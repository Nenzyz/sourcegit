namespace SourceGit.Commands
{
    public class BranchUpstream : Command
    {
        public BranchUpstream(string repo, string branch, string upstreamRef)
        {
            WorkingDirectory = repo;
            Context = repo;
            Args = $"branch {branch} --set-upstream-to={upstreamRef}";
        }
    }
}
