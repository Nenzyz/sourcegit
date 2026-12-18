using System.IO;
using System.Threading.Tasks;
using SourceGit.Models;
using Xunit;

namespace SourceGit.Tests.LinePatching
{
    // Reviewer question on the K fix: does the UPSTREAM block / range staging (PatchGenerator) glue lines the same way
    // when the shown diff hides the end-of-file newline change (--ignore-cr-at-eol is the default)?
    public class HunkStagingEofTests
    {
        private static async Task<TextDiff> DiffAsync(TempRepo repo, bool unstaged, bool ignoreCr)
        {
            var change = new Change { Path = "f" };
            if (unstaged)
                change.WorkTree = ChangeState.Modified;
            else
                change.Index = ChangeState.Modified;
            return (await new SourceGit.Commands.Diff(repo.Path, new DiffOption(change, unstaged), 3, false, ignoreCr).ReadAsync()).TextDiff;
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

        // What OnStageChunk / OnUnstageChunk / OnDiscardChunk do for a block chunk covering the whole hunk.
        private static async Task<bool> ApplyBlockAsync(TempRepo repo, TextDiff diff, bool unstaged, string args, bool revert)
        {
            var option = new DiffOption(new Change { Path = "f", WorkTree = unstaged ? ChangeState.Modified : ChangeState.None, Index = unstaged ? ChangeState.None : ChangeState.Modified }, unstaged);
            var patch = new PatchGenerator(option, diff, 1, diff.Lines.Count - 1, true, false);
            Assert.True(patch.IsValid);
            var tmp = Path.Combine(Path.GetTempPath(), "ls-test-" + System.Guid.NewGuid().ToString("N") + ".patch");
            try
            {
                patch.Generate(tmp, revert);
                return await new SourceGit.Commands.Apply(repo.Path, tmp, true, "nowarn", args).ExecAsync();
            }
            finally
            {
                File.Delete(tmp);
            }
        }

        [Fact]
        public async Task PatchGeneratorStillGluesWithIgnoreCr_SoBlockChunksAreRoutedThroughTheRawLinePatch()
        {
            // Pins the upstream behaviour that motivates the routing (PatchGenerator itself is left untouched).
            using var repo = new TempRepo();
            repo.Write("f", "a\nb\nc");
            repo.Commit();
            repo.Write("f", "a\nb\nc\nd");
            var diff = await DiffAsync(repo, true, true);
            Assert.True(await ApplyBlockAsync(repo, diff, true, "--cache --index", false));
            Assert.Equal("a\nb\ncd", ExactIndex(repo));
        }

        // What OnStageChunk / OnUnstageChunk / OnDiscardChunk do now when an ignore preference is on.
        private static async Task<bool> ApplyRoutedAsync(TempRepo repo, bool unstaged, LineAction action)
        {
            var shown = await DiffAsync(repo, unstaged, true);
            var raw = await DiffAsync(repo, unstaged, false);
            var chunk = new SourceGit.ViewModels.TextDiffSelectedChunk(0, 0, 1, shown.Lines.Count - 1, true, false);
            foreach (var part in SourceGit.ViewModels.BlockLineChunks.Split(shown, chunk))
            {
                var map = LineSelectionRemap.ToRaw(shown, part.LineIndexes, raw);
                Assert.NotNull(map);
                map = LineSelectionRemap.IncludeAdjacentHidden(shown, map, raw);
                var tmp = Path.Combine(Path.GetTempPath(), "ls-test-" + System.Guid.NewGuid().ToString("N") + ".patch");
                try
                {
                    var res = LinePatchBuilder.TryWrite(raw, "f", map.Hunk, map.Lines, action, tmp);
                    Assert.NotNull(res);
                    var args = LinePatchBuilder.ApplyArgs(action, raw, res);
                    Assert.True(await new SourceGit.Commands.Apply(repo.Path, tmp, true, "nowarn", args).ExecAsync());
                }
                finally
                {
                    File.Delete(tmp);
                }
            }

            return true;
        }

        [Fact]
        public async Task RoutedStageOfTheWholeHunkIsExact()
        {
            using var repo = new TempRepo();
            repo.Write("f", "a\nb\nc");
            repo.Commit();
            repo.Write("f", "a\nb\nc\nd");
            await ApplyRoutedAsync(repo, true, LineAction.Stage);
            Assert.Equal("a\nb\nc\nd", ExactIndex(repo));
        }

        [Fact]
        public async Task RoutedUnstageOfTheWholeHunkIsExact()
        {
            using var repo = new TempRepo();
            repo.Write("f", "a\nb\nc");
            repo.Commit();
            repo.Write("f", "a\nb\nc\nd");
            repo.Git("add", "f");
            await ApplyRoutedAsync(repo, false, LineAction.Unstage);
            Assert.Equal("a\nb\nc", ExactIndex(repo));
        }

        [Fact]
        public async Task RoutedDiscardOfTheWholeHunkIsExact()
        {
            using var repo = new TempRepo();
            repo.Write("f", "a\nb\nc");
            repo.Commit();
            repo.Write("f", "a\nb\nc\nd");
            await ApplyRoutedAsync(repo, true, LineAction.Discard);
            Assert.Equal("a\nb\nc", repo.Read("f"));
        }

        [Fact]
        public async Task RoutedStageOfTwoHunksLastFirstIsExact()
        {
            using var repo = new TempRepo();
            var baseText = string.Join("\n", System.Linq.Enumerable.Range(1, 30));
            repo.Write("f", baseText);
            repo.Commit();
            var lines = baseText.Split('\n');
            lines[1] = "TWO";
            lines[27] = "TWENTYEIGHT";
            var work = string.Join("\n", lines) + "\nextra";
            repo.Write("f", work);
            await ApplyRoutedAsync(repo, true, LineAction.Stage);
            Assert.Equal(work, ExactIndex(repo));
        }
    }
}
