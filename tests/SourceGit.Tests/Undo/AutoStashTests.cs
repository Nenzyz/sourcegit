using System.Linq;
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
        public async Task OnlyAnUntrackedNestedRepoCreatesNoStashEntryEvenWhenBodyLeavesConflicts()
        {
            using var repo = new TempRepo();
            repo.MakeMergeConflict();
            repo.Git("merge", "--abort");
            repo.MakeNestedRepo("nested");

            // git writes an EMPTY stash for an embedded repository; popping it into a conflicted index would fail
            var ok = await AutoStash.RunAsync(new TestUndoContext(repo.Path),
                () => new SourceGit.Commands.Merge(repo.Path, "other", "", false).ExecAsync().ContinueWith(_ => true));
            Assert.True(ok);
            Assert.Equal(OperationKind.Merge, await OperationState.DetectAsync(repo.Path));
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
        public async Task ThrowingBodyStillReappliesStashAndRethrows()
        {
            using var repo = new TempRepo();
            repo.Write("a.txt", "a");
            repo.Commit();
            repo.Write("a.txt", "edited");
            var log = new LogCapture();

            await Assert.ThrowsAsync<System.InvalidOperationException>(() =>
                AutoStash.RunAsync(new TestUndoContext(repo.Path, log), () => throw new System.InvalidOperationException("boom")));
            Assert.Equal("edited", repo.Read("a.txt"));
            Assert.Equal(string.Empty, repo.Git("stash", "list"));
            Assert.Contains(log.Lines, l => l.Contains("boom"));
        }

        [Fact]
        public async Task ConflictRefusesBeforeRunningBodyOrTouchingAnything()
        {
            using var repo = new TempRepo();
            repo.MakeMergeConflict();
            var before = repo.Read("c.txt");
            var ran = false;
            var log = new LogCapture();

            Assert.False(await AutoStash.RunAsync(new TestUndoContext(repo.Path, log), () => { ran = true; return Task.FromResult(true); }));
            Assert.False(ran);
            Assert.DoesNotContain("checkout", log.Lines.Single());
            Assert.Equal(before, repo.Read("c.txt"));
            Assert.Equal(string.Empty, repo.Git("stash", "list"));
        }

        private class ThrowOnPopLog : SourceGit.Models.ICommandLog
        {
            public System.Collections.Generic.List<string> Lines { get; } = new();
            public void AppendLine(string line)
            {
                if (line.Contains("stash pop") || line.Contains("stash apply"))
                    throw new System.IO.IOException("log failure");
                Lines.Add(line);
            }
        }

        [Fact]
        public async Task PopThrowingInCatchKeepsOriginalException()
        {
            using var repo = new TempRepo();
            repo.Write("a.txt", "a");
            repo.Commit();
            repo.Write("a.txt", "edited");
            var log = new ThrowOnPopLog();

            await Assert.ThrowsAsync<System.InvalidOperationException>(() =>
                AutoStash.RunAsync(new TestUndoContext(repo.Path, log), () => throw new System.InvalidOperationException("boom")));
            Assert.NotEqual(string.Empty, repo.Git("stash", "list")); // pop failed: changes stay safe in the stash
        }
    }
}
