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

            // Tower never forces: git cannot stash while unmerged entries exist, so the entry fails before anything
            // is touched. DoNothing runs the plain checkout, which git itself refuses during a conflict.
            if (mode != Models.DealWithLocalChanges.DoNothing &&
                (await new Commands.QueryUnmergedEntries(repo).GetResultAsync()).Count > 0)
            {
                ctx.Log?.AppendLine("Cannot undo/redo the checkout: resolve or abort the conflict first.");
                return false;
            }

            if (mode != Models.DealWithLocalChanges.DoNothing &&
                await new Commands.CountLocalChanges(repo, true).GetResultAsync() > 0)
            {
                // Untracked files are set aside too (ignored ones are not): a snapshot restore deletes files created after it.
                var before = await StashHelper.ListAsync(repo);
                if (!await new Commands.Stash(repo).Use(ctx.Log).PushAsync("UNDO_AUTO_STASH", true))
                    return false;
                // Nothing new in the list means nothing was set aside (e.g. only an untracked nested repo,
                // which "stash push -u" skips): continue without a pop. More than one new entry, or one that
                // cannot be matched, is ambiguous: fail and leave everything in the stash list.
                var known = new System.Collections.Generic.HashSet<string>(before.ConvertAll(x => x.SHA), System.StringComparer.Ordinal);
                var added = (await StashHelper.ListAsync(repo)).FindAll(x => !known.Contains(x.SHA));
                if (added.Count > 1)
                {
                    ctx.Log?.AppendLine("Could not identify the auto-stash; your local changes are safe in the stash list.");
                    return false;
                }

                stashSha = added.Count == 1 ? added[0].SHA : null;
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
