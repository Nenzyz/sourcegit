using System.Collections.Generic;
using System.Threading.Tasks;
using SourceGit.Models;
using SourceGit.ViewModels.Undo;
using Xunit;

namespace SourceGit.Tests.Undo
{
    public class HistoryRewriteActionTests
    {
        private static async Task<(UndoableAction Action, OperationTracker Tracker)> RunAsync(TempRepo repo, OperationKind kind, bool interactive, bool noCommit,
            System.Func<IUndoContext, Task<bool>> rerun)
        {
            var tracker = new OperationTracker();
            var recorded = new List<UndoableAction>();
            await UndoRecorder.TrackHistoryOperationAsync(repo.Path, tracker, "op", kind, interactive, noCommit, rerun,
                () => rerun(new TestUndoContext(repo.Path)), recorded.Add, null);
            return (recorded.Count == 1 ? recorded[0] : null, tracker);
        }

        private static TempRepo Diverged()
        {
            var repo = new TempRepo();
            repo.Write("a.txt", "a");
            repo.Commit("a");
            repo.Git("checkout", "-q", "-b", "other");
            repo.Write("b.txt", "b");
            repo.Commit("b");
            repo.Git("checkout", "-q", "main");
            repo.Write("m.txt", "m");
            repo.Commit("m");
            return repo;
        }

        [Fact]
        public async Task MergeCommitUndoResetsHardKeepingLocalEditsAndRedoReRuns()
        {
            using var repo = Diverged();
            var pre = repo.Git("rev-parse", "HEAD");
            var (action, _) = await RunAsync(repo, OperationKind.Merge, false, false,
                c => new SourceGit.Commands.Merge(c.RepoPath, "other", "", false).ExecAsync());
            Assert.NotNull(action);
            var merged = repo.Git("rev-parse", "HEAD");
            repo.Write("m.txt", "local edit");

            var ctx = new TestUndoContext(repo.Path);
            Assert.True(await action.UndoAsync(ctx));
            Assert.Equal(pre, repo.Git("rev-parse", "HEAD"));
            Assert.Equal("local edit", repo.Read("m.txt"));
            Assert.Equal(1, ctx.UpdateSubmodulesCount);

            repo.Git("checkout", "--", "m.txt");
            Assert.True(await action.RedoAsync(ctx));
            Assert.Equal(repo.Git("rev-parse", $"{merged}^{{tree}}"), repo.Git("rev-parse", "HEAD^{tree}"));
            Assert.Equal(2, repo.Git("rev-list", "--parents", "-n", "1", "HEAD").Split(' ').Length - 1);
        }

        [Fact]
        public async Task ConflictedMergeIsRecordedAndUndoAborts_RedoRestoresResolution()
        {
            using var repo = new TempRepo();
            repo.MakeMergeConflict();
            repo.Git("merge", "--abort");
            var (action, tracker) = await RunAsync(repo, OperationKind.Merge, false, false,
                c => new SourceGit.Commands.Merge(c.RepoPath, "other", "", false).ExecAsync());
            Assert.NotNull(action);
            Assert.NotNull(tracker.Active);

            repo.Write("c.txt", "half resolved\n");
            Assert.True(await action.UndoAsync(new TestUndoContext(repo.Path)));
            Assert.Equal(OperationKind.None, await OperationState.DetectAsync(repo.Path));
            Assert.Null(tracker.Active);

            Assert.True(await action.RedoAsync(new TestUndoContext(repo.Path)));
            Assert.Equal(OperationKind.Merge, await OperationState.DetectAsync(repo.Path));
            Assert.Equal("half resolved\n", repo.Read("c.txt"));
            Assert.NotNull(tracker.Active);
        }

        [Fact]
        public async Task NothingHappenedIsNotRecorded()
        {
            using var repo = Diverged();
            repo.Git("merge", "--no-edit", "other");
            var (action, _) = await RunAsync(repo, OperationKind.Merge, false, false,
                c => new SourceGit.Commands.Merge(c.RepoPath, "other", "", false).ExecAsync()); // already up to date
            Assert.Null(action);
            Assert.Equal(string.Empty, repo.Git("for-each-ref", "refs/sourcegit/undo/"));
        }

        [Fact]
        public async Task SquashMergeUndoRestoresPreSnapshot()
        {
            using var repo = Diverged();
            var (action, _) = await RunAsync(repo, OperationKind.Merge, false, true,
                c => new SourceGit.Commands.Merge(c.RepoPath, "other", "--squash", false).ExecAsync());
            Assert.NotNull(action);
            Assert.True(repo.Exists("b.txt"));
            Assert.True(await action.UndoAsync(new TestUndoContext(repo.Path)));
            Assert.False(repo.Exists("b.txt"));
            Assert.Equal(string.Empty, repo.Git("status", "--porcelain"));
            Assert.True(await action.RedoAsync(new TestUndoContext(repo.Path)));
            Assert.True(repo.Exists("b.txt"));
        }

        [Fact]
        public async Task CherryPickAndRevertUndo()
        {
            using var repo = Diverged();
            var pick = repo.Git("rev-parse", "other");
            var pre = repo.Git("rev-parse", "HEAD");
            var (cp, _) = await RunAsync(repo, OperationKind.CherryPick, false, false,
                c => new SourceGit.Commands.CherryPick(c.RepoPath, pick, false, false, string.Empty).ExecAsync());
            Assert.True(await cp.UndoAsync(new TestUndoContext(repo.Path)));
            Assert.Equal(pre, repo.Git("rev-parse", "HEAD"));

            var (rv, _) = await RunAsync(repo, OperationKind.Revert, false, false,
                c => new SourceGit.Commands.Revert(c.RepoPath, pre, true).ExecAsync());
            Assert.False(repo.Exists("m.txt"));
            Assert.True(await rv.UndoAsync(new TestUndoContext(repo.Path)));
            Assert.True(repo.Exists("m.txt"));
        }

        [Fact]
        public async Task InteractiveDropUndoIsSoftResetLeavingStagedReversal()
        {
            if (System.OperatingSystem.IsWindows())
                return;
            using var repo = new TempRepo();
            repo.Write("a.txt", "a");
            repo.Commit("a");
            repo.Write("x.txt", "x");
            repo.Commit("adds x");
            repo.Write("y.txt", "y");
            var pre = repo.Commit("adds y");
            var script = System.IO.Path.Combine(System.IO.Path.GetTempPath(), System.IO.Path.GetFileName(repo.Path) + "-seq.sh");
            System.IO.File.WriteAllText(script, "#!/bin/sh\nsed -i.bak '1s/^pick/drop/' \"$1\"\n");

            try
            {
                System.Func<IUndoContext, Task<bool>> drop = c =>
                    Task.FromResult(repo.GitAllowFail("-c", $"sequence.editor=sh {script}", "rebase", "-i", "HEAD~2") != null);
                var (action, _) = await RunAsync(repo, OperationKind.Rebase, true, false, drop);
                Assert.NotNull(action);
                Assert.False(repo.Exists("x.txt"));

                Assert.True(await action.UndoAsync(new TestUndoContext(repo.Path)));
                Assert.Equal(pre, repo.Git("rev-parse", "HEAD"));
                Assert.Contains("D  x.txt", repo.Git("status", "--porcelain")); // Tower parity: reversal left staged
            }
            finally
            {
                System.IO.File.Delete(script);
            }
        }
    }
}
