using System.Threading.Tasks;

namespace SourceGit.ViewModels.Undo
{
    public class IndexChangeAction : Models.UndoableAction
    {
        public override string Name => _name;

        public IndexChangeAction(string name, IndexState before, IndexState after)
        {
            _name = name;
            _before = before;
            _after = after;
        }

        /// <summary>
        ///     Snapshot the index (stage-0 tree plus unmerged entries). Returns null when it cannot be captured.
        /// </summary>
        public static Task<IndexState> CaptureAsync(string repo)
        {
            return IndexState.CaptureAsync(repo);
        }

        /// <summary>
        ///     Build the action from two captures. Returns null when either capture failed:
        ///     the stage/unstage itself must still run, but it is not recorded (cannot be undone).
        /// </summary>
        public static IndexChangeAction TryCreate(string name, IndexState before, IndexState after)
        {
            if (before == null || after == null)
                return null;
            return new IndexChangeAction(name, before, after);
        }

        public override async Task<bool> UndoAsync(Models.IUndoContext ctx)
        {
            return await _before.RestoreAsync(ctx.RepoPath, ctx.Log);
        }

        public override async Task<bool> RedoAsync(Models.IUndoContext ctx)
        {
            return await _after.RestoreAsync(ctx.RepoPath, ctx.Log);
        }

        public override async Task ReleaseAsync(string repoPath)
        {
            await _before.ReleaseAsync(repoPath);
            await _after.ReleaseAsync(repoPath);
        }

        private readonly string _name;
        private readonly IndexState _before;
        private readonly IndexState _after;
    }
}
