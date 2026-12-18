using System.Threading.Tasks;

namespace SourceGit.ViewModels.Undo
{
    public static class CheckoutHelper
    {
        /// <summary>Current HEAD: the branch name, or the commit sha with Detached = true.</summary>
        public static async Task<(string Ref, bool Detached)> QueryHeadAsync(string repo)
        {
            var branch = await new Commands.QueryCurrentBranch(repo).GetResultAsync();
            if (!string.IsNullOrEmpty(branch))
                return (branch, false);

            var sha = await new Commands.QueryRevisionByRefName(repo, "HEAD") { RaiseError = false }.GetResultAsync();
            return (sha, true);
        }

        /// <summary>
        ///     Undo/redo checkout. Never forces: whatever mode the original checkout used, local changes present now
        ///     (including edits made after that checkout) are auto-stashed, the checkout runs, <paramref name="afterCheckout"/>
        ///     runs (e.g. restoring a Discard-mode snapshot) and the stash is re-applied. If the re-apply conflicts the
        ///     stash is kept and the call reports failure. A clean tree skips the stash entirely.
        /// </summary>
        public static async Task<bool> CheckoutAsync(Models.IUndoContext ctx, string target, bool detached, Models.DealWithLocalChanges mode,
            System.Func<Task<bool>> afterCheckout = null)
        {
            var repo = ctx.RepoPath;

            async Task<bool> RunCheckoutAsync()
            {
                var ok = detached
                    ? await new Commands.Checkout(repo).Use(ctx.Log).CommitAsync(target, false)
                    : await new Commands.Checkout(repo).Use(ctx.Log).BranchAsync(target, false);

                if (ok && afterCheckout != null)
                    ok = await afterCheckout();
                return ok;
            }

            // DoNothing runs the plain checkout, which git itself refuses during a conflict.
            if (mode == Models.DealWithLocalChanges.DoNothing)
                return await RunCheckoutAsync();

            return await AutoStash.RunAsync(ctx, RunCheckoutAsync);
        }
    }
}
