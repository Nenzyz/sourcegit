using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using Xunit;
using Snap = SourceGit.Commands.WorkingTreeSnapshot;

namespace SourceGit.Tests.Commands
{
    /// <summary>
    ///     Counts files in the process-wide temp directory, so it must not overlap with any other test that creates
    ///     snapshots/temp indexes (those create transient "sourcegit-undo-*" files). DisableParallelization makes this
    ///     collection run alone, after the parallel ones finish.
    /// </summary>
    [CollectionDefinition(Name, DisableParallelization = true)]
    public class TempDirIsolationCollection
    {
        public const string Name = "temp-dir-isolation";
    }

    [Collection(TempDirIsolationCollection.Name)]
    public class WorkingTreeSnapshotTempFileTests
    {
        private static int TempLeftovers() => Directory.GetFiles(Path.GetTempPath(), "sourcegit-undo-*").Length;

        [Fact]
        public async Task FailedCaptureLeavesNoTempFiles()
        {
            using var repo = new TempRepo();
            repo.Write("a.txt", "base");
            repo.Commit("base");
            var before = TempLeftovers();

            // a path that exists nowhere makes `git add` fail after the temp files exist
            Assert.Null(await Snap.CaptureAsync(repo.Path, new List<string> { "no-such-file.txt" }, false));
            Assert.Equal(before, TempLeftovers());
        }
    }
}
