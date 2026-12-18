using System.Threading.Tasks;

namespace SourceGit.Models
{
    public interface IUndoContext
    {
        string RepoPath { get; }
        ICommandLog Log { get; }
        string CommitMessage { get; set; }
        Task UpdateSubmodulesAsync();
        void Complete();
    }
}
