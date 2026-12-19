using System;
using System.Collections.Generic;

namespace SourceGit.ViewModels
{
    /// <summary>
    ///     Pure helpers for the single-list Working Copy: one row per changed path plus its staging state.
    /// </summary>
    public static class WorkingCopyEntries
    {
        /// <param name="all">WorkingCopy._cached.</param>
        /// <param name="amendStaged">Staged changes when amending, otherwise null.</param>
        /// <param name="filter">Case-insensitive path filter, may be empty.</param>
        public static List<Models.Change> Build(List<Models.Change> all, List<Models.Change> amendStaged, string filter)
        {
            var noFilter = string.IsNullOrEmpty(filter);
            var rs = new List<Models.Change>();
            var seen = new HashSet<string>();

            foreach (var c in all)
            {
                seen.Add(c.Path);
                if (noFilter || c.Path.Contains(filter, StringComparison.OrdinalIgnoreCase))
                    rs.Add(c);
            }

            if (amendStaged != null)
            {
                foreach (var c in amendStaged)
                {
                    if (seen.Contains(c.Path))
                        continue;
                    if (noFilter || c.Path.Contains(filter, StringComparison.OrdinalIgnoreCase))
                        rs.Add(c);
                }
            }

            rs.Sort((l, r) => Models.FileSort.CompareChangePaths(l.Path, r.Path));
            return rs;
        }

        /// <param name="amendStagedPaths">Paths staged relative to the amended commit, or null when not amending.</param>
        public static Models.StagingState Of(Models.Change c, HashSet<string> amendStagedPaths)
        {
            if (c.IsConflicted)
                return Models.StagingState.Unstageable;

            var hasIndex = amendStagedPaths != null ? amendStagedPaths.Contains(c.Path) : c.Index != Models.ChangeState.None;
            var hasWorkTree = c.WorkTree != Models.ChangeState.None;

            if (hasIndex && hasWorkTree)
                return Models.StagingState.Partial;
            return hasIndex ? Models.StagingState.Staged : Models.StagingState.Unstaged;
        }

        // T1: Partial opens on the Unstaged diff.
        public static bool DefaultTabIsUnstaged(Models.StagingState s)
        {
            return s != Models.StagingState.Staged;
        }

        // T2: after a refresh, leave a tab that no longer has content. null = keep the current tab.
        public static bool? NextTabAfterRefresh(bool currentIsUnstaged, Models.StagingState s)
        {
            if (currentIsUnstaged && s == Models.StagingState.Staged)
                return false;
            if (!currentIsUnstaged && s == Models.StagingState.Unstaged)
                return true;
            return null;
        }
    }
}
