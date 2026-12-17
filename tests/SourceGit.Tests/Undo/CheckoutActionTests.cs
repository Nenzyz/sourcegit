using System.Threading.Tasks;
using SourceGit.Models;
using SourceGit.ViewModels.Undo;
using Xunit;

namespace SourceGit.Tests.Undo
{
    public class CheckoutActionTests
    {
        private static TempRepo TwoBranches()
        {
            var repo = new TempRepo();
            repo.Write("a.txt", "main");
            repo.Write("c.txt", "shared");
            repo.Commit("m");
            repo.Git("branch", "dev");
            repo.Git("checkout", "-q", "dev");
            repo.Write("a.txt", "dev");
            repo.Commit("d");
            repo.Git("checkout", "-q", "main");
            return repo;
        }

        [Fact]
        public async Task UndoReturnsToPreviousBranch()
        {
            using var repo = TwoBranches();
            var prev = await CheckoutHelper.QueryHeadAsync(repo.Path);
            Assert.Equal(("main", false), prev);
            repo.Git("checkout", "-q", "dev");

            var action = new CheckoutAction("Checkout dev", prev.Ref, prev.Detached, "dev", false, DealWithLocalChanges.DoNothing, null);
            var ctx = new TestUndoContext(repo.Path);
            Assert.True(await action.UndoAsync(ctx));
            Assert.Equal("main", repo.Git("branch", "--show-current"));
            Assert.True(await action.RedoAsync(ctx));
            Assert.Equal("dev", repo.Git("branch", "--show-current"));
        }

        [Fact]
        public async Task QueryHeadReportsDetachedSha()
        {
            using var repo = TwoBranches();
            var sha = repo.Git("rev-parse", "dev");
            repo.Git("checkout", "-q", "--detach", sha);
            Assert.Equal((sha, true), await CheckoutHelper.QueryHeadAsync(repo.Path));
        }

        [Fact]
        public async Task UndoFromDetachedReturnsToBranch()
        {
            using var repo = TwoBranches();
            var devSha = repo.Git("rev-parse", "dev");
            repo.Git("checkout", "-q", "--detach", devSha);
            var action = new CheckoutAction("Checkout commit", "main", false, devSha, true, DealWithLocalChanges.DoNothing, null);

            Assert.True(await action.UndoAsync(new TestUndoContext(repo.Path)));
            Assert.Equal("main", repo.Git("branch", "--show-current"));
            Assert.True(await action.RedoAsync(new TestUndoContext(repo.Path)));
            Assert.Equal(devSha, repo.Git("rev-parse", "HEAD"));
            Assert.Equal(string.Empty, repo.Git("branch", "--show-current"));
        }

        [Fact]
        public async Task UndoDiscardCheckoutRestoresLocalChanges()
        {
            using var repo = TwoBranches();
            repo.Write("a.txt", "local edit on main");
            var snap = await CheckoutAction.CaptureIfDiscardAsync(repo.Path, DealWithLocalChanges.Discard);
            Assert.NotNull(snap);
            repo.Git("checkout", "-q", "--force", "dev");

            var action = new CheckoutAction("Checkout dev", "main", false, "dev", false, DealWithLocalChanges.Discard, snap);
            Assert.True(await action.UndoAsync(new TestUndoContext(repo.Path)));
            Assert.Equal("main", repo.Git("branch", "--show-current"));
            Assert.Equal("local edit on main", repo.Read("a.txt"));
        }

        [Fact]
        public async Task StashAndReapplyCarriesChangesBack()
        {
            using var repo = TwoBranches();
            repo.Git("checkout", "-q", "dev");
            repo.Write("c.txt", "edited while on dev"); // c.txt is identical on both branches

            var action = new CheckoutAction("Checkout dev", "main", false, "dev", false, DealWithLocalChanges.StashAndReapply, null);
            Assert.True(await action.UndoAsync(new TestUndoContext(repo.Path)));
            Assert.Equal("main", repo.Git("branch", "--show-current"));
            Assert.Equal("edited while on dev", repo.Read("c.txt"));
            Assert.Equal(string.Empty, repo.Git("stash", "list"));
        }

        [Fact]
        public async Task NoSnapshotUnlessDiscard()
        {
            using var repo = TwoBranches();
            Assert.Null(await CheckoutAction.CaptureIfDiscardAsync(repo.Path, DealWithLocalChanges.DoNothing));
            Assert.Null(await CheckoutAction.CaptureIfDiscardAsync(repo.Path, DealWithLocalChanges.StashAndReapply));
        }

        [Fact]
        public async Task DiscardCaptureIsNullDuringConflictAndNoActionIsCreated()
        {
            using var repo = TwoBranches();
            repo.Git("checkout", "-q", "dev");
            repo.Git("checkout", "-q", "-b", "x", "main");
            repo.Write("a.txt", "x");
            repo.Commit("x");
            repo.Git("checkout", "-q", "dev");
            Assert.ThrowsAny<System.Exception>(() => repo.Git("merge", "x")); // a.txt conflicts: dev vs x

            var snap = await CheckoutAction.CaptureIfDiscardAsync(repo.Path, DealWithLocalChanges.Discard);
            Assert.Null(snap); // snapshot impossible: the checkout still runs, but is not recorded

            Assert.Null(await CheckoutAction.TryCreateAsync(repo.Path, "Checkout", "dev", false, "main", false, DealWithLocalChanges.Discard, snap));
        }

        [Fact]
        public async Task TryCreateRequiresSnapshotOnlyForDiscard()
        {
            using var repo = TwoBranches();
            var p = repo.Path;
            Assert.NotNull(await CheckoutAction.TryCreateAsync(p, "c", "main", false, "dev", false, DealWithLocalChanges.DoNothing, null));
            Assert.NotNull(await CheckoutAction.TryCreateAsync(p, "c", "main", false, "dev", false, DealWithLocalChanges.StashAndReapply, null));
            Assert.Null(await CheckoutAction.TryCreateAsync(p, "c", "main", false, "dev", false, DealWithLocalChanges.Discard, null));
            Assert.Null(await CheckoutAction.TryCreateAsync(p, "c", null, false, "dev", false, DealWithLocalChanges.DoNothing, null));

            repo.Write("a.txt", "edit");
            var snap = await CheckoutAction.CaptureIfDiscardAsync(p, DealWithLocalChanges.Discard);
            Assert.NotNull(await CheckoutAction.TryCreateAsync(p, "c", "main", false, "dev", false, DealWithLocalChanges.Discard, snap));
        }

        [Fact]
        public async Task TryCreateReleasesSnapshotWhenItReturnsNull()
        {
            using var repo = TwoBranches();
            repo.Write("a.txt", "edit");
            var snap = await CheckoutAction.CaptureIfDiscardAsync(repo.Path, DealWithLocalChanges.Discard);
            Assert.NotEqual(string.Empty, repo.Git("for-each-ref", "refs/sourcegit/undo/"));

            // unknown previous HEAD -> no action, and the pinned refs must not leak
            Assert.Null(await CheckoutAction.TryCreateAsync(repo.Path, "c", null, false, "dev", false, DealWithLocalChanges.Discard, snap));
            Assert.Equal(string.Empty, repo.Git("for-each-ref", "refs/sourcegit/undo/"));
        }

        [Fact]
        public async Task ReleaseSnapshotAsyncCoversCaptureOkButCheckoutFailed()
        {
            using var repo = TwoBranches();
            repo.Write("a.txt", "edit");
            var snap = await CheckoutAction.CaptureIfDiscardAsync(repo.Path, DealWithLocalChanges.Discard);
            Assert.NotEqual(string.Empty, repo.Git("for-each-ref", "refs/sourcegit/undo/"));

            await CheckoutAction.ReleaseSnapshotAsync(repo.Path, snap);
            Assert.Equal(string.Empty, repo.Git("for-each-ref", "refs/sourcegit/undo/"));

            await CheckoutAction.ReleaseSnapshotAsync(repo.Path, null); // null is a no-op
        }

        [Fact]
        public async Task RedoDiscardModeForceChecksOutTarget()
        {
            using var repo = TwoBranches();
            repo.Write("a.txt", "local edit on main");
            var snap = await CheckoutAction.CaptureIfDiscardAsync(repo.Path, DealWithLocalChanges.Discard);
            repo.Git("checkout", "-q", "--force", "dev");
            var action = new CheckoutAction("Checkout dev", "main", false, "dev", false, DealWithLocalChanges.Discard, snap);
            var ctx = new TestUndoContext(repo.Path);

            Assert.True(await action.UndoAsync(ctx));
            Assert.Equal("local edit on main", repo.Read("a.txt"));
            Assert.True(await action.RedoAsync(ctx));
            Assert.Equal("dev", repo.Git("branch", "--show-current"));
            Assert.Equal("dev", repo.Read("a.txt"));
        }

        [Fact]
        public async Task RedoStashAndReapplyCarriesChangesForward()
        {
            using var repo = TwoBranches();
            repo.Write("c.txt", "edited on main"); // identical on both branches
            var action = new CheckoutAction("Checkout dev", "main", false, "dev", false, DealWithLocalChanges.StashAndReapply, null);

            Assert.True(await action.RedoAsync(new TestUndoContext(repo.Path)));
            Assert.Equal("dev", repo.Git("branch", "--show-current"));
            Assert.Equal("edited on main", repo.Read("c.txt"));
            Assert.Equal(string.Empty, repo.Git("stash", "list"));
        }

        [Fact]
        public async Task FailedCheckoutReportsFailure()
        {
            using var repo = TwoBranches();
            var action = new CheckoutAction("Checkout nope", "main", false, "no-such-branch", false, DealWithLocalChanges.DoNothing, null);
            Assert.False(await action.RedoAsync(new TestUndoContext(repo.Path)));
            Assert.Equal("main", repo.Git("branch", "--show-current"));
        }

        [Fact]
        public async Task UndoDiscardModeReturnsToDetachedHead()
        {
            using var repo = TwoBranches();
            var mainSha = repo.Git("rev-parse", "main");
            repo.Git("checkout", "-q", "--detach", mainSha);
            repo.Write("a.txt", "local edit while detached");
            var snap = await CheckoutAction.CaptureIfDiscardAsync(repo.Path, DealWithLocalChanges.Discard);
            Assert.NotNull(snap);
            repo.Git("checkout", "-q", "--force", "dev");

            var action = new CheckoutAction("Checkout dev", mainSha, true, "dev", false, DealWithLocalChanges.Discard, snap);
            Assert.True(await action.UndoAsync(new TestUndoContext(repo.Path)));
            Assert.Equal(string.Empty, repo.Git("branch", "--show-current"));
            Assert.Equal(mainSha, repo.Git("rev-parse", "HEAD"));
            Assert.Equal("local edit while detached", repo.Read("a.txt"));
        }

        [Fact]
        public async Task ConflictingReapplyReportsFailureOnUndoAndRedo()
        {
            using var repo = TwoBranches();
            repo.Git("checkout", "-q", "dev");
            repo.Write("a.txt", "dev-edit"); // a.txt differs between branches: reapplying on main conflicts
            var action = new CheckoutAction("Checkout dev", "main", false, "dev", false, DealWithLocalChanges.StashAndReapply, null);
            var log = new LogCapture();
            var ctx = new TestUndoContext(repo.Path, log);

            Assert.False(await action.UndoAsync(ctx));
            Assert.Contains(log.Lines, l => l.Contains("reapply", System.StringComparison.OrdinalIgnoreCase));

            // redo path: from main (conflicted state cleaned) with a conflicting edit towards dev
            repo.Git("reset", "-q", "--hard");
            repo.Git("stash", "drop", "-q");
            repo.Git("checkout", "-q", "main");
            repo.Write("a.txt", "main-edit");
            Assert.False(await action.RedoAsync(ctx));
        }
    }
}
