namespace SourceGit.Commands
{
    public class StashStore : Command
    {
        public StashStore(string repo, string sha, string message)
        {
            WorkingDirectory = repo;
            Context = repo;
            Args = $"stash store -m {message.Quoted()} {sha}";
        }
    }
}
