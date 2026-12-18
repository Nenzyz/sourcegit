namespace SourceGit.Commands
{
    /// <summary>Checks out a commit inside an initialised submodule. Never forced: git refuses if local changes would be lost.</summary>
    public class SubmoduleCheckout : Command
    {
        public SubmoduleCheckout(string submoduleDir, string sha)
        {
            WorkingDirectory = submoduleDir;
            Context = submoduleDir;
            Args = $"checkout -q --detach {sha}";
        }
    }
}
