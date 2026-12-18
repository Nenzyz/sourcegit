using System.Threading.Tasks;
using SourceGit.ViewModels.Undo;
using Xunit;
using Snap = SourceGit.Commands.WorkingTreeSnapshot;

namespace SourceGit.Tests.Undo
{
    public class ConflictKindsTests
    {
        public static TheoryData<string> Kinds => new() { "both", "UD", "DU", "binary", "rename" };

        [Theory]
        [MemberData(nameof(Kinds))]
        public async Task SnapshotRestoreReproducesUnmergedEntriesExactly(string kind)
        {
            using var repo = new TempRepo();
            repo.MakeConflict(kind);
            var expected = repo.Git("ls-files", "-u");
            Assert.NotEqual(string.Empty, expected);

            var s = await Snap.CaptureAsync(repo.Path, null, false);
            Assert.NotNull(s);

            repo.GitAllowFail("add", "-A");
            Assert.Equal(string.Empty, repo.Git("ls-files", "-u"));

            Assert.True(await Snap.RestoreAsync(repo.Path, s, null));
            Assert.Equal(expected, repo.Git("ls-files", "-u"));
            await Snap.ReleaseAsync(repo.Path, s);
        }

        [Theory]
        [MemberData(nameof(Kinds))]
        public async Task IndexStateUndoRedoReproducesUnmergedEntriesExactly(string kind)
        {
            using var repo = new TempRepo();
            repo.MakeConflict(kind);
            var expected = repo.Git("ls-files", "-u");

            var before = await IndexChangeAction.CaptureAsync(repo.Path);
            repo.GitAllowFail("add", "-A");
            var afterLs = repo.Git("ls-files", "-s");
            var after = await IndexChangeAction.CaptureAsync(repo.Path);
            var action = IndexChangeAction.TryCreate("Stage", before, after);
            Assert.NotNull(action);
            var ctx = new TestUndoContext(repo.Path);

            Assert.True(await action.UndoAsync(ctx));
            Assert.Equal(expected, repo.Git("ls-files", "-u"));
            Assert.True(await action.RedoAsync(ctx));
            Assert.Equal(string.Empty, repo.Git("ls-files", "-u"));
            Assert.Equal(afterLs, repo.Git("ls-files", "-s"));
            await action.ReleaseAsync(repo.Path);
        }

        [Fact]
        public async Task PathsWithNewlinesAndLeadingQuotesSurvive()
        {
            if (System.OperatingSystem.IsWindows())
                return; // such file names are not valid on Windows

            using var repo = new TempRepo();
            repo.MakeConflict("both", "\"q\nname.txt");
            var expected = repo.Git("-c", "core.quotePath=false", "ls-files", "-u", "-z");
            Assert.Contains("\n", expected);

            var s = await Snap.CaptureAsync(repo.Path, null, false);
            Assert.NotNull(s);
            repo.GitAllowFail("add", "-A");
            Assert.True(await Snap.RestoreAsync(repo.Path, s, null));
            Assert.Equal(expected, repo.Git("-c", "core.quotePath=false", "ls-files", "-u", "-z"));
            await Snap.ReleaseAsync(repo.Path, s);
        }

        [Fact]
        public void SameAsDoesNotTreatFailedQueriesAsEqual()
        {
            Assert.False(new IndexState { Tree = "t", UnmergedCommit = "c1" }.SameAs(new IndexState { Tree = "t", UnmergedCommit = "c2" }));
            Assert.True(new IndexState { Tree = "t" }.SameAs(new IndexState { Tree = "t" }));
        }

        [Fact]
        public async Task TrackIndexChangeReleasesBeforeWhenOpThrows()
        {
            using var repo = new TempRepo();
            repo.MakeMergeConflict();
            await Assert.ThrowsAsync<System.InvalidOperationException>(() =>
                UndoRecorder.TrackIndexChangeAsync(repo.Path, () => throw new System.InvalidOperationException(), _ => { }, "Stage"));
            Assert.Equal(string.Empty, repo.Git("for-each-ref", "refs/sourcegit/undo/"));
        }
    }
}
