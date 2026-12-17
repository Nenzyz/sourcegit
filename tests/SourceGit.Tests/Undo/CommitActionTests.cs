using System.Threading.Tasks;
using SourceGit.ViewModels.Undo;
using Xunit;

namespace SourceGit.Tests.Undo
{
    public class CommitActionTests
    {
        [Fact]
        public async Task UndoSoftResetsAndRestoresMessage()
        {
            using var repo = new TempRepo();
            repo.Write("a.txt", "1");
            repo.Commit("base");
            var before = await CommitAction.QueryHeadAsync(repo.Path);
            repo.Write("a.txt", "2");
            var after = repo.Commit("my change");

            var action = new CommitAction("Commit", before, after, "my change");
            var ctx = new TestUndoContext(repo.Path);

            Assert.True(await action.UndoAsync(ctx));
            Assert.Equal(before, repo.Git("rev-parse", "HEAD"));
            Assert.Equal("a.txt", repo.Git("diff", "--cached", "--name-only"));
            Assert.Equal("my change", ctx.CommitMessage);

            Assert.True(await action.RedoAsync(ctx));
            Assert.Equal(after, repo.Git("rev-parse", "HEAD"));
            Assert.Equal(string.Empty, ctx.CommitMessage);
        }

        [Fact]
        public async Task UndoKeepsUserTypedMessage()
        {
            using var repo = new TempRepo();
            repo.Commit("base");
            var before = await CommitAction.QueryHeadAsync(repo.Path);
            var after = repo.Commit("second");
            var ctx = new TestUndoContext(repo.Path) { CommitMessage = "typing something" };

            Assert.True(await new CommitAction("Commit", before, after, "second").UndoAsync(ctx));
            Assert.Equal("typing something", ctx.CommitMessage);
        }

        [Fact]
        public async Task UndoInitialCommitMakesBranchUnborn()
        {
            using var repo = new TempRepo();
            Assert.Null(await CommitAction.QueryHeadAsync(repo.Path));
            repo.Write("a.txt", "1");
            var after = repo.Commit("initial");
            var action = new CommitAction("Commit", null, after, "initial");
            var ctx = new TestUndoContext(repo.Path);

            Assert.True(await action.UndoAsync(ctx));
            Assert.Null(await CommitAction.QueryHeadAsync(repo.Path));
            Assert.Contains("a.txt", repo.Git("diff", "--cached", "--name-only"));

            Assert.True(await action.RedoAsync(ctx));
            Assert.Equal(after, repo.Git("rev-parse", "HEAD"));
        }

        [Fact]
        public async Task UndoAmendRestoresOriginalCommit()
        {
            using var repo = new TempRepo();
            repo.Write("a.txt", "1");
            var original = repo.Commit("orig");
            repo.Write("a.txt", "2");
            repo.Git("add", "-A");
            repo.Git("commit", "-q", "--amend", "-m", "amended");
            var amended = repo.Git("rev-parse", "HEAD");

            var action = new CommitAction("Amend", original, amended, "amended");
            Assert.True(await action.UndoAsync(new TestUndoContext(repo.Path)));
            Assert.Equal(original, repo.Git("rev-parse", "HEAD"));
            Assert.Equal("2", repo.Read("a.txt"));
        }

        [Fact]
        public async Task TryCreateYieldsNoActionWhenHeadAfterIsUnknown()
        {
            using var repo = new TempRepo();
            var sha = repo.Commit("c");

            // A commit that reports success but whose new HEAD cannot be read is not recorded.
            Assert.Null(await CommitAction.TryCreateAsync(repo.Path, "Commit", sha, null, "m"));
            Assert.Null(await CommitAction.TryCreateAsync(repo.Path, "Commit", sha, string.Empty, "m"));
            Assert.Equal(string.Empty, repo.Git("for-each-ref", "refs/sourcegit/undo/"));

            // An unborn "before" (initial commit) is valid.
            var action = await CommitAction.TryCreateAsync(repo.Path, "Commit", null, sha, "m");
            Assert.NotNull(action);
            await action.ReleaseAsync(repo.Path);
        }

        [Fact]
        public async Task RedoAmendRestoresAmendedCommit()
        {
            using var repo = new TempRepo();
            repo.Write("a.txt", "1");
            var original = repo.Commit("orig");
            repo.Write("a.txt", "2");
            repo.Git("add", "-A");
            repo.Git("commit", "-q", "--amend", "-m", "amended");
            var amended = repo.Git("rev-parse", "HEAD");
            var action = new CommitAction("Amend", original, amended, "amended");
            var ctx = new TestUndoContext(repo.Path);

            Assert.True(await action.UndoAsync(ctx));
            Assert.True(await action.RedoAsync(ctx));
            Assert.Equal(amended, repo.Git("rev-parse", "HEAD"));
            Assert.Equal("2", repo.Read("a.txt"));
            Assert.Equal(string.Empty, repo.Git("status", "--porcelain"));
        }

        [Fact]
        public async Task RedoInitialCommitKeepsFilesAndClearsMessage()
        {
            using var repo = new TempRepo();
            repo.Write("a.txt", "1");
            var after = repo.Commit("initial");
            var action = new CommitAction("Commit", null, after, "initial");
            var ctx = new TestUndoContext(repo.Path);

            Assert.True(await action.UndoAsync(ctx));
            Assert.Equal("initial", ctx.CommitMessage);
            Assert.True(await action.RedoAsync(ctx));
            Assert.Equal(after, repo.Git("rev-parse", "HEAD"));
            Assert.Equal(string.Empty, ctx.CommitMessage);
            Assert.Equal("1", repo.Read("a.txt"));
            Assert.Equal(string.Empty, repo.Git("status", "--porcelain"));
        }

        [Fact]
        public async Task PinnedAmendSurvivesGcAndReleaseRemovesRefs()
        {
            using var repo = new TempRepo();
            repo.Write("a.txt", "1");
            var original = repo.Commit("orig");
            repo.Write("a.txt", "2");
            repo.Git("add", "-A");
            repo.Git("commit", "-q", "--amend", "-m", "amended");
            var amended = repo.Git("rev-parse", "HEAD");

            var action = await CommitAction.TryCreateAsync(repo.Path, "Amend", original, amended, "amended");
            Assert.NotNull(action);
            Assert.NotEqual(string.Empty, repo.Git("for-each-ref", "refs/sourcegit/undo/"));

            repo.Git("reflog", "expire", "--expire=now", "--all");
            repo.Git("gc", "-q", "--prune=now");

            Assert.True(await action.UndoAsync(new TestUndoContext(repo.Path)));
            Assert.Equal(original, repo.Git("rev-parse", "HEAD"));

            await action.ReleaseAsync(repo.Path);
            Assert.Equal(string.Empty, repo.Git("for-each-ref", "refs/sourcegit/undo/"));
        }
    }
}
