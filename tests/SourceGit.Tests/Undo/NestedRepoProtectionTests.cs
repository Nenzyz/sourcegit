using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Threading.Tasks;
using SourceGit.Commands;
using SourceGit.Models;
using SourceGit.ViewModels.Undo;
using Xunit;
using Snap = SourceGit.Commands.WorkingTreeSnapshot;

namespace SourceGit.Tests.Undo
{
    /// <summary>
    ///     Tower parity: no undo/redo path may alter an unrelated nested repository (an embedded .git directory inside
    ///     the working tree). Each test fingerprints every file of the nested repository around the path under test.
    /// </summary>
    [Collection("UndoBackupRoot")]
    public class NestedRepoProtectionTests : IDisposable
    {
        private readonly string _oldRoot = UndoBackup.Root;

        public NestedRepoProtectionTests()
        {
            UndoBackup.Root = Directory.CreateTempSubdirectory("sgbak-").FullName;
        }

        public void Dispose()
        {
            UndoBackup.Root = _oldRoot;
        }

        private static List<string> Fingerprint(string dir)
        {
            var list = new List<string>();
            foreach (var f in Directory.GetFiles(dir, "*", SearchOption.AllDirectories))
            {
                var rel = Path.GetRelativePath(dir, f).Replace('\\', '/');
                if (rel == ".git/index")
                    continue; // stat cache may be refreshed by git status in the outer repository
                list.Add(rel + ":" + Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(f))));
            }

            list.Sort(StringComparer.Ordinal);
            return list;
        }

        private static string Nested(TempRepo repo) => Path.Combine(repo.Path, "nested");

        private static TempRepo Diverged()
        {
            var repo = new TempRepo();
            repo.Write("a.txt", "a");
            repo.Commit("a");
            repo.Git("checkout", "-q", "-b", "other");
            repo.Write("b.txt", "b");
            repo.Commit("b");
            repo.Git("checkout", "-q", "main");
            repo.Write("m.txt", "m");
            repo.Commit("m");
            repo.MakeNestedRepo("nested");
            return repo;
        }

        private static async Task<(UndoableAction Action, OperationTracker Tracker, HistoryOperation Op, List<UndoableAction> All)> MergeAsync(TempRepo repo)
        {
            var tracker = new OperationTracker();
            var recorded = new List<UndoableAction>();
            Func<IUndoContext, Task<bool>> rerun = c => new Merge(c.RepoPath, "other", "", false).ExecAsync();
            await UndoRecorder.TrackHistoryOperationAsync(repo.Path, tracker, "Merge 'other'", OperationKind.Merge, false, false, rerun,
                () => rerun(new TestUndoContext(repo.Path)), recorded.Add, null);
            return (recorded[0], tracker, tracker.Active, recorded);
        }

        [Fact]
        public async Task MergeCommitUndoAndRedoLeaveNestedRepoUntouched()
        {
            using var repo = Diverged();
            var before = Fingerprint(Nested(repo));
            var (action, _, _, _) = await MergeAsync(repo);
            var ctx = new TestUndoContext(repo.Path);

            Assert.True(await action.UndoAsync(ctx));
            Assert.Equal(before, Fingerprint(Nested(repo)));
            Assert.True(await action.RedoAsync(ctx));
            Assert.Equal(before, Fingerprint(Nested(repo)));
        }

        [Fact]
        public async Task ConflictedMergeAbortUndoAndReplayRedoLeaveNestedRepoUntouched()
        {
            using var repo = new TempRepo();
            repo.MakeMergeConflict();
            repo.Git("merge", "--abort");
            repo.MakeNestedRepo("nested");
            var before = Fingerprint(Nested(repo));

            var (action, _, _, _) = await MergeAsync(repo);
            repo.Write("c.txt", "half resolved\n");
            var cap = new LogCapture();
            var ctx = new TestUndoContext(repo.Path, cap);

            Assert.True(await action.UndoAsync(ctx), string.Join("\n", cap.Lines));
            Assert.Equal(before, Fingerprint(Nested(repo)));
            Assert.True(await action.RedoAsync(ctx), string.Join("\n", cap.Lines));
            Assert.Equal(OperationKind.Merge, await OperationState.DetectAsync(repo.Path));
            Assert.Equal("half resolved\n", repo.Read("c.txt"));
            Assert.Equal(before, Fingerprint(Nested(repo)));
        }

        [Fact]
        public async Task ContinueStepUndoReplayLeavesNestedRepoUntouched()
        {
            using var repo = new TempRepo();
            repo.MakeMergeConflict();
            repo.Git("merge", "--abort");
            repo.MakeNestedRepo("nested");
            var before = Fingerprint(Nested(repo));

            var (_, tracker, op, recorded) = await MergeAsync(repo);
            repo.Write("c.txt", "resolved\n");
            repo.Git("add", "c.txt");
            var step = new OperationStep { Kind = StepKind.Continue, Before = await Snap.CaptureAsync(repo.Path, null, false) };
            await UndoRecorder.TrackStepAsync(repo.Path, tracker, op, step, "Continue Merge",
                () => OperationState.Continue(repo.Path, OperationKind.Merge).ExecAsync(), recorded.Add);
            Assert.Equal(2, recorded.Count);

            var ctx = new TestUndoContext(repo.Path);
            Assert.True(await recorded[1].UndoAsync(ctx));
            Assert.Equal(OperationKind.Merge, await OperationState.DetectAsync(repo.Path));
            Assert.Equal(before, Fingerprint(Nested(repo)));
            Assert.True(await recorded[1].RedoAsync(ctx));
            Assert.Equal(OperationKind.None, await OperationState.DetectAsync(repo.Path));
            Assert.Equal(before, Fingerprint(Nested(repo)));
        }

        [Fact]
        public async Task HardResetUndoAndRedoLeaveNestedRepoUntouched()
        {
            using var repo = new TempRepo();
            repo.Write("a.txt", "1");
            var first = repo.Commit("1");
            repo.Write("a.txt", "2");
            repo.Commit("2");
            repo.MakeNestedRepo("nested");
            repo.Write("a.txt", "uncommitted");
            var before = Fingerprint(Nested(repo));

            var action = await ResetAction.CaptureAsync(repo.Path, "Reset", first, "--hard");
            repo.Git("reset", "--hard", first);
            Assert.Equal(before, Fingerprint(Nested(repo)));

            var ctx = new TestUndoContext(repo.Path);
            Assert.True(await action.UndoAsync(ctx));
            Assert.Equal("uncommitted", repo.Read("a.txt"));
            Assert.Equal(before, Fingerprint(Nested(repo)));
            Assert.True(await action.RedoAsync(ctx));
            Assert.Equal("1", repo.Read("a.txt"));
            Assert.Equal(before, Fingerprint(Nested(repo)));
            await action.ReleaseAsync(repo.Path);
        }

        [Fact]
        public async Task DiscardAllIncludingUntrackedRedoLeavesNestedRepoUntouched()
        {
            using var repo = new TempRepo();
            repo.Write("a.txt", "1");
            repo.Commit();
            repo.MakeNestedRepo("nested");
            repo.Write("a.txt", "edit");
            repo.Write("u.txt", "untracked");
            var before = Fingerprint(Nested(repo));

            var action = await DiscardAction.CaptureAllAsync(repo.Path, "Discard all", true, true, false);
            Assert.NotNull(action);
            await Discard.AllAsync(repo.Path, true, true, false, null);
            // the discard itself removes the untracked nested repository (upstream behaviour, as in Tower);
            // the snapshot's backup copy is what brings it back byte for byte
            Assert.False(Directory.Exists(Nested(repo)));

            var ctx = new TestUndoContext(repo.Path);
            Assert.True(await action.UndoAsync(ctx));
            Assert.Equal("edit", repo.Read("a.txt"));
            Assert.Equal(before, Fingerprint(Nested(repo)));

            Assert.True(await action.RedoAsync(ctx)); // the discard again
            Assert.False(repo.Exists("u.txt"));
            Assert.False(Directory.Exists(Nested(repo)));
            Assert.True(await action.UndoAsync(ctx));
            Assert.Equal(before, Fingerprint(Nested(repo)));
            await action.ReleaseAsync(repo.Path);
        }

        [Fact]
        public async Task CheckoutUndoWithDirtyTreeLeavesNestedRepoUntouched()
        {
            using var repo = new TempRepo();
            repo.Write("a.txt", "a");
            repo.Write("c.txt", "c");
            repo.Commit("a");
            repo.Git("checkout", "-q", "-b", "dev");
            repo.Write("a.txt", "dev");
            repo.Commit("dev");
            repo.MakeNestedRepo("nested");
            repo.Write("c.txt", "edited while on dev");
            var before = Fingerprint(Nested(repo));

            var action = new CheckoutAction("Checkout dev", "main", false, "dev", false, DealWithLocalChanges.StashAndReapply, null);
            Assert.True(await action.UndoAsync(new TestUndoContext(repo.Path)));
            Assert.Equal("main", repo.Git("branch", "--show-current"));
            Assert.Equal("edited while on dev", repo.Read("c.txt"));
            Assert.Equal(before, Fingerprint(Nested(repo)));
        }
    }
}
