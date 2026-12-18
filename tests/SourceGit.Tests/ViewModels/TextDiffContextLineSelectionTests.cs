using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using SourceGit.Models;
using SourceGit.ViewModels;
using Xunit;

namespace SourceGit.Tests.LinePatching
{
    public class TextDiffContextLineSelectionTests
    {
        private static DiffOption Local(bool unstaged) =>
            new DiffOption(new Change { Path = "f", WorkTree = unstaged ? ChangeState.Modified : ChangeState.None, Index = unstaged ? ChangeState.None : ChangeState.Modified }, unstaged);

        //                                   0                   1     2     3     4
        private static TextDiff Diff() => DiffLineSelectionTests.Make("@@ -1,3 +1,3 @@", " a", "-b", "+B", " c");

        [Fact]
        public void OnlyWorkingCopyDiffsExceptStagedDeletionsGetASelection()
        {
            Assert.NotNull(new CombinedTextDiff(Local(true), Diff()).LineSelection);
            Assert.NotNull(new CombinedTextDiff(Local(false), Diff()).LineSelection);
            Assert.Null(new CombinedTextDiff(new DiffOption("HEAD~1", "HEAD", new Change { Path = "f" }), Diff()).LineSelection);
            Assert.Null(new TwoSideTextDiff(new DiffOption("HEAD~1", "HEAD", new Change { Path = "f" }), Diff()).LineSelection);

            var deletion = Diff();
            deletion.OldMode = 100644;
            deletion.NewMode = 0;
            Assert.Null(new CombinedTextDiff(Local(false), deletion).LineSelection);
            Assert.Null(new TwoSideTextDiff(Local(false), deletion).LineSelection);
            Assert.NotNull(new CombinedTextDiff(Local(true), deletion).LineSelection); // unstaged deletion is fine
        }

        [Fact]
        public void DiscardLinesIsNotOfferedForUnstagedDeletionsOrStagedDiffs()
        {
            var deletion = Diff();
            deletion.OldMode = 100644;
            deletion.NewMode = 0;

            Assert.True(new CombinedTextDiff(Local(true), Diff()).CanDiscardLines);
            Assert.True(new TwoSideTextDiff(Local(true), Diff()).CanDiscardLines);
            Assert.False(new CombinedTextDiff(Local(true), deletion).CanDiscardLines);   // apply would fail: the file is gone
            Assert.False(new TwoSideTextDiff(Local(true), deletion).CanDiscardLines);
            Assert.False(new CombinedTextDiff(Local(false), Diff()).CanDiscardLines);    // staged diff: unstage only
        }

        [Fact]
        public void SwitchModeKeepsTheSelectionAndANewDiffDoesNot()
        {
            var option = Local(true);
            var data = Diff();
            var combined = new CombinedTextDiff(option, data);
            combined.LineSelection.Press(3, false);
            combined.LineSelection.Release();

            var twoSides = combined.SwitchMode();
            Assert.Same(combined.LineSelection, twoSides.LineSelection);
            Assert.True(twoSides.LineSelection.IsSelected(3));

            var back = twoSides.SwitchMode();
            Assert.Same(combined.LineSelection, back.LineSelection);

            var reloaded = new CombinedTextDiff(option, Diff(), combined);
            Assert.NotSame(combined.LineSelection, reloaded.LineSelection);
            Assert.True(reloaded.LineSelection.IsEmpty);

            var reloadedSameData = new CombinedTextDiff(Local(true), data, combined); // another option instance = another load
            Assert.NotSame(combined.LineSelection, reloadedSameData.LineSelection);
        }

        [Fact]
        public void SideBySideRowsMapToCombinedIndexes()
        {
            var two = new TwoSideTextDiff(Local(true), Diff());
            // Old: @ a b c   New: @ a B c   (same rows)
            Assert.Equal(2, two.CombinedOfRow(2, true));
            Assert.Equal(3, two.CombinedOfRow(2, false));
            Assert.Equal(4, two.CombinedOfRow(3, true));
            Assert.Equal(-1, two.CombinedOfRow(9, true));
            Assert.Equal(-1, two.CombinedOfRow(-1, true));
            Assert.Equal(2, two.RowOfCombined(2));
            Assert.Equal(2, two.RowOfCombined(3));
            Assert.Equal(3, two.RowOfCombined(4));
            Assert.Equal(-1, two.RowOfCombined(5));
            Assert.Equal(-1, two.RowOfCombined(-1));

            var combined = new CombinedTextDiff(Local(true), Diff());
            Assert.Equal(3, combined.CombinedOfRow(3, true));
            Assert.Equal(-1, combined.CombinedOfRow(5, false));
            Assert.Equal(-1, combined.CombinedOfRow(-1, false));
            Assert.Equal(3, combined.RowOfCombined(3));
        }

        [Fact]
        public void UnevenBlocksLeaveFillerRowsThatMapToNothing()
        {
            //                                  0                   1     2     3     4     5     6     7
            var diff = DiffLineSelectionTests.Make("@@ -1,5 +1,3 @@", " a", "-b", "-c", "-d", "+B", " e", "@@ -20,1 +18,3 @@", "+x", "+y");
            var two = new TwoSideTextDiff(Local(true), diff);
            // rows: 0 @  1 a  2 (b|B)  3 (c|-)  4 (d|-)  5 e  6 @  7 (-|x)  8 (-|y)  — hunk 2 follows the filler
            Assert.Equal(2, two.CombinedOfRow(2, true));
            Assert.Equal(5, two.CombinedOfRow(2, false));
            Assert.Equal(3, two.CombinedOfRow(3, true));
            Assert.Equal(-1, two.CombinedOfRow(3, false));   // filler on the new side
            Assert.Equal(-1, two.CombinedOfRow(4, false));
            Assert.Equal(6, two.CombinedOfRow(5, true));
            Assert.Equal(-1, two.CombinedOfRow(7, true));    // filler on the old side
            Assert.Equal(8, two.CombinedOfRow(7, false));
            Assert.Equal(9, two.CombinedOfRow(8, false));

            Assert.Equal(2, two.RowOfCombined(2));
            Assert.Equal(3, two.RowOfCombined(3));
            Assert.Equal(4, two.RowOfCombined(4));
            Assert.Equal(2, two.RowOfCombined(5));  // '+B' pairs with '-b'
            Assert.Equal(5, two.RowOfCombined(6));
            Assert.Equal(7, two.RowOfCombined(8));
            Assert.Equal(8, two.RowOfCombined(9));
        }

        [Fact]
        public void ContextRowsMapToTheSameLineOnBothSidesAndAreNotSelectable()
        {
            var two = new TwoSideTextDiff(Local(true), Diff());
            Assert.Equal(1, two.CombinedOfRow(1, true));
            Assert.Equal(1, two.CombinedOfRow(1, false));
            Assert.False(two.LineSelection.IsSelectable(two.CombinedOfRow(1, true)));
            Assert.False(two.LineSelection.IsSelectable(two.CombinedOfRow(0, false)));
        }

        [Fact]
        public void ChunkChangeDetectionSeesLineIndexes()
        {
            var a = new TextDiffSelectedChunk(0, 10, 2, 3, true, false) { LineIndexes = new List<int> { 2, 3 }, Hunk = 0 };
            var same = new TextDiffSelectedChunk(0, 10, 2, 3, true, false) { LineIndexes = new List<int> { 2, 3 }, Hunk = 0 };
            var fewer = new TextDiffSelectedChunk(0, 10, 2, 3, true, false) { LineIndexes = new List<int> { 3 }, Hunk = 0 };
            var other = new TextDiffSelectedChunk(0, 10, 2, 3, true, false) { LineIndexes = new List<int> { 2, 4 }, Hunk = 0 };
            var block = new TextDiffSelectedChunk(0, 10, 2, 3, true, false);
            Assert.False(TextDiffSelectedChunk.IsChanged(a, same));
            Assert.True(TextDiffSelectedChunk.IsChanged(a, fewer));
            Assert.True(TextDiffSelectedChunk.IsChanged(a, other));
            Assert.True(TextDiffSelectedChunk.IsChanged(a, block));
            Assert.True(TextDiffSelectedChunk.IsChanged(block, a));
            Assert.False(TextDiffSelectedChunk.IsChanged(block, new TextDiffSelectedChunk(0, 10, 2, 3, true, false)));
            Assert.Equal(-1, block.Hunk);
            Assert.Null(block.LineIndexes);
        }

        // ---- selection → patch, through a real diff of a real repository -------------------------------------------

        private const string BaseText = "1\n2\n3\n4\n5\n6\n7\n8\n9\n10\n11\n12\n13\n14\n15\n16\n17\n18\n19\n20\n";

        // Hunk 1: 2→"two", 3 deleted, plus two additions (uneven block); hunk 2: "x" added after 18.
        private const string WorkText = "1\ntwo\n4\n5\n6\n7\n8\n9\n10\n11\n12\n13\n14\n15\n16\n17\n18\nx\n19\n20\n";

        private static async Task<string> StageViaRowsAsync(bool sideBySide, Func<TextDiffContext, List<(int Row, bool Old)>> clicks, LineAction action = LineAction.Stage)
        {
            using var repo = new TempRepo();
            repo.Write("f", BaseText);
            repo.Commit();
            repo.Write("f", WorkText);
            var diff = await LinePatchBuilderTests.DiffAsync(repo, "f", true);

            var option = new DiffOption(new Change { Path = "f", WorkTree = ChangeState.Modified }, true);
            TextDiffContext ctx = sideBySide ? new TwoSideTextDiff(option, diff) : new CombinedTextDiff(option, diff);
            foreach (var (row, old) in clicks(ctx))
            {
                var idx = ctx.CombinedOfRow(row, old);
                Assert.True(idx >= 0, "click on a filler row");
                ctx.LineSelection.Press(idx, false);
                ctx.LineSelection.Release();
            }

            var hunk = -1;
            for (var i = 0; i < diff.Lines.Count; i++)
            {
                if (ctx.LineSelection.IsSelected(i))
                {
                    hunk = ctx.LineSelection.HunkOf(i);
                    break;
                }
            }

            Assert.True(hunk >= 0);
            var picked = ctx.LineSelection.SelectedInHunk(hunk);
            var tmp = Path.Combine(Path.GetTempPath(), "ls-test-" + Guid.NewGuid().ToString("N") + ".patch");
            try
            {
                var patch = LinePatchBuilder.TryWrite(diff, "f", hunk, picked, action, tmp);
                Assert.NotNull(patch);
                Assert.True(await new SourceGit.Commands.Apply(repo.Path, tmp, true, "nowarn", LinePatchBuilder.ApplyArgs(action, diff, patch)).ExecAsync());
            }
            finally
            {
                File.Delete(tmp);
            }

            return (action == LineAction.Stage ? repo.Git("show", ":f") : repo.Read("f")).TrimEnd('\n');
        }

        // Finds the presenter row of the line with the given content on the given side of a side-by-side context.
        private static (int Row, bool Old) RowOf(TextDiffContext ctx, string content, bool old)
        {
            var two = (TwoSideTextDiff)ctx;
            var side = old ? two.Old : two.New;
            var row = side.FindIndex(l => l.Content == content && l.Type is TextDiffLineType.Added or TextDiffLineType.Deleted);
            Assert.True(row >= 0, content);
            return (row, old);
        }

        [Fact]
        public async Task SideBySideClicksOnBothPanesReachTheRightDiffLines()
        {
            // old pane "-3" (the uneven row below the paired 2 / two) plus new pane "+two": exactly those two lines move
            var result = await StageViaRowsAsync(true, ctx => new() { RowOf(ctx, "3", true), RowOf(ctx, "two", false) });
            Assert.Equal(BaseText.Replace("\n2\n3\n", "\n2\ntwo\n").TrimEnd('\n'), result);
        }

        [Fact]
        public async Task SideBySideSelectionInTheSecondHunkUsesItsOwnOffsets()
        {
            var result = await StageViaRowsAsync(true, ctx => new() { RowOf(ctx, "x", false) });
            Assert.Equal(BaseText.Replace("\n18\n", "\n18\nx\n").TrimEnd('\n'), result);
        }

        [Fact]
        public async Task CombinedAndSideBySideGiveTheSameResultForTheSameLine()
        {
            var combined = await StageViaRowsAsync(false, ctx => new() { (ctx.Data.Lines.FindIndex(l => l.Content == "two"), false) });
            var sideBySide = await StageViaRowsAsync(true, ctx => new() { RowOf(ctx, "two", false) });
            Assert.Equal(combined, sideBySide);
            Assert.Equal(BaseText.Replace("\n3\n", "\n3\ntwo\n").TrimEnd('\n'), combined);
        }

        [Fact]
        public async Task DiscardOfASideBySideOldPaneRowRestoresThatLine()
        {
            var result = await StageViaRowsAsync(true, ctx => new() { RowOf(ctx, "3", true) }, LineAction.Discard);
            Assert.Equal(WorkText.Replace("1\ntwo\n", "1\n3\ntwo\n").TrimEnd('\n'), result);
        }
    }
}
