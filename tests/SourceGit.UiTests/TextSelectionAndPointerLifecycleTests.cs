using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using SourceGit.Tests;
using Xunit;

namespace SourceGit.UiTests
{
    /// <summary>QA rows J (gutter vs text selection) and M (pointer lifecycle: nothing stays stuck).</summary>
    public class TextSelectionAndPointerLifecycleTests
    {
        private static Task<DiffHarness> OpenAsync(TempRepo repo = null) =>
            DiffHarness.OpenAsync(repo ?? Fixtures.WithEdits((3, "A3"), (4, "A4"), (5, "A5")), "f.txt", unstaged: true);

        private static void SelectText(DiffHarness h, int fromIdx, int toIdx)
        {
            h.Press(h.TextPoint(fromIdx));
            h.MoveTo(h.TextPoint(toIdx));
            h.Release(h.TextPoint(toIdx));
        }

        // ------------------------------------------------------------------ J

        [AvaloniaFact]
        public async Task PressingTheGutterClearsAnExistingTextSelection()
        {
            using var h = await OpenAsync();
            var area = h.CombinedPresenter.TextArea;

            SelectText(h, h.IndexOf("+A3"), h.IndexOf("+A5"));
            Assert.False(area.Selection.IsEmpty);

            h.Click(h.IndexOf("-line3"));

            Assert.True(area.Selection.IsEmpty);
            Assert.True(h.Selection.IsSelected(h.IndexOf("-line3")));
        }

        [AvaloniaFact]
        public async Task TextSelectionWithoutAGutterSelectionStillStagesTheTextRange()
        {
            using var repo = Fixtures.WithEdits((3, "A3"), (4, "A4"), (5, "A5"));
            using var h = await OpenAsync(repo);

            SelectText(h, h.IndexOf("+A3"), h.IndexOf("+A4"));
            h.MoveTo(h.TextPoint(h.IndexOf("+A4")), RawInputModifiers.None); // the popup follows the next hover over the selection
            Assert.True(h.Selection.IsEmpty);
            Assert.True(h.Popup.IsVisible);
            Assert.Equal("Stage", DiffHarness.LabelOf(h.BtnStage).Trim()); // text range = block mode, not "Stage Line(s)"
            Assert.Null(h.View.SelectedChunk.LineIndexes);

            h.Hotkey(Key.S);
            await h.WaitForAnyActionAsync(); // named "lines" or "hunk" depending on the ignore-CR route

            // only the selected "+A3 +A4" additions are staged; the deletions in between stay unstaged
            var staged = repo.Git("diff", "--cached", "-U0", "--", "f.txt");
            Assert.Contains("+A3", staged);
            Assert.Contains("+A4", staged);
            Assert.DoesNotContain("+A5", staged);
            Assert.DoesNotContain("-line3", staged);
        }

        // ------------------------------------------------------------------ M

        [AvaloniaFact]
        public async Task ReleasingOutsideTheWindowEndsTheGestureAndLeavesNothingStuck()
        {
            using var h = await OpenAsync();
            var a3 = h.IndexOf("+A3");
            var a5 = h.IndexOf("+A5");

            h.Press(h.GutterPoint(a3));
            h.MoveTo(new Point(-200, -200)); // far outside the window while the button is held
            h.Release(new Point(-200, -200));
            Assert.True(h.Selection.IsSelected(a3));

            // a stuck drag would now extend / change the selection on plain hover
            h.MoveTo(h.GutterPoint(a5), RawInputModifiers.None);
            h.MoveTo(h.GutterPoint(h.IndexOf("+A4")), RawInputModifiers.None);
            Assert.Equal(new[] { a3 }, Enumerable.Range(0, h.Diff.Lines.Count).Where(h.Selection.IsSelected));

            // the next press is a clean new gesture
            h.Click(a5);
            Assert.True(h.Selection.IsSelected(a5));
            Assert.True(h.Selection.IsSelected(a3));
        }

        [AvaloniaFact]
        public async Task LosingPointerCaptureMidDragEndsTheGesture()
        {
            using var h = await OpenAsync();
            var margin = DiffHarness.GutterOf(h.CombinedPresenter);
            IPointer pointer = null;
            margin.AddHandler(InputElement.PointerPressedEvent, (_, e) => pointer = e.Pointer, handledEventsToo: true);

            var first = h.IndexOf("-line3");
            h.Press(h.GutterPoint(first));
            Assert.NotNull(pointer);
            Assert.Same(margin, pointer.Captured);

            pointer.Capture(null); // e.g. a popup stole the capture
            Assert.Null(pointer.Captured);

            // still "holding the button", but the gesture is over: moving must not drag-select any more
            h.MoveTo(h.GutterPoint(h.IndexOf("-line5")), RawInputModifiers.LeftMouseButton);
            Assert.Equal(new[] { first }, Enumerable.Range(0, h.Diff.Lines.Count).Where(h.Selection.IsSelected));
            h.Release(h.GutterPoint(h.IndexOf("-line5")));
        }

        [AvaloniaFact]
        public async Task WheelScrollAndTextSelectionStillWorkAfterAnAbortedGutterDrag()
        {
            using var repo = new TempRepo();
            repo.Write("f.txt", Fixtures.Numbered(150));
            repo.Commit("base");
            repo.Write("f.txt", Fixtures.Numbered(150, (3, "A3"), (4, "A4"), (40, "B40"), (80, "C80"), (120, "D120")));
            using var h = await OpenAsync(repo);
            var view = h.CombinedPresenter.TextArea.TextView;

            h.Press(h.GutterPoint(h.IndexOf("+A3")));
            h.MoveTo(new Point(-50, 300));
            h.Release(new Point(-50, 300));

            var before = view.VerticalOffset;
            h.Window.MouseWheel(h.TextPoint(h.IndexOf("+A3")), new Vector(0, -10));
            h.Pump();
            Assert.True(view.VerticalOffset > before, "wheel scrolled the diff");

            h.CombinedPresenter.ScrollToHome();
            h.Pump();
            SelectText(h, h.IndexOf("+A3"), h.IndexOf("+A4"));
            Assert.False(h.CombinedPresenter.TextArea.Selection.IsEmpty);
        }

        [AvaloniaFact]
        public async Task TheHunkPopupHidesWhenThePointerLeavesTheDiff()
        {
            using var h = await OpenAsync();
            h.Click(h.IndexOf("+A3"));
            Assert.True(h.Popup.IsVisible);

            h.MoveTo(new Point(-20, -20), RawInputModifiers.None);

            Assert.False(h.Popup.IsVisible);
            Assert.Null(h.Context.SelectedChunk);
        }
    }
}
