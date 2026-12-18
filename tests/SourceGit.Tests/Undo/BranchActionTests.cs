using System.Collections.Generic;
using System.Threading.Tasks;
using SourceGit.Models;
using SourceGit.ViewModels.Undo;
using Xunit;

namespace SourceGit.Tests.Undo
{
    public class BranchActionTests
    {
        private const string NoRefs = "";

        [Fact]
        public async Task UndoCreateBranchDeletesIt()
        {
            using var repo = new TempRepo();
            var sha = repo.Commit("base");
            repo.Git("branch", "feat", sha);
            var action = new CreateBranchAction("Create feat", "feat", sha, null, null, false, "main", false, DealWithLocalChanges.DoNothing, null, null);
            var ctx = new TestUndoContext(repo.Path);

            Assert.True(await action.UndoAsync(ctx));
            Assert.Equal(string.Empty, repo.Git("branch", "--list", "feat"));
            Assert.True(await action.RedoAsync(ctx));
            Assert.Equal(sha, repo.Git("rev-parse", "feat"));
        }

        [Fact]
        public async Task UndoCreateAndCheckoutReturnsToPreviousBranch()
        {
            using var repo = new TempRepo();
            var sha = repo.Commit("base");
            repo.Git("checkout", "-q", "-b", "feat");
            var action = new CreateBranchAction("Create feat", "feat", sha, null, null, true, "main", false, DealWithLocalChanges.DoNothing, null, null);
            var ctx = new TestUndoContext(repo.Path);

            Assert.True(await action.UndoAsync(ctx));
            Assert.Equal("main", repo.Git("branch", "--show-current"));
            Assert.Equal(string.Empty, repo.Git("branch", "--list", "feat"));

            Assert.True(await action.RedoAsync(ctx));
            Assert.Equal("feat", repo.Git("branch", "--show-current"));
        }

        [Fact]
        public async Task UndoOverwriteRestoresOldTargetAndRedoOverwritesAgain()
        {
            using var repo = new TempRepo();
            var first = repo.Commit("1");
            var second = repo.Commit("2");
            repo.Git("branch", "feat", first);
            repo.Git("branch", "-f", "feat", second);
            var action = new CreateBranchAction("Create feat", "feat", second, first, null, false, "main", false, DealWithLocalChanges.DoNothing, null, null);
            var ctx = new TestUndoContext(repo.Path);

            Assert.True(await action.UndoAsync(ctx));
            Assert.Equal(first, repo.Git("rev-parse", "feat"));
            Assert.True(await action.RedoAsync(ctx));
            Assert.Equal(second, repo.Git("rev-parse", "feat"));
        }

        [Fact]
        public async Task RedoCreateRestoresUpstream()
        {
            using var remote = new TempRepo();
            remote.Commit("r");
            using var repo = new TempRepo();
            repo.Git("remote", "add", "origin", remote.Path);
            repo.Git("fetch", "-q", "origin");
            var sha = repo.Git("rev-parse", "origin/main");
            var action = new CreateBranchAction("Create feat", "feat", sha, null, "refs/remotes/origin/main", false, "main", false, DealWithLocalChanges.DoNothing, null, null);
            var ctx = new TestUndoContext(repo.Path);

            Assert.True(await action.RedoAsync(ctx));
            Assert.Equal("origin/main", repo.Git("rev-parse", "--abbrev-ref", "feat@{upstream}"));
        }

        [Fact]
        public async Task UndoCreateWithDiscardRestoresLocalChangesAndRedoChecksOutAgain()
        {
            using var repo = new TempRepo();
            repo.Write("a.txt", "1");
            var sha = repo.Commit("base");
            repo.Write("a.txt", "local edit");
            var snap = await CheckoutAction.CaptureIfDiscardAsync(repo.Path, DealWithLocalChanges.Discard);
            Assert.NotNull(snap);
            repo.Git("checkout", "-q", "--force", "-b", "feat"); // create + checkout, discarding
            Assert.Equal("1", repo.Read("a.txt"));

            var action = new CreateBranchAction("Create feat", "feat", sha, null, null, true, "main", false, DealWithLocalChanges.Discard, snap, null);
            var ctx = new TestUndoContext(repo.Path);
            Assert.True(await action.UndoAsync(ctx));
            Assert.Equal("main", repo.Git("branch", "--show-current"));
            Assert.Equal("local edit", repo.Read("a.txt"));
            Assert.Equal(string.Empty, repo.Git("branch", "--list", "feat"));

            Assert.True(await action.RedoAsync(ctx));
            Assert.Equal("feat", repo.Git("branch", "--show-current"));
            Assert.Equal("local edit", repo.Read("a.txt")); // redo never forces: the restored edit is carried forward
        }

        [Fact]
        public async Task UndoCreateReportsFailureWhenBranchIsGone()
        {
            using var repo = new TempRepo();
            var sha = repo.Commit("base");
            var action = new CreateBranchAction("Create feat", "feat", sha, null, null, false, "main", false, DealWithLocalChanges.DoNothing, null, null);
            Assert.False(await action.UndoAsync(new TestUndoContext(repo.Path))); // nothing to delete
        }

        [Fact]
        public async Task CreateTryCreateContractAndSnapshotRelease()
        {
            using var repo = new TempRepo();
            repo.Write("a.txt", "1");
            var sha = repo.Commit("base");
            var p = repo.Path;

            // plain create: no checkout, no snapshot
            Assert.NotNull(await CreateBranchAction.TryCreateAsync(p, "c", "feat", sha, null, null, false, "main", false, DealWithLocalChanges.DoNothing, null, null));
            // unknown branch sha: cannot be redone
            Assert.Null(await CreateBranchAction.TryCreateAsync(p, "c", "feat", null, null, null, false, "main", false, DealWithLocalChanges.DoNothing, null, null));
            // checked out but the previous HEAD is unknown: cannot be undone
            Assert.Null(await CreateBranchAction.TryCreateAsync(p, "c", "feat", sha, null, null, true, null, false, DealWithLocalChanges.DoNothing, null, null));
            // checked out in Discard mode without a snapshot: cannot restore the discarded changes
            Assert.Null(await CreateBranchAction.TryCreateAsync(p, "c", "feat", sha, null, null, true, "main", false, DealWithLocalChanges.Discard, null, null));

            repo.Write("a.txt", "edit");
            var snap = await CheckoutAction.CaptureIfDiscardAsync(p, DealWithLocalChanges.Discard);
            Assert.NotEqual(NoRefs, repo.Git("for-each-ref", "refs/sourcegit/undo/"));
            Assert.Null(await CreateBranchAction.TryCreateAsync(p, "c", "feat", null, null, null, true, "main", false, DealWithLocalChanges.Discard, snap, null));
            Assert.Equal(NoRefs, repo.Git("for-each-ref", "refs/sourcegit/undo/")); // released by the factory

            var snap2 = await CheckoutAction.CaptureIfDiscardAsync(p, DealWithLocalChanges.Discard);
            var action = await CreateBranchAction.TryCreateAsync(p, "c", "feat", sha, null, null, true, "main", false, DealWithLocalChanges.Discard, snap2, null);
            Assert.NotNull(action);
            await action.ReleaseAsync(p);
            Assert.Equal(NoRefs, repo.Git("for-each-ref", "refs/sourcegit/undo/"));
        }

        [Fact]
        public async Task UndoDeleteBranchesRecreatesWithUpstream()
        {
            using var remote = new TempRepo();
            remote.Commit("r");
            using var repo = new TempRepo();
            repo.Git("remote", "add", "origin", remote.Path);
            repo.Git("fetch", "-q", "origin");
            repo.Git("branch", "a", "origin/main");
            var shaA = repo.Git("rev-parse", "a");
            repo.Git("branch", "b", shaA);
            repo.Git("branch", "-D", "a");
            repo.Git("branch", "-D", "b");

            var action = new DeleteBranchesAction("Delete 2", new List<DeletedBranch>
            {
                new("a", shaA, "refs/remotes/origin/main"),
                new("b", shaA, null),
            });
            var ctx = new TestUndoContext(repo.Path);

            Assert.True(await action.UndoAsync(ctx));
            Assert.Equal(shaA, repo.Git("rev-parse", "a"));
            Assert.Equal(shaA, repo.Git("rev-parse", "b"));
            Assert.Equal("origin/main", repo.Git("rev-parse", "--abbrev-ref", "a@{upstream}"));

            Assert.True(await action.RedoAsync(ctx));
            Assert.Equal(string.Empty, repo.Git("branch", "--list", "a", "b"));
        }

        [Fact]
        public async Task DeleteUndoAndRedoReportRealOutcome()
        {
            using var repo = new TempRepo();
            var sha = repo.Commit("base");
            var action = new DeleteBranchesAction("Delete", new List<DeletedBranch> { new("gone", sha, null) });
            var ctx = new TestUndoContext(repo.Path);

            Assert.False(await action.RedoAsync(ctx)); // branch does not exist: nothing deleted
            Assert.True(await action.UndoAsync(ctx));
            Assert.False(await action.UndoAsync(ctx)); // already exists: cannot recreate
        }

        [Fact]
        public void DeleteTryCreateContract()
        {
            var one = new List<DeletedBranch> { new("a", "abc", null) };
            Assert.NotNull(DeleteBranchesAction.TryCreate("d", one, false));
            Assert.Null(DeleteBranchesAction.TryCreate("d", new List<DeletedBranch>(), false));
            Assert.Null(DeleteBranchesAction.TryCreate("d", null, false));
            Assert.Null(DeleteBranchesAction.TryCreate("d", new List<DeletedBranch> { new("a", null, null) }, false));
            Assert.Null(DeleteBranchesAction.TryCreate("d", one, true)); // the delete also removed a worktree
        }

        [Fact]
        public void LocalLabelIsAppendedWhenRemoteWasAlsoDeleted()
        {
            Assert.Equal("Delete branch 'a'", DeleteBranchesAction.MakeName("Delete branch 'a'", false));
            Assert.Equal("Delete branch 'a'" + App.Text("Undo.Name.LocalSuffix"), DeleteBranchesAction.MakeName("Delete branch 'a'", true));
        }

        [Fact]
        public async Task UndoOverwriteAlsoRestoresOldUpstream()
        {
            using var remote = new TempRepo();
            remote.Commit("1");
            using var repo = new TempRepo();
            repo.Git("remote", "add", "origin", remote.Path);
            repo.Git("fetch", "-q", "origin");
            repo.Git("branch", "feat", "origin/main");
            repo.Git("branch", "--set-upstream-to=origin/main", "feat");
            var first = repo.Git("rev-parse", "feat");
            repo.Git("branch", "--unset-upstream", "feat");
            repo.Write("z.txt", "z");
            var second = repo.Commit("local 2");
            repo.Git("branch", "-f", "feat", second);
            var action = await CreateBranchAction.TryCreateAsync(repo.Path, "c", "feat", second, first, null, false, "main", false,
                DealWithLocalChanges.DoNothing, null, "refs/remotes/origin/main");

            Assert.NotNull(action);
            Assert.True(await action.UndoAsync(new TestUndoContext(repo.Path)));
            Assert.Equal(first, repo.Git("rev-parse", "feat"));
            Assert.Equal("origin/main", repo.Git("rev-parse", "--abbrev-ref", "feat@{upstream}"));
        }
    }
}
