using System;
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
        ///     Build the action after a successful commit and pin both commits under
        ///     refs/sourcegit/undo/&lt;id&gt;/ so that undo/redo survive gc (an amended commit is otherwise unreachable).
        ///     Returns null when the new HEAD is unknown: the commit itself stands, but it is not recorded
        ///     (cannot be undone), and nothing is pinned.
        ///     An empty <paramref name="headBefore"/> is valid (initial commit).
        ///     Caller contract: a non-null action owns the pinned refs. Hand it to the UndoStack, or call
        ///     <see cref="ReleaseAsync"/> if you do not record it.
        /// </summary>
        public static async Task<CommitAction> TryCreateAsync(string repo, string name, string headBefore, string headAfter, string message)
        {
            if (string.IsNullOrEmpty(headAfter))
                return null;

            var action = new CommitAction(name, headBefore, headAfter, message) { _pinId = Guid.NewGuid().ToString("N") };
            var updater = new Commands.UpdateRef(repo) { RaiseError = false };
            var ok = await updater.SetAsync(action.PinRef("after"), headAfter);
            if (ok && !string.IsNullOrEmpty(headBefore))
                ok = await new Commands.UpdateRef(repo) { RaiseError = false }.SetAsync(action.PinRef("before"), headBefore);

            if (!ok)
            {
                await action.ReleaseAsync(repo);
                return null;
            }

            return action;
        }

        /// <summary>Deletes the pinned refs (no-op for an action that was never pinned).</summary>
        public override async Task ReleaseAsync(string repoPath)
        {
            if (_pinId == null)
                return;

            await new Commands.UpdateRef(repoPath) { RaiseError = false }.DeleteAsync(PinRef("before"));
            await new Commands.UpdateRef(repoPath) { RaiseError = false }.DeleteAsync(PinRef("after"));
        }

        private string PinRef(string leaf) => $"{Commands.WorkingTreeSnapshot.RefPrefix}{_pinId}/{leaf}";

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
        private string _pinId;
    }
}
