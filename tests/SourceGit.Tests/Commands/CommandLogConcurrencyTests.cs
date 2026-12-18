using System;
using System.Linq;
using System.Threading.Tasks;
using Xunit;

namespace SourceGit.Tests.Commands
{
    /// <summary>A fact that is reported as skipped (not silently passed) on Windows, where the test needs `sh`.</summary>
    public sealed class FactNotOnWindowsAttribute : FactAttribute
    {
        public FactNotOnWindowsAttribute()
        {
            if (OperatingSystem.IsWindows())
                Skip = "needs a POSIX sh";
        }
    }

    public class CommandLogConcurrencyTests
    {
        // Command.ExecAsync receives stdout and stderr on two different threads and appends both to the same log and
        // error list; unsynchronised, they lose entries or store nulls (seen as an NRE in CheckoutActionTests).
        [FactNotOnWindows]
        public async Task StdoutAndStderrLinesReachTheLogAndTheErrorListWithoutLoss()
        {
            const int n = 4000;
            using var repo = new TempRepo();
            for (var round = 0; round < 5; round++)
            {
                var context = Guid.NewGuid().ToString("N"); // the notification event is static: pick out our own
                string raised = null;
                void OnRaised(SourceGit.Models.Notification x)
                {
                    if (x.Group == context)
                        raised = x.Message;
                }

                var log = new LogCapture();
                var script = $"for i in $(seq 1 {n}); do echo out$i; echo err$i >&2; done; exit 1";
                var cmd = new SourceGit.Commands.Command
                {
                    Context = context,
                    WorkingDirectory = repo.Path,
                    Args = $"-c \"alias.noisy=!sh -c '{script}'\" noisy",
                    Log = log,
                };

                SourceGit.Models.Notification.Raised += OnRaised;
                try
                {
                    Assert.False(await cmd.ExecAsync());
                }
                finally
                {
                    SourceGit.Models.Notification.Raised -= OnRaised;
                }

                var lines = log.Lines;
                Assert.DoesNotContain(lines, l => l == null);
                Assert.Equal(n, lines.Count(l => l.StartsWith("out")));
                Assert.Equal(n, lines.Count(l => l.StartsWith("err")));

                // Every line (stdout and stderr) went through the shared error list too.
                Assert.NotNull(raised);
                var errs = raised.Split('\n');
                Assert.Equal(n, errs.Count(l => l.StartsWith("out")));
                Assert.Equal(n, errs.Count(l => l.StartsWith("err")));
            }
        }
    }
}
