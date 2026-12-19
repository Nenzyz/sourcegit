using System.Linq;
using System.Threading.Tasks;
using Avalonia.Headless.XUnit;
using SourceGit.Models;
using SourceGit.Tests;
using Xunit;

namespace SourceGit.UiTests
{
    /// <summary>The Unstaged | Staged tab strip above the diff of the single-list Working Copy (T1, T2) and line staging in both tabs.</summary>
    public class DiffTabsTests
    {
        private static string Text(string key) => SourceGit.App.Text(key);

        // f.txt: line 2 staged; lines 30 and 34 unstaged (apart, so each is its own change block of one hunk).
        private static TempRepo Partial()
        {
            var repo = Fixtures.WithPartialFile();
            repo.Write("f.txt", Fixtures.Numbered(40, (2, "staged edit"), (30, "u30"), (34, "u34")));
            return repo;
        }

        [AvaloniaFact]
        public async Task PartialFileOpensOnUnstaged()
        {
            using var repo = Fixtures.WithPartialFile();
            using var h = await WorkingCopyHarness.OpenAsync(repo, WorkingCopyLayout.Single);

            h.Select("f.txt");
            await h.WaitForDiffAsync(unstaged: true);

            Assert.True(h.DiffTabs.IsEffectivelyVisible);
            Assert.True(h.CurrentDiffIsUnstaged);
            Assert.True(h.UnstagedTab.IsChecked);
            Assert.True(h.UnstagedTab.IsEnabled);
            Assert.True(h.StagedTab.IsEnabled);
        }

        [AvaloniaFact]
        public async Task StagedOnlyFileOpensOnStagedAndUnstagedTabDisabled()
        {
            using var repo = Fixtures.WithFolderMix(); // d/b.txt is staged only
            using var h = await WorkingCopyHarness.OpenAsync(repo, WorkingCopyLayout.Single);

            h.Select("d/b.txt");
            await h.WaitForDiffAsync(unstaged: false);

            Assert.True(h.StagedTab.IsChecked);
            Assert.True(h.StagedTab.IsEnabled);
            Assert.False(h.UnstagedTab.IsEnabled);
        }

        [AvaloniaFact]
        public async Task SwitchingTabShowsStagedHunk()
        {
            using var repo = Fixtures.WithPartialFile();
            using var h = await WorkingCopyHarness.OpenAsync(repo, WorkingCopyLayout.Single);
            h.Select("f.txt");
            await h.WaitForDiffAsync(unstaged: true);
            var unstagedLines = h.DiffContext.Data.Lines.Select(l => l.Content).ToList();
            Assert.Contains("unstaged edit", unstagedLines);
            Assert.DoesNotContain("staged edit", unstagedLines);

            h.ClickControl(h.StagedTab);
            await h.WaitForDiffAsync(unstaged: false);

            var stagedLines = h.DiffContext.Data.Lines.Select(l => l.Content).ToList();
            Assert.Contains("staged edit", stagedLines);
            Assert.DoesNotContain("unstaged edit", stagedLines);
            Assert.True(h.StagedTab.IsChecked);

            h.ClickControl(h.UnstagedTab);
            await h.WaitForDiffAsync(unstaged: true);
            Assert.True(h.UnstagedTab.IsChecked);
        }

        [AvaloniaFact]
        public async Task TabsHiddenInSplitLayout()
        {
            using var repo = Fixtures.WithPartialFile();
            using var h = await WorkingCopyHarness.OpenAsync(repo);

            h.Select("f.txt");
            await h.WaitForDiffAsync(unstaged: true);

            Assert.False(h.DiffTabs.IsEffectivelyVisible);
        }

        [AvaloniaFact]
        public async Task TabsHiddenForConflict()
        {
            using var repo = Fixtures.WithConflict();
            using var h = await WorkingCopyHarness.OpenAsync(repo, WorkingCopyLayout.Single);

            // the first conflict is selected on load: its detail is the conflict panel, not a diff
            await h.WaitForRefreshAsync(() => h.Vm.DetailContext is SourceGit.ViewModels.Conflict, "the conflict detail");
            Assert.False(h.DiffTabs.IsEffectivelyVisible);
        }

        [AvaloniaFact]
        public async Task AutoSwitchWhenLastUnstagedHunkStaged()
        {
            using var repo = Fixtures.WithPartialFile();
            using var h = await WorkingCopyHarness.OpenAsync(repo, WorkingCopyLayout.Single);
            h.Select("f.txt");
            await h.WaitForDiffAsync(unstaged: true);

            repo.Git("add", "f.txt"); // the last unstaged hunk is staged: only the Staged tab has content left
            await h.RefreshNowAsync();
            await h.WaitForDiffAsync(unstaged: false);

            Assert.True(h.StagedTab.IsChecked);
            Assert.False(h.UnstagedTab.IsEnabled);
            Assert.False(h.Vm.DiffSideIsUnstaged);
        }

        [AvaloniaFact]
        public async Task LineStagingInUnstagedTab()
        {
            using var repo = Partial();
            using var h = await WorkingCopyHarness.OpenAsync(repo, WorkingCopyLayout.Single);
            h.Select("f.txt");
            await h.WaitForDiffAsync(unstaged: true);
            var diff = DiffHarness.Over(h);
            var worktree = repo.Read("f.txt");

            diff.Click(diff.IndexOf("+u30"));
            Assert.True(diff.Popup.IsVisible);
            Assert.Equal(Text("Hunk.StageLine"), DiffHarness.LabelOf(diff.BtnStage).Trim());
            Assert.Equal(Text("Hunk.DiscardLine"), DiffHarness.LabelOf(diff.BtnDiscard).Trim());

            diff.ClickButton(diff.BtnStage);
            await diff.WaitForActionAsync("Undo.Name.StageLines");

            var index = repo.Git("show", ":f.txt").Split('\n');
            Assert.Contains("u30", index);
            Assert.DoesNotContain("u34", index);              // the other unstaged change was not touched
            Assert.Contains("staged edit", index);            // the previously staged line stays staged
            Assert.Equal(worktree, repo.Read("f.txt"));        // work tree untouched
        }

        [AvaloniaFact]
        public async Task LineUnstagingInStagedTab()
        {
            using var repo = Partial();
            repo.Git("add", "f.txt"); // everything staged; the staged diff has the line 2, 30 and 34 changes
            using var h = await WorkingCopyHarness.OpenAsync(repo, WorkingCopyLayout.Single);
            h.Select("f.txt");
            await h.WaitForDiffAsync(unstaged: false);
            var diff = DiffHarness.Over(h);

            diff.Click(diff.IndexOf("+u30"));
            Assert.True(diff.Popup.IsVisible);
            Assert.Equal(Text("Hunk.UnstageLine"), DiffHarness.LabelOf(diff.BtnUnstage).Trim());

            diff.ClickButton(diff.BtnUnstage);
            await diff.WaitForActionAsync("Undo.Name.UnstageLines");

            var index = repo.Git("show", ":f.txt").Split('\n');
            Assert.DoesNotContain("u30", index);   // exactly that line left the index
            Assert.Contains("u34", index);
            Assert.Contains("staged edit", index);
        }
    }
}
