using System.Threading.Tasks;
using Xunit;

namespace SourceGit.Tests.Commands
{
    [Collection("TempFiles")]
    public class GitWrapperTests
    {
        [Fact]
        public async Task WriteTreeThenReadTreeRestoresIndex()
        {
            using var repo = new TempRepo();
            repo.Write("a.txt", "1");
            repo.Commit();
            var before = await new SourceGit.Commands.WriteTree(repo.Path).GetResultAsync();
            repo.Write("a.txt", "2");
            repo.Git("add", "a.txt");
            Assert.NotEqual(before, await new SourceGit.Commands.WriteTree(repo.Path).GetResultAsync());

            Assert.True(await new SourceGit.Commands.ReadTree(repo.Path, before).ExecAsync());
            Assert.Equal(before, await new SourceGit.Commands.WriteTree(repo.Path).GetResultAsync());
        }

        [Fact]
        public async Task WriteTreeReturnsNullDuringConflict()
        {
            using var repo = new TempRepo();
            repo.Write("a.txt", "base");
            repo.Commit();
            repo.Git("checkout", "-q", "-b", "other");
            repo.Write("a.txt", "other");
            repo.Commit();
            repo.Git("checkout", "-q", "main");
            repo.Write("a.txt", "main");
            repo.Commit();
            try
            { repo.Git("merge", "other"); }
            catch { /* conflict expected */ }

            Assert.Null(await new SourceGit.Commands.WriteTree(repo.Path).GetResultAsync());
        }

        [Fact]
        public async Task CommitTreeAndRefs()
        {
            using var repo = new TempRepo();
            repo.Write("a.txt", "1");
            var head = repo.Commit();
            var tree = await new SourceGit.Commands.WriteTree(repo.Path).GetResultAsync();
            var commit = await new SourceGit.Commands.CommitTree(repo.Path, tree, head).GetResultAsync();
            Assert.NotNull(commit);

            Assert.True(await new SourceGit.Commands.UpdateRef(repo.Path).SetAsync("refs/sourcegit/undo/x/index", commit));
            var refs = await new SourceGit.Commands.ForEachRef(repo.Path, "refs/sourcegit/undo/").GetResultAsync();
            Assert.Equal(new[] { "refs/sourcegit/undo/x/index" }, refs);

            Assert.True(await new SourceGit.Commands.UpdateRef(repo.Path).DeleteAsync("refs/sourcegit/undo/x/index"));
            Assert.Empty(await new SourceGit.Commands.ForEachRef(repo.Path, "refs/sourcegit/undo/").GetResultAsync());
        }

        [Fact]
        public async Task CommitTreeWithoutParentWorksInUnbornRepo()
        {
            using var repo = new TempRepo();
            var tree = await new SourceGit.Commands.WriteTree(repo.Path).GetResultAsync();
            Assert.NotNull(await new SourceGit.Commands.CommitTree(repo.Path, tree, null).GetResultAsync());
        }

        [Fact]
        public async Task StashStoreBringsBackDroppedStash()
        {
            using var repo = new TempRepo();
            repo.Write("a.txt", "1");
            repo.Commit();
            repo.Write("a.txt", "2");
            repo.Git("stash", "push", "-m", "work");
            var sha = repo.Git("rev-parse", "stash@{0}");
            var msg = repo.Git("log", "-1", "--format=%s", "stash@{0}");
            repo.Git("stash", "drop", "-q");

            Assert.True(await new SourceGit.Commands.StashStore(repo.Path, sha, msg).ExecAsync());
            Assert.Equal(sha, repo.Git("rev-parse", "stash@{0}"));
            Assert.Equal(msg, repo.Git("log", "-1", "--format=%s", "stash@{0}"));
        }

        [Fact]
        public async Task UntrackedFilesRespectIgnore()
        {
            using var repo = new TempRepo();
            repo.Write(".gitignore", "*.log\n");
            repo.Commit();
            repo.Write("new.txt", "n");
            repo.Write("dir/deep.txt", "d");
            repo.Write("x.log", "l");

            var normal = await new SourceGit.Commands.QueryUntrackedFiles(repo.Path, false).GetResultAsync();
            Assert.Equal(new[] { "dir/deep.txt", "new.txt" }, normal.ToArray());
            var all = await new SourceGit.Commands.QueryUntrackedFiles(repo.Path, true).GetResultAsync();
            Assert.Contains("x.log", all);
        }

        [Fact]
        public async Task TempIndexDoesNotTouchRealIndex()
        {
            using var repo = new TempRepo();
            repo.Write("a.txt", "1");
            repo.Commit();
            var realBefore = await new SourceGit.Commands.WriteTree(repo.Path).GetResultAsync();
            repo.Write("b.txt", "untracked");

            using var tmp = new SourceGit.Commands.TempIndex(repo.Path);
            Assert.True(await tmp.InitFromRepoIndexAsync());
            Assert.True((await tmp.RunAsync("add -A -- .")).IsSuccess);
            var tmpTree = (await tmp.RunAsync("write-tree")).StdOut.Trim();

            Assert.NotEqual(realBefore, tmpTree);
            Assert.Equal(realBefore, await new SourceGit.Commands.WriteTree(repo.Path).GetResultAsync());
            Assert.Contains("b.txt", repo.Git("ls-tree", "-r", "--name-only", tmpTree));
        }

        [Fact]
        public async Task BranchUpstreamSetsTracking()
        {
            using var remote = new TempRepo();
            remote.Write("a.txt", "1");
            remote.Commit();
            using var repo = new TempRepo();
            repo.Git("remote", "add", "origin", remote.Path);
            repo.Git("fetch", "-q", "origin");
            repo.Git("branch", "feat", "origin/main");
            repo.Git("branch", "--unset-upstream", "feat");

            Assert.True(await new SourceGit.Commands.BranchUpstream(repo.Path, "feat", "refs/remotes/origin/main").ExecAsync());
            Assert.Equal("origin/main", repo.Git("rev-parse", "--abbrev-ref", "feat@{upstream}"));
        }
    }
}
