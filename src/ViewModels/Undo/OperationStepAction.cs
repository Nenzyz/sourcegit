using System.Threading.Tasks;

namespace SourceGit.ViewModels.Undo
{
    /// <summary>
    ///     Undo/redo of one Continue / Commit step of an operation in progress. Undo replays the operation up to the
    ///     step and restores the snapshot taken just before it (Tower's GTGitReplayMergeSequenceAction); redo runs the step again.
    /// </summary>
    public class OperationStepAction : Models.UndoableAction
    {
        public override string Name => _name;

        public OperationStepAction(string name, HistoryOperation op, int index, OperationTracker tracker)
        {
            _name = name;
            _op = op;
            _index = index;
            _tracker = tracker;
            _op.AddRef();
        }

        public override async Task<bool> UndoAsync(Models.IUndoContext ctx)
        {
            if (_index >= _op.Steps.Count)
                return false;
            if (!await OperationReplay.RunProtectedAsync(ctx, _op, _tracker, _index, _op.Steps[_index].Before))
                return false;

            await _tracker.SetActiveAsync(ctx.RepoPath, _op);
            await ctx.UpdateSubmodulesAsync();
            return true;
        }

        public override async Task<bool> RedoAsync(Models.IUndoContext ctx)
        {
            if (_index >= _op.Steps.Count)
                return false;
            if (!await OperationReplay.RunStepAsync(ctx, _op, _op.Steps[_index]))
                return false;

            _op.Position = _index + 1;
            if (await OperationState.DetectAsync(ctx.RepoPath) != OperationKind.None)
                await _tracker.SetActiveAsync(ctx.RepoPath, _op);
            else if (_tracker.Active == _op)
                await _tracker.ClearAsync(ctx.RepoPath);
            await ctx.UpdateSubmodulesAsync();
            return true;
        }

        public override Task ReleaseAsync(string repoPath) => _op.ReleaseRefAsync(repoPath);

        private readonly string _name;
        private readonly HistoryOperation _op;
        private readonly int _index;
        private readonly OperationTracker _tracker;
    }
}
