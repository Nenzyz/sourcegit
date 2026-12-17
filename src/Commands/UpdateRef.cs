using System.Threading.Tasks;

namespace SourceGit.Commands
{
    public class UpdateRef : Command
    {
        public UpdateRef(string repo)
        {
            WorkingDirectory = repo;
            Context = repo;
        }

        public async Task<bool> SetAsync(string refName, string sha)
        {
            Args = $"update-ref {refName} {sha}";
            return await ExecAsync().ConfigureAwait(false);
        }

        public async Task<bool> DeleteAsync(string refName)
        {
            Args = $"update-ref -d {refName}";
            return await ExecAsync().ConfigureAwait(false);
        }
    }
}
