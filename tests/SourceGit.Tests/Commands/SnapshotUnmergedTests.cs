using System.Collections.Generic;
using System.Threading.Tasks;
using Xunit;
using Snap = SourceGit.Commands.WorkingTreeSnapshot;

namespace SourceGit.Tests.Commands
{
    public class SnapshotUnmergedTests
    {
        [Fact]
        public async Task CaptureDuringConflictRoundTrips()
        {
            using var repo = new TempRepo();
            repo.MakeMergeConflict();
            var markers = repo.Read("c.txt");
            var s = await Snap.CaptureAsync(repo.Path, null, false);
            Assert.NotNull(s);
            Assert.NotNull(s.UnmergedCommit);

            repo.Git("checkout", "--theirs", "c.txt");
            repo.Git("add", "c.txt");
            repo.Write("new.txt", "created later");

            Assert.True(await Snap.RestoreAsync(repo.Path, s, null));
            Assert.Equal(markers, repo.Read("c.txt"));
            Assert.False(repo.Exists("new.txt"));
            Assert.Equal(3, (await new SourceGit.Commands.QueryUnmergedEntries(repo.Path).GetResultAsync()).Count);
            await Snap.ReleaseAsync(repo.Path, s);
            Assert.Equal(string.Empty, repo.Git("for-each-ref", "refs/sourcegit/undo/"));
        }

        [Fact]
        public async Task PathLimitedCaptureIgnoresConflictsOutsideScope()
        {
            using var repo = new TempRepo();
            repo.Write("other.txt", "x");
            repo.Commit("x");
            repo.MakeMergeConflict();
            repo.Write("other.txt", "edited");
            var s = await Snap.CaptureAsync(repo.Path, new List<string> { "other.txt" }, false);
            Assert.NotNull(s);
            repo.Write("other.txt", "edited again");
            Assert.True(await Snap.RestoreAsync(repo.Path, s, null));
            Assert.Equal("edited", repo.Read("other.txt"));
            Assert.Equal(3, (await new SourceGit.Commands.QueryUnmergedEntries(repo.Path).GetResultAsync()).Count);
        }

        [Fact]
        public async Task SameContentDetectsChange()
        {
            using var repo = new TempRepo();
            repo.Write("a.txt", "a");
            repo.Commit();
            var a = await Snap.CaptureAsync(repo.Path, null, false);
            var b = await Snap.CaptureAsync(repo.Path, null, false);
            Assert.True(await Snap.SameContentAsync(repo.Path, a, b));
            repo.Write("a.txt", "changed");
            var c = await Snap.CaptureAsync(repo.Path, null, false);
            Assert.False(await Snap.SameContentAsync(repo.Path, a, c));
        }
    }
}
