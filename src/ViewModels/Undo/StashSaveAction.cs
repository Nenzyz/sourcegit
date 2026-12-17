using System;
using System.Threading.Tasks;

namespace SourceGit.ViewModels.Undo
{
    public class StashSaveAction : Models.UndoableAction
    {
        public override string Name => _name;

        public StashSaveAction(string name, Models.WorkingTreeSnapshot before, Models.WorkingTreeSnapshot after, string sha, string message)
        {
            _name = name;
            _before = before;
            _after = after;
            _sha = sha;
            _message = message;
        }

        /// <summary>
        ///     Build the action after a successful stash save. Returns null (not recorded, "cannot be undone") when
        ///     a snapshot or the stash sha is missing. Find the sha with <see cref="StashHelper.FindNewStashAsync"/>,
        ///     which yields null for a multi-entry save.
        ///     Snapshot contract: both snapshots are pinned under refs/sourcegit/undo/. When this returns null it has
        ///     released whichever were non-null; when it returns an action, the action owns both. If the stash itself
        ///     failed (or "after" was captured but the action will not be recorded), release the captured snapshots
        ///     with <see cref="StashHelper.ReleaseSnapshotsAsync"/>. "before" is captured BEFORE the stash, "after"
        ///     AFTER it; the stash commit is pinned too (<paramref name="sha"/> from
        ///     <see cref="StashHelper.FindNewStashAsync"/>, whose list must be read BEFORE the stash).
        /// </summary>
        public static async Task<StashSaveAction> TryCreateAsync(string repo, string name, Models.WorkingTreeSnapshot before,
            Models.WorkingTreeSnapshot after, string sha, string message)
        {
            var id = Guid.NewGuid().ToString("N");
            if (before == null || after == null || string.IsNullOrEmpty(sha) || !await StashHelper.PinAsync(repo, id, sha))
            {
                await StashHelper.ReleaseSnapshotsAsync(repo, before, after);
                return null;
            }

            return new StashSaveAction(name, before, after, sha, message) { _pinId = id };
        }

        public override async Task<bool> UndoAsync(Models.IUndoContext ctx)
        {
            if (!await Commands.WorkingTreeSnapshot.RestoreAsync(ctx.RepoPath, _before, ctx.Log))
                return false;
            return await StashHelper.DropByShaAsync(ctx, _sha);
        }

        public override async Task<bool> RedoAsync(Models.IUndoContext ctx)
        {
            if (!await new Commands.StashStore(ctx.RepoPath, _sha, _message).Use(ctx.Log).ExecAsync())
                return false;
            return await Commands.WorkingTreeSnapshot.RestoreAsync(ctx.RepoPath, _after, ctx.Log);
        }

        public override async Task ReleaseAsync(string repoPath)
        {
            await StashHelper.ReleaseSnapshotsAsync(repoPath, _before, _after);
            await StashHelper.UnpinAsync(repoPath, _pinId);
        }

        private string _pinId;
        private readonly string _name, _sha, _message;
        private readonly Models.WorkingTreeSnapshot _before, _after;
    }
}
