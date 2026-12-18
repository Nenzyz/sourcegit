using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using SourceGit.Models;
using Xunit;

namespace SourceGit.UiTests
{
    /// <summary>
    ///     The selection highlight is drawn, not just modelled: sample real rendered pixels of the gutter
    ///     (QA rows B/I/N/O — "highlight on both panes", "no stale highlight after reload", "still works after switching back").
    /// </summary>
    public class HighlightRenderingTests
    {
        [AvaloniaFact]
        public async Task SelectedLinesAreHighlightedAndDeselectedOnesAreNot()
        {
            using var h = await DiffHarness.OpenAsync(Fixtures.WithEdits((3, "A3"), (4, "A4")), "f.txt", unstaged: true);
            var a3 = h.IndexOf("+A3");
            var a4 = h.IndexOf("+A4");
            var plain = h.GutterColor(a3);

            h.Click(a3);
            Assert.NotEqual(plain, h.GutterColor(a3));
            Assert.Equal(plain, h.GutterColor(a4)); // a neighbour stays unhighlighted

            h.Click(a3);
            h.MoveTo(new Avalonia.Point(-20, -20), RawInputModifiers.None); // the hovered-hunk tint is not selection state
            Assert.Equal(plain, h.GutterColor(a3)); // toggled off again
        }

        [AvaloniaFact]
        public async Task SideBySideHighlightsBothPanes()
        {
            using var h = await DiffHarness.OpenAsync(Fixtures.WithEdits((3, "A3"), (4, "A4")), "f.txt", unstaged: true, sideBySide: true);
            var minus = h.IndexOf("-line3");
            var plus = h.IndexOf("+A3");
            var plainLeft = h.GutterColor(minus, oldSide: true);
            var plainRight = h.GutterColor(plus, oldSide: false);

            h.Click(minus, oldSide: true);
            h.Click(plus, oldSide: false);

            Assert.NotEqual(plainLeft, h.GutterColor(minus, oldSide: true));
            Assert.NotEqual(plainRight, h.GutterColor(plus, oldSide: false));

            // toggling the mode re-renders the same selection
            h.SwitchMode();
            Assert.NotEqual(plainLeft, h.GutterColor(minus));
        }

        [AvaloniaFact]
        public async Task NoStaleHighlightAfterAnActionAndReload()
        {
            using var repo = Fixtures.WithEdits((3, "A3"), (4, "A4"));
            using var h = await DiffHarness.OpenAsync(repo, "f.txt", unstaged: true);
            var a4 = h.IndexOf("+A4");
            var plain = h.GutterColor(a4);

            h.Click(h.IndexOf("-line4"));
            h.Click(a4);
            Assert.NotEqual(plain, h.GutterColor(a4));

            h.Hotkey(Key.S);
            await h.WaitForActionAsync("Undo.Name.StageLines");
            await h.ReloadAsync();

            // the reloaded diff now holds only the remaining change (-line3 +A3): nothing is highlighted
            var a3 = h.IndexOf("+A3");
            h.MoveTo(new Avalonia.Point(-20, -20), RawInputModifiers.None);
            Assert.True(h.Selection.IsEmpty);
            Assert.Equal(plain, h.GutterColor(a3));
        }

        [AvaloniaFact]
        public async Task SelectionAndGesturesStillWorkAfterTheViewIsDetachedAndAttachedAgain()
        {
            using var h = await DiffHarness.OpenAsync(Fixtures.WithEdits((3, "A3"), (4, "A4")), "f.txt", unstaged: true);
            var a3 = h.IndexOf("+A3");
            var a4 = h.IndexOf("+A4");
            var plain = h.GutterColor(a4);
            h.Click(a3);

            // switching tabs / files unloads the view and loads it again later
            var host = (ContentControl)h.Window.Content;
            var content = host.Content;
            host.Content = null;
            h.Pump();
            host.Content = content;
            h.Pump();

            Assert.True(h.Selection.IsSelected(a3));
            Assert.NotEqual(plain, h.GutterColor(a3));
            h.Click(a4);
            Assert.True(h.Selection.IsSelected(a4));
            Assert.NotEqual(plain, h.GutterColor(a4));
        }

        // Non-contiguous selection: the block frame/background must not bridge the unselected rows between the runs.
        private static async Task<DiffHarness> GappedAsync(bool sideBySide) =>
            await DiffHarness.OpenAsync(
                Fixtures.WithEdits((3, "A3"), (4, "A4"), (5, "A5"), (10, "A10"), (11, "A11")), "f.txt", unstaged: true, sideBySide: sideBySide);

        private static void SelectGapped(DiffHarness h)
        {
            h.Click(h.IndexOf("+A3"));
            h.Click(h.IndexOf("+A4"));
            h.Click(h.IndexOf("+A5"));
            h.Click(h.IndexOf("+A10"));
            h.MoveTo(h.TextPoint(h.IndexOf("+A10")), RawInputModifiers.None); // hover inside the hunk so the popup/frame is live
        }

        private async Task AssertOnlySelectedRowsAreMarked(bool sideBySide)
        {
            using var h = await GappedAsync(sideBySide);
            var plainContext = h.RowColor(h.IndexOf(" line7"));
            var unselectedAdded = h.RowColor(h.IndexOf("+A11"));
            SelectGapped(h);

            Assert.True(h.Selection.IsSelected(h.IndexOf("+A10")));
            Assert.False(h.Selection.IsSelected(h.IndexOf("+A11")));
            for (var n = 6; n <= 9; n++) // rows between the runs
                Assert.Equal(plainContext, h.RowColor(h.IndexOf($" line{n}")));
            Assert.Equal(unselectedAdded, h.RowColor(h.IndexOf("+A11"))); // unselected changed line next to a selected run
            foreach (var l in new[] { "+A3", "+A4", "+A5", "+A10" })
                Assert.NotEqual(plainContext, h.RowColor(h.IndexOf(l)));
            Assert.NotEqual(unselectedAdded, h.RowColor(h.IndexOf("+A10")));
        }

        [AvaloniaFact]
        public Task LineModeFrameDoesNotBridgeUnselectedRowsUnified() => AssertOnlySelectedRowsAreMarked(false);

        [AvaloniaFact]
        public Task LineModeFrameDoesNotBridgeUnselectedRowsSideBySide() => AssertOnlySelectedRowsAreMarked(true);

        [AvaloniaFact]
        public async Task BlockModeStillFramesTheWholeHoveredBlock()
        {
            using var h = await GappedAsync(false);
            var a4Before = h.RowColor(h.IndexOf("+A4"));
            var a11Before = h.RowColor(h.IndexOf("+A11"));
            h.MoveTo(h.TextPoint(h.IndexOf("+A4")), RawInputModifiers.None);
            Assert.True(h.Selection.IsEmpty);
            Assert.NotEqual(a4Before, h.RowColor(h.IndexOf("+A4")));   // hovered block framed
            Assert.Equal(a11Before, h.RowColor(h.IndexOf("+A11")));    // other block untouched
        }

        // Unequal replace blocks: in side-by-side the rows of consecutive diff lines are not monotonic.
        // (removed lines, added lines, side-by-side, first changed line left unselected)
        public static TheoryData<int, int, bool, bool> ReplaceShapes() => new()
        {
            { 3, 1, false, false }, { 3, 1, false, true }, { 3, 1, true, false }, { 3, 1, true, true },
            { 2, 1, false, false }, { 2, 1, true, false }, { 2, 1, true, true },
            { 1, 3, false, false }, { 1, 3, true, false }, { 1, 3, true, true },
        };

        [AvaloniaTheory]
        [MemberData(nameof(ReplaceShapes))]
        public async Task UnequalReplaceBlocksAreFramedOnEveryRow(int removed, int added, bool sideBySide, bool partial)
        {
            var del = Enumerable.Range(10, removed).Select(n => $"-line{n}").ToList();
            var add = Enumerable.Range(0, added).Select(n => $"B{n}").ToArray();
            using var repo = Fixtures.WithReplacedBlock(10, 9 + removed, add);
            using var h = await DiffHarness.OpenAsync(repo, "f.txt", unstaged: true, sideBySide: sideBySide);
            var all = del.Select(l => h.IndexOf(l)).Concat(add.Select(a => h.IndexOf("+" + a))).ToList();

            // partial: leave the first changed line unselected
            var chosen = partial ? all.Skip(1).ToList() : all;
            foreach (var i in chosen)
                h.Click(i, oldSide: sideBySide && h.Diff.Lines[i].Type == TextDiffLineType.Deleted);
            h.MoveTo(h.TextPoint(chosen[0], sideBySide && h.Diff.Lines[chosen[0]].Type == TextDiffLineType.Deleted), RawInputModifiers.None);
            Assert.NotNull(h.Context.SelectedChunk);

            // every selected line's row is framed on its own pane, however the rows of consecutive diff lines interleave
            foreach (var oldPane in sideBySide ? new[] { true, false } : new[] { false })
            {
                foreach (var i in all.Where(i => h.IsOnSide(i, oldPane)))
                    Assert.Equal(chosen.Contains(i), h.IsFramed(i, oldPane));
            }
        }

        [AvaloniaFact]
        public async Task LongRunCoveringTheWholeViewportIsStillFramed()
        {
            using var repo = Fixtures.WithReplacedBlock(5, 95, Enumerable.Range(0, 91).Select(n => $"X{n}").ToArray(), 100);
            using var h = await DiffHarness.OpenAsync(repo, "f.txt", unstaged: true);
            var first = h.IndexOf("-line5");
            var last = h.IndexOf("+X90");
            var presenter = h.CombinedPresenter;
            h.Selection.Press(first, false);
            h.Selection.Drag(last);
            h.Selection.Release();
            h.Pump();
            presenter.ScrollToLine(60);
            h.Pump();
            h.Pump();

            var view = presenter.TextArea.TextView;
            Assert.True(view.VerticalOffset > 0);
            var mid = view.VisualLines[view.VisualLines.Count / 2].FirstDocumentLine.LineNumber - 1;
            var inside = h.Selection.SelectedInHunk(h.Selection.HunkOf(first));
            Assert.Contains(mid, inside);
            h.MoveTo(h.TextPoint(mid), RawInputModifiers.None);
            Assert.NotNull(h.Context.SelectedChunk);
            Assert.True(h.IsFramed(mid));
        }
    }
}
