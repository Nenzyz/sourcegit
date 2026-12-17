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
        public async Task CaptureReturnsNullDuringConflictAndNoActionIsCreated()
        {
            using var repo = new TempRepo();
            repo.Write("a.txt", "base");
            repo.Commit("base");
            repo.Git("checkout", "-q", "-b", "other");
            repo.Write("a.txt", "other");
            repo.Commit("other");
            repo.Git("checkout", "-q", "main");
            repo.Write("a.txt", "main");
            repo.Commit("main");
            Assert.ThrowsAny<System.Exception>(() => repo.Git("merge", "other")); // conflicts

            var captured = await IndexChangeAction.CaptureAsync(repo.Path);
            Assert.Null(captured);

            // The stage/unstage itself still runs, but nothing is recorded: the factory yields no action.
            Assert.Null(IndexChangeAction.TryCreate("Stage", captured, captured));
            Assert.Null(IndexChangeAction.TryCreate("Stage", "abc", null));
            Assert.Null(IndexChangeAction.TryCreate("Stage", null, "abc"));
        }
    }
}
