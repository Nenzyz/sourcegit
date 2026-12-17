namespace SourceGit.Models
{
    public interface IUndoContext
    {
        string RepoPath { get; }
        ICommandLog Log { get; }
        string CommitMessage { get; set; }
        void Complete();
    }
}
