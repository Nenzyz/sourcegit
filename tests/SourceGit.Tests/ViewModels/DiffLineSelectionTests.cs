using System.Collections.Generic;
using System.Linq;
using SourceGit.Models;
using SourceGit.ViewModels;
using Xunit;

namespace SourceGit.Tests.LinePatching
{
    public class DiffLineSelectionTests
    {
        // rows: "@..." indicator, " x" context, "+x" added, "-x" deleted
        internal static TextDiff Make(params string[] rows)
        {
            var d = new TextDiff();
            foreach (var r in rows)
            {
                var type = r[0] switch
                {
                    '@' => TextDiffLineType.Indicator,
                    '+' => TextDiffLineType.Added,
                    '-' => TextDiffLineType.Deleted,
                    _ => TextDiffLineType.Normal,
                };
                d.Lines.Add(new TextDiffLine(type, r.Substring(1), System.Text.Encoding.UTF8.GetBytes(r.Substring(1)), 0, 0));
            }
            return d;
        }

        //                      0                  1     2     3     4     5     6                  7     8
        internal static readonly string[] Rows = { "@@ -1,4 +1,4 @@", " a", "-b", "+B", " c", "+d", "@@ -9,2 +9,3 @@", " e", "+f" };

        // Hunk 0 is a long run of changes broken by context: 1 -a, 2 -b, 3 +c, 4 +d, 5 ' e', 6 +f, 7 -g, 8 ' h', 9 +i; hunk 10 follows.
        private static readonly string[] Long = { "@@ -1,9 +1,9 @@", "-a", "-b", "+c", "+d", " e", "+f", "-g", " h", "+i", "@@ -20,1 +20,2 @@", "+j" };

        private static DiffLineSelection New(params string[] rows) => new(Make(rows.Length == 0 ? Rows : rows));

        private static List<int> L(params int[] i) => new(i);

        private static void Click(DiffLineSelection s, int idx, bool shift = false)
        {
            s.Press(idx, shift);
            s.Release();
        }

        [Fact]
        public void ClickTogglesOnlyChangedLines()
        {
            var s = New();
            var changes = 0;
            s.Changed += () => changes++;

            Click(s, 1);       // context: ignored
            Click(s, 0);       // indicator: ignored
            Click(s, -1);
            Click(s, 99);
            Assert.True(s.IsEmpty);
            Assert.Equal(0, changes);

            Click(s, 2);
            Assert.True(s.IsSelected(2));
            Assert.False(s.IsEmpty);
            Click(s, 2);
            Assert.False(s.IsSelected(2));
            Assert.True(s.IsEmpty);
            Assert.Equal(2, changes);
        }

        [Fact]
        public void OnlyAddedAndDeletedLinesAreSelectable()
        {
            var s = New();
            Assert.Equal(new[] { false, false, true, true, false, true, false, false, true }, Enumerable.Range(0, 9).Select(s.IsSelectable));
            Assert.False(s.IsSelectable(-1));
            Assert.False(s.IsSelectable(9));
            Assert.False(s.IsSelected(1));
        }

        [Fact]
        public void HunkOfIsTheNearestIndicatorAtOrBeforeTheIndex()
        {
            var s = New("+orphan", "@@ -1,1 +1,1 @@", "+x", "@@ -5,1 +5,1 @@", "+y");
            Assert.Equal(-1, s.HunkOf(0));
            Assert.Equal(1, s.HunkOf(1));
            Assert.Equal(1, s.HunkOf(2));
            Assert.Equal(3, s.HunkOf(3));
            Assert.Equal(3, s.HunkOf(4));
            Assert.Equal(3, s.HunkOf(40)); // clamped
            Assert.Equal(-1, s.HunkOf(-5));
            Assert.Empty(s.SelectedInHunk(-1));
        }

        [Fact]
        public void ClickSetsTheAnchorAndShiftClickSelectsTheRangeKeepingTheRest()
        {
            var s = New(Long);
            Click(s, 1);
            Click(s, 4, true);                 // anchor 1 → 4
            Assert.Equal(L(1, 2, 3, 4), s.SelectedInHunk(0));

            Click(s, 9);                       // new anchor 9, existing selection kept
            Click(s, 6, true);                 // backwards: 6..9, context 8 skipped
            Assert.Equal(L(1, 2, 3, 4, 6, 7, 9), s.SelectedInHunk(0));
        }

        [Fact]
        public void ShiftClickKeepsTheAnchorForRepeatedExtensions()
        {
            var s = New(Long);
            Click(s, 2);
            Click(s, 6, true);
            Assert.Equal(L(2, 3, 4, 6), s.SelectedInHunk(0));
            Click(s, 3, true);                 // anchor is still 2: nothing new, nothing removed
            Assert.Equal(L(2, 3, 4, 6), s.SelectedInHunk(0));
            Click(s, 1, true);                 // 1..2
            Assert.Equal(L(1, 2, 3, 4, 6), s.SelectedInHunk(0));
        }

        [Fact]
        public void ShiftClickOnASelectedLineStillExtends()
        {
            var s = New(Long);
            Click(s, 1);
            Click(s, 4);                       // anchor moves to 4
            Click(s, 1, true);                 // selected line, but shift extends 1..4
            Assert.Equal(L(1, 2, 3, 4), s.SelectedInHunk(0));
        }

        [Fact]
        public void WithoutAnchorShiftUsesTheLastSelectedLineThenTheHunkStart()
        {
            var s = New(Long);
            Click(s, 3);
            Click(s, 7);
            Click(s, 7);                       // deselecting clears the anchor
            Click(s, 9, true);                 // last selected line of the hunk is 3
            Assert.Equal(L(3, 4, 6, 7, 9), s.SelectedInHunk(0));

            var t = New(Long);
            Click(t, 3);
            Click(t, 3);                       // empty, no anchor
            Click(t, 6, true);                 // falls back to the hunk's first line
            Assert.Equal(L(1, 2, 3, 4, 6), t.SelectedInHunk(0));
        }

        [Fact]
        public void ShiftClickNeverReachesAnAnchorInAnotherHunk()
        {
            var s = New(Long);
            Click(s, 3);                       // hunk 0, anchor 3
            Click(s, 11);                      // hunk 10, anchor moves to 11
            Click(s, 6, true);                 // anchor lives in hunk 10, so use hunk 0's last selected line (3)
            Assert.Equal(L(3, 4, 6), s.SelectedInHunk(0));
            Assert.Equal(L(11), s.SelectedInHunk(10));

            var t = New(Long);
            Click(t, 11);
            Click(t, 6, true);                 // nothing selected in hunk 0: start of the hunk
            Assert.Equal(L(1, 2, 3, 4, 6), t.SelectedInHunk(0));
            Assert.Equal(L(11), t.SelectedInHunk(10));
        }

        [Fact]
        public void ShiftClickOnAnUnselectableLineIsIgnored()
        {
            var s = New(Long);
            var changes = 0;
            s.Changed += () => changes++;
            Click(s, 1);
            Click(s, 5, true);                 // context
            Click(s, 0, true);                 // indicator
            Assert.Equal(L(1), s.SelectedInHunk(0));
            Assert.Equal(1, changes);
            Click(s, 3, true);                 // anchor survived the ignored clicks
            Assert.Equal(L(1, 2, 3), s.SelectedInHunk(0));
        }

        [Fact]
        public void DragSelectsFromTheStartLineSkippingContext()
        {
            var s = New();
            s.Press(2, false);
            s.Drag(3);
            s.Drag(4);                         // context under the pointer: ignored
            s.Drag(5);
            s.Release();
            Assert.Equal(L(2, 3, 5), s.SelectedInHunk(0));
        }

        [Fact]
        public void DragStartingOnASelectedLineDeselects()
        {
            var s = New(Long);
            Click(s, 1);
            Click(s, 4, true);
            Click(s, 9);                       // 1..4 and 9 selected
            s.Press(4, false);                 // selected → deselect mode
            s.Drag(2);
            s.Drag(7);                         // 2, 3 leave the range and return to selected; 4 stays deselected
            s.Release();
            Assert.Equal(L(1, 2, 3, 9), s.SelectedInHunk(0));
        }

        [Fact]
        public void DragStartingOnAnUnselectedLineNeverDeselectsSelectedOnes()
        {
            var s = New(Long);
            Click(s, 3);
            s.Press(1, false);
            s.Drag(4);
            s.Release();
            Assert.Equal(L(1, 2, 3, 4), s.SelectedInHunk(0));
        }

        // (impl. decision) Tower evidence for shrinking drags is undetermined: lines leaving the range return to their pre-drag state.
        [Fact]
        public void DragGrowShrinkGrowRevertsLinesThatLeaveTheRange()
        {
            var s = New(Long);
            s.Press(1, false);
            s.Drag(7);
            Assert.Equal(L(1, 2, 3, 4, 6, 7), s.SelectedInHunk(0));
            s.Drag(3);                         // shrink: 4, 6, 7 return to unselected
            Assert.Equal(L(1, 2, 3), s.SelectedInHunk(0));
            s.Drag(6);                         // grow again
            s.Release();
            Assert.Equal(L(1, 2, 3, 4, 6), s.SelectedInHunk(0));
        }

        [Fact]
        public void ShrinkingASelectGestureKeepsLinesSelectedBeforeTheDrag()
        {
            var s = New(Long);
            Click(s, 6);
            s.Press(1, false);
            s.Drag(7);
            s.Drag(2);                         // 6 was selected before the drag: stays; 3, 4, 7 revert
            s.Release();
            Assert.Equal(L(1, 2, 6), s.SelectedInHunk(0));
        }

        [Fact]
        public void ShrinkingADeselectGestureReselectsLinesDeselectedTooFar()
        {
            var s = New(Long);
            Click(s, 1);
            Click(s, 4, true);                 // 1..4
            s.Press(4, false);
            s.Drag(1);
            Assert.Empty(s.SelectedInHunk(0));
            s.Drag(3);
            s.Release();
            Assert.Equal(L(1, 2), s.SelectedInHunk(0));
        }

        [Fact]
        public void DragUpwardsSelectsToo()
        {
            var s = New(Long);
            s.Press(9, false);
            s.Drag(6);
            s.Release();
            Assert.Equal(L(6, 7, 9), s.SelectedInHunk(0));
        }

        [Fact]
        public void DragNeverCrossesIntoAnotherHunkButResumesWhenItComesBack()
        {
            var s = New();
            s.Press(5, false);
            s.Drag(8);                         // other hunk
            Assert.Empty(s.SelectedInHunk(6));
            s.Drag(3);                         // back in the start hunk
            s.Release();
            Assert.Equal(L(3, 5), s.SelectedInHunk(0));
            Assert.Empty(s.SelectedInHunk(6));
        }

        [Fact]
        public void DragWithoutAPressTakesItsModeFromTheFirstSelectableLine()
        {
            var s = New(Long);
            Click(s, 2);
            s.Press(0, false);                 // indicator: ignored, no gesture started
            s.Drag(1);                         // first selectable line: unselected → select mode
            s.Drag(3);
            s.Release();
            Assert.Equal(L(1, 2, 3), s.SelectedInHunk(0));

            var t = New(Long);
            Click(t, 2);
            Click(t, 3);
            t.Drag(3);                         // selected → deselect mode, starts here
            t.Drag(2);
            t.Release();
            Assert.Empty(t.SelectedInHunk(0));
        }

        [Fact]
        public void ReleaseEndsTheGestureSoTheNextDragStartsFresh()
        {
            var s = New(Long);
            s.Press(1, false);
            s.Drag(2);
            s.Release();
            s.Drag(7);                         // no press: new gesture starting at 7, select mode
            s.Release();
            Assert.Equal(L(1, 2, 7), s.SelectedInHunk(0));

            s.Press(1, false);                 // selected: deselect gesture
            s.Release();
            s.Drag(3);                         // fresh gesture: 3 is unselected, so select
            s.Release();
            Assert.Equal(L(2, 3, 7), s.SelectedInHunk(0));
        }

        [Fact]
        public void DraggingAfterAShiftClickStartsANewGestureAtThePointer()
        {
            var s = New(Long);
            s.Press(1, false);
            s.Release();
            s.Press(3, true);                  // range 1..3, no drag mode
            s.Drag(7);                         // mode None → select, start 7
            s.Release();
            Assert.Equal(L(1, 2, 3, 7), s.SelectedInHunk(0));
        }

        [Fact]
        public void HunksAreIndependentAndClearable()
        {
            var s = New();
            Click(s, 3);
            Click(s, 8);
            Assert.Equal(0, s.HunkOf(3));
            Assert.Equal(6, s.HunkOf(8));
            Assert.Equal(L(3), s.SelectedInHunk(0));
            Assert.Equal(L(8), s.SelectedInHunk(6));

            s.ClearHunk(0);
            Assert.Empty(s.SelectedInHunk(0));
            Assert.Equal(L(8), s.SelectedInHunk(6));
            Assert.False(s.IsEmpty);
            s.Clear();
            Assert.True(s.IsEmpty);
        }

        [Fact]
        public void DeselectingInOneHunkLeavesTheOtherAlone()
        {
            var s = New(Long);
            Click(s, 2);
            Click(s, 11);
            Click(s, 2);
            Assert.Empty(s.SelectedInHunk(0));
            Assert.Equal(L(11), s.SelectedInHunk(10));
        }

        [Fact]
        public void SelectedInHunkIsAscendingNoMatterHowItWasBuilt()
        {
            var s = New(Long);
            Click(s, 9);
            Click(s, 2);
            Click(s, 6);
            Click(s, 1);
            Assert.Equal(L(1, 2, 6, 9), s.SelectedInHunk(0));
        }

        [Fact]
        public void ClearingNothingDoesNotFireChanged()
        {
            var s = New(Long);
            var changes = 0;
            s.Changed += () => changes++;

            s.Clear();
            s.ClearHunk(0);
            s.ClearHunk(-1);
            Click(s, 5);                        // context
            Assert.Equal(0, changes);
        }

        [Fact]
        public void ChangedFiresOncePerCallThatChangedTheSet()
        {
            var s = New(Long);
            var changes = 0;
            s.Changed += () => changes++;

            s.Press(1, false);                  // +1
            s.Drag(4);                          // +1 (2, 3, 4 in one call)
            s.Drag(4);                          // no change
            s.Drag(3);                          // +1 (4 leaves the range and reverts)
            s.Release();
            Assert.Equal(3, changes);

            Click(s, 4, true);                  // +1 (anchor 1 → 4: 4 is selected again)
            Assert.Equal(4, changes);
            Click(s, 4, true);                  // already selected: no change
            Assert.Equal(4, changes);
            Click(s, 6, true);                  // +1
            Assert.Equal(5, changes);
            s.ClearHunk(0);                     // +1
            s.ClearHunk(0);                     // no change
            Assert.Equal(6, changes);
            Click(s, 11);
            s.Clear();                          // +1
            s.Clear();
            Assert.Equal(8, changes);
        }

        [Fact]
        public void ClearForgetsTheAnchor()
        {
            var s = New(Long);
            Click(s, 6);
            s.Clear();
            Click(s, 3, true);                 // no anchor, no selection: from the hunk start
            Assert.Equal(L(1, 2, 3), s.SelectedInHunk(0));
        }

        [Fact]
        public void ClearHunkForgetsAnAnchorInThatHunkOnly()
        {
            var s = New(Long);
            Click(s, 6);
            s.ClearHunk(0);
            Click(s, 3, true);                 // anchor forgotten: from the hunk start
            Assert.Equal(L(1, 2, 3), s.SelectedInHunk(0));

            var t = New(Long);
            Click(t, 3);
            Click(t, 11);                      // anchor in hunk 10
            t.ClearHunk(0);
            Click(t, 11);                      // deselect: anchor cleared
            Click(t, 9);                       // anchor 9, hunk 0
            t.ClearHunk(10);                   // other hunk: anchor untouched
            Click(t, 6, true);
            Assert.Equal(L(6, 7, 9), t.SelectedInHunk(0));
        }
    }
}
