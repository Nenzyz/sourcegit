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
        ///     The single stash entry created since <paramref name="before"/> was listed.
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
