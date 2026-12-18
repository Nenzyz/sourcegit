using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using Xunit;
using Snap = SourceGit.Commands.WorkingTreeSnapshot;

namespace SourceGit.Tests.Commands
{
    public class WorkingTreeSnapshotTempFileTests
    {
        // The snapshot code writes its transient files under UndoTempFiles.Root. The test points that root at a
        // directory of its own, so files other tests, other test processes (another worktree) or the app create in the
        // shared system temp directory cannot be counted.
        [Fact]
        public async Task FailedCaptureLeavesNoTempFiles()
        {
            using var repo = new TempRepo();
            repo.Write("a.txt", "base");
            repo.Commit("base");

            var own = Path.Combine(Path.GetTempPath(), "ls-own-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(own);
            try
            {
                using (SourceGit.Commands.UndoTempFiles.UseRoot(own))
                {
                    // noise another process would produce in the system temp dir
                    var noise = Path.Combine(Path.GetTempPath(), "sourcegit-undo-" + Guid.NewGuid().ToString("N") + ".index");
                    await File.WriteAllTextAsync(noise, "x");
                    try
                    {
                        // a path that exists nowhere makes `git add` fail after the temp files exist
                        Assert.Null(await Snap.CaptureAsync(repo.Path, new List<string> { "no-such-file.txt" }, false));
                        Assert.Empty(Directory.GetFileSystemEntries(own));
                    }
                    finally
                    {
                        File.Delete(noise);
                    }
                }
            }
            finally
            {
                Directory.Delete(own, true);
            }
        }

        [Fact]
        public async Task TheTempRootIsUsedByTheSnapshotCode()
        {
            using var repo = new TempRepo();
            repo.Write("a.txt", "base");
            repo.Commit("base");
            var own = Path.Combine(Path.GetTempPath(), "ls-own-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(own);
            try
            {
                var seen = 0;
                using (SourceGit.Commands.UndoTempFiles.UseRoot(own))
                {
                    var watcher = new FileSystemWatcher(own) { EnableRaisingEvents = true };
                    watcher.Created += (_, _) => seen++;
                    var snap = await Snap.CaptureAsync(repo.Path, null, false);
                    Assert.NotNull(snap);
                    await Task.Delay(200);
                    watcher.Dispose();
                    await Snap.ReleaseAsync(repo.Path, snap);
                }

                Assert.True(seen > 0, "the temp index must be created under the injected root");
                Assert.Empty(Directory.GetFileSystemEntries(own));
            }
            finally
            {
                Directory.Delete(own, true);
            }
        }
    }
}
