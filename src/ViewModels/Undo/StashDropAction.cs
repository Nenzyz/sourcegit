using System;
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
        ///     Returns null (not recorded, "cannot be undone") when the stash sha is unknown or cannot be pinned.
        ///     Call order: read the stash sha BEFORE running the drop (it is gone from the stash list afterwards).
        ///     Calling this method itself AFTER the drop is fine: the commit is still in the object store until gc. The stash commit is pinned under refs/sourcegit/undo/&lt;id&gt;/stash
        ///     so the undo survives gc; a non-null action owns that ref (the UndoStack releases it, or call
        ///     <see cref="ReleaseAsync"/> if you do not record it). Nothing is pinned when this returns null.
        /// </summary>
        public static async Task<StashDropAction> TryCreateAsync(string repo, string name, string sha, string message)
        {
            if (string.IsNullOrEmpty(sha))
                return null;

            var id = Guid.NewGuid().ToString("N");
            if (!await StashHelper.PinAsync(repo, id, sha))
                return null;

            return new StashDropAction(name, sha, message) { _pinId = id };
        }

        public override Task ReleaseAsync(string repoPath)
        {
            return StashHelper.UnpinAsync(repoPath, _pinId);
        }

        public override async Task<bool> UndoAsync(Models.IUndoContext ctx)
        {
            return await new Commands.StashStore(ctx.RepoPath, _sha, _message).Use(ctx.Log).ExecAsync();
        }

        public override Task<bool> RedoAsync(Models.IUndoContext ctx)
        {
            return StashHelper.DropByShaAsync(ctx, _sha);
        }

        private string _pinId;
        private readonly string _name, _sha, _message;
    }
}
