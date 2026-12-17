using System.Threading.Tasks;

namespace SourceGit.ViewModels.Undo
{
    public class StashDropAction : Models.UndoableAction
    {
        public override string Name => _name;

        public StashDropAction(string name, string sha, string message)
        {
            _name = name;
            _sha = sha;
            _message = message;
        }

        /// <summary>
        ///     Returns null (not recorded) when the stash sha is unknown. Read the sha BEFORE dropping.
        ///     Holds no pinned refs (the dropped stash commit stays reachable only until gc, as in git itself),
        ///     so there is nothing to release.
        /// </summary>
        public static StashDropAction TryCreate(string name, string sha, string message)
        {
            return string.IsNullOrEmpty(sha) ? null : new StashDropAction(name, sha, message);
        }

        public override async Task<bool> UndoAsync(Models.IUndoContext ctx)
        {
            return await new Commands.StashStore(ctx.RepoPath, _sha, _message).Use(ctx.Log).ExecAsync();
        }

        public override Task<bool> RedoAsync(Models.IUndoContext ctx)
        {
            return StashHelper.DropByShaAsync(ctx, _sha);
        }

        private readonly string _name, _sha, _message;
    }
}
