namespace SourceGit.Commands
{
    public class ReadTree : Command
    {
        public ReadTree(string repo, string treeish)
        {
            WorkingDirectory = repo;
            Context = repo;
            Args = $"read-tree {treeish}";
        }
    }
}
