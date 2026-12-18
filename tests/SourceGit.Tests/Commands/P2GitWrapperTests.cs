using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Xunit;

namespace SourceGit.Tests.Commands
{
    public class P2GitWrapperTests
    {
        [Fact]
        public async Task QueryUnmergedEntriesListsAllStages()
        {
            using var repo = new TempRepo();
            repo.MakeMergeConflict();
            var entries = await new SourceGit.Commands.QueryUnmergedEntries(repo.Path).GetResultAsync();
            Assert.Equal(new[] { 1, 2, 3 }, entries.Select(e => e.Stage).OrderBy(x => x).ToArray());
            Assert.All(entries, e => Assert.Equal("c.txt", e.Path));
            Assert.All(entries, e => Assert.Equal("100644", e.Mode));
        }

        [Fact]
        public async Task QueryUnmergedEntriesEmptyWithoutConflict()
        {
            using var repo = new TempRepo();
            repo.Write("a.txt", "a");
            repo.Commit();
            Assert.Empty(await new SourceGit.Commands.QueryUnmergedEntries(repo.Path).GetResultAsync());
        }

        [Fact]
        public async Task UpdateIndexEntriesRecreatesStages()
        {
            using var repo = new TempRepo();
            repo.MakeMergeConflict();
            var entries = await new SourceGit.Commands.QueryUnmergedEntries(repo.Path).GetResultAsync();
            repo.Git("add", "c.txt");
            Assert.Empty(await new SourceGit.Commands.QueryUnmergedEntries(repo.Path).GetResultAsync());

            var lines = new List<string> { "0 0000000000000000000000000000000000000000\tc.txt" };
            lines.AddRange(entries.Select(e => $"{e.Mode} {e.Sha} {e.Stage}\t{e.Path}"));
            Assert.True(await new SourceGit.Commands.UpdateIndexEntries(repo.Path, lines).ExecAsync());
            Assert.Equal(3, (await new SourceGit.Commands.QueryUnmergedEntries(repo.Path).GetResultAsync()).Count);
        }

        [Fact]
        public async Task QueryTreeEntriesIsRecursive()
        {
            using var repo = new TempRepo();
            repo.Write("d/e/f.txt", "x");
            repo.Write("top.txt", "y");
            repo.Commit();
            var entries = await new SourceGit.Commands.QueryTreeEntries(repo.Path, "HEAD").GetResultAsync();
            Assert.Contains(entries, e => e.Path == "d/e/f.txt" && e.Mode == "100644" && e.Type == "blob");
            Assert.Contains(entries, e => e.Path == "top.txt");
        }
    }
}
