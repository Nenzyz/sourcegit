using System.Collections.Generic;
using System.Threading.Tasks;
using SourceGit.Models;
using SourceGit.ViewModels.Undo;
using Xunit;
using Snap = SourceGit.Commands.WorkingTreeSnapshot;

namespace SourceGit.Tests.Undo
{
    public class OperationStepActionTests
    {
        private static async Task<(HistoryOperation Op, OperationTracker Tracker, List<UndoableAction> Recorded)> StartConflictedMerge(TempRepo repo)
        {
            repo.MakeMergeConflict();
            repo.Git("merge", "--abort");
            var tracker = new OperationTracker();
            var recorded = new List<UndoableAction>();
            System.Func<IUndoContext, Task<bool>> rerun = c => new SourceGit.Commands.Merge(c.RepoPath, "other", "", false).ExecAsync();
            await UndoRecorder.TrackHistoryOperationAsync(repo.Path, tracker, "Merge 'other'", OperationKind.Merge, false, false, rerun,
                () => rerun(new TestUndoContext(repo.Path)), recorded.Add, null);
            return (tracker.Active, tracker, recorded);
        }

        [Fact]
        public async Task ContinueUndoReturnsToResolvedConflictAndRedoCommitsAgain()
        {
            using var repo = new TempRepo();
            var (op, tracker, recorded) = await StartConflictedMerge(repo);
            repo.Write("c.txt", "resolved\n");
            repo.Git("add", "c.txt");

            var step = new OperationStep { Kind = StepKind.Continue, Before = await Snap.CaptureAsync(repo.Path, null, false), Message = "merge msg" };
            await UndoRecorder.TrackStepAsync(repo.Path, tracker, op, step, "Continue Merge",
                () => OperationState.Continue(repo.Path, OperationKind.Merge).ExecAsync(), recorded.Add);
            Assert.Equal(2, recorded.Count);
            Assert.Equal(OperationKind.None, await OperationState.DetectAsync(repo.Path));
            Assert.Null(tracker.Active);

            var cont = recorded[1];
            Assert.True(await cont.UndoAsync(new TestUndoContext(repo.Path)));
            Assert.Equal(OperationKind.Merge, await OperationState.DetectAsync(repo.Path));
            Assert.Equal("resolved\n", repo.Read("c.txt"));
            Assert.Same(op, tracker.Active);

            Assert.True(await cont.RedoAsync(new TestUndoContext(repo.Path)));
            Assert.Equal(OperationKind.None, await OperationState.DetectAsync(repo.Path));
            Assert.Equal("resolved\n", repo.Git("show", "HEAD:c.txt") + "\n");
        }

        [Fact]
        public async Task StepStoresProgressFingerprintAndReplayFailsWhenItDiffers()
        {
            using var repo = new TempRepo();
            var (op, tracker, recorded) = await StartConflictedMerge(repo);
            repo.Write("c.txt", "resolved\n");
            repo.Git("add", "c.txt");
            var before = await Snap.CaptureAsync(repo.Path, null, false);
            var step = new OperationStep { Kind = StepKind.Continue, Before = before };
            await UndoRecorder.TrackStepAsync(repo.Path, tracker, op, step, "Continue Merge",
                () => OperationState.Continue(repo.Path, OperationKind.Merge).ExecAsync(), recorded.Add);
            Assert.False(string.IsNullOrEmpty(step.Progress));
            Assert.DoesNotContain(await SourceGit.ViewModels.Undo.CommitAction.QueryHeadAsync(repo.Path), step.Progress);

            // back to the conflict, then replay the same step against a recorded progress that does not match
            Assert.True(await recorded[1].UndoAsync(new TestUndoContext(repo.Path)));
            Assert.True(await OperationReplay.RunStepAsync(new TestUndoContext(repo.Path), op, step));

            Assert.True(await recorded[1].UndoAsync(new TestUndoContext(repo.Path)));
            var diverged = new OperationStep { Kind = StepKind.Continue, Before = step.Before, Progress = "Rebase|rebase-merge/msgnum=99" };
            Assert.False(await OperationReplay.RunStepAsync(new TestUndoContext(repo.Path), op, diverged));
        }

        [Fact]
        public async Task ContinueRefusedByGitIsNotRecorded()
        {
            using var repo = new TempRepo();
            var (op, tracker, recorded) = await StartConflictedMerge(repo);
            var step = new OperationStep { Kind = StepKind.Continue, Before = await Snap.CaptureAsync(repo.Path, null, false) };
            await UndoRecorder.TrackStepAsync(repo.Path, tracker, op, step, "Continue Merge",
                () => OperationState.Continue(repo.Path, OperationKind.Merge).ExecAsync(), recorded.Add); // unresolved: refused
            Assert.Single(recorded);
            Assert.Empty(op.Steps);
            Assert.Equal(string.Empty, repo.Git("for-each-ref", "refs/sourcegit/undo/" + step.Before.Id));
        }

        [Fact]
        public async Task AbortUndoRecreatesConflictWithPartialResolution()
        {
            using var repo = new TempRepo();
            var (op, tracker, recorded) = await StartConflictedMerge(repo);
            repo.Write("c.txt", "partial\n");
            await UndoRecorder.TrackAbortAsync(repo.Path, tracker, op, "Abort Merge",
                () => OperationState.Abort(repo.Path, OperationKind.Merge).ExecAsync(), recorded.Add);
            Assert.Equal(2, recorded.Count);
            Assert.Equal(OperationKind.None, await OperationState.DetectAsync(repo.Path));
            Assert.Null(tracker.Active);

            Assert.True(await recorded[1].UndoAsync(new TestUndoContext(repo.Path)));
            Assert.Equal(OperationKind.Merge, await OperationState.DetectAsync(repo.Path));
            Assert.Equal("partial\n", repo.Read("c.txt"));
            Assert.Equal(3, (await new SourceGit.Commands.QueryUnmergedEntries(repo.Path).GetResultAsync()).Count);
            Assert.Same(op, tracker.Active);

            Assert.True(await recorded[1].RedoAsync(new TestUndoContext(repo.Path)));
            Assert.Equal(OperationKind.None, await OperationState.DetectAsync(repo.Path));
            Assert.Null(tracker.Active);
        }

        [Fact]
        public async Task FailedAbortReleasesItsSnapshotAndIsNotRecorded()
        {
            using var repo = new TempRepo();
            var (op, tracker, recorded) = await StartConflictedMerge(repo);
            var refsBefore = repo.Git("for-each-ref", "--format=%(refname)", "refs/sourcegit/undo/");
            await UndoRecorder.TrackAbortAsync(repo.Path, tracker, op, "Abort Merge", () => Task.FromResult(false), recorded.Add);
            Assert.Single(recorded);
            Assert.Same(op, tracker.Active);
            Assert.Equal(refsBefore, repo.Git("for-each-ref", "--format=%(refname)", "refs/sourcegit/undo/"));
        }

        [Fact]
        public async Task SkipIsAStepButNotAnEntry()
        {
            using var repo = new TempRepo();
            repo.Write("c.txt", "base\n");
            repo.Commit("base");
            repo.Git("checkout", "-q", "-b", "feature");
            repo.Write("c.txt", "f1\n");
            repo.Commit("f1");
            repo.Git("checkout", "-q", "main");
            repo.Write("c.txt", "main\n");
            repo.Commit("main");
            repo.Git("checkout", "-q", "feature");

            var tracker = new OperationTracker();
            var recorded = new List<UndoableAction>();
            System.Func<IUndoContext, Task<bool>> rerun = c => new SourceGit.Commands.Rebase(c.RepoPath, "main", false, false).ExecAsync();
            await UndoRecorder.TrackHistoryOperationAsync(repo.Path, tracker, "Rebase", OperationKind.Rebase, false, false, rerun,
                () => rerun(new TestUndoContext(repo.Path)), recorded.Add, null);
            var op = tracker.Active;
            var step = new OperationStep { Kind = StepKind.Skip, Before = await Snap.CaptureAsync(repo.Path, null, false) };
            await UndoRecorder.TrackStepAsync(repo.Path, tracker, op, step, "Skip",
                () => OperationState.Skip(repo.Path, OperationKind.Rebase).ExecAsync(), recorded.Add);
            Assert.Single(recorded);
            Assert.Single(op.Steps);
            Assert.Equal(1, op.Position);
        }
    }
}
