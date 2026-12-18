using System.Collections.Generic;
using System.Threading.Tasks;
using SourceGit.ViewModels.Undo;
using Xunit;

namespace SourceGit.Tests.Undo
{
    public class ResetActionTests
    {
        private static TempRepo ThreeCommits(out string first)
        {
            var repo = new TempRepo();
            repo.Write("a.txt", "1");
            first = repo.Commit("1");
            repo.Write("a.txt", "2");
            repo.Commit("2");
            repo.Write("a.txt", "3");
            repo.Commit("3");
            return repo;
        }

        [Fact]
        public async Task HardResetUndoRestoresDiscardedChanges()
        {
            using var repo = ThreeCommits(out var first);
            var pre = repo.Git("rev-parse", "HEAD");
            repo.Write("a.txt", "uncommitted");
            var action = await ResetAction.CaptureAsync(repo.Path, "Reset", first, "--hard");
            repo.Git("reset", "--hard", first);

            var cap = new LogCapture();
            var ctx = new TestUndoContext(repo.Path, cap);
            Assert.True(await action.UndoAsync(ctx));
            Assert.Equal(pre, repo.Git("rev-parse", "HEAD"));
            Assert.Equal("uncommitted", repo.Read("a.txt"));

            Assert.True(await action.RedoAsync(ctx), string.Join("\n", cap.Lines));
            Assert.Equal(first, repo.Git("rev-parse", "HEAD"));
            Assert.Equal("1", repo.Read("a.txt")); // the hard reset discarded the edits again
            Assert.True(await action.UndoAsync(ctx), string.Join("\n", cap.Lines)); // fresh snapshot from redo time
            Assert.Equal(pre, repo.Git("rev-parse", "HEAD"));
            Assert.Equal("uncommitted", repo.Read("a.txt"));
            await action.ReleaseAsync(repo.Path);
            Assert.Equal(string.Empty, repo.Git("for-each-ref", "refs/sourcegit/undo/"));
        }

        [Fact]
        public async Task HardResetUndoReappliesEditsMadeAfterTheReset()
        {
            using var repo = new TempRepo();
            repo.Write("keep.txt", "k");
            repo.Write("a.txt", "1");
            var first = repo.Commit("1");
            repo.Write("a.txt", "2");
            var pre = repo.Commit("2");
            var action = await ResetAction.CaptureAsync(repo.Path, "Reset", first, "--hard");
            repo.Git("reset", "--hard", first);
            repo.Write("keep.txt", "edited after");   // tracked, identical in both commits
            repo.Write("new.txt", "created after");    // untracked

            Assert.True(await action.UndoAsync(new TestUndoContext(repo.Path)));
            Assert.Equal(pre, repo.Git("rev-parse", "HEAD"));
            Assert.Equal("2", repo.Read("a.txt"));
            Assert.Equal("edited after", repo.Read("keep.txt"));
            Assert.Equal("created after", repo.Read("new.txt"));
            Assert.Equal(string.Empty, repo.Git("stash", "list"));
            await action.ReleaseAsync(repo.Path);
        }

        [Fact]
        public async Task HardResetUndoFailsSafeWhenAnUntrackedFileClashesWithTheSnapshot()
        {
            using var repo = ThreeCommits(out var first);
            repo.Write("u.txt", "untracked");
            var action = await ResetAction.CaptureAsync(repo.Path, "Reset", first, "--hard");
            repo.Git("reset", "--hard", first); // u.txt survives the reset

            Assert.False(await action.UndoAsync(new TestUndoContext(repo.Path)));
            Assert.Contains("UNDO_AUTO_STASH", repo.Git("stash", "list")); // nothing lost: kept in the stash
            await action.ReleaseAsync(repo.Path);
        }

        [Fact]
        public async Task HardResetUndoRefusesWithUnmergedEntriesAndTouchesNothing()
        {
            using var repo = ThreeCommits(out var first);
            var action = await ResetAction.CaptureAsync(repo.Path, "Reset", first, "--hard");
            repo.Git("reset", "--hard", first);
            repo.Git("checkout", "-q", "-b", "side", first);
            repo.Write("c.txt", "side\n");
            repo.Commit("side");
            repo.Git("checkout", "-q", "main");
            repo.Write("c.txt", "main\n");
            repo.Commit("main");
            repo.GitAllowFail("merge", "--no-edit", "side");
            var head = repo.Git("rev-parse", "HEAD");

            Assert.False(await action.UndoAsync(new TestUndoContext(repo.Path)));
            Assert.Equal(head, repo.Git("rev-parse", "HEAD"));
            Assert.Equal(OperationKind.Merge, await OperationState.DetectAsync(repo.Path));
            await action.ReleaseAsync(repo.Path);
        }

        [Fact]
        public async Task SoftResetUndoLeavesEverythingUnstaged_TowerParity()
        {
            using var repo = ThreeCommits(out var first);
            var pre = repo.Git("rev-parse", "HEAD");
            repo.Write("b.txt", "staged before");
            repo.Git("add", "b.txt");
            var action = await ResetAction.CaptureAsync(repo.Path, "Reset", first, "--soft");
            repo.Git("reset", "--soft", first);

            Assert.True(await action.UndoAsync(new TestUndoContext(repo.Path)));
            Assert.Equal(pre, repo.Git("rev-parse", "HEAD"));
            Assert.Equal(string.Empty, repo.Git("diff", "--cached", "--name-only"));
            Assert.Equal("staged before", repo.Read("b.txt"));
            await action.ReleaseAsync(repo.Path);
        }

        [Fact]
        public async Task MixedResetUndoAndRedo()
        {
            using var repo = ThreeCommits(out var first);
            var pre = repo.Git("rev-parse", "HEAD");
            var action = await ResetAction.CaptureAsync(repo.Path, "Reset", first, "--mixed");
            repo.Git("reset", "--mixed", first);
            Assert.True(await action.UndoAsync(new TestUndoContext(repo.Path)));
            Assert.Equal(pre, repo.Git("rev-parse", "HEAD"));
            Assert.Equal(string.Empty, repo.Git("status", "--porcelain"));
            Assert.True(await action.RedoAsync(new TestUndoContext(repo.Path)));
            Assert.Equal(first, repo.Git("rev-parse", "HEAD"));
            await action.ReleaseAsync(repo.Path);
            Assert.Equal(string.Empty, repo.Git("for-each-ref", "refs/sourcegit/undo/"));
        }

        [Fact]
        public async Task HardResetToCurrentCommitIsRecordedWhenItDiscardedChangesAndUndoable()
        {
            using var repo = ThreeCommits(out _);
            var head = repo.Git("rev-parse", "HEAD");
            repo.Write("a.txt", "edited");
            repo.Write("u.txt", "untracked");
            var recorded = new List<SourceGit.Models.UndoableAction>();

            await UndoRecorder.TrackResetAsync(repo.Path, "Reset", head, "--hard", () => new SourceGit.Commands.Reset(repo.Path, head, "--hard").ExecAsync(), recorded.Add, null);
            Assert.Single(recorded);
            Assert.Equal("3", repo.Read("a.txt"));
            Assert.Equal("untracked", repo.Read("u.txt")); // reset --hard leaves untracked files alone

            var cap = new LogCapture();
            var ctx = new TestUndoContext(repo.Path, cap);
            Assert.True(await recorded[0].UndoAsync(ctx), string.Join("\n", cap.Lines));
            Assert.Equal(head, repo.Git("rev-parse", "HEAD"));
            Assert.Equal("edited", repo.Read("a.txt"));
            Assert.Equal("untracked", repo.Read("u.txt"));

            Assert.True(await recorded[0].RedoAsync(ctx), string.Join("\n", cap.Lines));
            Assert.Equal("3", repo.Read("a.txt"));
            Assert.Equal("untracked", repo.Read("u.txt"));
            await recorded[0].ReleaseAsync(repo.Path);
            Assert.Equal(string.Empty, repo.Git("for-each-ref", "refs/sourcegit/undo/"));
        }

        [Fact]
        public async Task HardResetToCurrentCommitOnCleanTreeIsNotRecordedAndPinsNothing()
        {
            using var repo = ThreeCommits(out _);
            var head = repo.Git("rev-parse", "HEAD");
            var recorded = new List<SourceGit.Models.UndoableAction>();
            await UndoRecorder.TrackResetAsync(repo.Path, "Reset", head, "--hard", () => new SourceGit.Commands.Reset(repo.Path, head, "--hard").ExecAsync(), recorded.Add, null);
            Assert.Empty(recorded);
            Assert.Equal(string.Empty, repo.Git("for-each-ref", "refs/sourcegit/undo/"));
        }

        [Fact]
        public async Task MixedResetToCurrentCommitIsRecordedWhenItUnstagedAndUndoRestagesKeepingLaterEdits()
        {
            using var repo = ThreeCommits(out _);
            var head = repo.Git("rev-parse", "HEAD");
            repo.Write("a.txt", "staged edit");
            repo.Git("add", "a.txt");
            var recorded = new List<SourceGit.Models.UndoableAction>();
            await UndoRecorder.TrackResetAsync(repo.Path, "Reset", head, "--mixed", () => new SourceGit.Commands.Reset(repo.Path, head, "--mixed").ExecAsync(), recorded.Add, null);
            Assert.Single(recorded);
            Assert.Equal(string.Empty, repo.Git("diff", "--cached", "--name-only"));

            repo.Write("later.txt", "later");
            Assert.True(await recorded[0].UndoAsync(new TestUndoContext(repo.Path)));
            Assert.Equal("a.txt", repo.Git("diff", "--cached", "--name-only"));
            Assert.Equal("later", repo.Read("later.txt"));
            await recorded[0].ReleaseAsync(repo.Path);
            Assert.Equal(string.Empty, repo.Git("for-each-ref", "refs/sourcegit/undo/"));
        }

        [Fact]
        public async Task ThrowingCaptureAfterTheResetReleasesEveryPin()
        {
            using var repo = ThreeCommits(out var first);
            var recorded = new List<SourceGit.Models.UndoableAction>();
            await Assert.ThrowsAsync<System.InvalidOperationException>(() => UndoRecorder.TrackResetAsync(repo.Path, "Reset", first, "--hard",
                () => new SourceGit.Commands.Reset(repo.Path, first, "--hard").ExecAsync(), recorded.Add, null,
                _ => throw new System.InvalidOperationException("capture failed")));
            Assert.Empty(recorded);
            Assert.Equal(string.Empty, repo.Git("for-each-ref", "refs/sourcegit/undo/"));
        }

        [Fact]
        public async Task HardResetWithInitialisedSubmoduleUndoSkipsTheAutoStashWhenNothingWasEdited()
        {
            using var repo = new TempRepo();
            repo.Write("a.txt", "1");
            repo.Commit("1");
            using var src = repo.AddSubmodule("sub");
            var first = repo.Git("rev-parse", "HEAD");
            // second commit moves the gitlink
            repo.Git("-C", "sub", "checkout", "-q", "HEAD~1");
            repo.Git("add", "sub");
            repo.Commit("bump submodule");
            repo.Write("a.txt", "edited");

            var recorded = new List<SourceGit.Models.UndoableAction>();
            // as Reset.Sure does: the submodule update is part of the tracked operation
            await UndoRecorder.TrackResetAsync(repo.Path, "Reset", first, "--hard", async () =>
            {
                var ok = await new SourceGit.Commands.Reset(repo.Path, first, "--hard").ExecAsync();
                repo.Git("-c", "protocol.file.allow=always", "submodule", "update", "--init", "--recursive");
                return ok;
            }, recorded.Add, null);
            Assert.Single(recorded);

            var cap = new LogCapture();
            Assert.True(await recorded[0].UndoAsync(new TestUndoContext(repo.Path, cap)), string.Join("\n", cap.Lines));
            Assert.DoesNotContain(cap.Lines, l => l.Contains("UNDO_AUTO_STASH"));
            Assert.Equal("edited", repo.Read("a.txt"));
            await recorded[0].ReleaseAsync(repo.Path);
        }

        [Fact]
        public async Task TrackRecordsOnlyWhenHeadMoved()
        {
            using var repo = ThreeCommits(out var first);
            var recorded = new List<SourceGit.Models.UndoableAction>();

            // reset that fails: nothing recorded, nothing leaked
            await UndoRecorder.TrackResetAsync(repo.Path, "Reset", first, "--hard", () => Task.FromResult(false), recorded.Add, null);
            Assert.Empty(recorded);
            Assert.Equal(string.Empty, repo.Git("for-each-ref", "refs/sourcegit/undo/"));

            // reset to where HEAD already is: nothing moved
            var head = repo.Git("rev-parse", "HEAD");
            await UndoRecorder.TrackResetAsync(repo.Path, "Reset", head, "--mixed", () => new SourceGit.Commands.Reset(repo.Path, head, "--mixed").ExecAsync(), recorded.Add, null);
            Assert.Empty(recorded);
            Assert.Equal(string.Empty, repo.Git("for-each-ref", "refs/sourcegit/undo/"));

            await UndoRecorder.TrackResetAsync(repo.Path, "Reset", first, "--mixed", () => new SourceGit.Commands.Reset(repo.Path, first, "--mixed").ExecAsync(), recorded.Add, null);
            Assert.Single(recorded);
            await recorded[0].ReleaseAsync(repo.Path);
            Assert.Equal(string.Empty, repo.Git("for-each-ref", "refs/sourcegit/undo/"));
        }
    }
}
