using System.Threading.Tasks;
using SourceGit.ViewModels.Undo;
using Xunit;
using Snap = SourceGit.Commands.WorkingTreeSnapshot;

namespace SourceGit.Tests.Undo
{
    public class StashActionTests
    {
        private static TempRepo Dirty()
        {
            var repo = new TempRepo();
            repo.Write("a.txt", "1");
            repo.Commit();
            repo.Write("a.txt", "work");
            repo.Write("u.txt", "untracked");
            return repo;
        }

        [Fact]
        public async Task UndoStashSaveRestoresChangesAndDropsStash()
        {
            using var repo = Dirty();
            var before = await Snap.CaptureAsync(repo.Path, null, false);
            repo.Git("stash", "push", "--include-untracked", "-m", "wip");
            var stash = (await StashHelper.ListAsync(repo.Path))[0];
            var after = await Snap.CaptureAsync(repo.Path, null, false);

            var action = new StashSaveAction("Stash", before, after, stash.SHA, stash.Message);
            var ctx = new TestUndoContext(repo.Path);

            Assert.True(await action.UndoAsync(ctx));
            Assert.Equal("work", repo.Read("a.txt"));
            Assert.Equal("untracked", repo.Read("u.txt"));
            Assert.Empty(await StashHelper.ListAsync(repo.Path));

            Assert.True(await action.RedoAsync(ctx));
            Assert.Equal("1", repo.Read("a.txt"));
            Assert.False(repo.Exists("u.txt"));
            Assert.Equal(stash.SHA, (await StashHelper.ListAsync(repo.Path))[0].SHA);
        }

        [Fact]
        public async Task UndoStashSaveWithKeepIndexWorks()
        {
            using var repo = Dirty();
            repo.Git("add", "a.txt");
            var before = await Snap.CaptureAsync(repo.Path, null, false);
            repo.Git("stash", "push", "--keep-index", "-m", "keep");
            var stash = (await StashHelper.ListAsync(repo.Path))[0];
            var after = await Snap.CaptureAsync(repo.Path, null, false);

            var action = new StashSaveAction("Stash", before, after, stash.SHA, stash.Message);
            Assert.True(await action.UndoAsync(new TestUndoContext(repo.Path)));
            Assert.Equal("work", repo.Read("a.txt"));
            Assert.Empty(await StashHelper.ListAsync(repo.Path));
        }

        [Fact]
        public async Task UndoStashSaveReportsFailureWhenStashIsGone()
        {
            using var repo = Dirty();
            var before = await Snap.CaptureAsync(repo.Path, null, false);
            repo.Git("stash", "push", "-m", "wip");
            var stash = (await StashHelper.ListAsync(repo.Path))[0];
            var after = await Snap.CaptureAsync(repo.Path, null, false);
            repo.Git("stash", "drop", "-q");

            var action = new StashSaveAction("Stash", before, after, stash.SHA, stash.Message);
            Assert.False(await action.UndoAsync(new TestUndoContext(repo.Path)));
        }

        [Fact]
        public async Task UndoDropBringsStashBack()
        {
            using var repo = Dirty();
            repo.Git("stash", "push", "-m", "keep me");
            var stash = (await StashHelper.ListAsync(repo.Path))[0];
            repo.Git("stash", "drop", "-q");

            var action = new StashDropAction("Drop", stash.SHA, stash.Message);
            var ctx = new TestUndoContext(repo.Path);
            Assert.True(await action.UndoAsync(ctx));
            Assert.Equal(stash.SHA, (await StashHelper.ListAsync(repo.Path))[0].SHA);
            Assert.True(await action.RedoAsync(ctx));
            Assert.Empty(await StashHelper.ListAsync(repo.Path));
        }

        [Fact]
        public async Task DropUndoAndRedoReportRealOutcome()
        {
            using var repo = Dirty();
            var ctx = new TestUndoContext(repo.Path);
            var action = new StashDropAction("Drop", "0000000000000000000000000000000000000001", "On main: x");
            Assert.False(await action.UndoAsync(ctx)); // no such object
            Assert.False(await action.RedoAsync(ctx)); // not in the list
        }

        [Fact]
        public async Task UndoDropRestoresMultiLineMessage()
        {
            using var repo = Dirty();
            repo.Git("stash", "push", "-m", "subject line\n\nbody line");
            var stash = (await StashHelper.ListAsync(repo.Path))[0];
            repo.Git("stash", "drop", "-q");

            Assert.True(await new StashDropAction("Drop", stash.SHA, stash.Message).UndoAsync(new TestUndoContext(repo.Path)));
            var restored = (await StashHelper.ListAsync(repo.Path))[0];
            Assert.Equal(stash.SHA, restored.SHA);
            Assert.Contains("subject line", restored.Message);
        }

        [Fact]
        public async Task UndoPopRestoresTreeAndStash()
        {
            using var repo = Dirty();
            repo.Git("stash", "push", "--include-untracked", "-m", "p");
            var stash = (await StashHelper.ListAsync(repo.Path))[0];
            var before = await Snap.CaptureAsync(repo.Path, null, false);
            repo.Git("stash", "pop", "-q", "--index");
            var after = await Snap.CaptureAsync(repo.Path, null, false);

            var action = new StashApplyAction("Pop", before, after, stash.SHA, stash.Message, true);
            var ctx = new TestUndoContext(repo.Path);
            Assert.True(await action.UndoAsync(ctx));
            Assert.Equal("1", repo.Read("a.txt"));
            Assert.False(repo.Exists("u.txt"));
            Assert.Equal(stash.SHA, (await StashHelper.ListAsync(repo.Path))[0].SHA);

            Assert.True(await action.RedoAsync(ctx));
            Assert.Equal("work", repo.Read("a.txt"));
            Assert.Empty(await StashHelper.ListAsync(repo.Path));
        }

        [Fact]
        public async Task UndoApplyKeepsStashAndRedoReapplies()
        {
            using var repo = Dirty();
            repo.Git("stash", "push", "-m", "a");
            var stash = (await StashHelper.ListAsync(repo.Path))[0];
            var before = await Snap.CaptureAsync(repo.Path, null, false);
            repo.Git("stash", "apply", "-q");
            var after = await Snap.CaptureAsync(repo.Path, null, false);

            var action = new StashApplyAction("Apply", before, after, stash.SHA, stash.Message, false);
            var ctx = new TestUndoContext(repo.Path);
            Assert.True(await action.UndoAsync(ctx));
            Assert.Equal("1", repo.Read("a.txt"));
            Assert.Single(await StashHelper.ListAsync(repo.Path));

            Assert.True(await action.RedoAsync(ctx));
            Assert.Equal("work", repo.Read("a.txt"));
            Assert.Single(await StashHelper.ListAsync(repo.Path)); // apply keeps the stash
        }

        [Fact]
        public async Task FindNewStashRecordsOnlyASingleNewEntry()
        {
            using var repo = Dirty();
            var before = await StashHelper.ListAsync(repo.Path);
            Assert.Null(await StashHelper.FindNewStashAsync(repo.Path, before)); // nothing created

            repo.Git("stash", "push", "--include-untracked", "-m", "one");
            var one = await StashHelper.FindNewStashAsync(repo.Path, before);
            Assert.NotNull(one);
            Assert.Equal((await StashHelper.ListAsync(repo.Path))[0].SHA, one.SHA);

            var before2 = await StashHelper.ListAsync(repo.Path);
            repo.Write("b.txt", "x");
            repo.Git("stash", "push", "--include-untracked", "-m", "two");
            repo.Write("c.txt", "y");
            repo.Git("stash", "push", "--include-untracked", "-m", "three");
            Assert.Null(await StashHelper.FindNewStashAsync(repo.Path, before2)); // multi-entry: not recorded
        }

        [Fact]
        public async Task SaveAndApplyTryCreateContractReleaseSnapshots()
        {
            using var repo = Dirty();
            var p = repo.Path;
            var s1 = await Snap.CaptureAsync(p, null, false);
            var s2 = await Snap.CaptureAsync(p, null, false);
            Assert.NotEqual(string.Empty, repo.Git("for-each-ref", "refs/sourcegit/undo/"));

            // a missing 'after' (or empty sha) -> null, and the other snapshot must not leak
            Assert.Null(await StashSaveAction.TryCreateAsync(p, "s", s1, null, "abc", "m"));
            Assert.Null(await StashApplyAction.TryCreateAsync(p, "s", null, s2, "abc", "m", true));
            Assert.Equal(string.Empty, repo.Git("for-each-ref", "refs/sourcegit/undo/"));

            var s3 = await Snap.CaptureAsync(p, null, false);
            var s4 = await Snap.CaptureAsync(p, null, false);
            Assert.Null(await StashSaveAction.TryCreateAsync(p, "s", s3, s4, "", "m"));
            Assert.Equal(string.Empty, repo.Git("for-each-ref", "refs/sourcegit/undo/"));

            var s5 = await Snap.CaptureAsync(p, null, false);
            var s6 = await Snap.CaptureAsync(p, null, false);
            var real = repo.Git("rev-parse", "HEAD");
            var save = await StashSaveAction.TryCreateAsync(p, "s", s5, s6, real, "m");
            Assert.NotNull(save);
            await save.ReleaseAsync(p);
            Assert.Equal(string.Empty, repo.Git("for-each-ref", "refs/sourcegit/undo/"));

            var s7 = await Snap.CaptureAsync(p, null, false);
            var s8 = await Snap.CaptureAsync(p, null, false);
            var apply = await StashApplyAction.TryCreateAsync(p, "a", s7, s8, real, "m", false);
            Assert.NotNull(apply);
            await apply.ReleaseAsync(p);
            Assert.Equal(string.Empty, repo.Git("for-each-ref", "refs/sourcegit/undo/"));

            Assert.Null(await StashDropAction.TryCreateAsync(p, "d", "", "m"));
            Assert.Null(await StashDropAction.TryCreateAsync(p, "d", "0000000000000000000000000000000000000001", "m")); // pin fails
            Assert.Equal(string.Empty, repo.Git("for-each-ref", "refs/sourcegit/undo/"));
        }

        [Fact]
        public async Task ReleaseSnapshotsReleasesBothAndToleratesNull()
        {
            using var repo = Dirty();
            var before = await Snap.CaptureAsync(repo.Path, null, false);
            var after = await Snap.CaptureAsync(repo.Path, null, false);
            Assert.NotEqual(string.Empty, repo.Git("for-each-ref", "refs/sourcegit/undo/"));

            await StashHelper.ReleaseSnapshotsAsync(repo.Path, before, after); // "after captured but the action failed"
            Assert.Equal(string.Empty, repo.Git("for-each-ref", "refs/sourcegit/undo/"));

            var only = await Snap.CaptureAsync(repo.Path, null, false);
            await StashHelper.ReleaseSnapshotsAsync(repo.Path, only, null);
            await StashHelper.ReleaseSnapshotsAsync(repo.Path, null, null);
            Assert.Equal(string.Empty, repo.Git("for-each-ref", "refs/sourcegit/undo/"));
        }

        [Fact]
        public async Task DroppedStashSurvivesGcWhilePinned()
        {
            using var repo = Dirty();
            repo.Git("stash", "push", "-m", "keep me");
            var stash = (await StashHelper.ListAsync(repo.Path))[0];
            repo.Git("stash", "drop", "-q");

            var action = await StashDropAction.TryCreateAsync(repo.Path, "Drop", stash.SHA, stash.Message);
            Assert.NotNull(action);
            repo.Git("reflog", "expire", "--expire=now", "--all");
            repo.Git("gc", "-q", "--prune=now");

            Assert.True(await action.UndoAsync(new TestUndoContext(repo.Path)));
            Assert.Equal(stash.SHA, (await StashHelper.ListAsync(repo.Path))[0].SHA);

            await action.ReleaseAsync(repo.Path);
            Assert.Equal(string.Empty, repo.Git("for-each-ref", "refs/sourcegit/undo/"));
        }

        [Fact]
        public async Task PoppedAndSavedStashesArePinnedUntilReleased()
        {
            using var repo = Dirty();
            repo.Git("stash", "push", "--include-untracked", "-m", "p");
            var stash = (await StashHelper.ListAsync(repo.Path))[0];
            var before = await Snap.CaptureAsync(repo.Path, null, false);
            repo.Git("stash", "pop", "-q", "--index");
            var after = await Snap.CaptureAsync(repo.Path, null, false);

            var pop = await StashApplyAction.TryCreateAsync(repo.Path, "Pop", before, after, stash.SHA, stash.Message, true);
            Assert.NotNull(pop);
            repo.Git("reflog", "expire", "--expire=now", "--all");
            repo.Git("gc", "-q", "--prune=now");
            Assert.True(await pop.UndoAsync(new TestUndoContext(repo.Path)));
            Assert.Equal(stash.SHA, (await StashHelper.ListAsync(repo.Path))[0].SHA);
            await pop.ReleaseAsync(repo.Path);
            Assert.Equal(string.Empty, repo.Git("for-each-ref", "refs/sourcegit/undo/"));
        }
    }
}
