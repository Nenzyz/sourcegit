using System.Threading.Tasks;
using SourceGit.ViewModels.Undo;
using Xunit;
using Snap = SourceGit.Commands.WorkingTreeSnapshot;

namespace SourceGit.Tests.Undo
{
    public class OperationReplayTests
    {
        /// <summary>main has c.txt="main"; feature has two commits editing c.txt ("f1", "f2"); returns repo on feature, ready to rebase onto main.</summary>
        private static TempRepo TwoStopRebase()
        {
            var repo = new TempRepo();
            repo.Write("c.txt", "base\n");
            repo.Commit("base");
            repo.Git("checkout", "-q", "-b", "feature");
            repo.Write("c.txt", "f1\n");
            repo.Commit("f1");
            repo.Write("c.txt", "f2\n");
            repo.Commit("f2");
            repo.Git("checkout", "-q", "main");
            repo.Write("c.txt", "main\n");
            repo.Commit("main");
            repo.Git("checkout", "-q", "feature");
            return repo;
        }

        private static System.Func<SourceGit.Models.IUndoContext, Task<bool>> RebaseOntoMain =>
            ctx => new SourceGit.Commands.Rebase(ctx.RepoPath, "main", false, false).ExecAsync();

        [Fact]
        public async Task ReplaysToSecondStopAndRestoresResolution()
        {
            using var repo = TwoStopRebase();
            var ctx = new TestUndoContext(repo.Path);
            var op = await HistoryOperation.BeginAsync(repo.Path, OperationKind.Rebase, "Rebase onto 'main'", false, false, RebaseOntoMain);
            await op.Rerun(ctx);                                  // stop 1 (f1 conflicts)

            repo.Write("c.txt", "resolved-1\n");
            repo.Git("add", "c.txt");
            var s1 = await Snap.CaptureAsync(repo.Path, null, false);
            await op.AppendStepAsync(repo.Path, new OperationStep { Kind = StepKind.Continue, Before = s1 });
            Assert.True(await OperationReplay.RunStepAsync(ctx, op, op.Steps[0]));   // stop 2 (f2 conflicts)
            op.Position = 1;

            repo.Write("c.txt", "resolved-2\n");
            repo.Git("add", "c.txt");
            var s2 = await Snap.CaptureAsync(repo.Path, null, false);

            repo.Git("rebase", "--abort");                         // throw everything away
            Assert.True(await OperationReplay.RunAsync(ctx, op, 1, s2));
            Assert.Equal(OperationKind.Rebase, await OperationState.DetectAsync(repo.Path));
            Assert.Equal("resolved-2\n", repo.Read("c.txt"));
            Assert.Contains("resolved-1", repo.Git("show", "HEAD:c.txt"));
            Assert.Equal(1, op.Position);
        }

        [Fact]
        public async Task ReplayFailsWhenOperationNoLongerStops()
        {
            using var repo = TwoStopRebase();
            var ctx = new TestUndoContext(repo.Path);
            var op = await HistoryOperation.BeginAsync(repo.Path, OperationKind.Rebase, "r", false, false,
                c => new SourceGit.Commands.Rebase(c.RepoPath, "HEAD", false, false).ExecAsync()); // no-op rebase never stops
            var s = await Snap.CaptureAsync(repo.Path, null, false);
            Assert.False(await OperationReplay.RunAsync(ctx, op, 0, s));
        }

        [Fact]
        public async Task SkipOnMergeIsAFailedStep()
        {
            using var repo = new TempRepo();
            repo.MakeMergeConflict();
            var ctx = new TestUndoContext(repo.Path);
            var op = await HistoryOperation.BeginAsync(repo.Path, OperationKind.Merge, "m", false, false, _ => Task.FromResult(true));
            Assert.False(await OperationReplay.RunStepAsync(ctx, op, new OperationStep { Kind = StepKind.Skip }));
            Assert.Equal(OperationKind.Merge, await OperationState.DetectAsync(repo.Path));
        }
    }
}
