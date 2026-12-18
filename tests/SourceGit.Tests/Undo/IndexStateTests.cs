using System.Threading.Tasks;
using SourceGit.ViewModels.Undo;
using Xunit;

namespace SourceGit.Tests.Undo
{
    public class IndexStateTests
    {
        [Fact]
        public async Task CleanIndexHasNoUnmergedCommit()
        {
            using var repo = new TempRepo();
            repo.Write("a.txt", "a");
            repo.Commit();
            var s = await IndexState.CaptureAsync(repo.Path);
            Assert.NotNull(s);
            Assert.Null(s.UnmergedCommit);
            Assert.Equal(repo.Git("write-tree"), s.Tree);
        }

        [Fact]
        public async Task StagingAConflictCanBeUndone()
        {
            using var repo = new TempRepo();
            repo.MakeMergeConflict();
            var before = await IndexChangeAction.CaptureAsync(repo.Path);
            Assert.NotNull(before);
            Assert.NotNull(before.UnmergedCommit);

            repo.Git("add", "c.txt");
            var after = await IndexChangeAction.CaptureAsync(repo.Path);
            var action = IndexChangeAction.TryCreate("Stage 1 file(s)", before, after);
            Assert.NotNull(action);

            Assert.True(await action.UndoAsync(new TestUndoContext(repo.Path)));
            Assert.Equal(3, (await new SourceGit.Commands.QueryUnmergedEntries(repo.Path).GetResultAsync()).Count);
            Assert.Equal(OperationKind.Merge, await OperationState.DetectAsync(repo.Path));

            Assert.True(await action.RedoAsync(new TestUndoContext(repo.Path)));
            Assert.Empty(await new SourceGit.Commands.QueryUnmergedEntries(repo.Path).GetResultAsync());

            await action.ReleaseAsync(repo.Path);
            Assert.Equal(string.Empty, repo.Git("for-each-ref", "refs/sourcegit/undo/"));
        }

        [Fact]
        public async Task SameAsComparesTreesNotCommits()
        {
            using var repo = new TempRepo();
            repo.MakeMergeConflict();
            var a = await IndexState.CaptureAsync(repo.Path);
            var b = await IndexState.CaptureAsync(repo.Path);
            Assert.True(a.SameAs(b));
            await a.ReleaseAsync(repo.Path);
            await b.ReleaseAsync(repo.Path);
        }
    }
}
