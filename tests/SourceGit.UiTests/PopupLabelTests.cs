using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using SourceGit.Models;
using SourceGit.Tests;
using SourceGit.ViewModels;
using SourceGit.Views;
using Xunit;

namespace SourceGit.UiTests
{
    /// <summary>QA rows C, E (labels), G (discard disabled), L (binary / image have no line selection).</summary>
    public class PopupLabelTests
    {
        private static Task<DiffHarness> UnstagedAsync() =>
            DiffHarness.OpenAsync(Fixtures.WithEdits((3, "A3"), (4, "A4"), (5, "A5"), (6, "A6")), "f.txt", unstaged: true);

        private static string Text(string key) => SourceGit.App.Text(key);

        [AvaloniaFact]
        public async Task OneSelectedLineSaysStageLineAndTwoSayStageLines()
        {
            using var h = await UnstagedAsync();

            h.Click(h.IndexOf("+A3"));
            Assert.True(h.Popup.IsVisible);
            Assert.Equal("Stage Line", DiffHarness.LabelOf(h.BtnStage).Trim());
            Assert.Equal(Text("Hunk.StageLine"), DiffHarness.LabelOf(h.BtnStage).Trim());
            Assert.Equal(Text("Hunk.DiscardLine"), DiffHarness.LabelOf(h.BtnDiscard).Trim());

            h.Click(h.IndexOf("+A4"));
            Assert.Equal("Stage Lines", DiffHarness.LabelOf(h.BtnStage).Trim());
            Assert.Equal(Text("Hunk.DiscardLines"), DiffHarness.LabelOf(h.BtnDiscard).Trim());
        }

        [AvaloniaFact]
        public async Task NoSelectionKeepsTheBlockLabelsAndDropsToItWhenTheSelectionIsCleared()
        {
            using var h = await UnstagedAsync();

            // hover over the hunk without any gutter selection: the classic block popup
            h.MoveTo(h.TextPoint(h.IndexOf("+A4")), Avalonia.Input.RawInputModifiers.None);
            Assert.True(h.Popup.IsVisible);
            Assert.Equal(Text("Hunk.Stage"), DiffHarness.LabelOf(h.BtnStage).Trim());
            Assert.Equal(Text("Hunk.Discard"), DiffHarness.LabelOf(h.BtnDiscard).Trim());
            Assert.True(h.BtnDiscard.IsEnabled);
            Assert.Null(h.View.SelectedChunk.LineIndexes);

            // select, then deselect again: the label goes back to plain "Stage"
            h.Click(h.IndexOf("+A4"));
            Assert.Equal(Text("Hunk.StageLine"), DiffHarness.LabelOf(h.BtnStage).Trim());
            h.Click(h.IndexOf("+A4"));
            h.MoveTo(h.TextPoint(h.IndexOf("+A4")), Avalonia.Input.RawInputModifiers.None);
            Assert.Equal(Text("Hunk.Stage"), DiffHarness.LabelOf(h.BtnStage).Trim());
        }

        [AvaloniaFact]
        public async Task StagedDiffOffersUnstageLinesAndNoDiscard()
        {
            using var repo = Fixtures.WithEdits((3, "A3"), (4, "A4"), (5, "A5"), (6, "A6"));
            repo.Git("add", "f.txt");
            using var h = await DiffHarness.OpenAsync(repo, "f.txt", unstaged: false);

            h.Click(h.IndexOf("+A3"));
            Assert.True(h.Popup.IsVisible);
            Assert.True(h.BtnUnstage.IsEffectivelyVisible);
            Assert.False(h.BtnStage.IsVisible);
            Assert.False(h.BtnDiscard.IsVisible); // no Discard in a staged diff
            Assert.Equal("Unstage Line", DiffHarness.LabelOf(h.BtnUnstage).Trim());

            h.Click(h.IndexOf("+A4"));
            Assert.Equal("Unstage Lines", DiffHarness.LabelOf(h.BtnUnstage).Trim());
        }

        [AvaloniaFact]
        public async Task DiscardIsDisabledForAnUnstagedDeletedFileButLinesAreStillSelectable()
        {
            using var repo = new TempRepo();
            repo.Write("f.txt", Fixtures.Numbered(10));
            repo.Commit("base");
            System.IO.File.Delete(System.IO.Path.Combine(repo.Path, "f.txt"));
            using var h = await DiffHarness.OpenAsync(repo, "f.txt", unstaged: true, state: ChangeState.Deleted);

            var line = h.IndexOf("-line2");
            h.Click(line);

            Assert.True(h.Selection.IsSelected(line));
            Assert.False(h.Context.CanDiscardLines);
            Assert.True(h.Popup.IsVisible);
            Assert.False(h.BtnDiscard.IsEnabled);
            Assert.True(h.BtnStage.IsEnabled);

            // ⌘D does nothing: the file stays gone and nothing is recorded
            h.Hotkey(Avalonia.Input.Key.D);
            await Task.Yield();
            h.Pump();
            Assert.False(repo.Exists("f.txt"));
            Assert.False(h.RepoVm.UndoStack.CanUndo);
        }

        [AvaloniaFact]
        public Task BinaryDiffHasNoLineSelectionAtAll() => AssertNoLineSelectionAsync("blob.bin", image: false);

        [AvaloniaFact]
        public Task ImageDiffHasNoLineSelectionAtAll() => AssertNoLineSelectionAsync("pic.png", image: true);

        private static async Task AssertNoLineSelectionAsync(string file, bool image)
        {
            using var repo = new TempRepo();
            var path = System.IO.Path.Combine(repo.Path, file);
            // a valid 1x1 PNG for the image case; a NUL-laden blob for the binary one
            byte[] one = image
                ? System.Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg==")
                : [0, 1, 2, 3, 0, 0, 7];
            byte[] two = image
                ? System.Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNk+M/wHwAEBgIApD5fRAAAAABJRU5ErkJggg==")
                : [0, 9, 9, 9, 0, 0, 8];
            System.IO.File.WriteAllBytes(path, one);
            repo.Commit("base");
            System.IO.File.WriteAllBytes(path, two);

            var change = new Change { Path = file, WorkTree = ChangeState.Modified };
            var ctx = new DiffContext(repo.Path, new DiffOption(change, true));
            await DiffHarness.UntilAsync(() => ctx.Content != null, "diff content");

            Assert.IsNotType<CombinedTextDiff>(ctx.Content);
            Assert.False(ctx.IsTextDiff);
            Assert.IsAssignableFrom<object>(ctx.Content);
            Assert.True(image ? ctx.Content is ImageDiff : ctx.Content is BinaryDiff);

            // render the real DiffView: it contains no text presenter, hence no gutter, hand cursor or selection
            var win = new Window { Width = 800, Height = 500, Content = new DiffView { DataContext = ctx } };
            win.Show();
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            Assert.Empty(Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(win).OfType<ThemedTextDiffPresenter>());
            win.Close();
        }
    }
}
