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

            // Merge conflict in progress: P2 snapshots record the unmerged entries, so capture now succeeds.
            repo.Git("checkout", "-q", "-b", "other");
            repo.Write("a.txt", "other");
            repo.Commit("other");
            repo.Git("checkout", "-q", "main");
            repo.Write("a.txt", "main");
            repo.Commit("main");
            Assert.ThrowsAny<System.Exception>(() => repo.Git("merge", "other"));
            var duringConflict = await DiscardAction.CaptureAllAsync(repo.Path, "Discard all", true, true, false);
            Assert.NotNull(duringConflict);
            await duringConflict.ReleaseAsync(repo.Path);
            var conflictedChange = await DiscardAction.CaptureChangesAsync(repo.Path, "Discard",
                new List<Change> { new Change { Path = "a.txt", WorkTree = ChangeState.Conflicted } });
            Assert.NotNull(conflictedChange);
            await conflictedChange.ReleaseAsync(repo.Path);

            // Nothing is left pinned once the captures are released.
            Assert.Equal(string.Empty, repo.Git("for-each-ref", "refs/sourcegit/undo/"));
        }

        [Fact]
        public async Task DiscardOfStagedRenameAndStagedDeleteStillCreatesEntryAndUndoRestores()
        {
            using var repo = new TempRepo();
            repo.Write("old.txt", "old content line one\nline two\nline three\n");
            repo.Write("del.txt", "to delete");
            repo.Commit();
            repo.Git("mv", "old.txt", "new.txt");
            repo.Git("rm", "-q", "del.txt");
            var changes = new List<Change>
            {
                new Change { Path = "new.txt", OriginalPath = "old.txt", Index = ChangeState.Renamed },
                new Change { Path = "del.txt", Index = ChangeState.Deleted },
            };

            var action = await DiscardAction.CaptureChangesAsync(repo.Path, "Discard 2", changes);
            Assert.NotNull(action);

            await SourceGit.Commands.Discard.ChangesAsync(repo.Path, changes, null); // the real discard

            Assert.True(await action.UndoAsync(new TestUndoContext(repo.Path)));
            Assert.True(repo.Exists("new.txt"));
            Assert.False(repo.Exists("old.txt"));
            Assert.False(repo.Exists("del.txt"));
            var staged = repo.Git("diff", "--cached", "--name-status");
            Assert.Contains("del.txt", staged);
            Assert.Contains("new.txt", staged);
        }

        [Fact]
        public async Task RedoDiscardAllRunsTheDiscardAgain()
        {
            using var repo = new TempRepo();
            repo.Write("a.txt", "1");
            repo.Commit();
            repo.Write("a.txt", "edit");
            repo.Write("u.txt", "untracked");
            var action = await DiscardAction.CaptureAllAsync(repo.Path, "Discard all", true, true, false);
            var ctx = new TestUndoContext(repo.Path);

            await SourceGit.Commands.Discard.AllAsync(repo.Path, true, true, false, null);
            Assert.True(await action.UndoAsync(ctx));
            Assert.Equal("edit", repo.Read("a.txt"));

            Assert.True(await action.RedoAsync(ctx));
            Assert.Equal("1", repo.Read("a.txt"));
            Assert.False(repo.Exists("u.txt"));
        }

        [Fact]
        public async Task RedoReportsFailureForAllAndChangesModes()
        {
            using var repo = new TempRepo();
            repo.Write("a.txt", "1");
            repo.Commit();
            repo.Write("a.txt", "edit");
            var all = await DiscardAction.CaptureAllAsync(repo.Path, "all", true, true, false);
            var changes = await DiscardAction.CaptureChangesAsync(repo.Path, "ch",
                new List<Change> { new Change { Path = "a.txt", WorkTree = ChangeState.Modified } });
            Assert.NotNull(all);
            Assert.NotNull(changes);

            // a repository path that does not exist: git cannot run, so redo must not claim success
            var broken = new TestUndoContext(Path.Combine(repo.Path, "no-such-dir"));
            Assert.False(await all.RedoAsync(broken));
            Assert.False(await changes.RedoAsync(broken));
        }

        [Fact]
        public async Task CaptureHunkReturnsNullOnIoError()
        {
            using var repo = new TempRepo();
            repo.Write("a.txt", "1");
            repo.Commit();
            repo.Write("a.txt", "2");
            Assert.Null(await DiscardAction.CaptureHunkAsync(repo.Path, "hunk", "a.txt", Path.Combine(repo.Path, "missing.patch")));
            Assert.Equal(string.Empty, repo.Git("for-each-ref", "refs/sourcegit/undo/"));
        }

        [Fact]
        public async Task DiscardOfUnstagedDeletedTrackedFileIsUndoable()
        {
            using var repo = new TempRepo();
            repo.Write("a.txt", "content");
            repo.Commit();
            File.Delete(Path.Combine(repo.Path, "a.txt")); // deleted in the worktree only
            var changes = new List<Change> { new Change { Path = "a.txt", WorkTree = ChangeState.Deleted } };

            var action = await DiscardAction.CaptureChangesAsync(repo.Path, "Discard", changes);
            Assert.NotNull(action);
            await SourceGit.Commands.Discard.ChangesAsync(repo.Path, changes, null);
            Assert.Equal("content", repo.Read("a.txt"));

            var ctx = new TestUndoContext(repo.Path);
            Assert.True(await action.UndoAsync(ctx));
            Assert.False(repo.Exists("a.txt")); // undo re-deletes it
            Assert.True(await action.RedoAsync(ctx));
            Assert.Equal("content", repo.Read("a.txt"));
        }

        [Fact]
        public async Task MixedDiscardOfDeletedModifiedAndUntrackedUndoesAll()
        {
            using var repo = new TempRepo();
            repo.Write("del.txt", "d");
            repo.Write("mod.txt", "m");
            repo.Write("dir/in.txt", "i");
            repo.Commit();
            File.Delete(Path.Combine(repo.Path, "del.txt"));
            repo.Write("mod.txt", "m-edit");
            repo.Write("new.txt", "n");
            var changes = new List<Change>
            {
                new Change { Path = "del.txt", WorkTree = ChangeState.Deleted },
                new Change { Path = "mod.txt", WorkTree = ChangeState.Modified },
                new Change { Path = "new.txt", WorkTree = ChangeState.Untracked },
                new Change { Path = "dir", WorkTree = ChangeState.Modified }, // a tracked directory path
            };

            var action = await DiscardAction.CaptureChangesAsync(repo.Path, "Discard", changes);
            Assert.NotNull(action);
            await SourceGit.Commands.Discard.ChangesAsync(repo.Path, changes, null);
            Assert.True(repo.Exists("del.txt"));

            Assert.True(await action.UndoAsync(new TestUndoContext(repo.Path)));
            Assert.False(repo.Exists("del.txt"));
            Assert.Equal("m-edit", repo.Read("mod.txt"));
            Assert.Equal("n", repo.Read("new.txt"));
        }

        [Fact]
        public async Task IndexFileNamesContainFilesAndAncestorDirectories()
        {
            using var repo = new TempRepo();
            repo.Write("dir/sub/x.txt", "x");
            repo.Write("top.txt", "t");
            repo.Commit();
            var names = await new SourceGit.Commands.QueryIndexFileNames(repo.Path).GetResultAsync();
            Assert.Contains("top.txt", names);
            Assert.Contains("dir/sub/x.txt", names);
            Assert.Contains("dir/sub", names);
            Assert.Contains("dir", names);
            Assert.DoesNotContain("nope", names);
        }
    }
}
