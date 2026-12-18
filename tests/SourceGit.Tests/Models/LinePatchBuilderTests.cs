using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using SourceGit.Models;
using Xunit;

namespace SourceGit.Tests.LinePatching
{
    public class LinePatchBuilderTests
    {
        // Real working-copy diff of one file, exactly as the diff view gets it (4 context lines, SourceGit's minimum).
        internal static async Task<TextDiff> DiffAsync(TempRepo repo, string file, bool unstaged, ChangeState state = ChangeState.Modified)
        {
            var change = new Change { Path = file };
            if (unstaged)
                change.WorkTree = state;
            else
                change.Index = state;
            var result = await new SourceGit.Commands.Diff(repo.Path, new DiffOption(change, unstaged), 4, false, false).ReadAsync();
            return result.TextDiff;
        }

        // "+text" / "-text" → index of that Added / Deleted line.
        internal static List<int> Pick(TextDiff diff, params string[] picks)
        {
            var result = new List<int>();
            foreach (var p in picks)
            {
                var type = p[0] == '+' ? TextDiffLineType.Added : TextDiffLineType.Deleted;
                var idx = diff.Lines.FindIndex(l => l.Type == type && l.Content == p.Substring(1));
                Assert.True(idx >= 0, $"line {p} not in diff");
                result.Add(idx);
            }
            return result;
        }

        internal static int HunkOf(TextDiff diff, int idx)
        {
            for (var i = idx; i >= 0; i--)
                if (diff.Lines[i].Type == TextDiffLineType.Indicator)
                    return i;
            return -1;
        }

        // Builds the patch for the picked lines (all in one hunk) and applies it with the production command.
        internal static async Task<bool> ApplyAsync(TempRepo repo, TextDiff diff, string file, LineAction action, params string[] picks)
        {
            var selected = Pick(diff, picks);
            var tmp = Path.Combine(Path.GetTempPath(), "ls-test-" + Guid.NewGuid().ToString("N") + ".patch");
            try
            {
                var patch = LinePatchBuilder.TryWrite(diff, file, HunkOf(diff, selected[0]), selected, action, tmp);
                Assert.NotNull(patch);
                var args = LinePatchBuilder.ApplyArgs(action, diff, patch);
                return await new SourceGit.Commands.Apply(repo.Path, tmp, true, "nowarn", args).ExecAsync();
            }
            finally
            {
                File.Delete(tmp);
            }
        }

        // Exact index content of a file (TempRepo.Git trims output, but trailing newlines are what the EOF cases check).
        private static string ExactIndex(TempRepo repo, string file)
        {
            var start = new System.Diagnostics.ProcessStartInfo("git") { WorkingDirectory = repo.Path, RedirectStandardOutput = true, UseShellExecute = false };
            start.ArgumentList.Add("cat-file");
            start.ArgumentList.Add("blob");
            start.ArgumentList.Add(":" + file);
            using var proc = System.Diagnostics.Process.Start(start)!;
            var text = proc.StandardOutput.ReadToEnd();
            proc.WaitForExit();
            Assert.Equal(0, proc.ExitCode);
            return text;
        }

        private static async Task<string> StageAsync(string baseText, string work, params string[] picks)
        {
            using var repo = new TempRepo();
            repo.Write("f", baseText);
            repo.Commit();
            repo.Write("f", work);
            var diff = await DiffAsync(repo, "f", true);
            Assert.True(await ApplyAsync(repo, diff, "f", LineAction.Stage, picks));
            Assert.Equal(work, repo.Read("f")); // worktree never changes on stage
            return ExactIndex(repo, "f");
        }

        private static async Task<string> UnstageAsync(string baseText, string staged, params string[] picks)
        {
            using var repo = new TempRepo();
            repo.Write("f", baseText);
            repo.Commit();
            repo.Write("f", staged);
            repo.Git("add", "f");
            var diff = await DiffAsync(repo, "f", false);
            Assert.True(await ApplyAsync(repo, diff, "f", LineAction.Unstage, picks));
            Assert.Equal(staged, repo.Read("f")); // worktree never changes on unstage
            return ExactIndex(repo, "f");
        }

        private static async Task<string> DiscardAsync(string baseText, string work, params string[] picks)
        {
            using var repo = new TempRepo();
            repo.Write("f", baseText);
            repo.Commit();
            repo.Write("f", work);
            var diff = await DiffAsync(repo, "f", true);
            Assert.True(await ApplyAsync(repo, diff, "f", LineAction.Discard, picks));
            Assert.Equal(baseText, ExactIndex(repo, "f")); // index never changes on discard
            return repo.Read("f");
        }

        [Theory]
        [InlineData("a\nb\n", "a\nx\nb\ny\n", new[] { "+y" }, "a\nb\ny\n")]
        [InlineData("a\nb\nc\n", "a\nc\n", new[] { "-b" }, "a\nc\n")]
        [InlineData("a\nb\nc\n", "a\nB\nc\n", new[] { "+B" }, "a\nb\nB\nc\n")]
        [InlineData("a\nb\nc\n", "a\nB\nc\n", new[] { "-b" }, "a\nc\n")]
        [InlineData("1\n2\n3\n4\n5\n", "1\nA\n2\n3\nB\n4\nC\n5\n", new[] { "+A", "+C" }, "1\nA\n2\n3\n4\nC\n5\n")]
        [InlineData("a\nx", "a\nx\ny", new[] { "+y" }, "a\nx\ny")]
        [InlineData("a\nx", "a\ny", new[] { "+y" }, "a\nx\ny")]
        [InlineData("a\nx", "a\ny", new[] { "-x" }, "a\n")]
        [InlineData("a\nb", "a\nb\n", new[] { "+b" }, "a\nb\nb\n")]
        [InlineData("a\nx", "a\nx\ny\n", new[] { "+y" }, "a\nx\ny\n")]
        [InlineData("a\nb\n", "", new[] { "-a", "-b" }, "")]
        public async Task StageMovesExactlyTheSelectedLines(string baseText, string work, string[] picks, string expectedIndex)
        {
            Assert.Equal(expectedIndex, await StageAsync(baseText, work, picks));
        }

        [Theory]
        [InlineData("a\nb\nc\n", "a\nB\nc\n", new[] { "+B" }, "a\nc\n")]
        [InlineData("a\nb\nc\n", "a\nB\nc\n", new[] { "-b" }, "a\nb\nB\nc\n")]
        [InlineData("a\nx", "a\ny", new[] { "+y" }, "a\n")]
        [InlineData("a\nx", "a\ny", new[] { "-x" }, "a\nx\ny")]
        public async Task UnstageMovesExactlyTheSelectedLines(string baseText, string staged, string[] picks, string expectedIndex)
        {
            Assert.Equal(expectedIndex, await UnstageAsync(baseText, staged, picks));
        }

        [Theory]
        [InlineData("a\nb\nc\n", "a\nB\nc\n", new[] { "+B" }, "a\nc\n")]
        [InlineData("a\nx", "a\ny", new[] { "-x" }, "a\nx\ny")]
        [InlineData("a\nx", "a\ny", new[] { "+y" }, "a\n")]
        public async Task DiscardRevertsExactlyTheSelectedLinesInTheWorktree(string baseText, string work, string[] picks, string expectedFile)
        {
            Assert.Equal(expectedFile, await DiscardAsync(baseText, work, picks));
        }

        private static string Numbers()
        {
            var sb = new System.Text.StringBuilder();
            for (var i = 1; i <= 20; i++)
                sb.Append(i).Append('\n');
            return sb.ToString();
        }

        [Fact]
        public async Task SecondHunkIsStagedAndUnstagedAtTheRightPlace()
        {
            var baseText = Numbers();
            var work = baseText.Replace("2\n", "2\nX\n").Replace("18\n", "18\nY\n");
            Assert.Equal(baseText.Replace("18\n", "18\nY\n"), await StageAsync(baseText, work, "+Y"));
            Assert.Equal(baseText.Replace("2\n", "2\nX\n"), await UnstageAsync(baseText, work, "+Y"));
        }

        [Fact]
        public async Task UntrackedFileStagesOnlyTheSelectedLines()
        {
            using var repo = new TempRepo();
            repo.Write("z", "z\n");
            repo.Commit();
            repo.Write("f", "a\nb\nc\n");
            var diff = await DiffAsync(repo, "f", true, ChangeState.Untracked);
            Assert.True(await ApplyAsync(repo, diff, "f", LineAction.Stage, "+a", "+c"));
            Assert.Equal("a\nc\n", ExactIndex(repo, "f"));
            Assert.Equal("a\nb\nc\n", repo.Read("f"));
        }

        [Fact]
        public async Task StagedNewFileUnstagesSelectedLinesAndUnstagedDeletionStagesSelectedLines()
        {
            using (var added = new TempRepo())
            {
                added.Write("z", "z\n");
                added.Commit();
                added.Write("f", "a\nb\nc\n");
                added.Git("add", "f");
                var staged = await DiffAsync(added, "f", false, ChangeState.Added); // "new file mode" diff
                Assert.True(await ApplyAsync(added, staged, "f", LineAction.Unstage, "+b"));
                Assert.Equal("a\nc\n", ExactIndex(added, "f"));
                Assert.Equal("a\nb\nc\n", added.Read("f"));
            }

            using var repo = new TempRepo();
            repo.Write("f", "a\nb\nc\n");
            repo.Commit();
            File.Delete(Path.Combine(repo.Path, "f"));
            var diff = await DiffAsync(repo, "f", true, ChangeState.Deleted);
            Assert.True(await ApplyAsync(repo, diff, "f", LineAction.Stage, "-b"));
            Assert.Equal("a\nc\n", ExactIndex(repo, "f"));
        }

        [Fact]
        public async Task ZeroContextHunksNeedUnidiffZeroAndStillApply()
        {
            // Whole-hunk selection of a full replacement leaves no context line.
            Assert.Equal("b\n", await StageAsync("a\n", "b\n", "-a", "+b"));
            Assert.Equal("a\n", await UnstageAsync("a\n", "b\n", "-a", "+b"));
            Assert.Equal("a\n", await DiscardAsync("a\n", "b\n", "-a", "+b"));

            using var repo = new TempRepo();
            repo.Write("z", "z\n");
            repo.Commit();
            repo.Write("f", "a\nb\n");
            var diff = await DiffAsync(repo, "f", true, ChangeState.Untracked);
            Assert.True(await ApplyAsync(repo, diff, "f", LineAction.Stage, "+a", "+b"));
            Assert.Equal("a\nb\n", ExactIndex(repo, "f"));
        }

        [Fact]
        public void NothingSelectedInTheHunkWritesNothing()
        {
            var diff = new TextDiff();
            diff.Lines.Add(new TextDiffLine(TextDiffLineType.Indicator, "@@ -1,2 +1,2 @@", null, 0, 0));
            diff.Lines.Add(new TextDiffLine(TextDiffLineType.Normal, "a", "a"u8.ToArray(), 1, 1));
            diff.Lines.Add(new TextDiffLine(TextDiffLineType.Deleted, "b", "b"u8.ToArray(), 2, 0));
            diff.Lines.Add(new TextDiffLine(TextDiffLineType.Added, "B", "B"u8.ToArray(), 0, 2));
            var tmp = Path.Combine(Path.GetTempPath(), "ls-test-" + Guid.NewGuid().ToString("N"));

            Assert.Null(LinePatchBuilder.TryWrite(diff, "f", 0, new[] { 1 }, LineAction.Stage, tmp)); // context only
            Assert.Null(LinePatchBuilder.TryWrite(diff, "f", 1, new[] { 2 }, LineAction.Stage, tmp)); // not an indicator
            Assert.False(File.Exists(tmp));
        }

        [Fact]
        public void ApplyArgsFollowTower()
        {
            var plain = new TextDiff();
            plain.Lines.Add(new TextDiffLine(TextDiffLineType.Added, "a", "a"u8.ToArray(), 0, 1));
            var eof = new TextDiff();
            eof.Lines.Add(new TextDiffLine(TextDiffLineType.Added, "a", "a"u8.ToArray(), 0, 1) { NoNewLineEndOfFile = true });
            var ctx = new LinePatchResult(true);

            Assert.Equal("--cached", LinePatchBuilder.ApplyArgs(LineAction.Stage, plain, ctx));
            Assert.Equal("--cached --reverse", LinePatchBuilder.ApplyArgs(LineAction.Unstage, plain, ctx));
            Assert.Equal("--reverse", LinePatchBuilder.ApplyArgs(LineAction.Discard, plain, ctx));
            Assert.Equal("--cached --recount --inaccurate-eof", LinePatchBuilder.ApplyArgs(LineAction.Stage, eof, ctx));
            Assert.Equal("--reverse --unidiff-zero", LinePatchBuilder.ApplyArgs(LineAction.Discard, plain, new LinePatchResult(false)));
            Assert.True(LinePatchBuilder.HasNoNewlineMarker(eof));
            Assert.False(LinePatchBuilder.HasNoNewlineMarker(plain));
        }
    }
}
