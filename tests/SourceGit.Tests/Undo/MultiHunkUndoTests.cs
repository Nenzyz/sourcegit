using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using SourceGit.Models;
using SourceGit.Tests.LinePatching;
using SourceGit.ViewModels;
using SourceGit.ViewModels.Undo;
using Xunit;

namespace SourceGit.Tests.Undo
{
    // C: one user action on several hunks = one combined patch = one undo entry.
    public class MultiHunkUndoTests
    {
        private static readonly string Base = string.Join("\n", Enumerable.Range(1, 40)) + "\n";

        private static string Work()
        {
            var l = Enumerable.Range(1, 40).Select(i => i.ToString()).ToList();
            l[1] = "TWO";
            l[30] = "THIRTYONE";
            return string.Join("\n", l) + "\n";
        }

        private static string Tmp() => Path.Combine(Path.GetTempPath(), "ls-test-" + System.Guid.NewGuid().ToString("N") + ".patch");

        private static async Task<(TempRepo, TextDiff, List<TextDiffSelectedChunk>)> SetupAsync(bool staged)
        {
            var repo = new TempRepo();
            repo.Write("f", Base);
            repo.Commit();
            repo.Write("f", Work());
            if (staged)
                repo.Git("add", "f");
            var diff = await LinePatchBuilderTests.DiffAsync(repo, "f", !staged);
            var parts = BlockLineChunks.Split(diff, new TextDiffSelectedChunk(0, 0, 1, diff.Lines.Count - 1, true, false));
            Assert.Equal(2, parts.Count);
            return (repo, diff, parts);
        }

        [Fact]
        public async Task BlockStageOverTwoHunksIsOneUndoEntryUndoneAndRedoneWhole()
        {
            var (repo, diff, parts) = await SetupAsync(false);
            using var _ = repo;
            var tmp = Tmp();
            try
            {
                var plan = LinePlanner.Build(diff, null, "f", parts, LineAction.Stage, true, tmp);
                var recorded = new List<IndexChangeAction>();
                Assert.True(await UndoRecorder.TrackIndexChangeAsync(repo.Path,
                    () => new SourceGit.Commands.Apply(repo.Path, tmp, true, "nowarn", plan.ApplyArgs).ExecAsync(), recorded.Add, "Stage hunk"));
                Assert.Single(recorded);
                Assert.Equal(Work().TrimEnd('\n'), repo.Git("show", ":f"));

                var ctx = new TestUndoContext(repo.Path);
                Assert.True(await recorded[0].UndoAsync(ctx));
                Assert.Equal(Base.TrimEnd('\n'), repo.Git("show", ":f"));
                Assert.True(await recorded[0].RedoAsync(ctx));
                Assert.Equal(Work().TrimEnd('\n'), repo.Git("show", ":f"));
            }
            finally
            {
                File.Delete(tmp);
            }
        }

        [Fact]
        public async Task BlockUnstageOverTwoHunksIsOneUndoEntry()
        {
            var (repo, diff, parts) = await SetupAsync(true);
            using var _ = repo;
            var tmp = Tmp();
            try
            {
                var plan = LinePlanner.Build(diff, null, "f", parts, LineAction.Unstage, true, tmp);
                var recorded = new List<IndexChangeAction>();
                Assert.True(await UndoRecorder.TrackIndexChangeAsync(repo.Path,
                    () => new SourceGit.Commands.Apply(repo.Path, tmp, true, "nowarn", plan.ApplyArgs).ExecAsync(), recorded.Add, "Unstage hunk"));
                Assert.Single(recorded);
                Assert.Equal(Base.TrimEnd('\n'), repo.Git("show", ":f"));
                Assert.True(await recorded[0].UndoAsync(new TestUndoContext(repo.Path)));
                Assert.Equal(Work().TrimEnd('\n'), repo.Git("show", ":f"));
            }
            finally
            {
                File.Delete(tmp);
            }
        }

        [Fact]
        public async Task BlockDiscardOverTwoHunksIsOneSnapshotAndOneRedoApply()
        {
            var (repo, diff, parts) = await SetupAsync(false);
            using var _ = repo;
            var tmp = Tmp();
            try
            {
                var plan = LinePlanner.Build(diff, null, "f", parts, LineAction.Discard, true, tmp);
                var recorded = new List<DiscardAction>();
                Assert.True(await UndoRecorder.TrackHunkDiscardAsync(repo.Path, "Discard hunk", "f", tmp,
                    () => new SourceGit.Commands.Apply(repo.Path, tmp, true, "nowarn", plan.ApplyArgs).ExecAsync(), plan.ApplyArgs, recorded.Add, null));
                Assert.Single(recorded);
                Assert.Equal(Base, repo.Read("f"));

                var ctx = new TestUndoContext(repo.Path);
                Assert.True(await recorded[0].UndoAsync(ctx));
                Assert.Equal(Work(), repo.Read("f"));
                Assert.True(await recorded[0].RedoAsync(ctx)); // the single combined patch, applied once
                Assert.Equal(Base, repo.Read("f"));
                await recorded[0].ReleaseAsync(repo.Path);
            }
            finally
            {
                File.Delete(tmp);
            }
        }
    }
}
