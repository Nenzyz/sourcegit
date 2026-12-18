using System.Collections.Generic;

namespace SourceGit.Models
{
    public class WorkingTreeSnapshot
    {
        public string Id { get; init; }
        public string IndexCommit { get; init; }
        public string WorktreeCommit { get; init; }
        public string UnmergedCommit { get; init; } // null when the index had no unmerged entries
        public List<string> Paths { get; init; } // null = whole repository
        public bool IncludeIgnored { get; init; }
        public List<NestedRepoBackup> Backups { get; init; } // null = no nested repositories
    }
}
