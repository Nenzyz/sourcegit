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
        public async Task DiscardCheckoutDuringConflictIsUndoable()
        {
            using var repo = TwoBranches();
            repo.Git("checkout", "-q", "dev");
            repo.Git("checkout", "-q", "-b", "x", "main");
            repo.Write("a.txt", "x");
            repo.Commit("x");
            repo.Git("checkout", "-q", "dev");
            Assert.ThrowsAny<System.Exception>(() => repo.Git("merge", "x")); // a.txt conflicts: dev vs x
            var markers = repo.Read("a.txt");

            var snap = await CheckoutAction.CaptureIfDiscardAsync(repo.Path, DealWithLocalChanges.Discard);
            Assert.NotNull(snap); // P2: the snapshot records the unmerged entries
            Assert.NotNull(snap.UnmergedCommit);

            repo.Git("checkout", "-q", "-f", "main");
            Assert.Empty(await new SourceGit.Commands.QueryUnmergedEntries(repo.Path).GetResultAsync());

            var action = await CheckoutAction.TryCreateAsync(repo.Path, "Checkout", "dev", false, "main", false, DealWithLocalChanges.Discard, snap);
            Assert.NotNull(action);
            var log = new LogCapture();
            var ctx = new TestUndoContext(repo.Path, log);

            Assert.True(await action.UndoAsync(ctx), string.Join("\n", log.Lines));
            Assert.Equal("dev", repo.Git("branch", "--show-current"));
            Assert.Equal(3, (await new SourceGit.Commands.QueryUnmergedEntries(repo.Path).GetResultAsync()).Count);
            Assert.Equal(markers, repo.Read("a.txt"));

            // Tower never forces: redo during a conflict is refused before anything is touched.
            var lsBefore = repo.Git("ls-files", "-u");
            var redoLog = new LogCapture();
            Assert.False(await action.RedoAsync(new TestUndoContext(repo.Path, redoLog)));
            Assert.Contains(redoLog.Lines, l => l.Contains("resolve or abort the conflict first"));
            Assert.Equal("dev", repo.Git("branch", "--show-current"));
            Assert.Equal(lsBefore, repo.Git("ls-files", "-u"));
            Assert.Equal(markers, repo.Read("a.txt"));
            Assert.Equal(string.Empty, repo.Git("stash", "list"));

            await action.ReleaseAsync(repo.Path);
            Assert.Equal(string.Empty, repo.Git("for-each-ref", "refs/sourcegit/undo/"));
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
        public async Task RedoDiscardModeNeverForcesAndCarriesRestoredEditsForward()
        {
            using var repo = TwoBranches();
            repo.Write("c.txt", "local edit on main"); // identical on both branches
            var snap = await CheckoutAction.CaptureIfDiscardAsync(repo.Path, DealWithLocalChanges.Discard);
            repo.Git("checkout", "-q", "--force", "dev");
            var action = new CheckoutAction("Checkout dev", "main", false, "dev", false, DealWithLocalChanges.Discard, snap);
            var ctx = new TestUndoContext(repo.Path);

            Assert.True(await action.UndoAsync(ctx));
            Assert.Equal("local edit on main", repo.Read("c.txt"));
            Assert.True(await action.RedoAsync(ctx));
            Assert.Equal("dev", repo.Git("branch", "--show-current"));
            Assert.Equal("dev", repo.Read("a.txt"));
            Assert.Equal("local edit on main", repo.Read("c.txt"));
            Assert.Equal(string.Empty, repo.Git("stash", "list"));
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

        private static async Task<CheckoutAction> DiscardCheckoutToDevAsync(TempRepo repo, string file, string edit)
        {
            repo.Write(file, edit);
            var snap = await CheckoutAction.CaptureIfDiscardAsync(repo.Path, DealWithLocalChanges.Discard);
            Assert.NotNull(snap);
            repo.Git("checkout", "-q", "--force", "dev");
            return new CheckoutAction("Checkout dev", "main", false, "dev", false, DealWithLocalChanges.Discard, snap);
        }

        [Fact]
        public async Task UndoDiscardCheckoutKeepsEditsMadeAfterTheCheckout()
        {
            using var repo = TwoBranches();
            var action = await DiscardCheckoutToDevAsync(repo, "a.txt", "discarded edit");
            repo.Write("c.txt", "later edit"); // made after the checkout; c.txt is identical on both branches

            Assert.True(await action.UndoAsync(new TestUndoContext(repo.Path)));
            Assert.Equal("main", repo.Git("branch", "--show-current"));
            Assert.Equal("discarded edit", repo.Read("a.txt"));
            Assert.Equal("later edit", repo.Read("c.txt"));
            Assert.Equal(string.Empty, repo.Git("stash", "list"));
        }

        [Fact]
        public async Task RedoDiscardCheckoutKeepsLaterEdits()
        {
            using var repo = TwoBranches();
            var action = await DiscardCheckoutToDevAsync(repo, "a.txt", "discarded edit");
            var ctx = new TestUndoContext(repo.Path);
            Assert.True(await action.UndoAsync(ctx));
            repo.Git("checkout", "-q", "--", "a.txt"); // drop the restored edit; only the later edit matters
            repo.Write("c.txt", "later edit");

            Assert.True(await action.RedoAsync(ctx));
            Assert.Equal("dev", repo.Git("branch", "--show-current"));
            Assert.Equal("later edit", repo.Read("c.txt"));
            Assert.Equal(string.Empty, repo.Git("stash", "list"));
        }

        [Fact]
        public async Task UndoDiscardCheckoutWithConflictingLaterEditKeepsItInStash()
        {
            using var repo = TwoBranches();
            var action = await DiscardCheckoutToDevAsync(repo, "c.txt", "discarded edit");
            repo.Write("a.txt", "later edit on dev"); // a.txt differs between branches: reapplying on main conflicts
            var log = new LogCapture();

            Assert.False(await action.UndoAsync(new TestUndoContext(repo.Path, log)));
            Assert.NotEqual(string.Empty, repo.Git("stash", "list"));
            Assert.Contains("later edit on dev", repo.Git("stash", "show", "-p", "stash@{0}"));
            Assert.Contains(log.Lines, l => l.Contains("stash", System.StringComparison.OrdinalIgnoreCase) && l.Contains("safe", System.StringComparison.OrdinalIgnoreCase));
        }

        [Fact]
        public async Task CleanTreeDiscardUndoIsUnchanged()
        {
            using var repo = TwoBranches();
            var action = await DiscardCheckoutToDevAsync(repo, "a.txt", "discarded edit");

            Assert.True(await action.UndoAsync(new TestUndoContext(repo.Path)));
            Assert.Equal("main", repo.Git("branch", "--show-current"));
            Assert.Equal("discarded edit", repo.Read("a.txt"));
            Assert.Equal(string.Empty, repo.Git("stash", "list"));
        }

        [Fact]
        public async Task UntrackedFileCreatedAfterDiscardCheckoutSurvivesUndoAndRedo()
        {
            using var repo = TwoBranches();
            var action = await DiscardCheckoutToDevAsync(repo, "c.txt", "discarded edit");
            repo.Write("new.txt", "created later"); // untracked, created after the checkout
            var ctx = new TestUndoContext(repo.Path);

            Assert.True(await action.UndoAsync(ctx));
            Assert.Equal("main", repo.Git("branch", "--show-current"));
            Assert.Equal("discarded edit", repo.Read("c.txt"));
            Assert.Equal("created later", repo.Read("new.txt"));

            Assert.True(await action.RedoAsync(ctx));
            Assert.Equal("dev", repo.Git("branch", "--show-current"));
            Assert.Equal("created later", repo.Read("new.txt"));
            Assert.Equal(string.Empty, repo.Git("stash", "list"));
        }

        [Fact]
        public async Task IgnoredFilesAreNotStashed()
        {
            using var repo = TwoBranches();
            repo.Write(".git/info/exclude", "*.log\n");
            repo.Write("keep.log", "ignored");
            repo.Write("c.txt", "edit");
            var action = new CheckoutAction("Checkout dev", "main", false, "dev", false, DealWithLocalChanges.StashAndReapply, null);
            repo.Git("checkout", "-q", "dev");

            Assert.True(await action.UndoAsync(new TestUndoContext(repo.Path)));
            Assert.Equal("ignored", repo.Read("keep.log"));
            Assert.Equal(string.Empty, repo.Git("stash", "list"));
        }

        [Fact]
        public async Task AutoStashIsPoppedByShaNotByIndex()
        {
            using var repo = TwoBranches();
            repo.Write("c.txt", "user edit"); // identical on both branches
            // a hook stashes something else right after our auto-stash, so stash@{0} is no longer ours
            var hook = System.IO.Path.Combine(repo.Path, ".git", "hooks", "post-checkout");
            System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(hook));
            System.IO.File.WriteAllText(hook, "#!/bin/sh\nif [ ! -f .git/hook-ran ]; then touch .git/hook-ran; echo hooked > a.txt; git stash push -q -m HOOK_STASH; fi\n");
            if (!System.OperatingSystem.IsWindows())
                System.IO.File.SetUnixFileMode(hook, System.IO.UnixFileMode.UserRead | System.IO.UnixFileMode.UserWrite | System.IO.UnixFileMode.UserExecute);
            var action = new CheckoutAction("Checkout dev", "main", false, "dev", false, DealWithLocalChanges.StashAndReapply, null);

            Assert.True(await action.RedoAsync(new TestUndoContext(repo.Path)));
            Assert.Equal("user edit", repo.Read("c.txt"));
            Assert.Equal("dev", repo.Read("a.txt")); // the hook's stash was not popped
            var list = repo.Git("stash", "list");
            Assert.Contains("HOOK_STASH", list);
            Assert.DoesNotContain("UNDO_AUTO_STASH", list);
        }

        [Fact]
        public async Task UntrackedNestedRepoDoesNotBreakDiscardUndo()
        {
            using var repo = TwoBranches();
            var action = await DiscardCheckoutToDevAsync(repo, "c.txt", "discarded edit");
            var nested = System.IO.Path.Combine(repo.Path, "nested");
            System.IO.Directory.CreateDirectory(nested);
            System.IO.File.WriteAllText(System.IO.Path.Combine(nested, "n.txt"), "n");
            using (var p = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("git", "init -q") { WorkingDirectory = nested }))
                p.WaitForExit();

            Assert.True(await action.UndoAsync(new TestUndoContext(repo.Path)));
            Assert.Equal("main", repo.Git("branch", "--show-current"));
            Assert.Equal("discarded edit", repo.Read("c.txt"));
            Assert.True(System.IO.Directory.Exists(System.IO.Path.Combine(nested, ".git")));
            Assert.Equal("n", repo.Read("nested/n.txt"));
            Assert.Equal(string.Empty, repo.Git("stash", "list"));
        }
    }
}
