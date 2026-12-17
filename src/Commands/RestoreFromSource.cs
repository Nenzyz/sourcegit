namespace SourceGit.Commands
{
    public class RestoreFromSource : Command
    {
        public RestoreFromSource(string repo, string source, string pathspecFile)
        {
            WorkingDirectory = repo;
            Context = repo;
            var spec = string.IsNullOrEmpty(pathspecFile) ? "-- ." : $"--pathspec-from-file={pathspecFile.Quoted()}";
            Args = $"restore --source={source} --worktree --ignore-unmatch {spec}";
        }
    }
}
