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
    public class IntentToAddTests : IDisposable
    {
        private readonly TempRepo _repo = new();
        private readonly RepositoryVm _vm;
        private readonly WorkingCopyVm _wc;

        public IntentToAddTests()
        {
            _repo.Write("seed.txt", "s\n");
            _repo.Write("gone.txt", "g\n");
            _repo.Git("add", "-A");
            _repo.Git("commit", "-q", "-m", "init");
            _vm = new RepositoryVm(false, _repo.Path, _repo.GitDir);
            _wc = new WorkingCopyVm(_vm);
        }

        public void Dispose()
        {
            _wc.Detach();
            _ = _vm.UndoStack.CloseAsync();
            _repo.Dispose();
        }

        private async Task<List<Change>> QueryAsync(bool includeUntracked = true)
            => await new SourceGit.Commands.QueryLocalChanges(_repo.Path, includeUntracked, false).GetResultAsync();

        private async Task RefreshAsync()
        {
            var changes = await QueryAsync(_vm.IncludeUntracked);
            changes.Sort((l, r) => FileSort.CompareChangePaths(l.Path, r.Path));
            _wc.SetData(changes);
        }

        private Change Row(string path) => _wc.VisibleAll.Single(x => x.Path == path);

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public async Task ParserStatesForEveryAddedFlavor(bool includeUntracked)
        {
            _repo.Write("n-empty.txt", "");
            _repo.Write("n-full.txt", "full\n");
            _repo.Write("staged.txt", "x\n");
            _repo.Write("staged-mod.txt", "x\n");
            _repo.Write("staged-del.txt", "x\n");
            _repo.Write("untracked.txt", "u\n");
            _repo.Git("add", "-N", "n-empty.txt", "n-full.txt");
            _repo.Git("add", "staged.txt", "staged-mod.txt", "staged-del.txt");
            _repo.Write("staged-mod.txt", "y\n");
            System.IO.File.Delete(System.IO.Path.Combine(_repo.Path, "staged-del.txt"));

            var list = await QueryAsync(includeUntracked);
            Change Get(string p) => list.SingleOrDefault(c => c.Path == p);

            foreach (var p in new[] { "n-empty.txt", "n-full.txt" })
            {
                Assert.Equal(ChangeState.None, Get(p).Index);
                Assert.Equal(ChangeState.Untracked, Get(p).WorkTree);
            }

            Assert.Equal(ChangeState.Added, Get("staged.txt").Index);
            Assert.Equal(ChangeState.None, Get("staged.txt").WorkTree);
            Assert.Equal(ChangeState.Added, Get("staged-mod.txt").Index);
            Assert.Equal(ChangeState.Modified, Get("staged-mod.txt").WorkTree);
            Assert.Equal(ChangeState.Added, Get("staged-del.txt").Index);
            Assert.Equal(ChangeState.Deleted, Get("staged-del.txt").WorkTree);

            if (includeUntracked)
                Assert.Equal(ChangeState.Untracked, Get("untracked.txt").WorkTree);
            else
                Assert.Null(Get("untracked.txt"));
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task StageUnstageUndoRedoCycleNeverVanishes(bool includeUntracked)
        {
            _repo.Write("new.txt", "hello\n");
            _repo.Git("add", "-N", "new.txt");
            _vm.IncludeUntracked = includeUntracked;
            await RefreshAsync();
            Assert.Equal(ChangeState.Untracked, Row("new.txt").WorkTree);

            await _wc.ToggleStagingAsync(new List<Change> { Row("new.txt") });
            await RefreshAsync();
            Assert.Equal(ChangeState.Added, Row("new.txt").Index);

            await _wc.ToggleStagingAsync(new List<Change> { Row("new.txt") });
            Assert.True(_vm.IncludeUntracked);
            await RefreshAsync();
            Assert.Equal(ChangeState.Untracked, Row("new.txt").WorkTree);
            Assert.Equal(ChangeState.None, Row("new.txt").Index);

            Assert.True(await _vm.UndoStack.UndoAsync());
            await RefreshAsync();
            Assert.Equal(ChangeState.Added, Row("new.txt").Index);

            Assert.True(await _vm.UndoStack.RedoAsync());
            await RefreshAsync();
            Assert.Equal(ChangeState.Untracked, Row("new.txt").WorkTree);
            Assert.Equal("hello\n", _repo.Read("new.txt"));
        }
    }
}
