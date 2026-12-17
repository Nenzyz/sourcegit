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
        ///     failed after a capture, release the captured snapshots with
        ///     <see cref="Commands.WorkingTreeSnapshot.ReleaseAsync"/>.
        /// </summary>
        public static async Task<StashApplyAction> TryCreateAsync(string repo, string name, Models.WorkingTreeSnapshot before,
            Models.WorkingTreeSnapshot after, string sha, string message, bool wasPop)
        {
            if (before == null || after == null || string.IsNullOrEmpty(sha))
            {
                await Commands.WorkingTreeSnapshot.ReleaseAsync(repo, before);
                await Commands.WorkingTreeSnapshot.ReleaseAsync(repo, after);
                return null;
            }

            return new StashApplyAction(name, before, after, sha, message, wasPop);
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
            await Commands.WorkingTreeSnapshot.ReleaseAsync(repoPath, _before);
            await Commands.WorkingTreeSnapshot.ReleaseAsync(repoPath, _after);
        }

        private readonly string _name, _sha, _message;
        private readonly bool _wasPop;
        private readonly Models.WorkingTreeSnapshot _before, _after;
    }
}
