using System.Collections.Generic;
using SourceGit.ViewModels;
using Xunit;

namespace SourceGit.Tests.LinePatching
{
    public class BlockLineChunksTests
    {
        // 0 @  1 ' a'  2 -b  3 +B  4 ' c'  5 +d  6 @  7 ' e'  8 +f
        private static TextDiffSelectedChunk Chunk(int start, int end, bool combined = true, bool old = false) => new(0, 0, start, end, combined, old);

        private static List<int> L(params int[] i) => new(i);

        [Fact]
        public void SplitsPerHunkLastFirstAndKeepsOnlyChangedLines()
        {
            var diff = DiffLineSelectionTests.Make(DiffLineSelectionTests.Rows);
            var parts = BlockLineChunks.Split(diff, Chunk(1, 8));
            Assert.Equal(2, parts.Count);
            Assert.Equal(6, parts[0].Hunk);
            Assert.Equal(L(8), parts[0].LineIndexes);
            Assert.Equal(0, parts[1].Hunk);
            Assert.Equal(L(2, 3, 5), parts[1].LineIndexes);
        }

        [Fact]
        public void ARangeStartingInsideAHunkFindsItsHunk()
        {
            var diff = DiffLineSelectionTests.Make(DiffLineSelectionTests.Rows);
            var parts = BlockLineChunks.Split(diff, Chunk(3, 5));
            Assert.Single(parts);
            Assert.Equal(0, parts[0].Hunk);
            Assert.Equal(L(3, 5), parts[0].LineIndexes);
        }

        [Fact]
        public void SingleSideChunksTakeOnlyTheirSide()
        {
            var diff = DiffLineSelectionTests.Make(DiffLineSelectionTests.Rows);
            Assert.Equal(L(2), BlockLineChunks.Split(diff, Chunk(1, 5, false, true))[0].LineIndexes);
            Assert.Equal(L(3, 5), BlockLineChunks.Split(diff, Chunk(1, 5, false, false))[0].LineIndexes);
        }

        [Fact]
        public void NoChangedLinesYieldsNothing()
        {
            var diff = DiffLineSelectionTests.Make(DiffLineSelectionTests.Rows);
            Assert.Empty(BlockLineChunks.Split(diff, Chunk(1, 1)));
        }
    }
}
