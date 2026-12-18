using System.Threading.Tasks;
using SourceGit.ViewModels.Undo;
using Xunit;

namespace SourceGit.Tests.Undo
{
    public class OperationStateTests
    {
        [Fact]
        public async Task DetectsNothingOnCleanRepo()
        {
            using var repo = new TempRepo();
            repo.Write("a.txt", "a");
            repo.Commit();
            Assert.Equal(OperationKind.None, await OperationState.DetectAsync(repo.Path));
        }

        [Fact]
        public async Task DetectsMergeAndAborts()
        {
            using var repo = new TempRepo();
            repo.MakeMergeConflict();
            Assert.Equal(OperationKind.Merge, await OperationState.DetectAsync(repo.Path));
            Assert.True(await OperationState.Abort(repo.Path, OperationKind.Merge).ExecAsync());
            Assert.Equal(OperationKind.None, await OperationState.DetectAsync(repo.Path));
        }

        [Fact]
        public async Task DetectsCherryPickRevertAndRebase()
        {
            using var repo = new TempRepo();
            repo.MakeMergeConflict();
            repo.Git("merge", "--abort");
            var other = repo.Git("rev-parse", "other");

            repo.GitAllowFail("cherry-pick", other);
            Assert.Equal(OperationKind.CherryPick, await OperationState.DetectAsync(repo.Path));
            repo.Git("cherry-pick", "--abort");

            repo.GitAllowFail("rebase", "other");
            Assert.Equal(OperationKind.Rebase, await OperationState.DetectAsync(repo.Path));
            repo.Git("rebase", "--abort");

            repo.Write("c.txt", "changed again\n");
            repo.Commit("c2");
            repo.GitAllowFail("revert", "--no-edit", "HEAD~1");
            Assert.Equal(OperationKind.Revert, await OperationState.DetectAsync(repo.Path));
        }
    }
}
