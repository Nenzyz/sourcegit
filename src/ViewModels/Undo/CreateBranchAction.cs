using System.Threading.Tasks;

namespace SourceGit.ViewModels.Undo
{
    public class CreateBranchAction : Models.UndoableAction
    {
        public override string Name => _name;

        /// <param name="previousSha">Non-null when an existing branch was overwritten.</param>
        /// <param name="upstream">Full upstream ref or null.</param>
        /// <param name="previousUpstream">Required: upstream ref of the overwritten branch (restored on undo), or null when it had none.</param>
        public CreateBranchAction(string name, string branch, string sha, string previousSha, string upstream,
            bool checkedOut, string prevRef, bool prevDetached, Models.DealWithLocalChanges mode, Models.WorkingTreeSnapshot snapshot, string previousUpstream)
        {
            _previousUpstream = previousUpstream;
            _name = name;
            _branch = branch;
            _sha = sha;
            _previousSha = previousSha;
            _upstream = upstream;
            _checkedOut = checkedOut;
            _prevRef = prevRef;
            _prevDetached = prevDetached;
            _mode = mode;
            _snapshot = snapshot;
        }

        /// <summary>
        ///     Build the action after a successful create (and optional checkout). Returns null when it cannot be
        ///     undone/redone faithfully (unknown branch sha; checked out with an unknown previous HEAD; checked out
        ///     in Discard mode without a snapshot). The git operation itself stands; it is simply not recorded.
        ///     Snapshot contract (same as <see cref="CheckoutAction.TryCreateAsync"/>): when this returns null it has
        ///     already released <paramref name="snapshot"/>; when it returns an action, the action owns it. If the
        ///     capture succeeded but the git operation failed, call <see cref="CheckoutAction.ReleaseSnapshotAsync"/>.
        /// </summary>
        public static async Task<CreateBranchAction> TryCreateAsync(string repo, string name, string branch, string sha, string previousSha,
            string upstream, bool checkedOut, string prevRef, bool prevDetached, Models.DealWithLocalChanges mode, Models.WorkingTreeSnapshot snapshot,
            string previousUpstream)
        {
            var invalid = string.IsNullOrEmpty(sha) ||
                (checkedOut && string.IsNullOrEmpty(prevRef)) ||
                (checkedOut && mode == Models.DealWithLocalChanges.Discard && snapshot == null);
            if (invalid)
            {
                await CheckoutAction.ReleaseSnapshotAsync(repo, snapshot);
                return null;
            }

            return new CreateBranchAction(name, branch, sha, previousSha, upstream, checkedOut, prevRef, prevDetached, mode, snapshot, previousUpstream);
        }

        public override async Task<bool> UndoAsync(Models.IUndoContext ctx)
        {
            if (_checkedOut)
            {
                if (!await CheckoutHelper.CheckoutAsync(ctx, _prevRef, _prevDetached, _mode))
                    return false;
                if (_snapshot != null && !await Commands.WorkingTreeSnapshot.RestoreAsync(ctx.RepoPath, _snapshot, ctx.Log))
                    return false;
            }

            if (!string.IsNullOrEmpty(_previousSha))
            {
                if (!await new Commands.Branch(ctx.RepoPath, _branch).Use(ctx.Log).CreateAsync(_previousSha, true))
                    return false;

                // The overwritten branch had its own upstream; a vanished one must not fail the undo.
                if (!string.IsNullOrEmpty(_previousUpstream) &&
                    !await new Commands.BranchUpstream(ctx.RepoPath, _branch, _previousUpstream) { RaiseError = false }.Use(ctx.Log).ExecAsync())
                    ctx.Log?.AppendLine($"Could not restore upstream '{_previousUpstream}' of '{_branch}'");
                return true;
            }

            return await new Commands.Branch(ctx.RepoPath, _branch).Use(ctx.Log).DeleteLocalAsync(true);
        }

        public override async Task<bool> RedoAsync(Models.IUndoContext ctx)
        {
            if (!await new Commands.Branch(ctx.RepoPath, _branch).Use(ctx.Log).CreateAsync(_sha, !string.IsNullOrEmpty(_previousSha)))
                return false;

            if (!string.IsNullOrEmpty(_upstream) &&
                !await new Commands.BranchUpstream(ctx.RepoPath, _branch, _upstream).Use(ctx.Log).ExecAsync())
                return false;

            if (_checkedOut)
                return await CheckoutHelper.CheckoutAsync(ctx, _branch, false, _mode);
            return true;
        }

        public override Task ReleaseAsync(string repoPath)
        {
            return Commands.WorkingTreeSnapshot.ReleaseAsync(repoPath, _snapshot);
        }

        private readonly string _name, _branch, _sha, _previousSha, _upstream, _prevRef, _previousUpstream;
        private readonly bool _checkedOut, _prevDetached;
        private readonly Models.DealWithLocalChanges _mode;
        private readonly Models.WorkingTreeSnapshot _snapshot;
    }
}
