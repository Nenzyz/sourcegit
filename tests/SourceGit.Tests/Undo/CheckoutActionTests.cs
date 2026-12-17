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
            repo.Git("checkout", "-q", "-b", "x", "main");
            repo.Write("a.txt", "x");
            repo.Commit("x");
            repo.Git("checkout", "-q", "dev");
            Assert.ThrowsAny<System.Exception>(() => repo.Git("merge", "x")); // a.txt conflicts: dev vs x

            var snap = await CheckoutAction.CaptureIfDiscardAsync(repo.Path, DealWithLocalChanges.Discard);
            Assert.Null(snap); // snapshot impossible: the checkout still runs, but is not recorded

            Assert.Null(CheckoutAction.TryCreate("Checkout", "dev", false, "main", false, DealWithLocalChanges.Discard, snap));
        }

        [Fact]
        public void TryCreateRequiresSnapshotOnlyForDiscard()
        {
            Assert.NotNull(CheckoutAction.TryCreate("c", "main", false, "dev", false, DealWithLocalChanges.DoNothing, null));
            Assert.NotNull(CheckoutAction.TryCreate("c", "main", false, "dev", false, DealWithLocalChanges.StashAndReapply, null));
            Assert.Null(CheckoutAction.TryCreate("c", "main", false, "dev", false, DealWithLocalChanges.Discard, null));
            Assert.NotNull(CheckoutAction.TryCreate("c", "main", false, "dev", false, DealWithLocalChanges.Discard, new WorkingTreeSnapshot { Id = "i" }));

            // A previous HEAD that could not be read (unborn) cannot be returned to.
            Assert.Null(CheckoutAction.TryCreate("c", null, false, "dev", false, DealWithLocalChanges.DoNothing, null));
        }
    }
}
