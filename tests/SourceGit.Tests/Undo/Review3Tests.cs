using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using SourceGit.Models;
using SourceGit.ViewModels.Undo;
using Xunit;
using Snap = SourceGit.Commands.WorkingTreeSnapshot;

namespace SourceGit.Tests.Undo
{
    public class Review3Tests
    {
        private static async Task<string> UnmergedPathsAsync(string repo) =>
            string.Join(",", (await new SourceGit.Commands.QueryUnmergedEntries(repo).GetResultAsync()).Select(e => $"{e.Stage}:{e.Path}").OrderBy(x => x));

        [Fact]
        public async Task UndoOfCompletedMergeFailsWhileAnotherOperationIsInProgress()
        {
            using var repo = new TempRepo();
            repo.Write("a.txt", "a");
            var first = repo.Commit("a");
            repo.Git("checkout", "-q", "-b", "other");
            repo.Write("b.txt", "b");
            repo.Commit("b");
            repo.Git("checkout", "-q", "main");
            repo.Write("m.txt", "m");
            repo.Commit("m");

            var tracker = new OperationTracker();
            var recorded = new List<UndoableAction>();
            System.Func<IUndoContext, Task<bool>> rerun = c => new SourceGit.Commands.Merge(c.RepoPath, "other", "", false).ExecAsync();
            await UndoRecorder.TrackHistoryOperationAsync(repo.Path, tracker, "Merge", OperationKind.Merge, false, false, rerun,
                () => rerun(new TestUndoContext(repo.Path)), recorded.Add, null);
            Assert.Single(recorded);

            // now a different operation (rebase) is in progress with a conflict
            repo.Write("c.txt", "main\n");
            repo.Commit("c main");
            repo.Git("checkout", "-q", "-b", "feat", first);
            repo.Write("c.txt", "feat\n");
            repo.Commit("c feat");
            repo.GitAllowFail("rebase", "main");
            Assert.Equal(OperationKind.Rebase, await OperationState.DetectAsync(repo.Path));
            var head = repo.Git("rev-parse", "HEAD");
            var unmerged = await UnmergedPathsAsync(repo.Path);
            var file = repo.Read("c.txt");
            var log = new LogCapture();

            Assert.False(await recorded[0].UndoAsync(new TestUndoContext(repo.Path, log)));
            Assert.Contains(log.Lines, l => l.Contains("resolve or abort the current operation first"));
            Assert.Equal(OperationKind.Rebase, await OperationState.DetectAsync(repo.Path));
            Assert.Equal(head, repo.Git("rev-parse", "HEAD"));
            Assert.Equal(unmerged, await UnmergedPathsAsync(repo.Path));
            Assert.Equal(file, repo.Read("c.txt"));
        }

        [Fact]
        public async Task AbortRedoRefusesToAbortAForeignOperation()
        {
            using var repo = new TempRepo();
            repo.MakeMergeConflict();
            repo.Git("merge", "--abort");
            var tracker = new OperationTracker();
            var recorded = new List<UndoableAction>();
            System.Func<IUndoContext, Task<bool>> rerun = c => new SourceGit.Commands.Merge(c.RepoPath, "other", "", false).ExecAsync();
            await UndoRecorder.TrackHistoryOperationAsync(repo.Path, tracker, "Merge", OperationKind.Merge, false, false, rerun,
                () => rerun(new TestUndoContext(repo.Path)), recorded.Add, null);
            await UndoRecorder.TrackAbortAsync(repo.Path, tracker, tracker.Active, "Abort", () => OperationState.Abort(repo.Path, OperationKind.Merge).ExecAsync(), recorded.Add);
            Assert.Equal(2, recorded.Count);
            Assert.True(await recorded[1].UndoAsync(new TestUndoContext(repo.Path)));

            // the tracked merge is aborted by someone else and an unrelated merge conflict (same kind) takes its place
            repo.Git("merge", "--abort");
            await tracker.ClearAsync(repo.Path);
            repo.GitAllowFail("merge", "--no-edit", "other");
            Assert.Equal(OperationKind.Merge, await OperationState.DetectAsync(repo.Path));

            Assert.False(await recorded[1].RedoAsync(new TestUndoContext(repo.Path)));
            Assert.Equal(OperationKind.Merge, await OperationState.DetectAsync(repo.Path));
        }

        /// <summary>main edits c.txt; feature has f1 (c.txt), f2 (c.txt), f3 (d.txt). Rebase onto main stops at f1, then at f2.</summary>
        private static TempRepo ThreeCommitRebase()
        {
            var repo = new TempRepo();
            repo.Write("c.txt", "base\n");
            repo.Commit("base");
            repo.Git("checkout", "-q", "-b", "feature");
            repo.Write("c.txt", "f1\n");
            repo.Commit("f1");
            repo.Write("c.txt", "f2\n");
            repo.Commit("f2");
            repo.Write("d.txt", "f3\n");
            repo.Commit("f3");
            repo.Git("checkout", "-q", "main");
            repo.Write("c.txt", "main\n");
            repo.Commit("main");
            repo.Git("checkout", "-q", "feature");
            return repo;
        }

        [Fact]
        public async Task SkipFromFirstConflictToSecondIsRecordedAndReplays()
        {
            using var repo = ThreeCommitRebase();
            var ctx = new TestUndoContext(repo.Path);
            var tracker = new OperationTracker();
            var recorded = new List<UndoableAction>();
            System.Func<IUndoContext, Task<bool>> rerun = c => new SourceGit.Commands.Rebase(c.RepoPath, "main", false, false).ExecAsync();
            await UndoRecorder.TrackHistoryOperationAsync(repo.Path, tracker, "Rebase", OperationKind.Rebase, false, false, rerun,
                () => rerun(ctx), recorded.Add, null);
            var op = tracker.Active;
            Assert.NotNull(op);
            var headAtStop1 = repo.Git("rev-parse", "HEAD");

            var step = new OperationStep { Kind = StepKind.Skip, Before = await Snap.CaptureAsync(repo.Path, null, false) };
            await UndoRecorder.TrackStepAsync(repo.Path, tracker, op, step, "Skip",
                () => OperationState.Skip(repo.Path, OperationKind.Rebase).ExecAsync(), recorded.Add);
            // HEAD did not move (skipped commit) and the kind is still Rebase, but git advanced to the next stop
            Assert.Equal(headAtStop1, repo.Git("rev-parse", "HEAD"));
            Assert.Single(op.Steps);
            Assert.Equal(1, op.Position);

            var s2 = await Snap.CaptureAsync(repo.Path, null, false);
            repo.Git("rebase", "--abort");
            Assert.True(await OperationReplay.RunAsync(ctx, op, 1, s2), string.Join("\n", ctx.Log is LogCapture l ? l.Lines : new()));
            Assert.Equal(OperationKind.Rebase, await OperationState.DetectAsync(repo.Path));
            Assert.Equal(1, op.Position);
        }

        [Fact]
        public async Task ContinueWithoutResolvingIsStillNotAStep()
        {
            using var repo = ThreeCommitRebase();
            var ctx = new TestUndoContext(repo.Path);
            var tracker = new OperationTracker();
            var recorded = new List<UndoableAction>();
            System.Func<IUndoContext, Task<bool>> rerun = c => new SourceGit.Commands.Rebase(c.RepoPath, "main", false, false).ExecAsync();
            await UndoRecorder.TrackHistoryOperationAsync(repo.Path, tracker, "Rebase", OperationKind.Rebase, false, false, rerun,
                () => rerun(ctx), recorded.Add, null);
            var op = tracker.Active;
            var step = new OperationStep { Kind = StepKind.Continue, Before = await Snap.CaptureAsync(repo.Path, null, false) };
            await UndoRecorder.TrackStepAsync(repo.Path, tracker, op, step, "Continue",
                () => OperationState.Continue(repo.Path, OperationKind.Rebase).ExecAsync(), recorded.Add); // unresolved: refused
            Assert.Empty(op.Steps);
            Assert.Single(recorded);
        }

        [Fact]
        public async Task ReplayThatStopsOnADifferentConflictIsDiverged()
        {
            using var repo = new TempRepo();
            repo.Write("c.txt", "base\n");
            repo.Write("d.txt", "base\n");
            repo.Commit("base");
            repo.Git("checkout", "-q", "-b", "other");
            repo.Write("c.txt", "other\n");
            repo.Commit("other c");
            repo.Git("checkout", "-q", "main");
            repo.Git("checkout", "-q", "-b", "other2");
            repo.Write("d.txt", "other2\n");
            repo.Commit("other2 d");
            repo.Git("checkout", "-q", "main");
            repo.Write("c.txt", "main\n");
            repo.Write("d.txt", "main\n");
            repo.Commit("main");

            repo.GitAllowFail("merge", "--no-edit", "other");
            var s = await Snap.CaptureAsync(repo.Path, null, false); // conflict on c.txt
            Assert.NotNull(s.UnmergedCommit);
            repo.Git("merge", "--abort");

            var op = await HistoryOperation.BeginAsync(repo.Path, OperationKind.Merge, "m", false, false,
                c => new SourceGit.Commands.Merge(c.RepoPath, "other2", "", false).ExecAsync()); // now conflicts on d.txt
            var log = new LogCapture();
            Assert.False(await OperationReplay.RunAsync(new TestUndoContext(repo.Path, log), op, 0, s));
            Assert.Contains(log.Lines, l => l.Contains("diverged"));
        }

        [Fact]
        public async Task ReplayStoppingOnTheSameConflictRestoresIt()
        {
            using var repo = new TempRepo();
            repo.MakeMergeConflict();
            var s = await Snap.CaptureAsync(repo.Path, null, false);
            repo.Git("merge", "--abort");
            var op = await HistoryOperation.BeginAsync(repo.Path, OperationKind.Merge, "m", false, false,
                c => new SourceGit.Commands.Merge(c.RepoPath, "other", "", false).ExecAsync());
            Assert.True(await OperationReplay.RunAsync(new TestUndoContext(repo.Path), op, 0, s));
            Assert.Equal(OperationKind.Merge, await OperationState.DetectAsync(repo.Path));
        }
    }
}
