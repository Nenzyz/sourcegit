using System.Collections.Generic;
using System.Threading.Tasks;

namespace SourceGit.Tests
{
    public class LogCapture : SourceGit.Models.ICommandLog
    {
        // Commands append from the stdout and stderr reader threads at once.
        private readonly object _lock = new();
        private readonly List<string> _lines = new();

        public List<string> Lines
        {
            get
            {
                lock (_lock)
                    return new List<string>(_lines);
            }
        }

        public void AppendLine(string line)
        {
            lock (_lock)
                _lines.Add(line);
        }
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
