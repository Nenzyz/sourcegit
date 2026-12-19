using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using SourceGit.Models;
using Xunit;
using RepositoryVm = SourceGit.ViewModels.Repository;
using WorkingCopyVm = SourceGit.ViewModels.WorkingCopy;

namespace SourceGit.Tests.Wct
{
    [Collection("FileSort")]
    public class WorkingCopyToggleTests : IDisposable
    {
        private readonly TempRepo _repo = new();
        private readonly RepositoryVm _vm;
        private readonly WorkingCopyVm _wc;
        private readonly WorkingCopyLayout _oldLayout;

        public WorkingCopyToggleTests()
        {
            _oldLayout = SourceGit.ViewModels.Preferences.Instance.WorkingCopyLayout;
            _repo.Write("a.txt", "a1\n");
            _repo.Write("d/b.txt", "b1\n");
            _repo.Write("d/c.txt", "c1\n");
            _repo.Git("add", "-A");
            _repo.Git("commit", "-q", "-m", "init");
            _vm = new RepositoryVm(false, _repo.Path, _repo.GitDir);
            _wc = new WorkingCopyVm(_vm);
        }

        public void Dispose()
        {
            _wc.Detach();
            SourceGit.ViewModels.Preferences.Instance.WorkingCopyLayout = _oldLayout;
            _ = _vm.UndoStack.CloseAsync();
            _repo.Dispose();
        }

        private void Refresh()
        {
            var changes = new SourceGit.Commands.QueryLocalChanges(_repo.Path, true, false).GetResultAsync().GetAwaiter().GetResult();
            changes.Sort((l, r) => FileSort.CompareChangePaths(l.Path, r.Path));
            _wc.SetData(changes);
        }

        private Change Row(string path) => _wc.VisibleAll.Single(x => x.Path == path);

        // Git() trims stdout, which eats the leading blank of " M"; derive XY from the two diffs instead.
        private string Porcelain(string path)
        {
            var idx = _repo.Git("diff", "--cached", "--name-only", "--", path).Length > 0 ? "M" : " ";
            var wt = _repo.Git("diff", "--name-only", "--", path).Length > 0 ? "M" : " ";
            return idx + wt;
        }

        private int UndoDepth()
        {
            var n = 0;
            var stack = _vm.UndoStack;
            // Depth probe through the public surface: one CanUndo per recorded entry.
            while (stack.CanUndo && n < 40)
            {
                stack.UndoAsync().GetAwaiter().GetResult();
                n++;
            }
            return n;
        }

        [Fact]
        public async Task UnstagedToStaged()
        {
            _repo.Write("a.txt", "a2\n");
            Refresh();
            await _wc.ToggleStagingAsync(new List<Change> { Row("a.txt") });
            Assert.Equal("M ", Porcelain("a.txt"));
        }

        [Fact]
        public async Task StagedToUnstaged()
        {
            _repo.Write("a.txt", "a2\n");
            _repo.Git("add", "a.txt");
            Refresh();
            await _wc.ToggleStagingAsync(new List<Change> { Row("a.txt") });
            Assert.Equal(" M", Porcelain("a.txt"));
        }

        [Fact]
        public async Task PartialStagesRest()
        {
            _repo.Write("a.txt", "a2\n");
            _repo.Git("add", "a.txt");
            _repo.Write("a.txt", "a3\n");
            Refresh();
            Assert.Equal("MM", Porcelain("a.txt"));
            await _wc.ToggleStagingAsync(new List<Change> { Row("a.txt") });
            Assert.Equal("M ", Porcelain("a.txt"));
        }

        [Fact]
        public async Task FolderPartialStagesAll()
        {
            _repo.Write("d/b.txt", "b2\n");
            _repo.Git("add", "d/b.txt");
            _repo.Write("d/c.txt", "c2\n");
            Refresh();
            var nodes = SourceGit.ViewModels.ChangeTreeNode.Build(_wc.VisibleAll, new HashSet<string>(), false);
            await _wc.ToggleFolderAsync(nodes.Single(n => n.IsFolder));
            Assert.Equal("M ", Porcelain("d/b.txt"));
            Assert.Equal("M ", Porcelain("d/c.txt"));
        }

        [Fact]
        public async Task FolderAllStagedUnstagesAll()
        {
            _repo.Write("d/b.txt", "b2\n");
            _repo.Write("d/c.txt", "c2\n");
            _repo.Git("add", "d");
            Refresh();
            var nodes = SourceGit.ViewModels.ChangeTreeNode.Build(_wc.VisibleAll, new HashSet<string>(), false);
            await _wc.ToggleFolderAsync(nodes.Single(n => n.IsFolder));
            Assert.Equal(" M", Porcelain("d/b.txt"));
            Assert.Equal(" M", Porcelain("d/c.txt"));
        }

        [Fact]
        public async Task MultiSelectionStagesWhenAnyRowIsNotStaged()
        {
            _repo.Write("a.txt", "a2\n");
            _repo.Git("add", "a.txt");          // a: staged
            _repo.Write("d/b.txt", "b2\n");     // b: unstaged
            Refresh();

            // mixed selection: stage, whatever the row order
            await _wc.ToggleStagingAsync(new List<Change> { Row("a.txt"), Row("d/b.txt") });
            Assert.Equal("M ", Porcelain("a.txt"));
            Assert.Equal("M ", Porcelain("d/b.txt"));

            Refresh();
            // everything staged: unstage both
            await _wc.ToggleStagingAsync(new List<Change> { Row("a.txt"), Row("d/b.txt") });
            Assert.Equal(" M", Porcelain("a.txt"));
            Assert.Equal(" M", Porcelain("d/b.txt"));
        }

        [Fact]
        public async Task ConflictedSkipped()
        {
            using var r = new TempRepo();
            r.MakeMergeConflict("c.txt");
            var vm = new RepositoryVm(false, r.Path, r.GitDir);
            var wc = new WorkingCopyVm(vm);
            var changes = await new SourceGit.Commands.QueryLocalChanges(r.Path, true, false).GetResultAsync();
            wc.SetData(changes);
            var conflict = wc.VisibleAll.Single(x => x.IsConflicted);

            await wc.ToggleStagingAsync(new List<Change> { conflict });

            Assert.StartsWith("UU", r.Git("status", "--porcelain"));
            Assert.False(vm.UndoStack.CanUndo);
            await vm.UndoStack.CloseAsync();
        }

        [Fact]
        public async Task EachToggleIsOneUndoEntry()
        {
            _repo.Write("a.txt", "a2\n");
            Refresh();
            await _wc.ToggleStagingAsync(new List<Change> { Row("a.txt") });
            Assert.Equal("a.txt", _repo.Git("diff", "--cached", "--name-only"));

            Refresh();
            await _wc.ToggleStagingAsync(new List<Change> { Row("a.txt") });
            Assert.Equal(string.Empty, _repo.Git("diff", "--cached", "--name-only"));

            // two toggles => exactly two undo entries
            Assert.True(await _vm.UndoStack.UndoAsync());
            Assert.Equal("a.txt", _repo.Git("diff", "--cached", "--name-only"));
            Assert.True(await _vm.UndoStack.UndoAsync());
            Assert.Equal(string.Empty, _repo.Git("diff", "--cached", "--name-only"));
            Assert.False(_vm.UndoStack.CanUndo);
        }

        [Fact]
        public async Task PartialToggleIsOneUndoEntry()
        {
            _repo.Write("a.txt", "a2\n");
            _repo.Git("add", "a.txt");
            _repo.Write("a.txt", "a3\n");
            Refresh();
            await _wc.ToggleStagingAsync(new List<Change> { Row("a.txt") });
            Assert.Equal(1, UndoDepth());
        }

        [Fact]
        public void SelectionTranslationSplitToSingle()
        {
            _repo.Write("a.txt", "a2\n");
            _repo.Git("add", "a.txt");
            _repo.Write("d/b.txt", "b2\n");
            Refresh();
            _wc.Attach();
            SourceGit.ViewModels.Preferences.Instance.WorkingCopyLayout = WorkingCopyLayout.Split;
            Assert.False(_wc.IsSingleList);

            _wc.SelectedStaged = new(new List<Change> { _wc.VisibleStaged.Single(x => x.Path == "a.txt") });
            SourceGit.ViewModels.Preferences.Instance.WorkingCopyLayout = WorkingCopyLayout.Single;

            Assert.True(_wc.IsSingleList);
            Assert.Equal(new[] { "a.txt" }, _wc.SelectedAll.Changes.Select(x => x.Path).ToArray());
        }

        [Fact]
        public void SelectionTranslationSingleToSplit()
        {
            _repo.Write("a.txt", "a2\n");
            _repo.Git("add", "a.txt");              // staged only
            _repo.Write("d/b.txt", "b2\n");         // unstaged only
            Refresh();
            SourceGit.ViewModels.Preferences.Instance.WorkingCopyLayout = WorkingCopyLayout.Single;
            _wc.Attach();
            Assert.True(_wc.IsSingleList);

            _wc.SelectedAll = new(new List<Change> { Row("a.txt"), Row("d/b.txt") });
            SourceGit.ViewModels.Preferences.Instance.WorkingCopyLayout = WorkingCopyLayout.Split;

            Assert.False(_wc.IsSingleList);
            // Split keeps a single-list selection: Unstaged wins when mixed
            Assert.Equal(new[] { "d/b.txt" }, _wc.SelectedUnstaged.Changes.Select(x => x.Path).ToArray());
            Assert.Empty(_wc.SelectedStaged.Changes);
        }

        [Fact]
        public void DefaultTabFollowsT1()
        {
            _repo.Write("a.txt", "a2\n");
            _repo.Git("add", "a.txt");              // staged
            _repo.Write("d/b.txt", "b2\n");         // unstaged
            _repo.Write("d/c.txt", "c2\n");
            _repo.Git("add", "d/c.txt");
            _repo.Write("d/c.txt", "c3\n");         // partial
            SourceGit.ViewModels.Preferences.Instance.WorkingCopyLayout = WorkingCopyLayout.Single;
            _wc.Attach();
            Refresh();

            _wc.SelectedAll = new(new List<Change> { Row("a.txt") });
            Assert.False(_wc.DiffSideIsUnstaged);
            Assert.True(_wc.CanShowStagedTab);
            Assert.False(_wc.CanShowUnstagedTab);

            _wc.SelectedAll = new(new List<Change> { Row("d/b.txt") });
            Assert.True(_wc.DiffSideIsUnstaged);
            Assert.False(_wc.CanShowStagedTab);

            _wc.SelectedAll = new(new List<Change> { Row("d/c.txt") });
            Assert.True(_wc.DiffSideIsUnstaged);
            Assert.True(_wc.CanShowStagedTab);
            Assert.True(_wc.CanShowUnstagedTab);
        }

        [Fact]
        public async Task AutoSwitchAfterStagingLastUnstagedHunk()
        {
            _repo.Write("a.txt", "a2\n");
            _repo.Git("add", "a.txt");
            _repo.Write("a.txt", "a3\n");           // partial, unstaged tab
            SourceGit.ViewModels.Preferences.Instance.WorkingCopyLayout = WorkingCopyLayout.Single;
            _wc.Attach();
            Refresh();
            _wc.SelectedAll = new(new List<Change> { Row("a.txt") });
            Assert.True(_wc.DiffSideIsUnstaged);

            _repo.Git("add", "a.txt");              // last unstaged hunk staged => now Staged only
            Refresh();

            Assert.False(_wc.DiffSideIsUnstaged);   // T2
            Assert.Equal("a.txt", _wc.SelectedAll.Changes.Single().Path); // selection kept by path
            await Task.CompletedTask;
        }
    }
}
