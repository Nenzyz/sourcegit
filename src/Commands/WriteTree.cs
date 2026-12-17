using System.Threading.Tasks;

namespace SourceGit.Commands
{
    public class WriteTree : Command
    {
        public WriteTree(string repo)
        {
            WorkingDirectory = repo;
            Context = repo;
            Args = "write-tree";
        }

        public async Task<string> GetResultAsync()
        {
            var rs = await ReadToEndAsync().ConfigureAwait(false);
            return rs.IsSuccess ? rs.StdOut.Trim() : null;
        }
    }
}
