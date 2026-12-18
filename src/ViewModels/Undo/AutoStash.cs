using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace SourceGit.ViewModels.Undo
{
    /// <summary>
    ///     Tower's auto-stash around an undo/redo step: local changes (untracked included) are set aside, the body runs
    ///     and the stash is re-applied. Never forces: git cannot stash while unmerged entries exist, so with a
    ///     conflict present the call fails before anything is touched. A clean tree skips the stash entirely.
    ///     If re-applying conflicts the stash is kept and the call reports failure.
    /// </summary>
    public static class AutoStash
    {
        public static async Task<bool> RunAsync(Models.IUndoContext ctx, Func<Task<bool>> body)
        {
            var repo = ctx.RepoPath;
            string stashSha = null;

            if ((await new Commands.QueryUnmergedEntries(repo).GetResultAsync()).Count > 0)
            {
                ctx.Log?.AppendLine("Cannot continue: resolve or abort the conflict first.");
                return false;
            }

            if (await new Commands.CountLocalChanges(repo, true).GetResultAsync() > 0)
            {
                // Untracked files are set aside too (ignored ones are not): a snapshot restore deletes files created after it.
                var before = await StashHelper.ListAsync(repo);
                if (!await new Commands.Stash(repo).Use(ctx.Log).PushAsync("UNDO_AUTO_STASH", true))
                    return false;
                // Nothing new in the list means nothing was set aside (e.g. only an untracked nested repo,
                // which "stash push -u" skips): continue without a pop. More than one new entry, or one that
                // cannot be matched, is ambiguous: fail and leave everything in the stash list.
                var known = new HashSet<string>(before.ConvertAll(x => x.SHA), StringComparer.Ordinal);
                var added = (await StashHelper.ListAsync(repo)).FindAll(x => !known.Contains(x.SHA));
                if (added.Count > 1)
                {
                    ctx.Log?.AppendLine("Could not identify the auto-stash; your local changes are safe in the stash list.");
                    return false;
                }

                stashSha = added.Count == 1 ? added[0].SHA : null;
                if (stashSha != null && await StashHelper.IsEmptyAsync(repo, stashSha))
                {
                    // Only an untracked nested repository was "stashed": git leaves it in place and records an empty
                    // entry. Popping that into a conflicted index would fail, so drop it and run without a stash.
                    await StashHelper.DropByShaAsync(ctx, stashSha);
                    stashSha = null;
                }
            }

            var ok = false;
            try
            {
                ok = await body();
            }
            catch (Exception e) when (stashSha != null)
            {
                // Never leave the user's changes only in the stash because the body threw.
                ctx.Log?.AppendLine($"Operation failed unexpectedly: {e.Message}");
                try
                {
                    await PopAsync(ctx, repo, stashSha);
                }
                catch (Exception popError)
                {
                    ctx.Log?.AppendLine($"Could not reapply your local changes: {popError.Message}; they are safe in the stash list.");
                }

                throw;
            }

            if (stashSha != null)
            {
                if (!await PopAsync(ctx, repo, stashSha))
                    return false;
            }

            return ok;
        }

        // Pop by sha: another process or hook may have pushed a stash in between.
        private static async Task<bool> PopAsync(Models.IUndoContext ctx, string repo, string stashSha)
        {
            var entry = (await StashHelper.ListAsync(repo)).Find(x => x.SHA.Equals(stashSha, StringComparison.Ordinal));
            if (entry == null || !await new Commands.Stash(repo).Use(ctx.Log).PopAsync(entry.Name))
            {
                ctx.Log?.AppendLine("Failed to reapply your local changes after the operation; they are safe in the stash list.");
                return false;
            }

            return true;
        }
    }
}
