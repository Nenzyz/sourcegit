using System.Threading.Tasks;
using SourceGit.ViewModels.Undo;
using Xunit;

namespace SourceGit.Tests.Undo
{
    public class IndexChangeActionTests
    {
        [Fact]
        public async Task UndoUnstagesRedoRestages()
        {
            using var repo = new TempRepo();
            repo.Write("a.txt", "1");
            repo.Commit();
            repo.Write("a.txt", "2");

            var before = await IndexChangeAction.CaptureAsync(repo.Path);
            repo.Git("add", "a.txt");
            var after = await IndexChangeAction.CaptureAsync(repo.Path);
            var action = IndexChangeAction.TryCreate("Stage 1 file", before, after);
            Assert.NotNull(action);
            var ctx = new TestUndoContext(repo.Path);

            Assert.True(await action.UndoAsync(ctx));
            Assert.Equal(string.Empty, repo.Git("diff", "--cached", "--name-only"));
            Assert.Equal("2", repo.Read("a.txt"));

            Assert.True(await action.RedoAsync(ctx));
            Assert.Equal("a.txt", repo.Git("diff", "--cached", "--name-only"));
        }

        [Fact]
        public async Task CaptureDuringConflictSucceedsAndNullCapturesYieldNoAction()
        {
            using var repo = new TempRepo();
            repo.MakeMergeConflict();

            var captured = await IndexChangeAction.CaptureAsync(repo.Path);
            Assert.NotNull(captured);
            await captured.ReleaseAsync(repo.Path);

            // A failed capture (null) still yields no action: the stage/unstage runs but is not recorded.
            Assert.Null(IndexChangeAction.TryCreate("Stage", null, captured));
            Assert.Null(IndexChangeAction.TryCreate("Stage", captured, null));
        }
    }
}
