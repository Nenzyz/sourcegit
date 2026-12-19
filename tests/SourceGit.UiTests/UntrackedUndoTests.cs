using System.IO;
using System.Linq;
using Avalonia.Headless.XUnit;
using SourceGit.Tests;
using Xunit;

namespace SourceGit.UiTests
{
    /// <summary>Stage / unstage of untracked files followed by ⌘Z / ⇧⌘Z must never lose a file or its content.</summary>
    public class UntrackedUndoTests
    {
        private static async System.Threading.Tasks.Task UndoAsync(WorkingCopyHarness h, bool redo = false)
        {
            await DiffHarness.UntilAsync(() => !h.RepoVm.UndoStack.IsBusy && (redo ? h.RepoVm.UndoStack.CanRedo : h.RepoVm.UndoStack.CanUndo), "an undo entry");
            Assert.True(redo ? await h.RepoVm.UndoStack.RedoAsync() : await h.RepoVm.UndoStack.UndoAsync());
            h.Pump();
            await h.RefreshNowAsync();
        }

        [AvaloniaFact]
        public async System.Threading.Tasks.Task StageUntrackedUndoRedoUnstageUndoKeepsFiles()
        {
            using var repo = new TempRepo();
            repo.Write("seed.txt", "s\n");
            repo.Commit("base");
            repo.Write("m.txt", "m\n");
            repo.Commit("m");
            repo.Write("m.txt", "m2\n");
            repo.Write("new.txt", "hello\n");
            repo.Write("d/sub.txt", "deep\n");
            File.WriteAllBytes(Path.Combine(repo.Path, "b.bin"), new byte[] { 0, 1, 2, 0, 255 });
            repo.Write("empty.txt", "");
            using var h = await WorkingCopyHarness.OpenAsync(repo);

            void AssertDisk()
            {
                Assert.Equal("hello\n", repo.Read("new.txt"));
                Assert.Equal("deep\n", repo.Read("d/sub.txt"));
                Assert.Equal("m2\n", repo.Read("m.txt"));
                Assert.Equal(new byte[] { 0, 1, 2, 0, 255 }, File.ReadAllBytes(Path.Combine(repo.Path, "b.bin")));
                Assert.True(File.Exists(Path.Combine(repo.Path, "empty.txt")));
            }

            var all = h.Vm.Unstaged.ToList();
            Assert.Equal(5, all.Count);
            await h.Vm.StageChangesAsync(all, null);
            await h.RefreshNowAsync();
            Assert.Equal(5, h.StagedPaths().Length);

            await UndoAsync(h);
            AssertDisk();
            Assert.Empty(h.StagedPaths());
            Assert.Equal(5, h.Vm.Unstaged.Count);

            await UndoAsync(h, redo: true);
            AssertDisk();
            Assert.Equal(5, h.StagedPaths().Length);
            Assert.Equal("hello\n", repo.Git("show", ":new.txt") + "\n");

            await h.Vm.UnstageChangesAsync(h.Vm.Staged.ToList(), null);
            await h.RefreshNowAsync();
            Assert.Empty(h.StagedPaths());

            await UndoAsync(h);
            AssertDisk();
            Assert.Equal(5, h.StagedPaths().Length);
            Assert.Equal("deep", repo.Git("show", ":d/sub.txt"));
        }

        [AvaloniaTheory]
        [InlineData(false)]
        [InlineData(true)]
        public async System.Threading.Tasks.Task UnstagedAddedFileStaysListedAsUntracked(bool single)
        {
            using var repo = new TempRepo();
            repo.Write("seed.txt", "s\n");
            repo.Commit("base");
            repo.Write("new.txt", "hello\n");
            repo.Git("add", "new.txt");
            using var h = await WorkingCopyHarness.OpenAsync(repo, single ? SourceGit.Models.WorkingCopyLayout.Single : SourceGit.Models.WorkingCopyLayout.Split);
            Assert.Single(h.Vm.Staged);

            await h.Vm.UnstageChangesAsync(h.Vm.Staged.ToList(), null);
            await h.RefreshNowAsync();
            Assert.Empty(h.StagedPaths());
            Assert.Equal("hello\n", repo.Read("new.txt"));
            Assert.Contains(h.Vm.Unstaged, c => c.Path == "new.txt" && c.WorkTree == SourceGit.Models.ChangeState.Untracked);
        }
    }
}
