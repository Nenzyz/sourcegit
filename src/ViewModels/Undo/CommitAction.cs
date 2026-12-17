using System.Threading.Tasks;

namespace SourceGit.ViewModels.Undo
{
    public class CommitAction : Models.UndoableAction
    {
        public override string Name => _name;

        /// <param name="headBefore">HEAD before the commit; null/empty when the branch was unborn.</param>
        public CommitAction(string name, string headBefore, string headAfter, string message)
        {
            _name = name;
            _before = headBefore;
            _after = headAfter;
            _message = message;
        }

        /// <summary>Current HEAD sha, or null for an unborn branch.</summary>
        public static Task<string> QueryHeadAsync(string repo)
        {
            return new Commands.QueryRevisionByRefName(repo, "HEAD") { RaiseError = false }.GetResultAsync();
        }

        /// <summary>
        ///     Build the action after a successful commit. Returns null when the new HEAD is unknown:
        ///     the commit itself stands, but it is not recorded (cannot be undone).
        ///     An empty <paramref name="headBefore"/> is valid (initial commit).
        /// </summary>
        public static CommitAction TryCreate(string name, string headBefore, string headAfter, string message)
        {
            if (string.IsNullOrEmpty(headAfter))
                return null;
            return new CommitAction(name, headBefore, headAfter, message);
        }

        public override async Task<bool> UndoAsync(Models.IUndoContext ctx)
        {
            bool ok;
            if (string.IsNullOrEmpty(_before))
                ok = await new Commands.UpdateRef(ctx.RepoPath).Use(ctx.Log).DeleteAsync("HEAD");
            else
                ok = await new Commands.Reset(ctx.RepoPath, _before, "--soft").Use(ctx.Log).ExecAsync();

            if (ok && string.IsNullOrEmpty(ctx.CommitMessage))
                ctx.CommitMessage = _message;
            return ok;
        }

        public override async Task<bool> RedoAsync(Models.IUndoContext ctx)
        {
            bool ok;
            if (string.IsNullOrEmpty(_before))
                ok = await new Commands.UpdateRef(ctx.RepoPath).Use(ctx.Log).SetAsync("HEAD", _after);
            else
                ok = await new Commands.Reset(ctx.RepoPath, _after, "--soft").Use(ctx.Log).ExecAsync();

            if (ok && ctx.CommitMessage == _message)
                ctx.CommitMessage = string.Empty;
            return ok;
        }

        private readonly string _name;
        private readonly string _before;
        private readonly string _after;
        private readonly string _message;
    }
}
