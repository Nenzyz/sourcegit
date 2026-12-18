using System;
using System.Linq;
using System.Threading.Tasks;
using Xunit;

namespace SourceGit.Tests.Commands
{
    public class CommandLogConcurrencyTests
    {
        // Command.ExecAsync receives stdout and stderr on two different threads and appends both to the same log;
        // an unsynchronised log list loses entries or stores nulls (seen as an NRE in CheckoutActionTests).
        [Fact]
        public async Task StdoutAndStderrLinesReachTheLogWithoutLossOrNulls()
        {
            if (OperatingSystem.IsWindows())
                return;

            const int n = 4000;
            using var repo = new TempRepo();
            for (var round = 0; round < 5; round++)
            {
                var log = new LogCapture();
                var script = $"for i in $(seq 1 {n}); do echo out$i; echo err$i >&2; done";
                var cmd = new SourceGit.Commands.Command
                {
                    WorkingDirectory = repo.Path,
                    Args = $"-c \"alias.noisy=!sh -c '{script}'\" noisy",
                    RaiseError = false,
                    Log = log,
                };

                Assert.True(await cmd.ExecAsync());
                Assert.DoesNotContain(log.Lines, l => l == null);
                Assert.Equal(n, log.Lines.Count(l => l.StartsWith("out")));
                Assert.Equal(n, log.Lines.Count(l => l.StartsWith("err")));
            }
        }
    }
}
