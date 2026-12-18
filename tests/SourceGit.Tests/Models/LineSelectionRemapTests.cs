using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using SourceGit.Models;
using Xunit;

namespace SourceGit.Tests.LinePatching
{
    // QA bug K: SourceGit's default diff options (--ignore-cr-at-eol) show the "-c / +c" end-of-file pair as plain
    // context, so a line patch built from that diff loses the information that the index's "c" has no newline.
    public class LineSelectionRemapTests
    {
        private static async Task<TextDiff> DiffAsync(TempRepo repo, bool unstaged, bool ignoreCr, bool ignoreWs = false, int context = 4)
        {
            var change = new Change { Path = "f" };
            if (unstaged)
                change.WorkTree = ChangeState.Modified;
            else
                change.Index = ChangeState.Modified;
            return (await new SourceGit.Commands.Diff(repo.Path, new DiffOption(change, unstaged), context, ignoreWs, ignoreCr).ReadAsync()).TextDiff;
        }

        private static string ExactIndex(TempRepo repo)
        {
            var start = new System.Diagnostics.ProcessStartInfo("git") { WorkingDirectory = repo.Path, RedirectStandardOutput = true, UseShellExecute = false };
            foreach (var a in new[] { "cat-file", "blob", ":f" })
                start.ArgumentList.Add(a);
            using var proc = System.Diagnostics.Process.Start(start)!;
            var text = proc.StandardOutput.ReadToEnd();
            proc.WaitForExit();
            return text;
        }

        private static async Task<bool> ApplyAsync(TempRepo repo, TextDiff diff, int hunk, List<int> picked, LineAction action)
        {
            var tmp = Path.Combine(Path.GetTempPath(), "ls-test-" + System.Guid.NewGuid().ToString("N") + ".patch");
            try
            {
                var patch = LinePatchBuilder.TryWrite(diff, "f", hunk, picked, action, tmp);
                Assert.NotNull(patch);
                var args = LinePatchBuilder.ApplyArgs(action, diff, patch);
                return await new SourceGit.Commands.Apply(repo.Path, tmp, true, "nowarn", args).ExecAsync();
            }
            finally
            {
                File.Delete(tmp);
            }
        }

        [Fact]
        public async Task TheShownDiffAloneGluesTheLinesTogether()
        {
            // Documents the bug: patch built straight from the ignore-cr-at-eol diff.
            using var repo = new TempRepo();
            repo.Write("f", "a\nb\nc");
            repo.Commit();
            repo.Write("f", "a\nb\nc\nd");
            var shown = await DiffAsync(repo, true, true);
            var d = shown.Lines.FindIndex(l => l.Type == TextDiffLineType.Added && l.Content == "d");
            Assert.True(shown.Lines.FindIndex(l => l.Type == TextDiffLineType.Deleted) < 0); // the EOF pair is hidden
            Assert.True(await ApplyAsync(repo, shown, LinePatchBuilderTests.HunkOf(shown, d), new List<int> { d }, LineAction.Stage));
            Assert.Equal("a\nb\ncd", ExactIndex(repo));
        }

        [Theory]
        [InlineData(true, "a\nb\nc", "a\nb\nc\nd", "d", "a\nb\nc\nd")]
        [InlineData(true, "a\nb\nc", "a\nb\nc\nd\ne", "d", "a\nb\nc\nd\n")]
        [InlineData(true, "a\nb\nc\n", "a\nb\nc\nd", "d", "a\nb\nc\nd")]
        [InlineData(true, "a\nb\nc", "a\nb\nc\nd\n", "d", "a\nb\nc\nd\n")]
        public async Task StageThroughTheRawDiffKeepsTheNewlineOfTheOldLastLine(bool _, string baseText, string work, string pick, string expected)
        {
            using var repo = new TempRepo();
            repo.Write("f", baseText);
            repo.Commit();
            repo.Write("f", work);
            var shown = await DiffAsync(repo, true, true);
            var raw = await DiffAsync(repo, true, false);
            var d = shown.Lines.FindIndex(l => l.Type == TextDiffLineType.Added && l.Content == pick);

            var map = LineSelectionRemap.ToRaw(shown, new[] { d }, raw);
            Assert.NotNull(map);
            Assert.True(await ApplyAsync(repo, raw, map.Hunk, map.Lines, LineAction.Stage));
            Assert.Equal(expected, ExactIndex(repo));
        }

        [Fact]
        public async Task UnstageAndDiscardThroughTheRawDiff()
        {
            using var repo = new TempRepo();
            repo.Write("f", "a\nb\nc");
            repo.Commit();
            repo.Write("f", "a\nb\nc\nd");

            var shown = await DiffAsync(repo, true, true);
            var raw = await DiffAsync(repo, true, false);
            var d = shown.Lines.FindIndex(l => l.Type == TextDiffLineType.Added && l.Content == "d");
            var map = LineSelectionRemap.ToRaw(shown, new[] { d }, raw);
            Assert.True(await ApplyAsync(repo, raw, map.Hunk, map.Lines, LineAction.Discard));
            Assert.Equal("a\nb\nc\n", repo.Read("f"));

            repo.Write("f", "a\nb\nc\nd");
            repo.Git("add", "f");
            var shownS = await DiffAsync(repo, false, true);
            var rawS = await DiffAsync(repo, false, false);
            var ds = shownS.Lines.FindIndex(l => l.Type == TextDiffLineType.Added && l.Content == "d");
            var mapS = LineSelectionRemap.ToRaw(shownS, new[] { ds }, rawS);
            Assert.True(await ApplyAsync(repo, rawS, mapS.Hunk, mapS.Lines, LineAction.Unstage));
            Assert.Equal("a\nb\nc\n", ExactIndex(repo));
        }

        [Fact]
        public void LinesMissingFromTheRawDiffOrSplitAcrossHunksYieldNull()
        {
            var shown = DiffLineSelectionTests.Make("@@ -1,2 +1,2 @@", "-a", "+b");
            var raw = DiffLineSelectionTests.Make("@@ -1,2 +1,2 @@", "-a");
            Assert.Null(LineSelectionRemap.ToRaw(shown, new[] { 2 }, raw));
        }

        [Fact]
        public async Task DiffsRecordTheirContextLineCount()
        {
            using var repo = new TempRepo();
            repo.Write("f", "a\nb\nc");
            repo.Commit();
            repo.Write("f", "a\nb\nc\nd");
            Assert.Equal(7, (await DiffAsync(repo, true, false, false, 7)).NumContextLines);
        }

        [Fact]
        public async Task WithIgnoreCrOffTheRawDiffIsTheShownDiff()
        {
            using var repo = new TempRepo();
            repo.Write("f", "a\nb\nc");
            repo.Commit();
            repo.Write("f", "a\nb\nc\nd");
            var shown = await DiffAsync(repo, true, false);
            var raw = await DiffAsync(repo, true, false);
            var d = shown.Lines.FindIndex(l => l.Type == TextDiffLineType.Added && l.Content == "d");
            var c = shown.Lines.FindIndex(l => l.Type == TextDiffLineType.Added && l.Content == "c");
            var oldC = shown.Lines.FindIndex(l => l.Type == TextDiffLineType.Deleted && l.Content == "c");
            var map = LineSelectionRemap.ToRaw(shown, new[] { d, c, oldC }, raw);
            Assert.NotNull(map);
            Assert.Equal(new List<int> { oldC, c, d }, map.Lines);
            Assert.True(await ApplyAsync(repo, raw, map.Hunk, map.Lines, LineAction.Stage));
            Assert.Equal("a\nb\nc\nd", ExactIndex(repo));
        }

        [Fact]
        public async Task WithIgnoreWhitespaceTheHiddenWhitespaceChangeStaysUnstaged()
        {
            using var repo = new TempRepo();
            repo.Write("f", "a\nb \nc\n");
            repo.Commit();
            repo.Write("f", "a\nb\nc\nd\n"); // "b " -> "b" is hidden by --ignore-space-change
            var shown = await DiffAsync(repo, true, false, true);
            var raw = await DiffAsync(repo, true, false, false);
            Assert.DoesNotContain(shown.Lines, l => l.Type == TextDiffLineType.Deleted);
            Assert.Contains(raw.Lines, l => l.Type == TextDiffLineType.Deleted);
            var d = shown.Lines.FindIndex(l => l.Type == TextDiffLineType.Added && l.Content == "d");
            var map = LineSelectionRemap.ToRaw(shown, new[] { d }, raw);
            Assert.NotNull(map);
            Assert.True(await ApplyAsync(repo, raw, map.Hunk, map.Lines, LineAction.Stage));
            Assert.Equal("a\nb \nc\nd\n", ExactIndex(repo));
        }

        [Fact]
        public async Task CrlfFileWithIgnoreCrOnStagesTheSelectedLineWithItsCr()
        {
            using var repo = new TempRepo();
            repo.Write("f", "a\r\nb\r\nc");
            repo.Commit();
            repo.Write("f", "a\r\nb\r\nc\r\nd");
            var shown = await DiffAsync(repo, true, true);
            var raw = await DiffAsync(repo, true, false);
            var d = shown.Lines.FindIndex(l => l.Type == TextDiffLineType.Added && l.Content.TrimEnd('\r') == "d");
            Assert.True(d > 0);
            var map = LineSelectionRemap.ToRaw(shown, new[] { d }, raw);
            Assert.NotNull(map);
            Assert.True(await ApplyAsync(repo, raw, map.Hunk, map.Lines, LineAction.Stage));
            // the unselected "+c\r" stays unstaged, so the index's c only gains a plain newline (no CR is invented)
            Assert.Equal("a\r\nb\r\nc\nd", ExactIndex(repo));
        }
    }
}
