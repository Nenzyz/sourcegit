using System.Threading.Tasks;
using SourceGit.ViewModels.Undo;
using Xunit;

namespace SourceGit.Tests.Undo
{
    public class AutoStashTests
    {
        [Fact]
        public async Task CleanTreeRunsBodyWithoutStash()
        {
            using var repo = new TempRepo();
            repo.Write("a.txt", "a");
            repo.Commit();
            var ran = false;
            Assert.True(await AutoStash.RunAsync(new TestUndoContext(repo.Path), () => { ran = true; return Task.FromResult(true); }));
            Assert.True(ran);
            Assert.Equal(string.Empty, repo.Git("stash", "list"));
        }

        [Fact]
        public async Task DirtyTreeIsStashedAroundBodyAndReapplied()
        {
            using var repo = new TempRepo();
            repo.Write("a.txt", "a");
            var first = repo.Commit("1");
            repo.Write("b.txt", "b");
            repo.Commit("2");
            repo.Write("a.txt", "edited");
            repo.Write("u.txt", "untracked");

            var ok = await AutoStash.RunAsync(new TestUndoContext(repo.Path),
                () => new SourceGit.Commands.Reset(repo.Path, first, "--hard").ExecAsync());
            Assert.True(ok);
            Assert.Equal(first, repo.Git("rev-parse", "HEAD"));
            Assert.Equal("edited", repo.Read("a.txt"));
            Assert.Equal("untracked", repo.Read("u.txt"));
            Assert.Equal(string.Empty, repo.Git("stash", "list"));
        }

        [Fact]
        public async Task BodyFailureStillReappliesStashAndReportsFailure()
        {
            using var repo = new TempRepo();
            repo.Write("a.txt", "a");
            repo.Commit();
            repo.Write("a.txt", "edited");

            Assert.False(await AutoStash.RunAsync(new TestUndoContext(repo.Path), () => Task.FromResult(false)));
            Assert.Equal("edited", repo.Read("a.txt"));
            Assert.Equal(string.Empty, repo.Git("stash", "list"));
        }

        [Fact]
        public async Task ConflictRefusesBeforeRunningBodyOrTouchingAnything()
        {
            using var repo = new TempRepo();
            repo.MakeMergeConflict();
            var before = repo.Read("c.txt");
            var ran = false;

            Assert.False(await AutoStash.RunAsync(new TestUndoContext(repo.Path), () => { ran = true; return Task.FromResult(true); }));
            Assert.False(ran);
            Assert.Equal(before, repo.Read("c.txt"));
            Assert.Equal(string.Empty, repo.Git("stash", "list"));
        }
    }
}
