using System;
using System.Diagnostics;
using System.Threading.Tasks;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using SourceGit.Tests;
using SourceGit.ViewModels;
using Xunit;

namespace SourceGit.UiTests
{
    /// <summary>
    ///     QA row K, the real bug: a file whose last line has no newline ("a\nb\nc" → "a\nb\nc\nd", no final newline either side).
    ///     With the shipped default (ignore CR at EOL = on) the shown diff hides the end-of-file change, so the popup / block
    ///     actions must go through the raw diff. Each case runs with the preference ON (default) and OFF.
    /// </summary>
    public class EofNewlineRegressionTests
    {
        private const string Base = "a\nb\nc";
        private const string Work = "a\nb\nc\nd";

        private static async Task WithIgnoreCRAsync(bool ignoreCR, Func<Task> body)
        {
            var pref = Preferences.Instance;
            var before = pref.IgnoreCRAtEOLInDiff;
            pref.IgnoreCRAtEOLInDiff = ignoreCR;
            try
            {
                await body();
            }
            finally
            {
                pref.IgnoreCRAtEOLInDiff = before;
            }
        }

        private static TempRepo Repo()
        {
            var repo = new TempRepo();
            repo.Write("e.txt", Base);
            repo.Commit("base");
            repo.Write("e.txt", Work);
            return repo;
        }

        private static string Raw(TempRepo repo, params string[] args)
        {
            var start = new ProcessStartInfo("git") { WorkingDirectory = repo.Path, RedirectStandardOutput = true, UseShellExecute = false };
            foreach (var a in args)
                start.ArgumentList.Add(a);
            using var p = Process.Start(start)!;
            var text = p.StandardOutput.ReadToEnd();
            p.WaitForExit();
            return text;
        }

        private static string Index(TempRepo r) => Raw(r, "show", ":e.txt");

        [Fact]
        public void DefaultPreferenceIgnoresCRAtEol()
        {
            Assert.True(new Preferences().IgnoreCRAtEOLInDiff); // the app ships with it on; every "ON" case below relies on it
        }

        [AvaloniaTheory]
        [InlineData(true)]
        [InlineData(false)]
        public Task StageSelectedLastLine(bool ignoreCR) => WithIgnoreCRAsync(ignoreCR, async () =>
        {
            using var repo = Repo();
            using var h = await DiffHarness.OpenAsync(repo, "e.txt", unstaged: true);

            h.Click(h.IndexOf("+d"));
            h.Hotkey(Key.S);
            await h.WaitForAnyActionAsync();

            Assert.Equal(Work, Index(repo));
            Assert.Equal(Work, repo.Read("e.txt"));
        });

        [AvaloniaTheory]
        [InlineData(true)]
        [InlineData(false)]
        public Task StageWholeHunkWithNoSelection(bool ignoreCR) => WithIgnoreCRAsync(ignoreCR, async () =>
        {
            using var repo = Repo();
            using var h = await DiffHarness.OpenAsync(repo, "e.txt", unstaged: true);

            h.MoveTo(h.TextPoint(h.IndexOf("+d")), RawInputModifiers.None); // hover the hunk: block popup, no gutter selection
            Assert.True(h.Selection.IsEmpty);
            h.Hotkey(Key.S);
            await h.WaitForAnyActionAsync();

            Assert.Equal(Work, Index(repo));
            Assert.Equal(Work, repo.Read("e.txt"));
        });

        [AvaloniaTheory]
        [InlineData(true)]
        [InlineData(false)]
        public Task UnstageSelectedLastLine(bool ignoreCR) => WithIgnoreCRAsync(ignoreCR, async () =>
        {
            using var repo = Repo();
            repo.Git("add", "e.txt");
            using var h = await DiffHarness.OpenAsync(repo, "e.txt", unstaged: false);

            h.Click(h.IndexOf("+d"));
            h.Hotkey(Key.U);
            await h.WaitForAnyActionAsync();

            // only line d is unstaged: c's own end-of-line change is a separate line change and stays staged
            Assert.Equal("a\nb\nc\n", Index(repo));
            Assert.Equal(Work, repo.Read("e.txt"));
        });

        [AvaloniaTheory]
        [InlineData(true)]
        [InlineData(false)]
        public Task UnstageWholeHunkWithNoSelection(bool ignoreCR) => WithIgnoreCRAsync(ignoreCR, async () =>
        {
            using var repo = Repo();
            repo.Git("add", "e.txt");
            using var h = await DiffHarness.OpenAsync(repo, "e.txt", unstaged: false);

            h.MoveTo(h.TextPoint(h.IndexOf("+d")), RawInputModifiers.None);
            h.Hotkey(Key.U);
            await h.WaitForAnyActionAsync();

            Assert.Equal(Base, Index(repo));
            Assert.Equal(Work, repo.Read("e.txt"));
        });

        [AvaloniaTheory]
        [InlineData(true)]
        [InlineData(false)]
        public Task DiscardSelectedLastLine(bool ignoreCR) => WithIgnoreCRAsync(ignoreCR, async () =>
        {
            using var repo = Repo();
            using var h = await DiffHarness.OpenAsync(repo, "e.txt", unstaged: true);

            h.Click(h.IndexOf("+d"));
            h.Hotkey(Key.D);
            await h.WaitForAnyActionAsync();

            // only line d is discarded: c keeps the newline that line d's presence gave it
            Assert.Equal("a\nb\nc\n", repo.Read("e.txt"));
            Assert.Equal(Base, Index(repo));

            Assert.True(await h.UndoAsync());
            Assert.Equal(Work, repo.Read("e.txt"));
        });

        [AvaloniaTheory]
        [InlineData(true)]
        [InlineData(false)]
        public Task DiscardWholeHunkWithNoSelection(bool ignoreCR) => WithIgnoreCRAsync(ignoreCR, async () =>
        {
            using var repo = Repo();
            using var h = await DiffHarness.OpenAsync(repo, "e.txt", unstaged: true);

            h.MoveTo(h.TextPoint(h.IndexOf("+d")), RawInputModifiers.None);
            h.Hotkey(Key.D);
            await h.WaitForAnyActionAsync();

            Assert.Equal(Base, repo.Read("e.txt"));
            Assert.Equal(Base, Index(repo));

            Assert.True(await h.UndoAsync());
            Assert.Equal(Work, repo.Read("e.txt"));
        });
    }
}
