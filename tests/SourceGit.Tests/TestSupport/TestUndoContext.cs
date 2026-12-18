using System.Collections.Generic;
using System.Threading.Tasks;

namespace SourceGit.Tests
{
    public class LogCapture : SourceGit.Models.ICommandLog
    {
        public List<string> Lines { get; } = new();
        public void AppendLine(string line) => Lines.Add(line);
    }

    public class TestUndoContext : SourceGit.Models.IUndoContext
    {
        private class NullLog : SourceGit.Models.ICommandLog
        {
            public void AppendLine(string line) { }
        }

        public TestUndoContext(string repoPath, SourceGit.Models.ICommandLog log = null)
        {
            RepoPath = repoPath;
            Log = log ?? new NullLog();
        }

        public string RepoPath { get; }
        public SourceGit.Models.ICommandLog Log { get; }
        public string CommitMessage { get; set; } = string.Empty;
        public int CompleteCount { get; private set; }
        public int UpdateSubmodulesCount { get; private set; }
        public Task UpdateSubmodulesAsync()
        {
            UpdateSubmodulesCount++;
            return Task.CompletedTask;
        }

        public void Complete() => CompleteCount++;
    }
}
