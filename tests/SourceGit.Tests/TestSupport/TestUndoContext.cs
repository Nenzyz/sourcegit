namespace SourceGit.Tests
{
    public class TestUndoContext : SourceGit.Models.IUndoContext
    {
        private class NullLog : SourceGit.Models.ICommandLog
        {
            public void AppendLine(string line) { }
        }

        public TestUndoContext(string repoPath) { RepoPath = repoPath; }
        public string RepoPath { get; }
        public SourceGit.Models.ICommandLog Log { get; } = new NullLog();
        public string CommitMessage { get; set; } = string.Empty;
        public int CompleteCount { get; private set; }
        public void Complete() => CompleteCount++;
    }
}
