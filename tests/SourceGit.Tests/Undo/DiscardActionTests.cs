using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using SourceGit.Models;
using SourceGit.ViewModels.Undo;
using Xunit;

namespace SourceGit.Tests.Undo
{
    public class DiscardActionTests
    {
        [Fact]
        public async Task UndoDiscardOfFilesRestoresThem()
        {
            using var repo = new TempRepo();
            repo.Write("a.txt", "1");
            repo.Commit();
            repo.Write("a.txt", "local edit");
            repo.Write("n.txt", "new file");
            var changes = new List<Change>
            {
                new Change { Path = "a.txt", WorkTree = ChangeState.Modified },
                new Change { Path = "n.txt", WorkTree = ChangeState.Untracked },
            };

            var action = await DiscardAction.CaptureChangesAsync(repo.Path, "Discard 2", changes);
            Assert.NotNull(action);
            await SourceGit.Commands.Discard.ChangesAsync(repo.Path, changes, null);
            Assert.Equal("1", repo.Read("a.txt"));
            Assert.False(repo.Exists("n.txt"));

            var ctx = new TestUndoContext(repo.Path);
            Assert.True(await action.UndoAsync(ctx));
            Assert.Equal("local edit", repo.Read("a.txt"));
            Assert.Equal("new file", repo.Read("n.txt"));

            Assert.True(await action.RedoAsync(ctx));
            Assert.Equal("1", repo.Read("a.txt"));
            Assert.False(repo.Exists("n.txt"));
        }

        [Fact]
        public async Task UndoDiscardAllRestoresIndexAndWorktree()
        {
            using var repo = new TempRepo();
            repo.Write("a.txt", "1");
            repo.Commit();
            repo.Write("a.txt", "staged");
            repo.Git("add", "a.txt");
            repo.Write("u.txt", "untracked");

            var action = await DiscardAction.CaptureAllAsync(repo.Path, "Discard all", true, true, false);
            Assert.NotNull(action);
            await SourceGit.Commands.Discard.AllAsync(repo.Path, true, true, false, null);
            Assert.Equal("1", repo.Read("a.txt"));

            Assert.True(await action.UndoAsync(new TestUndoContext(repo.Path)));
            Assert.Equal("staged", repo.Read("a.txt"));
            Assert.Equal("a.txt", repo.Git("diff", "--cached", "--name-only"));
            Assert.Equal("untracked", repo.Read("u.txt"));
        }

        [Fact]
        public async Task UndoDiscardHunkRestoresAndRedoReapplies()
        {
            using var repo = new TempRepo();
            repo.Write("a.txt", "l1\nl2\nl3\n");
            repo.Commit();
            repo.Write("a.txt", "l1\nCHANGED\nl3\n");
            var patch = Path.Combine(repo.Path, "..", Path.GetRandomFileName());
            File.WriteAllText(patch, repo.Git("diff", "a.txt") + "\n");

            var action = await DiscardAction.CaptureHunkAsync(repo.Path, "Discard hunk", "a.txt", patch);
            Assert.NotNull(action);
            repo.Git("apply", "--reverse", patch);
            File.Delete(patch);
            Assert.Equal("l1\nl2\nl3\n", repo.Read("a.txt"));

            var ctx = new TestUndoContext(repo.Path);
            Assert.True(await action.UndoAsync(ctx));
            Assert.Equal("l1\nCHANGED\nl3\n", repo.Read("a.txt"));
            Assert.True(await action.RedoAsync(ctx));
            Assert.Equal("l1\nl2\nl3\n", repo.Read("a.txt"));
        }

        [Fact]
        public async Task ReleaseRemovesSnapshotRefs()
        {
            using var repo = new TempRepo();
            repo.Write("a.txt", "1");
            repo.Commit();
            repo.Write("a.txt", "2");
            var action = await DiscardAction.CaptureAllAsync(repo.Path, "x", true, false, false);
            Assert.NotNull(action);
            Assert.NotEqual(string.Empty, repo.Git("for-each-ref", "refs/sourcegit/undo/"));
            await action.ReleaseAsync(repo.Path);
            Assert.Equal(string.Empty, repo.Git("for-each-ref", "refs/sourcegit/undo/"));
        }

        [Fact]
        public async Task CaptureReturnsNullWhenSnapshotIsImpossible()
        {
            using var repo = new TempRepo();
            repo.Write("a.txt", "base");
            repo.Commit("base");

            // Empty change list and a path that exists nowhere: no snapshot, so no undo entry.
            Assert.Null(await DiscardAction.CaptureChangesAsync(repo.Path, "Discard", new List<Change>()));
            Assert.Null(await DiscardAction.CaptureChangesAsync(repo.Path, "Discard",
                new List<Change> { new Change { Path = "missing.txt", WorkTree = ChangeState.Modified } }));

            // Hunk capture of an absent path.
            var patch = Path.Combine(repo.Path, "..", Path.GetRandomFileName());
            File.WriteAllText(patch, "irrelevant\n");
            Assert.Null(await DiscardAction.CaptureHunkAsync(repo.Path, "Discard hunk", "missing.txt", patch));
            File.Delete(patch);

            // Merge conflict in progress: the index cannot be written as a tree.
            repo.Git("checkout", "-q", "-b", "other");
            repo.Write("a.txt", "other");
            repo.Commit("other");
            repo.Git("checkout", "-q", "main");
            repo.Write("a.txt", "main");
            repo.Commit("main");
            Assert.ThrowsAny<System.Exception>(() => repo.Git("merge", "other"));
            Assert.Null(await DiscardAction.CaptureAllAsync(repo.Path, "Discard all", true, true, false));
            Assert.Null(await DiscardAction.CaptureChangesAsync(repo.Path, "Discard",
                new List<Change> { new Change { Path = "a.txt", WorkTree = ChangeState.Conflicted } }));

            // Nothing was pinned by the failed captures.
            Assert.Equal(string.Empty, repo.Git("for-each-ref", "refs/sourcegit/undo/"));
        }
    }
}
