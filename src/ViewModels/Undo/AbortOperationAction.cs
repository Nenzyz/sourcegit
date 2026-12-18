using System.Threading.Tasks;

namespace SourceGit.ViewModels.Undo
{
    /// <summary>Undo of "Abort": replays the operation to where it was and restores the state captured just before the abort.</summary>
    public class AbortOperationAction : Models.UndoableAction
    {
        public override string Name => _name;

        public AbortOperationAction(string name, HistoryOperation op, int position, Models.WorkingTreeSnapshot beforeAbort, OperationTracker tracker)
        {
            _name = name;
            _op = op;
            _position = position;
            _beforeAbort = beforeAbort;
            _tracker = tracker;
            _op.AddRef();
        }

        public override async Task<bool> UndoAsync(Models.IUndoContext ctx)
        {
            if (!await OperationReplay.RunProtectedAsync(ctx, _op, _tracker, _position, _beforeAbort))
                return false;

            await _tracker.SetActiveAsync(ctx.RepoPath, _op);
            await ctx.UpdateSubmodulesAsync();
            return true;
        }

        public override async Task<bool> RedoAsync(Models.IUndoContext ctx)
        {
            var running = await OperationState.DetectAsync(ctx.RepoPath);
            if (running == OperationKind.None)
                return false;
            if (_tracker.Active != _op || running != _op.Kind)
            {
                ctx.Log?.AppendLine(OperationReplay.ForeignOperationMessage);
                return false;
            }

            if (!await OperationState.Abort(ctx.RepoPath, running).Use(ctx.Log).ExecAsync())
                return false;

            if (_tracker.Active == _op)
                await _tracker.ClearAsync(ctx.RepoPath);
            await ctx.UpdateSubmodulesAsync();
            return true;
        }

        public override async Task ReleaseAsync(string repoPath)
        {
            await Commands.WorkingTreeSnapshot.ReleaseAsync(repoPath, _beforeAbort);
            await _op.ReleaseRefAsync(repoPath);
        }

        private readonly string _name;
        private readonly HistoryOperation _op;
        private readonly int _position;
        private readonly Models.WorkingTreeSnapshot _beforeAbort;
        private readonly OperationTracker _tracker;
    }
}
