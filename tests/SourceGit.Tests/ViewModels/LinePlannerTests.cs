using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using SourceGit.Models;
using SourceGit.ViewModels;
using Xunit;

namespace SourceGit.Tests.LinePatching
{
    public class LinePlannerTests
    {
        private static async Task<TextDiff> DiffAsync(TempRepo repo, bool unstaged, bool ignoreCr, bool ignoreWs = false)
        {
            var change = new Change { Path = "f" };
            if (unstaged)
                change.WorkTree = ChangeState.Modified;
            else
                change.Index = ChangeState.Modified;
            return (await new SourceGit.Commands.Diff(repo.Path, new DiffOption(change, unstaged), 3, ignoreWs, ignoreCr).ReadAsync()).TextDiff;
        }

        private static List<TextDiffSelectedChunk> Block(TextDiff diff) =>
            BlockLineChunks.Split(diff, new TextDiffSelectedChunk(0, 0, 1, diff.Lines.Count - 1, true, false));

        private static async Task<bool> ApplyAsync(TempRepo repo, LinePlan plan, string patchFile)
        {
            return await new SourceGit.Commands.Apply(repo.Path, patchFile, true, "nowarn", plan.ApplyArgs).ExecAsync();
        }

        private static string Tmp() => Path.Combine(Path.GetTempPath(), "ls-test-" + System.Guid.NewGuid().ToString("N") + ".patch");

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

        private static readonly string Base = string.Join("\n", Enumerable.Range(1, 40)) + "\n";

        private static string Work()
        {
            var l = Enumerable.Range(1, 40).Select(i => i.ToString()).ToList();
            l[1] = "TWO";
            l[30] = "THIRTYONE";
            return string.Join("\n", l) + "\n";
        }

        [Fact]
        public async Task AnUnmappableLastHunkProducesNoPatchAtAll()
        {
            using var repo = new TempRepo();
            repo.Write("f", Base);
            repo.Commit();
            repo.Write("f", Work());
            var shown = await DiffAsync(repo, true, true);
            // the file changes under the user: the raw diff no longer has the last hunk's line
            repo.Write("f", Work().Replace("THIRTYONE", "ELSE"));
            var raw = await DiffAsync(repo, true, false);
            var parts = Block(shown);
            Assert.Equal(2, parts.Count);

            var tmp = Tmp();
            try
            {
                Assert.Null(LinePlanner.Build(shown, raw, "f", parts, LineAction.Stage, true, tmp));
                Assert.Equal(Base.TrimEnd('\n'), repo.Git("show", ":f")); // nothing applied
            }
            finally
            {
                File.Delete(tmp);
            }
        }

        [Fact]
        public async Task ABlockOverTwoHunksIsOnePatchAndOneApply()
        {
            using var repo = new TempRepo();
            repo.Write("f", Base);
            repo.Commit();
            repo.Write("f", Work());
            var shown = await DiffAsync(repo, true, true);
            var raw = await DiffAsync(repo, true, false);
            var tmp = Tmp();
            try
            {
                var plan = LinePlanner.Build(shown, raw, "f", Block(shown), LineAction.Stage, true, tmp);
                Assert.NotNull(plan);
                Assert.True(await ApplyAsync(repo, plan, tmp));
                Assert.Equal(Work(), ExactIndex(repo));
            }
            finally
            {
                File.Delete(tmp);
            }
        }

        [Fact]
        public async Task AHiddenWhitespaceChangeNextToABlockIsNotStaged()
        {
            using var repo = new TempRepo();
            repo.Write("f", "a\nb \n");
            repo.Commit();
            repo.Write("f", "a\nb\nd\n"); // "b " -> "b" is hidden by --ignore-space-change and sits right before the shown +d
            var shown = await DiffAsync(repo, true, false, true);
            var raw = await DiffAsync(repo, true, false);
            var tmp = Tmp();
            try
            {
                var plan = LinePlanner.Build(shown, raw, "f", Block(shown), LineAction.Stage, true, tmp);
                Assert.NotNull(plan);
                Assert.True(await ApplyAsync(repo, plan, tmp));
                Assert.Equal("a\nb \nd\n", ExactIndex(repo)); // the whitespace edit stays unstaged
            }
            finally
            {
                File.Delete(tmp);
            }
        }

        [Fact]
        public async Task ARangeNeverGrabsHiddenChanges()
        {
            using var repo = new TempRepo();
            repo.Write("f", "a\nb\nc");
            repo.Commit();
            repo.Write("f", "a\nb\nc\nd");
            var shown = await DiffAsync(repo, true, true);
            var raw = await DiffAsync(repo, true, false);
            var tmp = Tmp();
            try
            {
                // includeHidden = false is what a partial text-range chunk uses
                var plan = LinePlanner.Build(shown, raw, "f", Block(shown), LineAction.Stage, false, tmp);
                Assert.NotNull(plan);
                Assert.True(await ApplyAsync(repo, plan, tmp));
                Assert.Equal("a\nb\nc\nd", ExactIndex(repo)); // the EOF pair is still handled correctly by the raw patch
            }
            finally
            {
                File.Delete(tmp);
            }
        }

        [Fact]
        public async Task TheEofNewlineCaseStillMovesTheWholeHunkForABlock()
        {
            using var repo = new TempRepo();
            repo.Write("f", "a\nb\nc");
            repo.Commit();
            repo.Write("f", "a\nb\nc\nd");
            var shown = await DiffAsync(repo, true, true);
            var raw = await DiffAsync(repo, true, false);
            var tmp = Tmp();
            try
            {
                var plan = LinePlanner.Build(shown, raw, "f", Block(shown), LineAction.Stage, true, tmp);
                Assert.True(await ApplyAsync(repo, plan, tmp));
                Assert.Equal("a\nb\nc\nd", ExactIndex(repo));
                Assert.Equal("", repo.Git("diff"));
            }
            finally
            {
                File.Delete(tmp);
            }
        }

        [Fact]
        public async Task TwoShownHunksBridgedByAHiddenChangeBecomeOneRawHunk()
        {
            using var repo = new TempRepo();
            var l = Enumerable.Range(1, 20).Select(n => n.ToString()).ToList();
            l[5] = "six ";
            repo.Write("f", string.Join("\n", l) + "\n");
            repo.Commit();
            l[1] = "TWO";
            l[5] = "six"; // whitespace-only: hidden by --ignore-space-change, bridges the two hunks in the raw diff
            l[9] = "TEN";
            repo.Write("f", string.Join("\n", l) + "\n");
            var shown = await DiffAsync(repo, true, false, true);
            var raw = await DiffAsync(repo, true, false);
            var parts = Block(shown);
            Assert.Equal(2, parts.Count);
            Assert.Equal(1, raw.Lines.Count(x => x.Type == TextDiffLineType.Indicator)); // one raw hunk

            var tmp = Tmp();
            try
            {
                var plan = LinePlanner.Build(shown, raw, "f", parts, LineAction.Stage, true, tmp);
                Assert.NotNull(plan);
                Assert.True(await ApplyAsync(repo, plan, tmp));
                var index = repo.Git("show", ":f").Split('\n');
                Assert.Equal("TWO", index[1]);
                Assert.Equal("TEN", index[9]);
                Assert.Equal("six ", index[5]); // the whitespace edit was not part of the selection
            }
            finally
            {
                File.Delete(tmp);
            }
        }

        [Fact]
        public void WithoutARawDiffAStaleOrEmptySelectionYieldsNoPlanSoTheCallerCanNotify()
        {
            var shown = DiffLineSelectionTests.Make(DiffLineSelectionTests.Rows);
            var tmp = Tmp();
            try
            {
                // hunk index 1 is a context line, not an indicator
                var stale = new List<TextDiffSelectedChunk> { new TextDiffSelectedChunk(0, 0, 1, 2, true, false) { Hunk = 1, LineIndexes = new List<int> { 2 } } };
                Assert.Null(LinePlanner.Build(shown, null, "f", stale, LineAction.Stage, false, tmp));

                // a hunk whose selection holds no changed line
                var empty = new List<TextDiffSelectedChunk> { new TextDiffSelectedChunk(0, 0, 1, 2, true, false) { Hunk = 0, LineIndexes = new List<int> { 1 } } };
                Assert.Null(LinePlanner.Build(shown, null, "f", empty, LineAction.Stage, false, tmp));
            }
            finally
            {
                File.Delete(tmp);
            }
        }
    }
}
