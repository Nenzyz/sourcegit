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
        /// </summary>
        public static CheckoutAction TryCreate(string name, string prevRef, bool prevDetached, string target, bool targetDetached,
            Models.DealWithLocalChanges mode, Models.WorkingTreeSnapshot snapshot)
        {
            if (string.IsNullOrEmpty(prevRef))
                return null;
            if (mode == Models.DealWithLocalChanges.Discard && snapshot == null)
                return null;
            return new CheckoutAction(name, prevRef, prevDetached, target, targetDetached, mode, snapshot);
        }

        public override async Task<bool> UndoAsync(Models.IUndoContext ctx)
        {
            if (!await CheckoutHelper.CheckoutAsync(ctx, _prevRef, _prevDetached, _mode))
                return false;
            if (_snapshot != null)
                return await Commands.WorkingTreeSnapshot.RestoreAsync(ctx.RepoPath, _snapshot, ctx.Log);
            return true;
        }

        public override Task<bool> RedoAsync(Models.IUndoContext ctx)
        {
            return CheckoutHelper.CheckoutAsync(ctx, _target, _targetDetached, _mode);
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
