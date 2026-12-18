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
            string stashSha = null;

            if (mode != Models.DealWithLocalChanges.DoNothing &&
                await new Commands.CountLocalChanges(repo, true).GetResultAsync() > 0)
            {
                // Untracked files are set aside too (ignored ones are not): a snapshot restore deletes files created after it.
                var before = await StashHelper.ListAsync(repo);
                if (!await new Commands.Stash(repo).Use(ctx.Log).PushAsync("UNDO_AUTO_STASH", true))
                    return false;
                stashSha = (await StashHelper.FindNewStashAsync(repo, before))?.SHA;
                if (stashSha == null)
                {
                    ctx.Log?.AppendLine("Could not identify the auto-stash; your local changes are safe in the stash list.");
                    return false;
                }
            }

            var ok = detached
                ? await new Commands.Checkout(repo).Use(ctx.Log).CommitAsync(target, false)
                : await new Commands.Checkout(repo).Use(ctx.Log).BranchAsync(target, false);

            if (ok && afterCheckout != null)
                ok = await afterCheckout();

            if (stashSha != null)
            {
                // Pop by sha: another process or hook may have pushed a stash in between.
                var entry = (await StashHelper.ListAsync(repo)).Find(x => x.SHA.Equals(stashSha, System.StringComparison.Ordinal));
                if (entry == null || !await new Commands.Stash(repo).Use(ctx.Log).PopAsync(entry.Name))
                {
                    ctx.Log?.AppendLine("Failed to reapply your local changes after the checkout; they are safe in the stash list.");
                    return false;
                }
            }

            return ok;
        }
    }
}
