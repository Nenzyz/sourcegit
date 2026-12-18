using System.Threading.Tasks;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using SourceGit.Models;
using SourceGit.Tests;
using Xunit;

namespace SourceGit.UiTests
{
    /// <summary>QA rows D, E, F, H, K, O: popup buttons and hotkeys apply real git changes; ⌘Z / ⇧⌘Z go through the UndoStack.</summary>
    public class LineActionTests
    {
        // -line3 +A3 as one modification, plus an untouched-by-selection second change at line 4.
        private static TempRepo TwoChanges() => Fixtures.WithEdits((3, "A3"), (4, "A4"));

        private static readonly string StagedA3 = Fixtures.Numbered(40, (3, "line4"), (4, "A3"));

        private static string Index(TempRepo r) => r.Git("show", ":f.txt") + "\n";
        private static string Head(TempRepo r) => r.Git("show", "HEAD:f.txt") + "\n";

        private static async Task<DiffHarness> SelectA3Async(TempRepo repo, bool unstaged = true)
        {
            var h = await DiffHarness.OpenAsync(repo, "f.txt", unstaged);
            h.Click(h.IndexOf(unstaged ? "-line3" : "-line3"));
            h.Click(h.IndexOf("+A3"));
            return h;
        }

        [AvaloniaFact]
        public async Task HotkeyStageStagesOnlyTheSelectedLinesAndUndoRedoRestoreThem()
        {
            using var repo = TwoChanges();
            using var h = await SelectA3Async(repo);
            var onlyA3 = StagedA3; // -line3 +A3 picked, -line4 +A4 not: the unpicked deletion stays, so A3 lands after line4

            h.Hotkey(Key.S);
            await h.WaitForActionAsync("Undo.Name.StageLines");
            Assert.Equal(onlyA3, Index(repo));
            Assert.Equal(Fixtures.Numbered(40, (3, "A3"), (4, "A4")), repo.Read("f.txt")); // worktree untouched

            Assert.True(await h.UndoAsync());
            Assert.Equal(Head(repo), Index(repo));

            Assert.True(await h.RedoAsync());
            Assert.Equal(onlyA3, Index(repo));
        }

        [AvaloniaFact]
        public async Task StageButtonClickDoesTheSameAsTheHotkey()
        {
            using var repo = TwoChanges();
            using var h = await SelectA3Async(repo);

            h.ClickButton(h.BtnStage);
            await h.WaitForActionAsync("Undo.Name.StageLines");

            Assert.Equal(StagedA3, Index(repo));
        }

        [AvaloniaFact]
        public async Task HotkeyUnstageUnstagesOnlyTheSelectedLinesInAStagedDiff()
        {
            using var repo = TwoChanges();
            repo.Git("add", "f.txt");
            using var h = await SelectA3Async(repo, unstaged: false);

            h.Hotkey(Key.U);
            await h.WaitForActionAsync("Undo.Name.UnstageLines");

            Assert.Equal(Fixtures.Numbered(40, (4, "A4")), Index(repo)); // only the A4 change is still staged
            Assert.Equal(Fixtures.Numbered(40, (3, "A3"), (4, "A4")), repo.Read("f.txt"));

            Assert.True(await h.UndoAsync());
            Assert.Equal(Fixtures.Numbered(40, (3, "A3"), (4, "A4")), Index(repo));
            Assert.True(await h.RedoAsync());
            Assert.Equal(Fixtures.Numbered(40, (4, "A4")), Index(repo));
        }

        [AvaloniaFact]
        public async Task HotkeyDiscardRevertsOnlyTheSelectedLinesAndUndoRestoresThem()
        {
            using var repo = TwoChanges();
            using var h = await SelectA3Async(repo);

            h.Hotkey(Key.D);
            await h.WaitForActionAsync("Undo.Name.DiscardLines");

            Assert.Equal(Fixtures.Numbered(40, (4, "A4")), repo.Read("f.txt")); // line 3 back to "line3"
            Assert.Equal(Head(repo), Index(repo));                              // the index is never touched

            Assert.True(await h.UndoAsync());
            Assert.Equal(Fixtures.Numbered(40, (3, "A3"), (4, "A4")), repo.Read("f.txt"));
            Assert.True(await h.RedoAsync());
            Assert.Equal(Fixtures.Numbered(40, (4, "A4")), repo.Read("f.txt"));
        }

        [AvaloniaFact]
        public async Task DiscardButtonClickDiscardsTheSelectedLines()
        {
            using var repo = TwoChanges();
            using var h = await SelectA3Async(repo);

            h.ClickButton(h.BtnDiscard);
            await h.WaitForActionAsync("Undo.Name.DiscardLines");

            Assert.Equal(Fixtures.Numbered(40, (4, "A4")), repo.Read("f.txt"));
        }

        [AvaloniaFact]
        public async Task AfterAnActionTheActedHunkIsClearedTheOtherKeptAndAReloadHasNoStaleHighlight()
        {
            using var repo = Fixtures.WithEdits((2, "TWO"), (30, "THIRTY"));
            using var h = await DiffHarness.OpenAsync(repo, "f.txt", unstaged: true);
            h.Click(h.IndexOf("+THIRTY")); // a selection in hunk 2 ...
            h.Click(h.IndexOf("+TWO"));    // ... then hunk 1, whose popup is the one that acts
            h.Click(h.IndexOf("-line2"));
            var hunk1 = h.Selection.HunkOf(h.IndexOf("+TWO"));
            var hunk2 = h.Selection.HunkOf(h.IndexOf("+THIRTY"));

            h.Hotkey(Key.S);
            await h.WaitForActionAsync("Undo.Name.StageLines");

            Assert.Equal(SourceGit.App.Text("Undo.Name.StageLines"), h.RepoVm.UndoStack.UndoName);
            Assert.Equal(Fixtures.Numbered(40, (2, "TWO")), Index(repo));
            Assert.Empty(h.Selection.SelectedInHunk(hunk1));  // acted hunk cleared at once (Tower)
            Assert.Single(h.Selection.SelectedInHunk(hunk2)); // other hunk untouched

            // the diff view reloads from git afterwards: a fresh context, no stale highlight, hunk 1 is gone
            await h.ReloadAsync();
            Assert.True(h.Selection.IsEmpty);
            Assert.DoesNotContain(h.Diff.Lines, l => l.Content == "TWO");
            Assert.Contains(h.Diff.Lines, l => l.Content == "THIRTY");
        }

        [AvaloniaFact]
        public async Task LastLineWithoutATrailingNewlineCanBeStagedAndUnstaged()
        {
            using var repo = new TempRepo();
            repo.Write("e.txt", "a\nb\nc");           // no newline at EOF
            repo.Commit("base");
            repo.Write("e.txt", "a\nb\nc\nd");        // appends "d" (and terminates "c")
            using var h = await DiffHarness.OpenAsync(repo, "e.txt", unstaged: true);

            h.Click(h.IndexOf("+d"));
            h.Hotkey(Key.S);
            await h.WaitForActionAsync("Undo.Name.StageLines");
            Assert.Equal("a\nb\nc\nd", repo.Git("show", ":e.txt"));
            Assert.Equal("a\nb\nc\nd", repo.Read("e.txt"));

            // and back out again from the staged diff
            using var staged = await DiffHarness.OpenAsync(repo, "e.txt", unstaged: false);
            staged.Click(staged.IndexOf("+d"));
            staged.Hotkey(Key.U);
            await staged.WaitForActionAsync("Undo.Name.UnstageLines");
            Assert.Equal("a\nb\nc", repo.Git("show", ":e.txt"));
        }

        [AvaloniaFact]
        public async Task CrlfFileKeepsItsLineEndingsWhenTheLastLineIsStagedAndUnstaged()
        {
            using var repo = new TempRepo();
            repo.Write("w.txt", "a\r\nb\r\nc\r\n");
            repo.Commit("base");
            repo.Write("w.txt", "a\r\nb\r\nc\r\nd\r\n");
            using var h = await DiffHarness.OpenAsync(repo, "w.txt", unstaged: true);

            h.Click(h.IndexOf("+d"));
            h.Hotkey(Key.S);
            await h.WaitForActionAsync("Undo.Name.StageLines");
            Assert.Equal("a\r\nb\r\nc\r\nd\r\n", ShowRaw(repo, ":w.txt"));

            using var staged = await DiffHarness.OpenAsync(repo, "w.txt", unstaged: false);
            staged.Click(staged.IndexOf("+d"));
            staged.Hotkey(Key.U);
            await staged.WaitForActionAsync("Undo.Name.UnstageLines");
            Assert.Equal("a\r\nb\r\nc\r\n", ShowRaw(repo, ":w.txt"));
            Assert.Equal("a\r\nb\r\nc\r\nd\r\n", repo.Read("w.txt"));
        }

        [AvaloniaFact]
        public async Task UntrackedNewFileCanBePartiallyStagedAndPartiallyDiscardedWithUndo()
        {
            using var repo = new TempRepo();
            repo.Write("seed.txt", "x\n");
            repo.Commit("base");
            repo.Write("n.txt", "one\ntwo\nthree\nfour\n");
            using var h = await DiffHarness.OpenAsync(repo, "n.txt", unstaged: true, state: ChangeState.Untracked);

            h.Click(h.IndexOf("+one"));
            h.Click(h.IndexOf("+two"));
            h.Hotkey(Key.S);
            await h.WaitForActionAsync("Undo.Name.StageLines");
            Assert.Equal("one\ntwo", repo.Git("show", ":n.txt"));
            Assert.Equal("one\ntwo\nthree\nfour\n", repo.Read("n.txt"));

            // the file is tracked-with-changes now; a new diff for the remaining lines, discard "four"
            await h.ReloadAsync();
            h.Click(h.IndexOf("+four"));
            h.Hotkey(Key.D);
            await h.WaitForActionAsync("Undo.Name.DiscardLines");
            Assert.Equal("one\ntwo\nthree\n", repo.Read("n.txt"));

            Assert.True(await h.UndoAsync());
            Assert.Equal("one\ntwo\nthree\nfour\n", repo.Read("n.txt"));
        }

        private static string ShowRaw(TempRepo repo, string spec)
        {
            var start = new System.Diagnostics.ProcessStartInfo("git") { WorkingDirectory = repo.Path, RedirectStandardOutput = true, UseShellExecute = false };
            start.ArgumentList.Add("show");
            start.ArgumentList.Add(spec);
            using var p = System.Diagnostics.Process.Start(start)!;
            var text = p.StandardOutput.ReadToEnd();
            p.WaitForExit();
            return text;
        }
    }
}
