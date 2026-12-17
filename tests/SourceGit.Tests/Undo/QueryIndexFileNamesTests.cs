using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;
using Xunit;

namespace SourceGit.Tests.Undo
{
    public class QueryIndexFileNamesTests
    {
        private sealed class Capture : TraceListener
        {
            public readonly System.Text.StringBuilder Text = new();
            public override void Write(string message) => Text.Append(message);
            public override void WriteLine(string message) => Text.AppendLine(message);
        }

        [Fact]
        public async Task LogsALineWhenGitFailsAndReturnsEmptySet()
        {
            var notARepo = Path.Combine(Path.GetTempPath(), "sg-not-a-repo-" + System.Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(notARepo);
            var listener = new Capture();
            Trace.Listeners.Add(listener);
            try
            {
                var names = await new SourceGit.Commands.QueryIndexFileNames(notARepo).GetResultAsync();
                Assert.Empty(names);
                Assert.Contains("QueryIndexFileNames", listener.Text.ToString());
            }
            finally
            {
                Trace.Listeners.Remove(listener);
                Directory.Delete(notARepo, true);
            }
        }
    }
}
