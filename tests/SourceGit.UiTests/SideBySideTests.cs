using System.Linq;
using System.Threading.Tasks;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Xunit;

namespace SourceGit.UiTests
{
    /// <summary>QA row I: side-by-side selection, shared between both panes, kept across the unified ↔ side-by-side toggle.</summary>
    public class SideBySideTests
    {
        private static Task<DiffHarness> OpenAsync(bool sideBySide) =>
            DiffHarness.OpenAsync(Fixtures.WithEdits((3, "A3"), (4, "A4")), "f.txt", unstaged: true, sideBySide: sideBySide);

        [AvaloniaFact]
        public async Task LeftMinusAndRightPlusCanBeSelectedInOneHunkAndShareTheSelection()
        {
            using var h = await OpenAsync(sideBySide: true);
            Assert.True(h.Context.IsSideBySide());
            Assert.Equal(2, h.Presenters.Count);

            var minus = h.IndexOf("-line3");
            var plus = h.IndexOf("+A3");
            h.Click(minus, oldSide: true);
            h.Click(plus, oldSide: false);

            Assert.True(h.Selection.IsSelected(minus));
            Assert.True(h.Selection.IsSelected(plus));
            Assert.Same(h.Selection, ((SourceGit.ViewModels.TextDiffContext)h.Side(true).DataContext).LineSelection);
            Assert.Same(h.Selection, ((SourceGit.ViewModels.TextDiffContext)h.Side(false).DataContext).LineSelection);
            Assert.True(h.Popup.IsVisible);
            Assert.Equal("Stage Lines", DiffHarness.LabelOf(h.BtnStage).Trim());
        }

        [AvaloniaFact]
        public async Task SideBySideDragAndShiftClickWorkOnEachPane()
        {
            using var h = await OpenAsync(sideBySide: true);

            h.Drag(h.IndexOf("-line3"), h.IndexOf("-line4"), oldSide: true);
            Assert.Equal(2, Enumerable.Range(0, h.Diff.Lines.Count).Count(h.Selection.IsSelected));

            h.Click(h.IndexOf("+A3"), oldSide: false);
            h.Click(h.IndexOf("+A4"), oldSide: false, mods: RawInputModifiers.Shift);
            Assert.Equal(4, Enumerable.Range(0, h.Diff.Lines.Count).Count(h.Selection.IsSelected));
        }

        [AvaloniaFact]
        public async Task StagingASideBySideSelectionAppliesBothPanesLines()
        {
            using var repo = Fixtures.WithEdits((3, "A3"), (4, "A4"));
            using var h = await DiffHarness.OpenAsync(repo, "f.txt", unstaged: true, sideBySide: true);

            h.Click(h.IndexOf("-line3"), oldSide: true);
            h.Click(h.IndexOf("+A3"), oldSide: false);
            h.Hotkey(Key.S);
            await h.WaitForActionAsync("Undo.Name.StageLines");

            Assert.Equal(Fixtures.Numbered(40, (3, "line4"), (4, "A3")), repo.Git("show", ":f.txt") + "\n");
        }

        [AvaloniaFact]
        public async Task TheSelectionSurvivesTogglingBetweenUnifiedAndSideBySide()
        {
            using var h = await OpenAsync(sideBySide: false);
            var minus = h.IndexOf("-line3");
            var plus = h.IndexOf("+A3");
            h.Click(minus);
            h.Click(plus);
            var selection = h.Selection;

            h.SwitchMode();
            Assert.True(h.Context.IsSideBySide());
            Assert.Same(selection, h.Selection);
            Assert.True(h.Selection.IsSelected(minus));
            Assert.True(h.Selection.IsSelected(plus));

            // the new panes still take gestures against the very same selection
            h.Click(h.IndexOf("+A4"), oldSide: false);
            Assert.True(h.Selection.IsSelected(h.IndexOf("+A4")));

            h.SwitchMode();
            Assert.False(h.Context.IsSideBySide());
            Assert.Same(selection, h.Selection);
            Assert.True(h.Selection.IsSelected(minus));
            Assert.True(h.Selection.IsSelected(h.IndexOf("+A4")));
        }
    }
}
