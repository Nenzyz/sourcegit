using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using SourceGit.Models;
using SourceGit.ViewModels;
using SourceGit.Views;
using Xunit;

namespace SourceGit.UiTests
{
    /// <summary>The staging checkbox column of <see cref="ChangeCollectionView"/> and the single-list Working Copy built on it.</summary>
    public class SingleListTests
    {
        private static Change Make(string path, ChangeState index, ChangeState workTree)
        {
            var c = new Change { Path = path };
            c.Set(index, workTree);
            return c;
        }

        private static List<Change> Mixed() =>
        [
            Make("a.txt", ChangeState.Modified, ChangeState.None),      // "M "
            Make("b.txt", ChangeState.None, ChangeState.Modified),      // " M"
            Make("c.txt", ChangeState.Modified, ChangeState.Modified),  // "MM"
            Make("d.txt", ChangeState.Conflicted, ChangeState.Conflicted), // "UU"
        ];

        private static void Pump(Window w)
        {
            for (var i = 0; i < 3; i++)
            {
                Dispatcher.UIThread.RunJobs();
                AvaloniaHeadlessPlatform.ForceRenderTimerTick();
                w.UpdateLayout();
            }
        }

        private static (Window Window, ChangeCollectionView View) Host(List<Change> changes, bool showCheckBox, ChangeViewMode mode = ChangeViewMode.List)
        {
            var view = new ChangeCollectionView { ViewMode = mode };
            if (showCheckBox)
            {
                view.ShowStagingCheckBox = true;
                view.StagingStateProvider = c => WorkingCopyEntries.Of(c, null);
            }

            view.Changes = changes;
            var window = new Window { Width = 400, Height = 300, Content = view };
            window.Show();
            Pump(window);
            return (window, view);
        }

        private static ChangeStagingCheckBox CheckBoxOf(ChangeCollectionView view, string path) =>
            view.GetVisualDescendants().OfType<ChangeStagingCheckBox>().Single(c => c.DataContext is Change { } ch && ch.Path == path);

        private static void Click(Window window, Control control)
        {
            var p = control.TranslatePoint(new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), window)!.Value;
            window.MouseMove(p);
            window.MouseDown(p, MouseButton.Left);
            window.MouseUp(p, MouseButton.Left);
            Pump(window);
        }

        [AvaloniaFact]
        public void CheckBoxHiddenByDefault()
        {
            var (window, view) = Host(Mixed(), false);
            try
            {
                Assert.All(view.GetVisualDescendants().OfType<ChangeStagingCheckBox>(), c => Assert.False(c.IsEffectivelyVisible));
            }
            finally
            {
                window.Close();
            }
        }

        [AvaloniaFact]
        public void CheckBoxStatesRenderTriState()
        {
            var (window, view) = Host(Mixed(), true);
            try
            {
                Assert.True(CheckBoxOf(view, "a.txt").IsChecked);
                Assert.False(CheckBoxOf(view, "b.txt").IsChecked);
                Assert.Null(CheckBoxOf(view, "c.txt").IsChecked);
                Assert.False(CheckBoxOf(view, "d.txt").IsEffectivelyVisible);
                Assert.True(CheckBoxOf(view, "a.txt").IsEffectivelyVisible);
            }
            finally
            {
                window.Close();
            }
        }

        [AvaloniaFact]
        public void ClickRaisesToggleAndKeepsSelection()
        {
            var changes = Mixed();
            var (window, view) = Host(changes, true);
            try
            {
                view.Selection = new ChangeSelection(new List<Change> { changes[1] });
                Pump(window);

                StagingToggleRequestedEventArgs raised = null;
                view.StagingToggleRequested += (_, e) => raised = e;

                // a row outside the selection: toggles just that row, selection untouched
                Click(window, CheckBoxOf(view, "a.txt"));
                Assert.NotNull(raised);
                Assert.Equal(["a.txt"], raised.Changes.Select(c => c.Path).ToArray());
                Assert.Null(raised.Folder);
                Assert.Equal(["b.txt"], view.Selection.Changes.Select(c => c.Path).ToArray());

                // a row inside a multi-selection: the event carries the whole selection
                view.Selection = new ChangeSelection(new List<Change> { changes[0], changes[1] });
                Pump(window);
                raised = null;
                Click(window, CheckBoxOf(view, "b.txt"));
                Assert.NotNull(raised);
                Assert.Equal(["a.txt", "b.txt"], raised.Changes.Select(c => c.Path).OrderBy(p => p).ToArray());
                Assert.Equal(2, view.Selection.Count);
            }
            finally
            {
                window.Close();
            }
        }

        [AvaloniaFact]
        public void TreeFolderCheckBoxAggregatesAndRaisesFolder()
        {
            var changes = new List<Change>
            {
                Make("d/x.txt", ChangeState.Modified, ChangeState.None),
                Make("d/y.txt", ChangeState.None, ChangeState.Modified),
            };
            var (window, view) = Host(changes, true, ChangeViewMode.Tree);
            try
            {
                var tree = (ChangeCollectionAsTree)view.Content;
                var folder = tree.Rows.Single(r => r.IsFolder);
                Assert.Equal(StagingState.Partial, folder.StagingState);

                var box = view.GetVisualDescendants().OfType<ChangeStagingCheckBox>().Single(c => c.DataContext == folder);
                Assert.Null(box.IsChecked);

                StagingToggleRequestedEventArgs raised = null;
                view.StagingToggleRequested += (_, e) => raised = e;
                Click(window, box);
                Assert.Same(folder, raised?.Folder);
                Assert.Null(raised.Changes);
            }
            finally
            {
                window.Close();
            }
        }

        [AvaloniaFact]
        public void AutoIconShowsWorktreeStateWhenPresent()
        {
            // Index = Added (green), WorkTree = Modified (gold)
            var both = Make("f.txt", ChangeState.Added, ChangeState.Modified);
            var indexOnly = Make("f.txt", ChangeState.Added, ChangeState.None);
            var theme = Avalonia.Styling.ThemeVariant.Light;

            ChangeStatusIcon Icon(Change c, ChangeStatusIconMode? mode, bool unstaged) =>
                new() { Change = c, IsUnstagedChange = unstaged, Mode = mode, Width = 14, Height = 14 };

            StatusIconColorTests.AssertClose(Colors.Goldenrod, StatusIconColorTests.Probe(theme, Icon(both, ChangeStatusIconMode.Auto, false)));
            StatusIconColorTests.AssertClose(Colors.LimeGreen, StatusIconColorTests.Probe(theme, Icon(indexOnly, ChangeStatusIconMode.Auto, true)));
            // no mode: the flag decides, exactly as before
            StatusIconColorTests.AssertClose(Colors.LimeGreen, StatusIconColorTests.Probe(theme, Icon(both, null, false)));
            StatusIconColorTests.AssertClose(Colors.Goldenrod, StatusIconColorTests.Probe(theme, Icon(both, null, true)));
        }

        // ------------------------------------------------------------ the single-list Working Copy

        [AvaloniaFact]
        public async System.Threading.Tasks.Task SingleLayoutShowsOneListWithAllPaths()
        {
            using var repo = Fixtures.WithFolderMix();
            using var h = await WorkingCopyHarness.OpenAsync(repo, WorkingCopyLayout.Single);

            Assert.Single(h.Lists);
            Assert.Equal(["a.txt", "d/b.txt", "d/c.txt"], h.Rows.Select(r => ((Change)r.DataContext).Path).OrderBy(p => p, System.StringComparer.Ordinal).ToArray());
            Assert.True(h.CheckBoxOf("d/b.txt").IsChecked);   // staged
            Assert.False(h.CheckBoxOf("a.txt").IsChecked);    // unstaged
        }

        [AvaloniaFact]
        public async System.Threading.Tasks.Task ToolbarToggleSwitchesLayoutAndPersists()
        {
            using var repo = Fixtures.WithFolderMix();
            using var h = await WorkingCopyHarness.OpenAsync(repo);
            var pref = SourceGit.ViewModels.Preferences.Instance;
            Assert.Equal(2, h.Lists.Count);
            Assert.False(h.LayoutToggle.IsChecked);

            h.ClickControl(h.LayoutToggle);
            Assert.Equal(WorkingCopyLayout.Single, pref.WorkingCopyLayout);
            Assert.Single(h.Lists);
            Assert.True(h.LayoutToggle.IsChecked);

            h.ClickControl(h.LayoutToggle);
            Assert.Equal(WorkingCopyLayout.Split, pref.WorkingCopyLayout);
            Assert.Equal(2, h.Lists.Count);
            Assert.False(h.LayoutToggle.IsChecked);
        }

        [AvaloniaFact]
        public async System.Threading.Tasks.Task ClickingCheckboxStagesFile()
        {
            using var repo = Fixtures.WithFolderMix();
            using var h = await WorkingCopyHarness.OpenAsync(repo, WorkingCopyLayout.Single);
            Assert.DoesNotContain("a.txt", h.StagedPaths());

            h.ClickCheckBox("a.txt");
            await h.WaitForRefreshAsync(() => h.CheckBoxOf("a.txt").IsChecked == true, "a.txt checked");

            Assert.Contains("a.txt", h.StagedPaths());
        }

        [AvaloniaFact]
        public async System.Threading.Tasks.Task FolderCheckboxStagesAll()
        {
            using var repo = Fixtures.WithFolderMix();
            using var h = await WorkingCopyHarness.OpenAsync(repo, WorkingCopyLayout.Single, ChangeViewMode.Tree);
            Assert.Null(h.CheckBoxOf("d").IsChecked);   // d/b.txt staged, d/c.txt not

            h.ClickCheckBox("d");
            await h.WaitForRefreshAsync(() => h.CheckBoxOf("d").IsChecked == true, "folder d checked");

            var staged = h.StagedPaths();
            Assert.Contains("d/b.txt", staged);
            Assert.Contains("d/c.txt", staged);
            Assert.DoesNotContain("a.txt", staged);
        }

        [AvaloniaFact]
        public async System.Threading.Tasks.Task SplitLayoutUnchanged()
        {
            using var repo = Fixtures.WithFolderMix();
            using var h = await WorkingCopyHarness.OpenAsync(repo);

            Assert.Equal(2, h.Lists.Count);
            Assert.Equal(["a.txt", "d/c.txt"], h.Lists[0].GetVisualDescendants().OfType<ListBoxItem>().Select(r => ((Change)r.DataContext).Path).OrderBy(p => p, System.StringComparer.Ordinal).ToArray());
            Assert.Equal(["d/b.txt"], h.Lists[1].GetVisualDescendants().OfType<ListBoxItem>().Select(r => ((Change)r.DataContext).Path).ToArray());
            Assert.All(h.Lists.SelectMany(l => l.GetVisualDescendants().OfType<ChangeStagingCheckBox>()), c => Assert.False(c.IsEffectivelyVisible));
        }
    }
}
