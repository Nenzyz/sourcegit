using System.Threading.Tasks;

namespace SourceGit.ViewModels.Undo
{
    public class CheckoutAction : Models.UndoableAction
    {
        public override string Name => _name;

        public CheckoutAction(string name, string prevRef, bool prevDetached, string target, bool targetDetached,
            Models.DealWithLocalChanges mode, Models.WorkingTreeSnapshot snapshot)
        {
            _name = name;
            _prevRef = prevRef;
            _prevDetached = prevDetached;
            _target = target;
            _targetDetached = targetDetached;
            _mode = mode;
            _snapshot = snapshot;
        }

        /// <summary>
        ///     Snapshot the working tree before a Discard-mode checkout; null for the other modes.
        ///     Null is ambiguous for <see cref="Models.DealWithLocalChanges.Discard"/> (capture failed),
        ///     so callers go through <see cref="TryCreate"/>, which refuses that combination.
        /// </summary>
        public static async Task<Models.WorkingTreeSnapshot> CaptureIfDiscardAsync(string repo, Models.DealWithLocalChanges mode)
        {
            if (mode != Models.DealWithLocalChanges.Discard)
                return null;
            return await Commands.WorkingTreeSnapshot.CaptureAsync(repo, null, false);
        }

        /// <summary>
        ///     Build the action after a successful checkout. Returns null when it cannot be undone faithfully:
        ///     Discard mode without a snapshot (capture failed), or an unknown previous HEAD.
        ///     The checkout itself stands; it is simply not recorded.
        ///     Snapshot contract: a non-null <paramref name="snapshot"/> is pinned under refs/sourcegit/undo/.
        ///     When this method returns null it has already released the snapshot. When it returns an action,
        ///     the action owns the snapshot (the UndoStack releases it).
        ///     If the capture succeeded but the checkout itself failed, no action is ever created: call
        ///     <see cref="ReleaseSnapshotAsync"/> instead.
        /// </summary>
        public static async Task<CheckoutAction> TryCreateAsync(string repo, string name, string prevRef, bool prevDetached,
            string target, bool targetDetached, Models.DealWithLocalChanges mode, Models.WorkingTreeSnapshot snapshot)
        {
            if (string.IsNullOrEmpty(prevRef) || (mode == Models.DealWithLocalChanges.Discard && snapshot == null))
            {
                await ReleaseSnapshotAsync(repo, snapshot);
                return null;
            }

            return new CheckoutAction(name, prevRef, prevDetached, target, targetDetached, mode, snapshot);
        }

        /// <summary>Unpin a snapshot from <see cref="CaptureIfDiscardAsync"/> that will not be recorded. Null is a no-op.</summary>
        public static Task ReleaseSnapshotAsync(string repo, Models.WorkingTreeSnapshot snapshot)
        {
            return Commands.WorkingTreeSnapshot.ReleaseAsync(repo, snapshot);
        }

        public override async Task<bool> UndoAsync(Models.IUndoContext ctx)
        {
            return await CheckoutHelper.CheckoutAsync(ctx, _prevRef, _prevDetached, _mode,
                () => RestoreSnapshotAsync(ctx, _snapshot));
        }

        public override Task<bool> RedoAsync(Models.IUndoContext ctx)
        {
            return CheckoutHelper.CheckoutAsync(ctx, _target, _targetDetached, _mode);
        }

        internal static Task<bool> RestoreSnapshotAsync(Models.IUndoContext ctx, Models.WorkingTreeSnapshot snapshot)
        {
            return snapshot == null ? Task.FromResult(true) : Commands.WorkingTreeSnapshot.RestoreAsync(ctx.RepoPath, snapshot, ctx.Log);
        }

        public override Task ReleaseAsync(string repoPath)
        {
            return Commands.WorkingTreeSnapshot.ReleaseAsync(repoPath, _snapshot);
        }

        private readonly string _name;
        private readonly string _prevRef;
        private readonly bool _prevDetached;
        private readonly string _target;
        private readonly bool _targetDetached;
        private readonly Models.DealWithLocalChanges _mode;
        private readonly Models.WorkingTreeSnapshot _snapshot;
    }
}
