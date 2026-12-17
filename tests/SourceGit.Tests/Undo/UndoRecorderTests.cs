using System.Threading.Tasks;
using SourceGit.ViewModels.Undo;
using Xunit;

namespace SourceGit.Tests.Undo
{
    public class UndoRecorderTests
    {
        [Fact]
        public async Task TracksOnlyRealIndexChanges()
        {
            using var repo = new TempRepo();
            repo.Write("a.txt", "1");
            repo.Commit();
            repo.Write("a.txt", "2");
            IndexChangeAction recorded = null;

            var ok = await UndoRecorder.TrackIndexChangeAsync(repo.Path, async () => { repo.Git("add", "a.txt"); return await Task.FromResult(true); }, a => recorded = a, "Stage");
            Assert.True(ok);
            Assert.NotNull(recorded);

            recorded = null;
            await UndoRecorder.TrackIndexChangeAsync(repo.Path, () => Task.FromResult(true), a => recorded = a, "No-op");
            Assert.Null(recorded); // index unchanged -> nothing recorded

            await UndoRecorder.TrackIndexChangeAsync(repo.Path, () => Task.FromResult(false), a => recorded = a, "Failed");
            Assert.Null(recorded); // failed op -> nothing recorded
        }

        [Fact]
        public async Task AttemptedDiscardIsRecordedEvenWhenGitReportedFailure()
        {
            using var repo = new TempRepo();
            repo.Write("a.txt", "1");
            repo.Write("b.txt", "1");
            repo.Commit();
            repo.Write("a.txt", "edit a");
            repo.Write("b.txt", "edit b");
            var changes = new System.Collections.Generic.List<SourceGit.Models.Change>
            {
                new SourceGit.Models.Change { Path = "a.txt", WorkTree = SourceGit.Models.ChangeState.Modified },
                new SourceGit.Models.Change { Path = "b.txt", WorkTree = SourceGit.Models.ChangeState.Modified },
            };
            var action = await DiscardAction.CaptureChangesAsync(repo.Path, "Discard 2", changes);
            repo.Git("checkout", "--", "a.txt"); // git "ran", discarded one file, then failed on the other

            DiscardAction recorded = null;
            await UndoRecorder.SettleDiscardAsync(repo.Path, action, true, a => recorded = a);
            Assert.Same(action, recorded);
            Assert.NotEqual(string.Empty, repo.Git("for-each-ref", "refs/sourcegit/undo/")); // pins kept

            Assert.True(await recorded.UndoAsync(new TestUndoContext(repo.Path)));
            Assert.Equal("edit a", repo.Read("a.txt"));
            Assert.Equal("edit b", repo.Read("b.txt"));
            await recorded.ReleaseAsync(repo.Path);
        }

        [Fact]
        public async Task DiscardThatNeverRanReleasesItsSnapshot()
        {
            using var repo = new TempRepo();
            repo.Write("a.txt", "1");
            repo.Commit();
            repo.Write("a.txt", "edit");
            var changes = new System.Collections.Generic.List<SourceGit.Models.Change>
            {
                new SourceGit.Models.Change { Path = "a.txt", WorkTree = SourceGit.Models.ChangeState.Modified },
            };
            var action = await DiscardAction.CaptureChangesAsync(repo.Path, "Discard 1", changes);

            DiscardAction recorded = null;
            await UndoRecorder.SettleDiscardAsync(repo.Path, action, false, a => recorded = a);
            Assert.Null(recorded);
            Assert.Equal(string.Empty, repo.Git("for-each-ref", "refs/sourcegit/undo/"));

            await UndoRecorder.SettleDiscardAsync(repo.Path, null, true, a => recorded = a); // null capture: no-op
            Assert.Null(recorded);
        }
    }
}
