using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using SourceGit.Models;
using SourceGit.Tests;
using SourceGit.ViewModels;
using SourceGit.Views;

namespace SourceGit.UiTests
{
    /// <summary>
    ///     Hosts the real <see cref="SourceGit.Views.WorkingCopy"/> inside a headless window on a temp git repository, under a real
    ///     <see cref="SourceGit.ViewModels.Repository"/>, so layout, staging checkboxes and diff tabs can be driven like a user would.
    /// </summary>
    public sealed class WorkingCopyHarness : IDisposable
    {
        public TempRepo Repo { get; }
        public ViewModels.Repository RepoVm { get; }
        public ViewModels.WorkingCopy Vm => RepoVm.WorkingCopy;
        public Window Window { get; }
        public Views.WorkingCopy View { get; }

        private readonly WorkingCopyLayout _oldLayout;
        private readonly ChangeViewMode _oldViewMode;

        private WorkingCopyHarness(TempRepo repo, WorkingCopyLayout layout, ChangeViewMode viewMode, bool repositoryHost)
        {
            Repo = repo;
            var pref = ViewModels.Preferences.Instance;
            _oldLayout = pref.WorkingCopyLayout;
            _oldViewMode = pref.ChangeViewMode;
            pref.ChangeViewMode = viewMode;

            SourceGit.App.SetLocale("en_US");
            RepoVm = new ViewModels.Repository(false, repo.Path, repo.GitDir);
            RepoVm.Open();
            pref.WorkingCopyLayout = layout;

            View = new Views.WorkingCopy { DataContext = RepoVm.WorkingCopy };
            // the diff actions look the Repository up as an ancestor of the diff view, like in the app
            // The Repository view also builds a working copy of its own (with its own HotKeys); hosting there is only needed by the diff actions.
            Window = new Window { Width = 1300, Height = 800, Content = repositoryHost ? new Views.Repository { Content = View, DataContext = RepoVm } : View };
        }

        /// <summary>Opens the working copy of <paramref name="repo"/> with the given layout, loaded with the repo's current changes.</summary>
        public static async Task<WorkingCopyHarness> OpenAsync(TempRepo repo, WorkingCopyLayout layout = WorkingCopyLayout.Split,
            ChangeViewMode viewMode = ChangeViewMode.List, bool repositoryHost = true)
        {
            var h = new WorkingCopyHarness(repo, layout, viewMode, repositoryHost);
            h.Window.Show();
            await h.RefreshNowAsync();
            return h;
        }

        /// <summary>Reads the changes from git and feeds them to the working copy, deterministically (no watcher involved).</summary>
        public async Task RefreshNowAsync()
        {
            var changes = await new Commands.QueryLocalChanges(Repo.Path, true, false).GetResultAsync();
            changes.Sort((l, r) => FileSort.CompareChangePaths(l.Path, r.Path));
            Vm.SetData(changes);
            Pump();
        }

        public void SetLayout(WorkingCopyLayout layout)
        {
            ViewModels.Preferences.Instance.WorkingCopyLayout = layout;
            Pump();
        }

        // ---------------------------------------------------------------- pumping

        public void Pump()
        {
            for (var i = 0; i < 3; i++)
            {
                Dispatcher.UIThread.RunJobs();
                AvaloniaHeadlessPlatform.ForceRenderTimerTick();
                Window.UpdateLayout();
            }
        }

        /// <summary>
        ///     Pumps until the working copy refreshed after a git action: <paramref name="condition"/> holds
        ///     (an observable condition, never a fixed sleep).
        /// </summary>
        public async Task WaitForRefreshAsync(Func<bool> condition, string what = "the working copy refresh", int timeoutMs = 15000)
        {
            // rows are rebuilt by the refresh: lay them out before looking, and treat "row not realised yet" as "not yet"
            await DiffHarness.UntilAsync(() =>
            {
                Window.UpdateLayout();
                try
                {
                    return condition();
                }
                catch (InvalidOperationException)
                {
                    return false;
                }
            }, what, timeoutMs);
            Pump();
        }

        // ---------------------------------------------------------------- structure

        /// <summary>The change lists currently on screen (two in Split layout, one in Single layout).</summary>
        public IReadOnlyList<ChangeCollectionView> Lists =>
            View.GetVisualDescendants().OfType<ChangeCollectionView>().Where(v => v.IsEffectivelyVisible).ToList();

        /// <summary>The rows (list items) currently realised in the visible change lists.</summary>
        public IReadOnlyList<ListBoxItem> Rows =>
            Lists.SelectMany(l => l.GetVisualDescendants().OfType<ListBoxItem>()).ToList();

        private static string PathOf(object row) => row switch
        {
            Change c => c.Path,
            ViewModels.ChangeTreeNode n => n.FullPath,
            _ => null,
        };

        /// <summary>The staging checkbox of the row for <paramref name="path"/> (a file path, or a folder path in tree mode).</summary>
        public ChangeStagingCheckBox CheckBoxOf(string path) =>
            Lists.SelectMany(l => l.GetVisualDescendants().OfType<ChangeStagingCheckBox>()).Single(c => PathOf(c.DataContext) == path);

        public void ClickControl(Control control)
        {
            var p = control.TranslatePoint(new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), Window)!.Value;
            Window.MouseMove(p);
            Window.MouseDown(p, MouseButton.Left);
            Window.MouseUp(p, MouseButton.Left);
            Pump();
        }

        public void ClickCheckBox(string path) => ClickControl(CheckBoxOf(path));

        /// <summary>Selects the row of <paramref name="path"/> by clicking it.</summary>
        public void Select(string path)
        {
            var row = Rows.First(r => PathOf(r.DataContext) == path); // a partly staged file has a row in each Split list: the first is Unstaged
            ClickControl(row);
        }

        public ToggleButton LayoutToggle => View.FindControl<ToggleButton>("LayoutToggle")!;

        // ---------------------------------------------------------------- diff tabs

        public Control DiffTabs => View.FindControl<Control>("DiffTabs")!;
        public RadioButton UnstagedTab => View.FindControl<RadioButton>("UnstagedDiffTab")!;
        public RadioButton StagedTab => View.FindControl<RadioButton>("StagedDiffTab")!;

        /// <summary>The text diff currently hosted in the right column, or null while none is loaded.</summary>
        public TextDiffView TextDiffView => View.GetVisualDescendants().OfType<TextDiffView>().FirstOrDefault();

        public TextDiffContext DiffContext => TextDiffView?.DataContext as TextDiffContext;

        /// <summary>Whether the diff on screen compares the work tree (true) or the index (false).</summary>
        public bool CurrentDiffIsUnstaged => DiffContext!.Option.IsUnstaged;

        /// <summary>Waits until the hosted diff shows the given side.</summary>
        public async Task WaitForDiffAsync(bool unstaged)
        {
            await WaitForRefreshAsync(() => DiffContext is { } c && c.Option.IsUnstaged == unstaged, $"the {(unstaged ? "unstaged" : "staged")} diff");
        }

        public string[] StagedPaths() => Repo.Git("diff", "--cached", "--name-only").Split('\n', StringSplitOptions.RemoveEmptyEntries);

        public void Dispose()
        {
            Window.Close();
            RepoVm.Close();

            var released = RepoVm.UndoStack.WaitForReleasesAsync();
            var sw = System.Diagnostics.Stopwatch.StartNew();
            while (!released.IsCompleted && sw.ElapsedMilliseconds < 5000)
            {
                Dispatcher.UIThread.RunJobs();
                System.Threading.Thread.Yield();
            }

            Dispatcher.UIThread.RunJobs();

            var pref = ViewModels.Preferences.Instance;
            pref.WorkingCopyLayout = _oldLayout;
            pref.ChangeViewMode = _oldViewMode;
        }
    }
}
