namespace SourceGit.Models
{
    /// <summary>A whole-directory copy of an untracked nested repository (Tower's GTBackupManager).</summary>
    public class NestedRepoBackup
    {
        public string Path { get; init; }
        public string Folder { get; init; }
    }
}
