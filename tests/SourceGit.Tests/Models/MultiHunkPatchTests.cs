using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using SourceGit.Models;
using Xunit;

namespace SourceGit.Tests.LinePatching
{
    // One combined patch for several hunks: a single apply that moves every hunk or none (atomic).
    public class MultiHunkPatchTests
    {
        private static readonly string Base = string.Join("\n", Enumerable.Range(1, 40)) + "\n";

        // hunk 1: line 2 modified, hunk 2: "x" inserted after 20, hunk 3: line 38 deleted
        private static string Work()
        {
            var l = Enumerable.Range(1, 40).Select(i => i.ToString()).ToList();
            l[1] = "TWO";
            l.Insert(20, "x");
            l.RemoveAt(38); // was line 38 (index shifts by the insert)
            return string.Join("\n", l) + "\n";
        }

        private static List<(int, IEnumerable<int>)> AllHunks(TextDiff diff)
        {
            var result = new List<(int, IEnumerable<int>)>();
            var hunk = -1;
            List<int> cur = null;
            for (var i = 0; i < diff.Lines.Count; i++)
            {
                var t = diff.Lines[i].Type;
                if (t == TextDiffLineType.Indicator)
                {
                    if (cur != null)
                        result.Add((hunk, cur));
                    hunk = i;
                    cur = new List<int>();
                }
                else if (t is TextDiffLineType.Added or TextDiffLineType.Deleted)
                {
                    cur.Add(i);
                }
            }

            if (cur != null)
                result.Add((hunk, cur));
            return result;
        }

        private static async Task<bool> ApplyAsync(TempRepo repo, TextDiff diff, IReadOnlyList<(int, IEnumerable<int>)> hunks, LineAction action)
        {
            var tmp = Path.Combine(Path.GetTempPath(), "ls-test-" + System.Guid.NewGuid().ToString("N") + ".patch");
            try
            {
                var patch = LinePatchBuilder.TryWriteMany(diff, "f", hunks, action, tmp);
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
        public async Task StageThreeHunksInOneApply()
        {
            using var repo = new TempRepo();
            repo.Write("f", Base);
            repo.Commit();
            repo.Write("f", Work());
            var diff = await LinePatchBuilderTests.DiffAsync(repo, "f", true);
            var hunks = AllHunks(diff);
            Assert.Equal(3, hunks.Count);
            Assert.True(await ApplyAsync(repo, diff, hunks, LineAction.Stage));
            Assert.Equal(Work(), repo.Git("show", ":f") + "\n");
            Assert.Equal("", repo.Git("diff"));
        }

        [Fact]
        public async Task UnstageThreeHunksInOneApply()
        {
            using var repo = new TempRepo();
            repo.Write("f", Base);
            repo.Commit();
            repo.Write("f", Work());
            repo.Git("add", "f");
            var diff = await LinePatchBuilderTests.DiffAsync(repo, "f", false);
            Assert.True(await ApplyAsync(repo, diff, AllHunks(diff), LineAction.Unstage));
            Assert.Equal(Base.TrimEnd('\n'), repo.Git("show", ":f"));
        }

        [Fact]
        public async Task DiscardThreeHunksInOneApply()
        {
            using var repo = new TempRepo();
            repo.Write("f", Base);
            repo.Commit();
            repo.Write("f", Work());
            var diff = await LinePatchBuilderTests.DiffAsync(repo, "f", true);
            Assert.True(await ApplyAsync(repo, diff, AllHunks(diff), LineAction.Discard));
            Assert.Equal(Base, repo.Read("f"));
        }

        [Fact]
        public async Task OnlySomeHunksAndAHunkWithoutChangesYieldsNull()
        {
            using var repo = new TempRepo();
            repo.Write("f", Base);
            repo.Commit();
            repo.Write("f", Work());
            var diff = await LinePatchBuilderTests.DiffAsync(repo, "f", true);
            var hunks = AllHunks(diff);

            // first and last hunk only
            Assert.True(await ApplyAsync(repo, diff, [hunks[0], hunks[2]], LineAction.Stage));
            var staged = repo.Git("show", ":f").Split('\n');
            Assert.Equal("TWO", staged[1]);
            Assert.DoesNotContain("x", staged);

            var tmp = Path.Combine(Path.GetTempPath(), "ls-test-" + System.Guid.NewGuid().ToString("N") + ".patch");
            try
            {
                Assert.Null(LinePatchBuilder.TryWriteMany(diff, "f", [hunks[0], (hunks[1].Item1, new List<int>())], LineAction.Stage, tmp));
            }
            finally
            {
                File.Delete(tmp);
            }
        }
    }
}
