using System;
using System.IO;
using System.Threading.Tasks;
using SourceGit.Models;
using SourceGit.Tests.LinePatching;
using SourceGit.ViewModels.Undo;
using Xunit;

namespace SourceGit.Tests.Undo
{
    public class LineUndoTests
    {
        private static string NewPatchPath() => Path.Combine(Path.GetTempPath(), "ls-test-" + Guid.NewGuid().ToString("N") + ".patch");

        [Fact]
        public async Task StageLinesIsRecordedUndoneAndRedone()
        {
            using var repo = new TempRepo();
            repo.Write("f", "a\nb\nc\n");
            repo.Commit();
            repo.Write("f", "a\nB\nc\nd\n");
            var diff = await LinePatchBuilderTests.DiffAsync(repo, "f", true);
            var sel = LinePatchBuilderTests.Pick(diff, "+d");
            var tmp = NewPatchPath();
            try
            {
                var patch = LinePatchBuilder.TryWrite(diff, "f", LinePatchBuilderTests.HunkOf(diff, sel[0]), sel, LineAction.Stage, tmp);
                var args = LinePatchBuilder.ApplyArgs(LineAction.Stage, diff, patch);
                IndexChangeAction recorded = null;
                var ok = await UndoRecorder.TrackIndexChangeAsync(repo.Path,
                    () => new SourceGit.Commands.Apply(repo.Path, tmp, true, "nowarn", args).ExecAsync(), a => recorded = a, "Stage lines");
                Assert.True(ok);
                Assert.NotNull(recorded);
                Assert.Equal("a\nb\nc\nd", repo.Git("show", ":f"));

                var ctx = new TestUndoContext(repo.Path);
                Assert.True(await recorded.UndoAsync(ctx));
                Assert.Equal("a\nb\nc", repo.Git("show", ":f"));
                Assert.True(await recorded.RedoAsync(ctx));
                Assert.Equal("a\nb\nc\nd", repo.Git("show", ":f"));
                Assert.Equal("a\nB\nc\nd\n", repo.Read("f"));
            }
            finally
            {
                File.Delete(tmp);
            }
        }

        [Fact]
        public async Task UnstageLinesIsRecordedUndoneAndRedone()
        {
            using var repo = new TempRepo();
            repo.Write("f", "a\nb\nc\n");
            repo.Commit();
            repo.Write("f", "a\nB\nc\n");
            repo.Git("add", "f");
            var diff = await LinePatchBuilderTests.DiffAsync(repo, "f", false);
            var sel = LinePatchBuilderTests.Pick(diff, "+B");
            var tmp = NewPatchPath();
            try
            {
                var patch = LinePatchBuilder.TryWrite(diff, "f", LinePatchBuilderTests.HunkOf(diff, sel[0]), sel, LineAction.Unstage, tmp);
                var args = LinePatchBuilder.ApplyArgs(LineAction.Unstage, diff, patch);
                IndexChangeAction recorded = null;
                Assert.True(await UndoRecorder.TrackIndexChangeAsync(repo.Path,
                    () => new SourceGit.Commands.Apply(repo.Path, tmp, true, "nowarn", args).ExecAsync(), a => recorded = a, "Unstage lines"));
                Assert.Equal("a\nc", repo.Git("show", ":f"));

                var ctx = new TestUndoContext(repo.Path);
                Assert.True(await recorded.UndoAsync(ctx));
                Assert.Equal("a\nB\nc", repo.Git("show", ":f"));
                Assert.True(await recorded.RedoAsync(ctx));
                Assert.Equal("a\nc", repo.Git("show", ":f"));
            }
            finally
            {
                File.Delete(tmp);
            }
        }

        [Fact]
        public async Task DiscardLinesIsUndoneAndRedoneWithTheSameApplyArgs()
        {
            using var repo = new TempRepo();
            repo.Write("f", "a\nx");
            repo.Commit();
            repo.Write("f", "a\ny"); // EOF case: needs --recount --inaccurate-eof on redo too
            var diff = await LinePatchBuilderTests.DiffAsync(repo, "f", true);
            var sel = LinePatchBuilderTests.Pick(diff, "-x");
            var tmp = NewPatchPath();
            try
            {
                var patch = LinePatchBuilder.TryWrite(diff, "f", LinePatchBuilderTests.HunkOf(diff, sel[0]), sel, LineAction.Discard, tmp);
                var args = LinePatchBuilder.ApplyArgs(LineAction.Discard, diff, patch);
                Assert.Contains("--inaccurate-eof", args);

                var action = await DiscardAction.CaptureHunkAsync(repo.Path, "Discard lines", "f", tmp, args);
                Assert.NotNull(action);
                Assert.True(await new SourceGit.Commands.Apply(repo.Path, tmp, true, "nowarn", args).ExecAsync());
                Assert.Equal("a\nx\ny", repo.Read("f"));

                var ctx = new TestUndoContext(repo.Path);
                Assert.True(await action.UndoAsync(ctx));
                Assert.Equal("a\ny", repo.Read("f"));
                Assert.True(await action.RedoAsync(ctx));
                Assert.Equal("a\nx\ny", repo.Read("f"));
                await action.ReleaseAsync(repo.Path);
            }
            finally
            {
                File.Delete(tmp);
            }
        }

        [Fact]
        public async Task DiscardLinesOfAnUntrackedFileIsUndoneAndRedoneExactly()
        {
            using var repo = new TempRepo();
            repo.Write("keep", "k\n");
            repo.Commit();
            repo.Write("n", "one\ntwo\nthree\nfour\n"); // untracked
            var diff = await LinePatchBuilderTests.DiffAsync(repo, "n", true, ChangeState.Untracked);
            var sel = LinePatchBuilderTests.Pick(diff, "+two", "+four");
            var tmp = NewPatchPath();
            try
            {
                var patch = LinePatchBuilder.TryWrite(diff, "n", LinePatchBuilderTests.HunkOf(diff, sel[0]), sel, LineAction.Discard, tmp);
                var args = LinePatchBuilder.ApplyArgs(LineAction.Discard, diff, patch);

                var action = await DiscardAction.CaptureHunkAsync(repo.Path, "Discard lines", "n", tmp, args);
                Assert.NotNull(action);
                Assert.True(await new SourceGit.Commands.Apply(repo.Path, tmp, true, "nowarn", args).ExecAsync());
                Assert.Equal("one\nthree\n", repo.Read("n"));

                var ctx = new TestUndoContext(repo.Path);
                Assert.True(await action.UndoAsync(ctx));
                Assert.Equal("one\ntwo\nthree\nfour\n", repo.Read("n"));
                Assert.True(await action.RedoAsync(ctx));
                Assert.Equal("one\nthree\n", repo.Read("n"));
                await action.ReleaseAsync(repo.Path);
            }
            finally
            {
                File.Delete(tmp);
            }
        }

        [Fact]
        public async Task DiscardRedoKeepsNonUtf8AndCrLfBytesIntact()
        {
            using var repo = new TempRepo();
            var baseBytes = new byte[] { (byte)'a', 13, 10, 0xE9, (byte)'t', 0xE9, 13, 10, (byte)'c', 13, 10 };
            var workBytes = new byte[] { (byte)'a', 13, 10, 0xE8, (byte)'t', 0xE8, 13, 10, (byte)'c', 13, 10, (byte)'d', 0xFF, 13, 10 };
            File.WriteAllBytes(Path.Combine(repo.Path, "f"), baseBytes);
            repo.Commit();
            File.WriteAllBytes(Path.Combine(repo.Path, "f"), workBytes);

            var diff = await LinePatchBuilderTests.DiffAsync(repo, "f", true);
            var all = new System.Collections.Generic.List<int>();
            for (var i = 0; i < diff.Lines.Count; i++)
            {
                if (diff.Lines[i].Type is TextDiffLineType.Added or TextDiffLineType.Deleted)
                    all.Add(i);
            }

            var tmp = NewPatchPath();
            DiscardAction action;
            try
            {
                var patch = LinePatchBuilder.TryWrite(diff, "f", 0, all, LineAction.Discard, tmp);
                var args = LinePatchBuilder.ApplyArgs(LineAction.Discard, diff, patch);
                action = await DiscardAction.CaptureHunkAsync(repo.Path, "Discard lines", "f", tmp, args);
                Assert.NotNull(action);
                Assert.True(await new SourceGit.Commands.Apply(repo.Path, tmp, true, "nowarn", args).ExecAsync());
                Assert.Equal(baseBytes, File.ReadAllBytes(Path.Combine(repo.Path, "f")));
            }
            finally
            {
                File.Delete(tmp); // the caller deletes the patch file right after the op, as in production
            }

            var ctx = new TestUndoContext(repo.Path);
            Assert.True(await action.UndoAsync(ctx));
            Assert.Equal(workBytes, File.ReadAllBytes(Path.Combine(repo.Path, "f")));
            Assert.True(await action.RedoAsync(ctx));
            Assert.Equal(baseBytes, File.ReadAllBytes(Path.Combine(repo.Path, "f")));
            await action.ReleaseAsync(repo.Path);
        }

        [Fact]
        public async Task ThrowingDiscardOpReleasesTheSnapshotAndRethrows()
        {
            using var repo = new TempRepo();
            repo.Write("f", "a\nb\n");
            repo.Commit();
            repo.Write("f", "a\nB\n");
            var diff = await LinePatchBuilderTests.DiffAsync(repo, "f", true);
            var sel = LinePatchBuilderTests.Pick(diff, "+B");
            var tmp = NewPatchPath();
            try
            {
                var patch = LinePatchBuilder.TryWrite(diff, "f", 0, sel, LineAction.Discard, tmp);
                Assert.NotNull(patch);
                DiscardAction recorded = null;
                var notRecorded = 0;

                await Assert.ThrowsAsync<InvalidOperationException>(() => UndoRecorder.TrackHunkDiscardAsync(repo.Path, "Discard lines", "f", tmp,
                    () => throw new InvalidOperationException("boom"), "--reverse", a => recorded = a, () => notRecorded++));

                Assert.Null(recorded);
                Assert.Equal(0, notRecorded);
                Assert.Equal(string.Empty, repo.Git("for-each-ref", "refs/sourcegit/undo/"));
            }
            finally
            {
                File.Delete(tmp);
            }
        }

        [Fact]
        public async Task FailedAndSuccessfulDiscardOpsKeepTheirContracts()
        {
            using var repo = new TempRepo();
            repo.Write("f", "a\nb\n");
            repo.Commit();
            repo.Write("f", "a\nB\n");
            var tmp = NewPatchPath();
            File.WriteAllText(tmp, "x\n");
            try
            {
                DiscardAction recorded = null;
                Assert.False(await UndoRecorder.TrackHunkDiscardAsync(repo.Path, "n", "f", tmp, () => Task.FromResult(false), "--reverse", a => recorded = a, null));
                Assert.Null(recorded);
                Assert.Equal(string.Empty, repo.Git("for-each-ref", "refs/sourcegit/undo/")); // released, not leaked

                Assert.True(await UndoRecorder.TrackHunkDiscardAsync(repo.Path, "n", "f", tmp, () => Task.FromResult(true), "--reverse", a => recorded = a, null));
                Assert.NotNull(recorded);
                Assert.NotEqual(string.Empty, repo.Git("for-each-ref", "refs/sourcegit/undo/")); // owned by the recorded action
                await recorded.ReleaseAsync(repo.Path);

                var notified = 0;
                Assert.True(await UndoRecorder.TrackHunkDiscardAsync(repo.Path, "n", "missing", tmp, () => Task.FromResult(true), "--reverse", a => recorded = null, () => notified++));
                Assert.Equal(1, notified); // null capture: run the op anyway and notify
            }
            finally
            {
                File.Delete(tmp);
            }
        }
    }
}
