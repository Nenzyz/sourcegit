using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace SourceGit.ViewModels.Undo
{
    public static class StashHelper
    {
        public static Task<List<Models.Stash>> ListAsync(string repo)
        {
            return new Commands.QueryStashes(repo).GetResultAsync();
        }

        /// <summary>
        ///     Release the before/after snapshots of a stash save or apply in one call. Either may be null.
        ///     Use it when "after" was captured but the action then failed or will not be recorded.
        ///     Note: "before" is captured BEFORE the git action, "after" is captured AFTER it succeeded.
        /// </summary>
        public static async Task ReleaseSnapshotsAsync(string repo, Models.WorkingTreeSnapshot before, Models.WorkingTreeSnapshot after)
        {
            await Commands.WorkingTreeSnapshot.ReleaseAsync(repo, before);
            await Commands.WorkingTreeSnapshot.ReleaseAsync(repo, after);
        }

        /// <summary>Pin a stash commit under refs/sourcegit/undo/&lt;id&gt;/stash so it survives gc. False on failure.</summary>
        public static Task<bool> PinAsync(string repo, string id, string sha)
        {
            return new Commands.UpdateRef(repo) { RaiseError = false }.SetAsync(PinRef(id), sha);
        }

        public static async Task UnpinAsync(string repo, string id)
        {
            if (id != null)
                await new Commands.UpdateRef(repo) { RaiseError = false }.DeleteAsync(PinRef(id));
        }

        private static string PinRef(string id) => $"{Commands.WorkingTreeSnapshot.RefPrefix}{id}/stash";

        /// <summary>
        ///     The single stash entry created since <paramref name="before"/> was listed.
        ///     <paramref name="before"/> must be read BEFORE the stash is created; reading it afterwards makes the
        ///     new entry look known and nothing is found.
        ///     Null when none was created or when MORE than one was (old-git batched pathspec stash):
        ///     such a save is not recorded ("cannot be undone").
        /// </summary>
        public static async Task<Models.Stash> FindNewStashAsync(string repo, List<Models.Stash> before)
        {
            var known = new HashSet<string>(StringComparer.Ordinal);
            foreach (var s in before)
                known.Add(s.SHA);

            Models.Stash found = null;
            foreach (var s in await ListAsync(repo))
            {
                if (known.Contains(s.SHA))
                    continue;
                if (found != null)
                    return null;
                found = s;
            }

            return found;
        }

        /// <summary>
        ///     True when the stash holds nothing: its worktree and index trees equal its base and its untracked part (if any)
        ///     is empty. git writes such an entry when the only "change" is an untracked embedded repository.
        /// </summary>
        public static async Task<bool> IsEmptyAsync(string repo, string sha)
        {
            var tree = await new Commands.QueryRevisionByRefName(repo, $"{sha}^{{tree}}").GetResultAsync();
            var baseTree = await new Commands.QueryRevisionByRefName(repo, $"{sha}^1^{{tree}}").GetResultAsync();
            var indexTree = await new Commands.QueryRevisionByRefName(repo, $"{sha}^2^{{tree}}").GetResultAsync();
            if (tree == null || tree != baseTree || tree != indexTree)
                return false;

            var untracked = await new Commands.QueryRevisionByRefName(repo, $"{sha}^3").GetResultAsync();
            return untracked == null || (await new Commands.QueryTreeEntries(repo, untracked).GetResultAsync()).Count == 0;
        }

        /// <summary>Drops the stash with this sha. Returns false when it is not in the list or the drop fails.</summary>
        public static async Task<bool> DropByShaAsync(Models.IUndoContext ctx, string sha)
        {
            foreach (var s in await ListAsync(ctx.RepoPath))
            {
                if (s.SHA.Equals(sha, StringComparison.Ordinal))
                    return await new Commands.Stash(ctx.RepoPath).Use(ctx.Log).DropAsync(s.Name);
            }

            return false;
        }
    }
}
