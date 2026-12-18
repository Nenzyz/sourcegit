namespace SourceGit.Models
{
    public class UnmergedEntry
    {
        public string Mode { get; init; }
        public string Sha { get; init; }
        public int Stage { get; init; }
        public string Path { get; init; }
    }
}
