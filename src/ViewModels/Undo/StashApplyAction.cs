using System;
using System.Threading.Tasks;

namespace SourceGit.ViewModels.Undo
{
    public class StashApplyAction : Models.UndoableAction
    {
        public override string Name => _name;

        public StashApplyAction(string name, Models.WorkingTreeSnapshot before, Models.WorkingTreeSnapshot after, string sha, string message, bool wasPop)
        {
            _name = name;
            _before = before;
            _after = after;
            _sha = sha;
            _message = message;
            _wasPop = wasPop;
        }

        /// <summary>
        ///     Build the action after a successful apply/pop. Returns null (not recorded, "cannot be undone") when a
        ///     snapshot or the stash sha is missing.
        ///     Snapshot contract: both snapshots are pinned under refs/sourcegit/undo/. When this returns null it has
        ///     released whichever were non-null; when it returns an action, the action owns both. If the apply itself
        ///     failed (or "after" was captured but the action will not be recorded), release the captured snapshots
        ///     with <see cref="StashHelper.ReleaseSnapshotsAsync"/>. "before" is captured BEFORE the apply/pop,
        ///     "after" AFTER it succeeded. The stash commit is pinned too, so a popped stash can be stored back
        ///     after gc.
        /// </summary>
        public static async Task<StashApplyAction> TryCreateAsync(string repo, string name, Models.WorkingTreeSnapshot before,
            Models.WorkingTreeSnapshot after, string sha, string message, bool wasPop)
        {
            var id = Guid.NewGuid().ToString("N");
            if (before == null || after == null || string.IsNullOrEmpty(sha) || !await StashHelper.PinAsync(repo, id, sha))
            {
                await StashHelper.ReleaseSnapshotsAsync(repo, before, after);
                return null;
            }

            return new StashApplyAction(name, before, after, sha, message, wasPop) { _pinId = id };
        }

        public override async Task<bool> UndoAsync(Models.IUndoContext ctx)
        {
            if (!await Commands.WorkingTreeSnapshot.RestoreAsync(ctx.RepoPath, _before, ctx.Log))
                return false;
            if (_wasPop)
                return await new Commands.StashStore(ctx.RepoPath, _sha, _message).Use(ctx.Log).ExecAsync();
            return true;
        }

        public override async Task<bool> RedoAsync(Models.IUndoContext ctx)
        {
            if (!await Commands.WorkingTreeSnapshot.RestoreAsync(ctx.RepoPath, _after, ctx.Log))
                return false;
            if (_wasPop)
                return await StashHelper.DropByShaAsync(ctx, _sha);
            return true;
        }

        public override async Task ReleaseAsync(string repoPath)
        {
            await StashHelper.ReleaseSnapshotsAsync(repoPath, _before, _after);
            await StashHelper.UnpinAsync(repoPath, _pinId);
        }

        private string _pinId;
        private readonly string _name, _sha, _message;
        private readonly bool _wasPop;
        private readonly Models.WorkingTreeSnapshot _before, _after;
    }
}
