using System.Threading.Tasks;

namespace SourceGit.Commands
{
    public class CommitTree : Command
    {
        public CommitTree(string repo, string tree, string parent)
        {
            WorkingDirectory = repo;
            Context = repo;
            var p = string.IsNullOrEmpty(parent) ? string.Empty : $"-p {parent} ";
            Args = $"-c user.name=SourceGit -c user.email=undo@sourcegit.local commit-tree {tree} {p}-m \"SourceGit undo snapshot\"";
        }

        public async Task<string> GetResultAsync()
        {
            var rs = await ReadToEndAsync().ConfigureAwait(false);
            return rs.IsSuccess ? rs.StdOut.Trim() : null;
        }
    }
}
