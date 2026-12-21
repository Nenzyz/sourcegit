using System.Collections.Generic;
using System.Linq;
using SourceGit.Models;
using Xunit;
using WorkingCopyEntries = SourceGit.ViewModels.WorkingCopyEntries;

namespace SourceGit.Tests.Wct
{
    [Collection("FileSort")]
    public class WorkingCopyEntriesTests
    {
        private static Change Make(string path, ChangeState index, ChangeState workTree)
        {
            var c = new Change { Path = path };
            c.Index = index;
            c.WorkTree = workTree;
            return c;
        }

        [Theory]
        [InlineData(ChangeState.None, ChangeState.Modified, StagingState.Unstaged)]
        [InlineData(ChangeState.Modified, ChangeState.None, StagingState.Staged)]
        [InlineData(ChangeState.Modified, ChangeState.Modified, StagingState.Partial)]
        [InlineData(ChangeState.Added, ChangeState.None, StagingState.Staged)]
        [InlineData(ChangeState.Added, ChangeState.Modified, StagingState.Partial)]
        [InlineData(ChangeState.None, ChangeState.Untracked, StagingState.Unstaged)]
        [InlineData(ChangeState.None, ChangeState.Deleted, StagingState.Unstaged)]
        [InlineData(ChangeState.Deleted, ChangeState.None, StagingState.Staged)]
        [InlineData(ChangeState.Renamed, ChangeState.None, StagingState.Staged)]
        [InlineData(ChangeState.Renamed, ChangeState.Modified, StagingState.Partial)]
        [InlineData(ChangeState.None, ChangeState.Conflicted, StagingState.Unstageable)]
        public void StateFromPorcelainPair(ChangeState index, ChangeState workTree, StagingState expected)
        {
            var c = Make("a.txt", index, workTree);
            Assert.Equal(expected, WorkingCopyEntries.Of(c, null));
        }

        [Fact]
        public void FilterKeepsMatchingPathsOnly()
        {
            var all = new List<Change>
            {
                Make("src/Foo.cs", ChangeState.None, ChangeState.Modified),
                Make("docs/readme.md", ChangeState.None, ChangeState.Modified),
            };
            var rs = WorkingCopyEntries.Build(all, null, "FOO");
            Assert.Single(rs);
            Assert.Equal("src/Foo.cs", rs[0].Path);
        }

        [Fact]
        public void FinderSortOrder()
        {
            var old = FileSort.FinderStyle;
            try
            {
                var all = new List<Change>
                {
                    Make("file10.txt", ChangeState.None, ChangeState.Modified),
                    Make("file2.txt", ChangeState.None, ChangeState.Modified),
                };
                FileSort.FinderStyle = true;
                var on = WorkingCopyEntries.Build(all, null, string.Empty).Select(x => x.Path).ToList();
                Assert.Equal(new[] { "file2.txt", "file10.txt" }, on);

                FileSort.FinderStyle = false;
                var off = WorkingCopyEntries.Build(all, null, string.Empty).Select(x => x.Path).ToList();
                Assert.Equal(all.Select(x => x.Path).OrderBy(x => x, System.Collections.Generic.Comparer<string>.Create(FileSort.CompareChangePaths)).ToList(), off);
            }
            finally
            {
                FileSort.FinderStyle = old;
            }
        }

        [Fact]
        public void AmendOnlyPathAppearsStaged()
        {
            var all = new List<Change> { Make("b.txt", ChangeState.None, ChangeState.Modified) };
            var amend = new List<Change> { Make("a.txt", ChangeState.Modified, ChangeState.None) };
            var rs = WorkingCopyEntries.Build(all, amend, string.Empty);

            Assert.Equal(2, rs.Count);
            var paths = new HashSet<string> { "a.txt" };
            var a = rs.Single(x => x.Path == "a.txt");
            Assert.Equal(StagingState.Staged, WorkingCopyEntries.Of(a, paths));
            var b = rs.Single(x => x.Path == "b.txt");
            Assert.Equal(StagingState.Unstaged, WorkingCopyEntries.Of(b, paths));
        }

        [Fact]
        public void AmendIndexSideFollowsAmendPaths()
        {
            // Worktree-modified file that is part of the amend commit => Partial.
            var c = Make("a.txt", ChangeState.None, ChangeState.Modified);
            Assert.Equal(StagingState.Partial, WorkingCopyEntries.Of(c, new HashSet<string> { "a.txt" }));
        }

        [Fact]
        public void DefaultTab()
        {
            Assert.True(WorkingCopyEntries.DefaultTabIsUnstaged(StagingState.Partial));
            Assert.False(WorkingCopyEntries.DefaultTabIsUnstaged(StagingState.Staged));
            Assert.True(WorkingCopyEntries.DefaultTabIsUnstaged(StagingState.Unstaged));
        }

        [Fact]
        public void AutoSwitch()
        {
            Assert.False(WorkingCopyEntries.NextTabAfterRefresh(true, StagingState.Staged));
            Assert.True(WorkingCopyEntries.NextTabAfterRefresh(false, StagingState.Unstaged));
            Assert.Null(WorkingCopyEntries.NextTabAfterRefresh(true, StagingState.Partial));
            Assert.Null(WorkingCopyEntries.NextTabAfterRefresh(true, StagingState.Unstaged));
            Assert.Null(WorkingCopyEntries.NextTabAfterRefresh(false, StagingState.Staged));
            Assert.Null(WorkingCopyEntries.NextTabAfterRefresh(false, StagingState.Partial));
        }
    }
}
