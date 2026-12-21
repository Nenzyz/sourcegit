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
            c.Index = index;
            c.WorkTree = workTree;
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
            var oldLayout = ViewModels.Preferences.Instance.WorkingCopyLayout;
            ViewModels.Preferences.Instance.WorkingCopyLayout = showCheckBox ? WorkingCopyLayout.Single : WorkingCopyLayout.Split;
            var view = new ChangeCollectionView { ViewMode = mode };
            if (showCheckBox)
            {
                view.ShowStagingCheckBox = true;
                view.StagingStateProvider = c => WorkingCopyEntries.Of(c, null);
            }

            view.Changes = changes;
            var window = new Window { Width = 400, Height = 300, Content = view };
            window.Closed += (_, _) => ViewModels.Preferences.Instance.WorkingCopyLayout = oldLayout;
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
        public void TowerRowsAreFlatNotItalicAndBorderless()
        {
            var (window, view) = Host(Mixed(), true);
            try
            {
                Assert.All(view.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible),
                    t => Assert.NotEqual(Avalonia.Media.FontStyle.Italic, t.FontStyle));
                var box = CheckBoxOf(view, "a.txt").GetVisualDescendants().OfType<Border>().First(b => b.Name == "Box");
                Assert.Equal(new Thickness(0), box.BorderThickness);
                Assert.NotNull(box.Background); // solid fill, accent when checked
                var unchecked_ = CheckBoxOf(view, "b.txt").GetVisualDescendants().OfType<Border>().First(b => b.Name == "Box");
                Assert.NotEqual(((Avalonia.Media.ISolidColorBrush)box.Background).Color, ((Avalonia.Media.ISolidColorBrush)unchecked_.Background).Color);
            }
            finally
            {
                window.Close();
            }
        }

        private static List<Change> NestedTree() =>
        [
            Make("d/x.txt", ChangeState.Modified, ChangeState.None),
            Make("d/sub/y.txt", ChangeState.Modified, ChangeState.None),
            Make("d/sub/z.txt", ChangeState.None, ChangeState.Modified),
        ];

        private static (double Box, double Status, double Name)? RowXs(ChangeCollectionView view, Window window, string label)
        {
            var row = view.GetVisualDescendants().OfType<ListBoxItem>().Single(r => r.DataContext is ViewModels.ChangeTreeNode n && n.DisplayName == label);
            double X(Visual v) => v.TranslatePoint(new Point(0, 0), view)!.Value.X;
            var box = row.GetVisualDescendants().OfType<ChangeStagingCheckBox>().Single();
            var status = row.GetVisualDescendants().OfType<ChangeStatusIcon>().Single();
            var name = row.GetVisualDescendants().OfType<TextBlock>().First(t => t.Text == label);
            return (X(box), X(status), X(name));
        }

        [AvaloniaFact]
        public void PinnedStatusColumnKeepsCheckboxAndIconAtSameXAcrossDepths()
        {
            var old = ViewModels.Preferences.Instance.PinStagingStatusColumn;
            ViewModels.Preferences.Instance.PinStagingStatusColumn = true;
            var (window, view) = Host(NestedTree(), true, ChangeViewMode.Tree);
            try
            {
                Assert.True(view.IsStatusPinned);
                var top = RowXs(view, window, "x.txt")!.Value; // depth 1
                var deep = RowXs(view, window, "y.txt")!.Value; // depth 2
                Assert.Equal(top.Box, deep.Box, 0.5);
                Assert.Equal(top.Status, deep.Status, 0.5);
                Assert.True(top.Status > top.Box);
                Assert.True(deep.Name > top.Name + 8); // name still indents with depth
                Assert.True(top.Name > top.Status);   // and sits right of the pinned column
                var folderBox = view.GetVisualDescendants().OfType<ChangeStagingCheckBox>().First(c => c.DataContext is ViewModels.ChangeTreeNode { IsFolder: true } n && n.DisplayName == "d");
                Assert.Equal(top.Box, folderBox.TranslatePoint(new Point(0, 0), view)!.Value.X, 0.5);
            }
            finally
            {
                window.Close();
                ViewModels.Preferences.Instance.PinStagingStatusColumn = old;
            }
        }

        [AvaloniaFact]
        public void UnpinnedStatusColumnKeepsCheckboxIndentedWithDepth()
        {
            ViewModels.Preferences.Instance.PinStagingStatusColumn = false;
            var (window, view) = Host(NestedTree(), true, ChangeViewMode.Tree);
            try
            {
                Assert.False(view.IsStatusPinned);
                var top = RowXs(view, window, "x.txt")!.Value;
                var deep = RowXs(view, window, "y.txt")!.Value;
                Assert.True(deep.Box > top.Box + 8);
                Assert.True(deep.Status > top.Status + 8);
            }
            finally
            {
                window.Close();
            }
        }

        [AvaloniaFact]
        public void PinnedCheckboxClickStillRaisesToggle()
        {
            var old = ViewModels.Preferences.Instance.PinStagingStatusColumn;
            ViewModels.Preferences.Instance.PinStagingStatusColumn = true;
            var (window, view) = Host(NestedTree(), true, ChangeViewMode.Tree);
            try
            {
                var raised = 0;
                view.StagingToggleRequested += (_, _) => raised++;
                var row = view.GetVisualDescendants().OfType<ListBoxItem>().Single(r => r.DataContext is ViewModels.ChangeTreeNode n && n.DisplayName == "y.txt");
                Click(window, row.GetVisualDescendants().OfType<ChangeStagingCheckBox>().Single());
                Assert.Equal(1, raised);
            }
            finally
            {
                window.Close();
                ViewModels.Preferences.Instance.PinStagingStatusColumn = old;
            }
        }

        [AvaloniaFact]
        public void TowerTreeUsesHollowChevronAndSolidFolder()
        {
            var changes = new List<Change> { Make("d/x.txt", ChangeState.Modified, ChangeState.None) };
            var (window, view) = Host(changes, true, ChangeViewMode.Tree);
            try
            {
                var chevron = view.GetVisualDescendants().OfType<Avalonia.Controls.Shapes.Path>().First(p => p.Name == "ChevronPath");
                Assert.NotNull(chevron.Stroke);
                Assert.Equal(Avalonia.Media.Colors.Transparent, ((Avalonia.Media.ISolidColorBrush)chevron.Fill).Color);
                var folder = view.GetVisualDescendants().OfType<Avalonia.Controls.Shapes.Path>().First(p => p.Name == "FolderPath");
                Assert.Same(window.FindResource("Icons.Folder.Open.Solid"), folder.Data);
            }
            finally
            {
                window.Close();
            }
        }

        [AvaloniaFact]
        public void DefaultTreeKeepsFilledExpander()
        {
            var changes = new List<Change> { Make("d/x.txt", ChangeState.Modified, ChangeState.None) };
            var (window, view) = Host(changes, false, ChangeViewMode.Tree);
            try
            {
                var chevron = view.GetVisualDescendants().OfType<Avalonia.Controls.Shapes.Path>().First(p => p.Name == "ChevronPath");
                Assert.Null(chevron.Stroke);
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

        // ------------------------------------------------------------ Task 14: keyboard + merged menu

        private static string[] Headers(ContextMenu menu) =>
            menu.Items.OfType<MenuItem>().Select(i => i.Header as string ?? "?").ToArray();

        private static ContextMenu UnstagedMenu(WorkingCopyHarness h, params string[] paths)
        {
            var m = typeof(SourceGit.Views.WorkingCopy).GetMethod("CreateContextMenuForUnstagedChanges", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
            var sel = new ChangeSelection(paths.Select(p => h.Vm.VisibleUnstaged.First(c => c.Path == p)).ToList());
            return (ContextMenu)m.Invoke(h.View, [h.RepoVm, h.Vm, sel])!;
        }

        private static ContextMenu StagedMenu(WorkingCopyHarness h, params string[] paths)
        {
            var sel = new ChangeSelection(paths.Select(p => h.Vm.VisibleStaged.First(c => c.Path == p)).ToList());
            return h.View.CreateContextMenuForStagedChanges(h.RepoVm, h.Vm, sel);
        }

        [AvaloniaFact]
        public async System.Threading.Tasks.Task SplitMenusUnchanged()
        {
            // expected header lists captured from the code before the menu items were factored out
            using var repo = Fixtures.WithFolderMix();
            using var h = await WorkingCopyHarness.OpenAsync(repo);

            Assert.Equal("Open|Open in External Merge Tool|Reveal in File Explorer|-|Stage|Discard...|Stash...|Save as Patch...|Assume unchanged|-|File History|Blame (HEAD-only)|-|Copy Path|Copy Full Path",
                string.Join("|", Headers(UnstagedMenu(h, "a.txt"))));
            Assert.Equal("Stage 2 files|Discard 2 files...|Stash 2 files...|Save as Patch...",
                string.Join("|", Headers(UnstagedMenu(h, "a.txt", "d/c.txt"))));
            Assert.Equal("Open|Open in External Merge Tool|Reveal in File Explorer|-|Unstage|Stash...|Save as Patch...|-|File History|Blame (HEAD-only)|-|Copy Path|Copy Full Path",
                string.Join("|", Headers(StagedMenu(h, "d/b.txt"))));
        }

        private static ContextMenu SingleMenu(WorkingCopyHarness h, params string[] paths)
        {
            var m = typeof(SourceGit.Views.WorkingCopy).GetMethod("CreateContextMenuForSingleList", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
            var sel = new ChangeSelection(paths.Select(p => h.Vm.VisibleAll.First(c => c.Path == p)).ToList());
            return (ContextMenu)m.Invoke(h.View, [h.RepoVm, h.Vm, sel])!;
        }

        private static void Key(WorkingCopyHarness h, Key key, RawInputModifiers mods = RawInputModifiers.None)
        {
            var phys = key == Avalonia.Input.Key.Return ? PhysicalKey.Enter : System.Enum.Parse<PhysicalKey>(key.ToString());
            h.Window.KeyPress(key, mods, phys, key.ToString().ToLowerInvariant());
            h.Window.KeyRelease(key, mods, phys, key.ToString().ToLowerInvariant());
            h.Pump();
        }

        private static RawInputModifiers Cmd => System.OperatingSystem.IsMacOS() ? RawInputModifiers.Meta : RawInputModifiers.Control;

        [AvaloniaFact]
        public async System.Threading.Tasks.Task SpaceTogglesSelection()
        {
            using var repo = Fixtures.WithFolderMix();
            using var h = await WorkingCopyHarness.OpenAsync(repo, WorkingCopyLayout.Single, repositoryHost: false);

            h.Select("a.txt");
            Key(h, Avalonia.Input.Key.Space);
            await h.WaitForRefreshAsync(() => h.StagedPaths().Contains("a.txt"), "a.txt staged by Space");

            // git has the file staged, but Space acts on the selected row: wait until the view model has refreshed it too
            // (else the second Space still sees the stale Unstaged row and stages again)
            await h.WaitForRefreshAsync(() => h.Vm.SelectedAll.Changes.Count == 1 &&
                WorkingCopyEntries.Of(h.Vm.SelectedAll.Changes[0], null) == StagingState.Staged, "selected a.txt refreshed as staged");

            Key(h, Avalonia.Input.Key.Space); // all staged now: unstages
            await h.WaitForRefreshAsync(() => !h.StagedPaths().Contains("a.txt"), "a.txt unstaged by Space");
        }

        [AvaloniaFact]
        public async System.Threading.Tasks.Task EnterTogglesSelection()
        {
            using var repo = Fixtures.WithFolderMix();
            using var h = await WorkingCopyHarness.OpenAsync(repo, WorkingCopyLayout.Single);

            h.Select("d/b.txt"); // staged only
            Key(h, Avalonia.Input.Key.Return);
            await h.WaitForRefreshAsync(() => !h.StagedPaths().Contains("d/b.txt"), "d/b.txt unstaged by Enter");
        }

        [AvaloniaFact]
        public async System.Threading.Tasks.Task MenuHelpersFilterMixedSelection()
        {
            using var repo = Fixtures.WithFolderMix();
            using var h = await WorkingCopyHarness.OpenAsync(repo, WorkingCopyLayout.Single);

            var mixed = h.Vm.VisibleAll.Where(c => c.Path is "d/b.txt" or "a.txt").ToList();
            var u = SourceGit.Views.WorkingCopyContextMenus.Unstageable(mixed);
            var s = SourceGit.Views.WorkingCopyContextMenus.Stageable(mixed);
            Assert.All(u.Concat(s), c => Assert.False(c.IsConflicted));
            Assert.Contains(u, c => c.Path == "d/b.txt");
            Assert.DoesNotContain(s, c => c.Path == "d/b.txt"); // fully staged: nothing to stage
            Assert.Equal(["a.txt"], SourceGit.Views.WorkingCopyContextMenus.Discardable(mixed).Select(c => c.Path).ToArray());
        }

        [AvaloniaFact]
        public async System.Threading.Tasks.Task DeleteOpensDiscardOnlyForRowsWithWorktreeSide()
        {
            using var repo = Fixtures.WithFolderMix();
            using var h = await WorkingCopyHarness.OpenAsync(repo, WorkingCopyLayout.Single);

            var all = h.Vm.VisibleAll;
            var staged = all.Where(c => c.Path == "d/b.txt").ToList();
            var mixed = all.Where(c => c.Path is "d/b.txt" or "a.txt").ToList();
            Assert.Empty(SourceGit.Views.WorkingCopyContextMenus.Discardable(staged)); // WithFolderMix stages the whole file: no work-tree side
            Assert.Equal(["a.txt"], SourceGit.Views.WorkingCopyContextMenus.Discardable(mixed).Select(c => c.Path).ToArray());

            // pressing Delete on the staged-only row must change nothing
            h.Select("d/b.txt");
            Key(h, Avalonia.Input.Key.Delete);
            Assert.Contains("d/b.txt", h.StagedPaths());
            Assert.Equal("b2\n", System.IO.File.ReadAllText(System.IO.Path.Combine(repo.Path, "d", "b.txt")).Replace("\r\n", "\n"));
        }

        [AvaloniaFact]
        public async System.Threading.Tasks.Task ContextMenuUnionItems()
        {
            using var repo = Fixtures.WithPartialFile();
            repo.Write("g.txt", "new\n");
            repo.Git("add", "g.txt"); // g.txt: staged only
            repo.Write("h.txt", "u\n"); // h.txt: untracked => unstaged only
            using var h = await WorkingCopyHarness.OpenAsync(repo, WorkingCopyLayout.Single);

            var stagedOnly = Headers(SingleMenu(h, "g.txt"));
            Assert.Contains("Unstage", stagedOnly);
            Assert.DoesNotContain("Stage", stagedOnly);
            Assert.DoesNotContain(stagedOnly, x => x.StartsWith("Discard"));

            var unstagedOnly = Headers(SingleMenu(h, "h.txt"));
            Assert.Contains("Stage", unstagedOnly);
            Assert.DoesNotContain("Unstage", unstagedOnly);
            Assert.Contains("Discard...", unstagedOnly);

            var partial = Headers(SingleMenu(h, "f.txt"));
            Assert.Equal(["Stage", "Unstage", "Discard..."], partial.Where(x => x is "Stage" or "Unstage" or "Discard...").ToArray());
            Assert.Contains("Copy Path", partial);
            Assert.Contains("File History", partial);
            Assert.Contains("Reveal in File Explorer", partial);
            Assert.Contains("Open", partial);
        }

        [AvaloniaFact]
        public async System.Threading.Tasks.Task CmdF_FocusesFilter()
        {
            using var repo = Fixtures.WithFolderMix();
            using var h = await WorkingCopyHarness.OpenAsync(repo, WorkingCopyLayout.Single);

            h.Select("a.txt");
            Key(h, Avalonia.Input.Key.F, Cmd);
            Assert.True(h.View.FindControl<TextBox>("LocalChangesSearchBox")!.IsFocused);
        }

        [AvaloniaFact]
        public async System.Threading.Tasks.Task StageAllHotkeysControlInSplitLayout()
        {
            using var repo = Fixtures.WithFolderMix();
            using var h = await WorkingCopyHarness.OpenAsync(repo, WorkingCopyLayout.Split, repositoryHost: false);

            h.Select("a.txt"); // gives the keyboard focus a home, as in the app
            Key(h, Avalonia.Input.Key.S, Cmd | RawInputModifiers.Shift);
            await h.WaitForRefreshAsync(() => h.StagedPaths().Length == 3, "everything staged by the hotkey");
        }

        [AvaloniaFact]
        public async System.Threading.Tasks.Task StageAllHotkeysWorkInSingleLayout()
        {
            // Cmd+Shift+S / Cmd+Shift+U are bound on the (hidden) Split buttons and on the Single-list buttons
            using var repo = Fixtures.WithFolderMix();
            using var h = await WorkingCopyHarness.OpenAsync(repo, WorkingCopyLayout.Single, repositoryHost: false);

            h.Select("a.txt");
            Key(h, Avalonia.Input.Key.S, Cmd | RawInputModifiers.Shift);
            await h.WaitForRefreshAsync(() => h.StagedPaths().Length == 3, "everything staged by the hotkey");

            Key(h, Avalonia.Input.Key.U, Cmd | RawInputModifiers.Shift);
            await h.WaitForRefreshAsync(() => h.StagedPaths().Length == 0, "everything unstaged by the hotkey");
        }

        [AvaloniaFact]
        public async System.Threading.Tasks.Task StageAllHotkeyFollowsRuntimeLayoutSwitch()
        {
            using var repo = Fixtures.WithFolderMix();
            using var h = await WorkingCopyHarness.OpenAsync(repo, WorkingCopyLayout.Single, repositoryHost: false);
            h.SetLayout(WorkingCopyLayout.Split);
            h.Select("a.txt");

            Key(h, Avalonia.Input.Key.S, Cmd | RawInputModifiers.Shift);
            await h.WaitForRefreshAsync(() => h.StagedPaths().Length == 3, "everything staged in Split after the switch");

            h.SetLayout(WorkingCopyLayout.Single);
            h.Select("a.txt");
            Key(h, Avalonia.Input.Key.U, Cmd | RawInputModifiers.Shift);
            await h.WaitForRefreshAsync(() => h.StagedPaths().Length == 0, "everything unstaged in Single after the switch");
        }

        // ------------------------------------------------------------ Task 16: integration regressions

        private static async System.Threading.Tasks.Task UndoAsync(WorkingCopyHarness h)
        {
            await DiffHarness.UntilAsync(() => h.RepoVm.UndoStack.CanUndo && !h.RepoVm.UndoStack.IsBusy, "an undo entry");
            Assert.True(await h.RepoVm.UndoStack.UndoAsync());
            h.Pump();
            await h.RefreshNowAsync(); // the file watcher is not part of the harness
        }

        [AvaloniaFact]
        public async System.Threading.Tasks.Task UndoAfterCheckboxRestoresUncheckedBox()
        {
            using var repo = Fixtures.WithFolderMix();
            using var h = await WorkingCopyHarness.OpenAsync(repo, WorkingCopyLayout.Single);

            h.ClickCheckBox("a.txt");
            await h.WaitForRefreshAsync(() => h.CheckBoxOf("a.txt").IsChecked == true, "a.txt checked");

            await UndoAsync(h);
            await h.WaitForRefreshAsync(() => h.CheckBoxOf("a.txt").IsChecked == false, "a.txt unchecked again");
            Assert.DoesNotContain("a.txt", h.StagedPaths());
        }

        [AvaloniaFact]
        public async System.Threading.Tasks.Task UndoAfterFolderToggleRestoresPartial()
        {
            using var repo = Fixtures.WithFolderMix();
            using var h = await WorkingCopyHarness.OpenAsync(repo, WorkingCopyLayout.Single, ChangeViewMode.Tree);
            Assert.Null(h.CheckBoxOf("d").IsChecked);

            h.ClickCheckBox("d");
            await h.WaitForRefreshAsync(() => h.CheckBoxOf("d").IsChecked == true, "folder d checked");

            await UndoAsync(h); // one entry for the whole folder
            await h.WaitForRefreshAsync(() => h.CheckBoxOf("d").IsChecked == null, "folder d partial again");
            Assert.Equal(["d/b.txt"], h.StagedPaths());
        }

        [AvaloniaFact]
        public async System.Threading.Tasks.Task FinderSortAppliesToSingleList()
        {
            using var repo = new SourceGit.Tests.TempRepo();
            repo.Write("d-a.txt", "1\n");
            repo.Write("d/z.txt", "1\n");
            repo.Commit("base");
            repo.Write("d-a.txt", "2\n");
            repo.Write("d/z.txt", "2\n");

            var pref = SourceGit.ViewModels.Preferences.Instance;
            var old = pref.SortFilesLikeFinder;
            try
            {
                pref.SortFilesLikeFinder = false;
                using var h = await WorkingCopyHarness.OpenAsync(repo, WorkingCopyLayout.Single);
                string[] Order() => h.Vm.VisibleAll.Select(c => c.Path).ToArray();
                Assert.Equal(["d-a.txt", "d/z.txt"], Order()); // plain: '-' sorts before '/'

                pref.SortFilesLikeFinder = true; // Repository refreshes the working copy on this
                await h.WaitForRefreshAsync(() => Order().SequenceEqual(["d/z.txt", "d-a.txt"]), "Finder order");

                pref.SortFilesLikeFinder = false;
                await h.WaitForRefreshAsync(() => Order().SequenceEqual(["d-a.txt", "d/z.txt"]), "plain order again");
            }
            finally
            {
                pref.SortFilesLikeFinder = old;
            }
        }

        [AvaloniaFact]
        public async System.Threading.Tasks.Task AmendModeShowsCommitFilesChecked()
        {
            using var repo = new SourceGit.Tests.TempRepo();
            repo.Write("a.txt", "a1\n");
            repo.Write("b.txt", "b1\n");
            repo.Commit("base");
            repo.Write("b.txt", "b2\n");
            repo.Commit("second");         // b.txt is in the commit being amended and clean in the index
            repo.Write("a.txt", "a2\n");  // a.txt is only modified in the work tree
            using var h = await WorkingCopyHarness.OpenAsync(repo, WorkingCopyLayout.Single);
            Assert.DoesNotContain("b.txt", h.Vm.VisibleAll.Select(c => c.Path));

            h.Vm.UseAmend = true;
            await h.WaitForRefreshAsync(() => h.CheckBoxOf("b.txt").IsChecked == true, "b.txt checked in amend mode");
            Assert.False(h.CheckBoxOf("a.txt").IsChecked);
            Assert.Empty(h.StagedPaths()); // nothing is staged in git: the check is amend-relative

            h.Vm.UseAmend = false;
            await h.WaitForRefreshAsync(() => h.Vm.VisibleAll.All(c => c.Path != "b.txt"), "b.txt gone after leaving amend mode");
        }

        [AvaloniaFact]
        public async System.Threading.Tasks.Task ConflictRowHasNoCheckboxAndShowsConflictPanel()
        {
            using var repo = Fixtures.WithConflict();
            using var h = await WorkingCopyHarness.OpenAsync(repo, WorkingCopyLayout.Single);

            Assert.Contains(h.Vm.VisibleAll, c => c.IsConflicted);
            var row = h.Rows.Single(r => r.DataContext is Change { IsConflicted: true });
            Assert.All(row.GetVisualDescendants().OfType<ChangeStagingCheckBox>(), c => Assert.False(c.IsEffectivelyVisible));

            h.ClickControl(row);
            await h.WaitForRefreshAsync(() => h.Vm.DetailContext is SourceGit.ViewModels.Conflict, "the conflict panel");
            Assert.NotEmpty(h.View.GetVisualDescendants().OfType<SourceGit.Views.Conflict>());
            Assert.False(h.DiffTabs.IsEffectivelyVisible);
        }

        [AvaloniaFact]
        public async System.Threading.Tasks.Task FilterAppliesToSingleList()
        {
            using var repo = Fixtures.WithFolderMix();
            using var h = await WorkingCopyHarness.OpenAsync(repo, WorkingCopyLayout.Single);
            Assert.Equal(3, h.Vm.VisibleAll.Count);

            h.Vm.Filter = "d/b";
            h.Pump();
            await h.WaitForRefreshAsync(() => h.Vm.VisibleAll.Count == 1, "the filtered list");
            Assert.Equal(["d/b.txt"], h.Vm.VisibleAll.Select(c => c.Path).ToArray());
            Assert.Equal(["d/b.txt"], h.Rows.Select(r => ((Change)r.DataContext).Path).ToArray());

            h.Vm.ClearFilter();
            await h.WaitForRefreshAsync(() => h.Vm.VisibleAll.Count == 3, "the unfiltered list");
        }

        [AvaloniaFact]
        public async System.Threading.Tasks.Task LayoutSwitchKeepsSelection()
        {
            using var repo = Fixtures.WithFolderMix();
            using var h = await WorkingCopyHarness.OpenAsync(repo, WorkingCopyLayout.Single);

            h.Select("a.txt");
            Assert.Equal(["a.txt"], h.Vm.SelectedAll.Changes.Select(c => c.Path).ToArray());

            h.SetLayout(WorkingCopyLayout.Split);
            Assert.Equal(["a.txt"], h.Vm.SelectedUnstaged.Changes.Select(c => c.Path).ToArray());

            h.SetLayout(WorkingCopyLayout.Single);
            Assert.Equal(["a.txt"], h.Vm.SelectedAll.Changes.Select(c => c.Path).ToArray());

            // a staged-only file goes to the Staged list in Split
            h.Select("d/b.txt");
            h.SetLayout(WorkingCopyLayout.Split);
            Assert.Equal(["d/b.txt"], h.Vm.SelectedStaged.Changes.Select(c => c.Path).ToArray());
        }

        [AvaloniaFact]
        public void TowerChangesTreeWithoutCheckBoxUsesHollowChevronAndSolidFolder()
        {
            var changes = new List<Change> { Make("d/x.txt", ChangeState.Modified, ChangeState.None) };
            var (window, view) = Host(changes, true, ChangeViewMode.Tree);
            try
            {
                // Commit Detail style: no staging column, Tower layout preference still on.
                view.ShowStagingCheckBox = false;
                Pump(window);
                var chevron = view.GetVisualDescendants().OfType<Avalonia.Controls.Shapes.Path>().First(p => p.Name == "ChevronPath");
                Assert.NotNull(chevron.Stroke);
                Assert.Contains(view.GetVisualDescendants().OfType<Avalonia.Controls.Shapes.Path>(), p => p.Name == "FolderPath");
            }
            finally
            {
                window.Close();
            }
        }

        [AvaloniaFact]
        public void TowerBranchTreeUsesWireframeColoredFoldersChevronAndBranchColor()
        {
            var old = ViewModels.Preferences.Instance.WorkingCopyLayout;
            ViewModels.Preferences.Instance.WorkingCopyLayout = WorkingCopyLayout.Single;
            var builder = new BranchTreeNode.Builder(BranchSortMode.Name, BranchSortMode.Name);
            builder.Run([
                new Branch { Name = "feature/a", FullName = "refs/heads/feature/a", IsLocal = true, Head = "1" },
            ], [], true);
            var tree = new BranchTree { Nodes = builder.Locals };
            var window = new Window { Width = 400, Height = 300, Content = tree };
            try
            {
                window.Show();
                Pump(window);
                var paths = tree.GetVisualDescendants().OfType<Avalonia.Controls.Shapes.Path>().ToList();
                var chevron = paths.First(p => p.Name == "ChevronPath");
                Assert.NotNull(chevron.Stroke);
                Assert.Contains(paths, p => ReferenceEquals(p.Data, window.FindResource("Icons.Folder.Open")) &&
                    ((ISolidColorBrush)p.Fill).Color == ((ISolidColorBrush)window.FindResource("Brush.ChangeStatus.Folder")).Color);
                Assert.DoesNotContain(paths, p => ReferenceEquals(p.Data, window.FindResource("Icons.Folder.Open.Solid")));
                Assert.Contains(paths, p => ReferenceEquals(p.Data, window.FindResource("Icons.Branch")) &&
                    ((ISolidColorBrush)p.Fill).Color == ((ISolidColorBrush)window.FindResource("Brush.ChangeStatus.Branch")).Color);

                ViewModels.Preferences.Instance.WorkingCopyLayout = WorkingCopyLayout.Split;
                Pump(window);
                paths = tree.GetVisualDescendants().OfType<Avalonia.Controls.Shapes.Path>().ToList();
                Assert.Null(paths.First(p => p.Name == "ChevronPath").Stroke);
                Assert.Contains(paths, p => ReferenceEquals(p.Data, window.FindResource("Icons.Folder.Open")));
            }
            finally
            {
                window.Close();
                ViewModels.Preferences.Instance.WorkingCopyLayout = old;
            }
        }
    }
}
