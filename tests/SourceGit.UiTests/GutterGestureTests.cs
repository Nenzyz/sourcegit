using System.Linq;
using System.Threading.Tasks;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Xunit;

namespace SourceGit.UiTests
{
    /// <summary>QA rows A (cursor) and B (gutter gestures), driven through the real LineNumberMargin pointer handlers.</summary>
    public class GutterGestureTests
    {
        // 4 consecutive changed lines in one hunk: -line3 -line4 -line5 -line6 +A3 +A4 +A5 +A6
        private static Task<DiffHarness> OneHunkAsync() =>
            DiffHarness.OpenAsync(Fixtures.WithEdits((3, "A3"), (4, "A4"), (5, "A5"), (6, "A6")), "f.txt", unstaged: true);

        private static string Picked(DiffHarness h) =>
            string.Join(",", Enumerable.Range(0, h.Diff.Lines.Count).Where(h.Selection.IsSelected).Select(i => h.Diff.Lines[i].Content));

        [AvaloniaFact]
        public async Task ClickTogglesALine()
        {
            using var h = await OneHunkAsync();
            var a3 = h.IndexOf("+A3");

            h.Click(a3);
            Assert.Equal("A3", Picked(h));

            h.Click(a3);
            Assert.Equal("", Picked(h));
            Assert.True(h.Selection.IsEmpty);
        }

        [AvaloniaFact]
        public async Task DragSelectsTheRangeUnderThePointer()
        {
            using var h = await OneHunkAsync();

            h.Drag(h.IndexOf("-line3"), h.IndexOf("-line5"));

            Assert.Equal("line3,line4,line5", Picked(h));
        }

        [AvaloniaFact]
        public async Task DragStartingOnASelectedLineDeselects()
        {
            using var h = await OneHunkAsync();
            h.Drag(h.IndexOf("-line3"), h.IndexOf("-line5"));

            h.Drag(h.IndexOf("-line4"), h.IndexOf("-line5"));

            Assert.Equal("line3", Picked(h));
        }

        [AvaloniaFact]
        public async Task DraggingBackShrinksTheRange()
        {
            using var h = await OneHunkAsync();
            var from = h.IndexOf("-line3");

            h.Press(h.GutterPoint(from));
            h.MoveTo(h.GutterPoint(h.IndexOf("-line6")));
            Assert.Equal("line3,line4,line5,line6", Picked(h));

            h.MoveTo(h.GutterPoint(h.IndexOf("-line4")));
            Assert.Equal("line3,line4", Picked(h));

            h.Release(h.GutterPoint(h.IndexOf("-line4")));
            Assert.Equal("line3,line4", Picked(h));
        }

        [AvaloniaFact]
        public async Task ShiftClickExtendsFromTheAnchor()
        {
            using var h = await OneHunkAsync();

            h.Click(h.IndexOf("-line3"));
            h.Click(h.IndexOf("-line5"), mods: RawInputModifiers.Shift);
            Assert.Equal("line3,line4,line5", Picked(h));

            h.Click(h.IndexOf("-line6"), mods: RawInputModifiers.Shift);
            Assert.Equal("line3,line4,line5,line6", Picked(h));
        }

        [AvaloniaFact]
        public async Task NonContiguousPicksInOneHunkAreKept()
        {
            using var h = await OneHunkAsync();

            h.Click(h.IndexOf("-line3"));
            h.Click(h.IndexOf("+A5"));
            h.Click(h.IndexOf("-line6"));

            Assert.Equal("line3,line6,A5", Picked(h));
            Assert.False(h.Selection.IsSelected(h.IndexOf("-line4")));
        }

        [AvaloniaFact]
        public async Task ASelectionInOneHunkLeavesTheOtherHunksAlone()
        {
            using var repo = Fixtures.WithEdits((2, "TWO"), (30, "THIRTY"));
            using var h = await DiffHarness.OpenAsync(repo, "f.txt", unstaged: true);
            var hunk1 = h.Selection.HunkOf(h.IndexOf("+TWO"));
            var hunk2 = h.Selection.HunkOf(h.IndexOf("+THIRTY"));
            Assert.NotEqual(hunk1, hunk2);

            h.Click(h.IndexOf("+TWO"));
            Assert.Single(h.Selection.SelectedInHunk(hunk1));
            Assert.Empty(h.Selection.SelectedInHunk(hunk2));

            // a drag that starts in hunk 1 and ends in hunk 2 never leaks into hunk 2
            h.Drag(h.IndexOf("-line2"), h.IndexOf("-line30"));
            Assert.Empty(h.Selection.SelectedInHunk(hunk2));

            // and hunk 2 keeps its own, independent selection
            h.Click(h.IndexOf("+THIRTY"));
            Assert.Single(h.Selection.SelectedInHunk(hunk2));
            Assert.NotEmpty(h.Selection.SelectedInHunk(hunk1));
        }

        [AvaloniaFact]
        public async Task ContextAndHunkHeaderLinesAreNotSelectable()
        {
            using var h = await OneHunkAsync();
            var header = h.IndexOf("@@");
            var context = h.IndexOf(" line1");

            h.Click(header);
            Assert.True(h.Selection.IsEmpty);
            h.Click(context);
            Assert.True(h.Selection.IsEmpty);
            h.Drag(context, header);
            Assert.True(h.Selection.IsEmpty);

            // a drag that starts on a changed line sweeps over context rows without selecting them
            h.Drag(h.IndexOf("-line6"), h.IndexOf("+A3"));
            var picked = Enumerable.Range(0, h.Diff.Lines.Count).Where(h.Selection.IsSelected)
                .All(i => h.Diff.Lines[i].Type is SourceGit.Models.TextDiffLineType.Added or SourceGit.Models.TextDiffLineType.Deleted);
            Assert.True(picked);
        }

        [AvaloniaFact]
        public async Task HandCursorOnlyOverChangedLineNumbers()
        {
            using var h = await OneHunkAsync();
            var margin = DiffHarness.GutterOf(h.CombinedPresenter);

            h.MoveTo(h.GutterPoint(h.IndexOf("-line3")), RawInputModifiers.None);
            Assert.NotNull(margin.Cursor);

            h.MoveTo(h.GutterPoint(h.IndexOf(" line1")), RawInputModifiers.None);
            Assert.Null(margin.Cursor);

            h.MoveTo(h.GutterPoint(h.IndexOf("@@")), RawInputModifiers.None);
            Assert.Null(margin.Cursor);
        }
    }
}
