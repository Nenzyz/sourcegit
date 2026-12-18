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
    }
}
