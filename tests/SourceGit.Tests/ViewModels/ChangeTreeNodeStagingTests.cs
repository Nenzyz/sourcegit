using System;
using System.Collections.Generic;
using SourceGit.Models;
using Xunit;
using ChangeTreeNode = SourceGit.ViewModels.ChangeTreeNode;

namespace SourceGit.Tests.Wct
{
    public class ChangeTreeNodeStagingTests
    {
        private static Change Make(string path, ChangeState index, ChangeState workTree)
        {
            var c = new Change { Path = path };
            c.Set(index, workTree);
            return c;
        }

        private static StagingState Of(Change c)
        {
            if (c.IsConflicted)
                return StagingState.Unstageable;
            if (c.Index != ChangeState.None && c.WorkTree != ChangeState.None)
                return StagingState.Partial;
            return c.Index != ChangeState.None ? StagingState.Staged : StagingState.Unstaged;
        }

        private static List<ChangeTreeNode> Tree(bool compact, params Change[] cs)
        {
            var nodes = ChangeTreeNode.Build(cs, new HashSet<string>(), compact);
            ChangeTreeNode.ApplyStagingStates(nodes, Of);
            return nodes;
        }

        private static readonly ChangeState M = ChangeState.Modified;
        private static readonly ChangeState N = ChangeState.None;

        [Fact]
        public void AllStaged()
        {
            var t = Tree(false, Make("d/a", M, N), Make("d/b", M, N));
            Assert.Equal(StagingState.Staged, t[0].StagingState);
            Assert.True(t[0].IsStagedTriState);
        }

        [Fact]
        public void AllUnstaged()
        {
            var t = Tree(false, Make("d/a", N, M), Make("d/b", N, M));
            Assert.Equal(StagingState.Unstaged, t[0].StagingState);
            Assert.False(t[0].IsStagedTriState);
        }

        [Fact]
        public void Mixed()
        {
            var t = Tree(false, Make("d/a", M, N), Make("d/b", N, M));
            Assert.Equal(StagingState.Partial, t[0].StagingState);
            Assert.Null(t[0].IsStagedTriState);
        }

        [Fact]
        public void OnePartialChild()
        {
            var t = Tree(false, Make("d/a", M, N), Make("d/b", M, M));
            Assert.Equal(StagingState.Partial, t[0].StagingState);
        }

        [Fact]
        public void NestedAggregatesBottomUp()
        {
            var t = Tree(false, Make("d/x/a", M, N), Make("d/x/b", M, N), Make("d/y/c", N, M));
            var d = t[0];
            Assert.Equal(StagingState.Partial, d.StagingState);
            Assert.Equal(StagingState.Staged, d.Children[0].StagingState);
            Assert.Equal(StagingState.Unstaged, d.Children[1].StagingState);
        }

        [Fact]
        public void CompactFoldersSameResult()
        {
            var cs = new[] { Make("d/x/a", M, N), Make("d/x/b", M, M) };
            var plain = Tree(false, cs);
            var compact = Tree(true, cs);
            Assert.Equal(plain[0].StagingState, compact[0].StagingState);
            Assert.Equal(StagingState.Partial, compact[0].StagingState);
        }

        [Fact]
        public void UnstageableIgnored()
        {
            var t = Tree(false, Make("d/a", M, N), Make("d/c", N, ChangeState.Conflicted));
            Assert.Equal(StagingState.Staged, t[0].StagingState);
            Assert.True(t[0].CanToggleStaging);
        }

        [Fact]
        public void OnlyUnstageableFolderIsUnstageable()
        {
            var t = Tree(false, Make("d/c", N, ChangeState.Conflicted));
            Assert.Equal(StagingState.Unstageable, t[0].StagingState);
            Assert.False(t[0].CanToggleStaging);
        }

        [Fact]
        public void FileNodesGetOwnState()
        {
            var t = Tree(false, Make("a", M, M));
            Assert.Equal(StagingState.Partial, t[0].StagingState);
            Assert.True(t[0].CanToggleStaging);
        }
    }
}
