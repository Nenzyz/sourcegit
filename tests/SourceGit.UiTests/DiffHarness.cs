using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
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
    ///     Hosts the real <see cref="TextDiffView"/> (presenters, gutter margins, hunk popup) inside a headless window,
    ///     under a <see cref="SourceGit.Views.Repository"/> whose DataContext is a real <see cref="SourceGit.ViewModels.Repository"/>
    ///     on a temp git repository, and drives it with simulated pointer / key input.
    /// </summary>
    public sealed class DiffHarness : IDisposable
    {
        public static readonly KeyModifiers CmdKey = OperatingSystem.IsMacOS() ? KeyModifiers.Meta : KeyModifiers.Control;
        public static readonly RawInputModifiers CmdRaw = OperatingSystem.IsMacOS() ? RawInputModifiers.Meta : RawInputModifiers.Control;

        public TempRepo Repo { get; }
        public ViewModels.Repository RepoVm { get; }
        public Window Window { get; }
        public TextDiffView View => _viewProvider != null ? _viewProvider() : _view;
        public string File { get; }
        public bool Unstaged { get; }
        public ChangeState State { get; }

        public TextDiffContext Context => (TextDiffContext)View.DataContext;
        public DiffLineSelection Selection => Context.LineSelection;
        public TextDiff Diff => Context.Data;

        private TextDiffView _view;
        private readonly Func<TextDiffView> _viewProvider;
        private readonly bool _borrowed;

        /// <summary>Drives the diff view hosted inside a <see cref="WorkingCopyHarness"/> with the same gutter / popup helpers (the working copy harness owns the window and repository).</summary>
        public static DiffHarness Over(WorkingCopyHarness wc) => new(wc);

        private DiffHarness(WorkingCopyHarness wc)
        {
            Repo = wc.Repo;
            RepoVm = wc.RepoVm;
            Window = wc.Window;
            File = null;
            _borrowed = true;
            _viewProvider = () => wc.TextDiffView;
        }

        private DiffHarness(TempRepo repo, string file, bool unstaged, ChangeState state)
        {
            Repo = repo;
            File = file;
            Unstaged = unstaged;
            State = state;
            RepoVm = new ViewModels.Repository(false, repo.Path, repo.GitDir);
            RepoVm.Open();
            SourceGit.App.SetLocale("en_US");
            Window = new Window { Width = 900, Height = 600 };
        }

        /// <summary>Shows the diff of <paramref name="file"/> in <paramref name="repo"/> (as the working-copy diff view would).</summary>
        public static async Task<DiffHarness> OpenAsync(TempRepo repo, string file, bool unstaged, bool sideBySide = false,
            ChangeState state = ChangeState.Modified)
        {
            var h = new DiffHarness(repo, file, unstaged, state);
            await h.LoadAsync(sideBySide, null);
            return h;
        }

        public DiffOption Option()
        {
            var change = new Change { Path = File };
            if (Unstaged)
                change.WorkTree = State;
            else
                change.Index = State;
            return new DiffOption(change, Unstaged);
        }

        /// <summary>Re-reads the diff from git, like the diff view does after the working copy changed.</summary>
        public async Task ReloadAsync()
        {
            var sideBySide = Context.IsSideBySide();
            await LoadAsync(sideBySide, Context);
        }

        private async Task LoadAsync(bool sideBySide, TextDiffContext previous)
        {
            var option = Option();
            var pref = ViewModels.Preferences.Instance; // the diff view loads with the user's ignore preferences
            var result = await new Commands.Diff(Repo.Path, option, 4, pref.IgnoreWhitespaceChangesInDiff, pref.IgnoreCRAtEOLInDiff).ReadAsync();
            TextDiffContext ctx = sideBySide
                ? new TwoSideTextDiff(option, result.TextDiff, previous)
                : new CombinedTextDiff(option, result.TextDiff, previous);

            _view = new TextDiffView { DataContext = ctx };
            // what DiffView.axaml's data template does: the popup follows the context's SelectedChunk
            View.Bind(TextDiffView.SelectedChunkProperty, new Avalonia.Data.Binding(nameof(TextDiffContext.SelectedChunk)) { Mode = Avalonia.Data.BindingMode.OneWay });
            Window.Content = new Views.Repository { DataContext = RepoVm, Content = View };
            if (!Window.IsVisible)
                Window.Show();
            Pump();
        }

        /// <summary>Toggles unified ↔ side-by-side exactly as DiffContext.CheckSettings does (keeps the line selection).</summary>
        public void SwitchMode()
        {
            View.DataContext = Context.SwitchMode();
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

        /// <summary>Pumps the dispatcher until <paramref name="condition"/> holds (an observable condition, never a fixed sleep).</summary>
        public static async Task UntilAsync(Func<bool> condition, string what, int timeoutMs = 15000)
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            while (!condition())
            {
                Dispatcher.UIThread.RunJobs();
                AvaloniaHeadlessPlatform.ForceRenderTimerTick();
                if (condition())
                    return;
                if (sw.ElapsedMilliseconds > timeoutMs)
                    throw new TimeoutException("Timed out waiting for: " + what);
                await Task.Delay(1);
            }
        }

        /// <summary>Waits for the (async void) popup action to land on the undo stack under <paramref name="undoNameKey"/>, then flushes UI work.</summary>
        public async Task WaitForActionAsync(string undoNameKey)
        {
            var name = SourceGit.App.Text(undoNameKey);
            await UntilAsync(() => RepoVm.UndoStack.UndoName == name && !RepoVm.UndoStack.IsBusy, $"undo entry '{name}'");
            Pump();
        }

        /// <summary>Waits until some undoable action landed (whatever its name), for actions whose entry name is not under test.</summary>
        public async Task WaitForAnyActionAsync(int timeoutMs = 8000)
        {
            await UntilAsync(() => RepoVm.UndoStack.CanUndo && !RepoVm.UndoStack.IsBusy, "an undo entry", timeoutMs);
            Pump();
        }

        public async Task<bool> UndoAsync()
        {
            var ok = await RepoVm.UndoStack.UndoAsync();
            Pump();
            return ok;
        }

        public async Task<bool> RedoAsync()
        {
            var ok = await RepoVm.UndoStack.RedoAsync();
            Pump();
            return ok;
        }

        // ---------------------------------------------------------------- presenters & geometry

        public IReadOnlyList<ThemedTextDiffPresenter> Presenters =>
            View.GetVisualDescendants().OfType<ThemedTextDiffPresenter>().ToList();

        public ThemedTextDiffPresenter CombinedPresenter => View.GetVisualDescendants().OfType<CombinedTextDiffPresenter>().Single();

        public SingleSideTextDiffPresenter Side(bool old) =>
            View.GetVisualDescendants().OfType<SingleSideTextDiffPresenter>().Single(p => p.IsOld == old);

        public static ThemedTextDiffPresenter.LineNumberMargin GutterOf(ThemedTextDiffPresenter p) =>
            p.TextArea.LeftMargins.OfType<ThemedTextDiffPresenter.LineNumberMargin>().Last(m => m.IsVisible);

        /// <summary>Index of the first diff line with this raw text ("+x", "-x", " x", "@@ …" prefix match), searched from <paramref name="from"/>.</summary>
        public int IndexOf(string raw, int from = 0)
        {
            for (var i = from; i < Diff.Lines.Count; i++)
            {
                var l = Diff.Lines[i];
                var prefix = l.Type switch
                {
                    TextDiffLineType.Added => "+",
                    TextDiffLineType.Deleted => "-",
                    TextDiffLineType.Normal => " ",
                    _ => "",
                };
                var text = l.Type == TextDiffLineType.Indicator ? l.Content : prefix + l.Content;
                if (text.StartsWith(raw, StringComparison.Ordinal))
                    return i;
            }

            throw new InvalidOperationException($"no diff line starts with '{raw}'");
        }

        /// <summary>Window coordinates of the gutter cell of diff line <paramref name="idx"/> on the given pane.</summary>
        public Point GutterPoint(int idx, bool oldSide = false)
        {
            var presenter = Context.IsSideBySide() ? (ThemedTextDiffPresenter)Side(oldSide) : CombinedPresenter;
            var margin = GutterOf(presenter);
            var view = presenter.TextArea.TextView;
            var row = Context.RowOfCombined(idx);
            if (Context.IsSideBySide())
                row = RowOfCombinedOnSide(idx, oldSide);
            var visual = view.GetVisualLine(row + 1) ?? throw new InvalidOperationException($"line {idx} (row {row}) is not laid out");
            var y = visual.VisualTop - view.VerticalOffset + visual.Height / 2;
            var x = margin.TranslatePoint(new Point(margin.Bounds.Width / 2, 0), Window)!.Value.X;
            var yw = view.TranslatePoint(new Point(0, y), Window)!.Value.Y;
            return new Point(x, yw);
        }

        private int RowOfCombinedOnSide(int idx, bool oldSide)
        {
            var two = (TwoSideTextDiff)Context;
            // the row that shows this combined line on that side
            for (var row = 0; row < Math.Max(two.Old.Count, two.New.Count); row++)
            {
                if (two.CombinedOfRow(row, oldSide) == idx)
                    return row;
            }

            throw new InvalidOperationException($"combined line {idx} is not on the {(oldSide ? "old" : "new")} side");
        }

        /// <summary>Window coordinates of the text area of diff line <paramref name="idx"/> (not the gutter).</summary>
        public Point TextPoint(int idx, bool oldSide = false)
        {
            var presenter = Context.IsSideBySide() ? (ThemedTextDiffPresenter)Side(oldSide) : CombinedPresenter;
            var view = presenter.TextArea.TextView;
            var row = Context.IsSideBySide() ? RowOfCombinedOnSide(idx, oldSide) : Context.RowOfCombined(idx);
            var visual = view.GetVisualLine(row + 1)!;
            var y = visual.VisualTop - view.VerticalOffset + visual.Height / 2;
            return view.TranslatePoint(new Point(40, y), Window)!.Value;
        }

        // ---------------------------------------------------------------- input

        public void Press(Point p, RawInputModifiers mods = RawInputModifiers.None)
        {
            Window.MouseMove(p, mods);
            Window.MouseDown(p, MouseButton.Left, mods);
            Pump();
        }

        public void MoveTo(Point p, RawInputModifiers mods = RawInputModifiers.LeftMouseButton)
        {
            Window.MouseMove(p, mods);
            Pump();
        }

        public void Release(Point p, RawInputModifiers mods = RawInputModifiers.None)
        {
            Window.MouseUp(p, MouseButton.Left, mods);
            Pump();
        }

        public void Click(int idx, bool oldSide = false, RawInputModifiers mods = RawInputModifiers.None)
        {
            var p = GutterPoint(idx, oldSide);
            Press(p, mods);
            Release(p, mods);
        }

        public void Drag(int from, int to, bool oldSide = false)
        {
            Press(GutterPoint(from, oldSide));
            MoveTo(GutterPoint(to, oldSide));
            Release(GutterPoint(to, oldSide));
        }

        public void Hotkey(Key key, bool shift = false)
        {
            var mods = CmdRaw | (shift ? RawInputModifiers.Shift : RawInputModifiers.None);
            Window.KeyPress(key, mods, Enum.Parse<PhysicalKey>(key.ToString()), key.ToString().ToLowerInvariant());
            Window.KeyRelease(key, mods, Enum.Parse<PhysicalKey>(key.ToString()), key.ToString().ToLowerInvariant());
            Pump();
        }

        // ---------------------------------------------------------------- rendering

        /// <summary>Renders the window and returns the colour of the pixel under <paramref name="p"/> (window coordinates).</summary>
        public Avalonia.Media.Color PixelAt(Point p)
        {
            Pump();
            using var frame = Window.CaptureRenderedFrame() ?? throw new InvalidOperationException("no frame was rendered");
            using var fb = frame.Lock();
            var x = Math.Clamp((int)p.X, 0, fb.Size.Width - 1);
            var y = Math.Clamp((int)p.Y, 0, fb.Size.Height - 1);
            var offset = y * fb.RowBytes + x * 4;
            var px = new byte[4];
            System.Runtime.InteropServices.Marshal.Copy(fb.Address + offset, px, 0, 4);
            return fb.Format == Avalonia.Platform.PixelFormat.Bgra8888
                ? Avalonia.Media.Color.FromArgb(px[3], px[2], px[1], px[0])
                : Avalonia.Media.Color.FromArgb(px[3], px[0], px[1], px[2]);
        }

        /// <summary>Colour of a gutter cell, sampled at the top-left corner of its row, clear of the digits.</summary>
        public Avalonia.Media.Color GutterColor(int idx, bool oldSide = false)
        {
            var p = GutterPoint(idx, oldSide);
            var margin = GutterOf(Context.IsSideBySide() ? (ThemedTextDiffPresenter)Side(oldSide) : CombinedPresenter);
            return PixelAt(new Point(p.X - margin.Bounds.Width / 2 + 1, p.Y - 8));
        }

        /// <summary>
        ///     Whether the selection frame tints the row of diff line <paramref name="idx"/>: its colour with the popup chunk present differs
        ///     from its colour with the chunk removed (the gutter-selection highlight stays in both).
        /// </summary>
        public bool IsFramed(int idx, bool oldSide = false)
        {
            var chunk = Context.SelectedChunk;
            var framed = RowColor(idx, oldSide);
            Context.SelectedChunk = null;
            Pump();
            var plain = RowColor(idx, oldSide);
            Context.SelectedChunk = chunk;
            Pump();
            return framed != plain;
        }

        public int RowOn(int idx, bool oldSide) => Context.IsSideBySide() ? RowOfCombinedOnSide(idx, oldSide) : Context.RowOfCombined(idx);


        /// <summary>True when diff line <paramref name="idx"/> has a row on the given pane (always in unified mode).</summary>
        public bool IsOnSide(int idx, bool oldSide)
        {
            if (!Context.IsSideBySide())
                return true;
            var two = (TwoSideTextDiff)Context;
            for (var row = 0; row < Math.Max(two.Old.Count, two.New.Count); row++)
            {
                if (two.CombinedOfRow(row, oldSide) == idx)
                    return true;
            }

            return false;
        }

        /// <summary>Colour of the text area of diff line <paramref name="idx"/>, sampled in the empty space right of its text (where only the row background / selection frame shows).</summary>
        public Avalonia.Media.Color RowColor(int idx, bool oldSide = false)
        {
            var presenter = Context.IsSideBySide() ? (ThemedTextDiffPresenter)Side(oldSide) : CombinedPresenter;
            var view = presenter.TextArea.TextView;
            var row = Context.IsSideBySide() ? RowOfCombinedOnSide(idx, oldSide) : Context.RowOfCombined(idx);
            var visual = view.GetVisualLine(row + 1)!;
            var y = visual.VisualTop - view.VerticalOffset + visual.Height / 2;
            return PixelAt(view.TranslatePoint(new Point(view.Bounds.Width - 40, y), Window)!.Value);
        }

        // ---------------------------------------------------------------- popup

        public StackPanel Popup => View.FindControl<StackPanel>("Popup")!;
        public Button BtnStage => View.FindControl<Button>("BtnStageChunk")!;
        public Button BtnUnstage => View.FindControl<Button>("BtnUnstageChunk")!;
        public Button BtnDiscard => View.FindControl<Button>("BtnDiscardChunk")!;

        public static string LabelOf(Button b) =>
            string.Concat(((TextBlock)b.Content!).Inlines!.OfType<Avalonia.Controls.Documents.Run>().Take(1).Select(r => r.Text));

        public void ClickButton(Button b)
        {
            b.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        }

        public void Dispose()
        {
            if (_borrowed)
                return;

            Window.Close();
            RepoVm.Close();

            // Close() releases the undo history in the background and continues on the UI thread: let that finish (pumping,
            // bounded) so no stray continuation is still running when the next test is dispatched onto the shared session.
            var released = RepoVm.UndoStack.WaitForReleasesAsync();
            var sw = System.Diagnostics.Stopwatch.StartNew();
            while (!released.IsCompleted && sw.ElapsedMilliseconds < 5000)
            {
                Dispatcher.UIThread.RunJobs();
                System.Threading.Thread.Yield();
            }

            Dispatcher.UIThread.RunJobs();
        }
    }
}
