using Xunit;

namespace SourceGit.Tests
{
    public class TempRepoTests
    {
        [Fact]
        public void CommitCreatesHead()
        {
            using var repo = new TempRepo();
            repo.Write("a.txt", "hello");
            var sha = repo.Commit("first");
            Assert.Equal(sha, repo.Git("rev-parse", "HEAD"));
            Assert.Equal("hello", repo.Read("a.txt"));
        }
    }
}
