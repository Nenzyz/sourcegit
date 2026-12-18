using System.Threading.Tasks;
using SourceGit.ViewModels.Undo;
using Xunit;

namespace SourceGit.Tests.Undo
{
    public class HistoryOperationTests
    {
        private static System.Func<SourceGit.Models.IUndoContext, Task<bool>> MergeOther =>
            ctx => new SourceGit.Commands.Merge(ctx.RepoPath, "other", "", false).ExecAsync();

        [Fact]
        public async Task ClassifiesInProgressCompletedAndNothing()
        {
            using var repo = new TempRepo();
            repo.MakeMergeConflict();
            repo.Git("merge", "--abort");

            var op = await HistoryOperation.BeginAsync(repo.Path, OperationKind.Merge, "Merge 'other'", false, false, MergeOther);
            Assert.Equal(repo.Git("rev-parse", "HEAD"), op.PreHead);
            await op.Rerun(new TestUndoContext(repo.Path));
            Assert.Equal(HistoryOutcome.InProgress, await op.ClassifyAsync(repo.Path));
            repo.Git("merge", "--abort");
            Assert.Null(await op.ClassifyAsync(repo.Path));

            repo.Git("merge", "--no-edit", "-X", "theirs", "other");
            Assert.Equal(HistoryOutcome.Completed, await op.ClassifyAsync(repo.Path));
            await op.ReleaseRefAsync(repo.Path);
        }

        [Fact]
        public async Task NoCommitVariantIsUncommitted()
        {
            using var repo = new TempRepo();
            repo.Write("a.txt", "a");
            repo.Commit("a");
            repo.Git("checkout", "-q", "-b", "other");
            repo.Write("b.txt", "b");
            var pick = repo.Commit("b");
            repo.Git("checkout", "-q", "main");

            var op = await HistoryOperation.BeginAsync(repo.Path, OperationKind.CherryPick, "Cherry-pick", false, true,
                ctx => new SourceGit.Commands.CherryPick(ctx.RepoPath, pick, true, false, string.Empty).ExecAsync());
            Assert.NotNull(op.S0);
            await op.Rerun(new TestUndoContext(repo.Path));
            Assert.Equal(HistoryOutcome.Uncommitted, await op.ClassifyAsync(repo.Path));
            await op.ReleaseRefAsync(repo.Path);
        }

        [Fact]
        public async Task RefCountReleasesPinsAtZero()
        {
            using var repo = new TempRepo();
            repo.Write("a.txt", "a");
            repo.Commit();
            var op = await HistoryOperation.BeginAsync(repo.Path, OperationKind.Merge, "m", false, true, MergeOther);
            op.AddRef();
            op.AddRef();
            await op.ReleaseRefAsync(repo.Path);
            Assert.NotEqual(string.Empty, repo.Git("for-each-ref", "refs/sourcegit/undo/"));
            await op.ReleaseRefAsync(repo.Path);
            Assert.Equal(string.Empty, repo.Git("for-each-ref", "refs/sourcegit/undo/"));
        }

        [Fact]
        public async Task StepsAreAppendedDroppedAndReleased()
        {
            using var repo = new TempRepo();
            repo.Write("a.txt", "a");
            repo.Commit();
            var op = await HistoryOperation.BeginAsync(repo.Path, OperationKind.Rebase, "r", false, false, MergeOther);
            var s1 = await SourceGit.Commands.WorkingTreeSnapshot.CaptureAsync(repo.Path, null, false);
            var s2 = await SourceGit.Commands.WorkingTreeSnapshot.CaptureAsync(repo.Path, null, false);
            await op.AppendStepAsync(repo.Path, new OperationStep { Kind = StepKind.Continue, Before = s1 });
            op.Position = 1;
            await op.AppendStepAsync(repo.Path, new OperationStep { Kind = StepKind.Skip, Before = s2 });
            Assert.Equal(2, op.Steps.Count);

            // appending at Position 1 again drops steps >= 1 and releases their snapshot refs
            op.Position = 1;
            var s3 = await SourceGit.Commands.WorkingTreeSnapshot.CaptureAsync(repo.Path, null, false);
            await op.AppendStepAsync(repo.Path, new OperationStep { Kind = StepKind.Commit, Before = s3 });
            Assert.Equal(2, op.Steps.Count);
            Assert.Equal(StepKind.Commit, op.Steps[1].Kind);
            Assert.Equal(string.Empty, repo.Git("for-each-ref", $"refs/sourcegit/undo/{s2.Id}/"));
            Assert.NotEqual(string.Empty, repo.Git("for-each-ref", $"refs/sourcegit/undo/{s3.Id}/"));

            await op.RemoveStepAsync(repo.Path, 1);
            Assert.Single(op.Steps);
            Assert.Equal(string.Empty, repo.Git("for-each-ref", $"refs/sourcegit/undo/{s3.Id}/"));

            await op.ReleaseRefAsync(repo.Path);
            Assert.Equal(string.Empty, repo.Git("for-each-ref", "refs/sourcegit/undo/"));
        }

        [Fact]
        public async Task TrackerOnlyReturnsMatchingInProgressOperation()
        {
            using var repo = new TempRepo();
            repo.MakeMergeConflict();
            var op = await HistoryOperation.BeginAsync(repo.Path, OperationKind.Merge, "m", false, false, MergeOther);
            var tracker = new OperationTracker();
            await tracker.SetActiveAsync(repo.Path, op);
            Assert.Same(op, await tracker.TryGetAsync(repo.Path));
            repo.Git("merge", "--abort");
            Assert.Null(await tracker.TryGetAsync(repo.Path));
            await tracker.ClearAsync(repo.Path);
            Assert.Equal(string.Empty, repo.Git("for-each-ref", "refs/sourcegit/undo/"));
        }

        [Fact]
        public async Task StackClearReleasesTheActiveOperation()
        {
            using var repo = new TempRepo();
            repo.Write("a.txt", "a");
            repo.Commit();
            var stack = new SourceGit.ViewModels.UndoStack(repo.Path, _ => new TestUndoContext(repo.Path), (_, _) => { });
            var op = await HistoryOperation.BeginAsync(repo.Path, OperationKind.Merge, "m", false, false, MergeOther);
            await stack.Operations.SetActiveAsync(repo.Path, op);
            stack.Clear();
            await stack.WaitForReleasesAsync();
            Assert.Null(stack.Operations.Active);
            Assert.Equal(string.Empty, repo.Git("for-each-ref", "refs/sourcegit/undo/"));
        }
    }
}
