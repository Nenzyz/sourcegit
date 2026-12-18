using System.Threading.Tasks;

namespace SourceGit.ViewModels.Undo
{
    /// <summary>
    ///     Undo/redo of merge, rebase (incl. interactive), cherry-pick and revert, Tower style. Undo aborts the operation
    ///     while it is in progress, otherwise resets back to the pre-HEAD (hard + auto-stash; soft for the interactive
    ///     family; snapshot restore for no-commit variants). Redo re-runs the operation (new shas) via
    ///     <see cref="OperationReplay"/>.
    /// </summary>
    public class HistoryRewriteAction : Models.UndoableAction
    {
        public override string Name => _op.Name;

        public HistoryRewriteAction(HistoryOperation op, HistoryOutcome outcome, OperationTracker tracker)
        {
            _op = op;
            _outcome = outcome;
            _tracker = tracker;
            _op.AddRef();
        }

        public override async Task<bool> UndoAsync(Models.IUndoContext ctx)
        {
            var repo = ctx.RepoPath;
            var running = await OperationState.DetectAsync(repo);
            if (running != OperationKind.None && (_tracker.Active != _op || running != _op.Kind))
            {
                ctx.Log?.AppendLine(OperationReplay.ForeignOperationMessage); // not ours: leave it completely alone
                return false;
            }

            bool ok;
            if (running != OperationKind.None)
            {
                await ReleaseSxAsync(repo);
                _sx = await Commands.WorkingTreeSnapshot.CaptureAsync(repo, null, false); // null tolerated: redo re-creates the conflict without the partial resolution
                _positionAtUndo = _op.Position;
                ok = await OperationState.Abort(repo, running).Use(ctx.Log).ExecAsync();
            }
            else
            {
                _positionAtUndo = 0;
                if (_outcome == HistoryOutcome.Uncommitted)
                    ok = await Commands.WorkingTreeSnapshot.RestoreAsync(repo, _op.S0, ctx.Log);
                else if (_op.IsInteractive)
                    ok = await new Commands.Reset(repo, _op.PreHead, "--soft").Use(ctx.Log).ExecAsync(); // Tower: reset mode 2, no auto-stash
                else
                    ok = await AutoStash.RunAsync(ctx, () => new Commands.Reset(repo, _op.PreHead, "--hard").Use(ctx.Log).ExecAsync()); // Tower: mode 1 + auto-stash
            }

            if (ok)
            {
                _op.Position = 0;
                if (_tracker.Active == _op)
                    await _tracker.ClearAsync(repo);
                await ctx.UpdateSubmodulesAsync();
            }

            return ok;
        }

        public override async Task<bool> RedoAsync(Models.IUndoContext ctx)
        {
            var repo = ctx.RepoPath;
            // Tower: redo re-runs the operation (new shas), auto-stashed like every git-moving undo/redo.
            var ok = await OperationReplay.RunProtectedAsync(ctx, _op, _tracker, _positionAtUndo, _sx);
            if (!ok)
                return false;

            if (await OperationState.DetectAsync(repo) != OperationKind.None)
                await _tracker.SetActiveAsync(repo, _op);
            await ctx.UpdateSubmodulesAsync();
            return true;
        }

        public override async Task ReleaseAsync(string repoPath)
        {
            await ReleaseSxAsync(repoPath);
            await _op.ReleaseRefAsync(repoPath);
        }

        private async Task ReleaseSxAsync(string repo)
        {
            if (_sx != null)
                await Commands.WorkingTreeSnapshot.ReleaseAsync(repo, _sx);
            _sx = null;
        }

        private readonly HistoryOperation _op;
        private readonly HistoryOutcome _outcome;
        private readonly OperationTracker _tracker;
        private Models.WorkingTreeSnapshot _sx;
        private int _positionAtUndo;
    }
}
