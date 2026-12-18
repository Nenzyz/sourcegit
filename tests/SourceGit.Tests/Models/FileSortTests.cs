using System;
using System.Collections.Generic;
using System.Linq;
using SourceGit.Models;
using SourceGit.ViewModels;
using Xunit;

namespace SourceGit.Tests.Sorting
{
    [CollectionDefinition("FileSort", DisableParallelization = true)]
    public class FileSortCollection { }

    // Restores the process-wide switch whatever a test does, so test order can never leak state.
    public sealed class FinderScope : IDisposable
    {
        private readonly bool _old = FileSort.FinderStyle;

        public FinderScope(bool on)
        {
            FileSort.FinderStyle = on;
        }

        public void Dispose()
        {
            FileSort.FinderStyle = _old;
        }
    }

    [Collection("FileSort")]
    public class FileSortComparerTests
    {
        private readonly Xunit.Abstractions.ITestOutputHelper _output;

        public FileSortComparerTests(Xunit.Abstractions.ITestOutputHelper output)
        {
            _output = output;
        }

        private static List<string> SortPaths(params string[] paths)
        {
            var list = paths.ToList();
            list.Sort(FileSort.ComparePaths);
            return list;
        }

        [Fact]
        public void FoldersAreInterleavedWithFiles()
        {
            Assert.Equal(["a.txt", "b/x.txt", "c.txt", "d/y.txt"], SortPaths("d/y.txt", "c.txt", "b/x.txt", "a.txt"));
        }

        [Fact]
        public void NumericRunsCompareAsNumbers()
        {
            Assert.Equal(["file2", "file10"], SortPaths("file10", "file2"));
            Assert.Equal(["v1.9", "v1.10"], SortPaths("v1.10", "v1.9"));
        }

        [Fact]
        public void CaseIsIgnoredBeforeTieBreak()
        {
            Assert.Equal(["apple", "Banana", "cherry"], SortPaths("cherry", "Banana", "apple"));
        }

        [Fact]
        public void NamesDifferingOnlyByCaseAreStableAndDeterministic()
        {
            var one = SortPaths("readme", "README");
            var two = SortPaths("README", "readme");
            Assert.Equal(one, two);
            Assert.NotEqual(0, FileSort.CompareNames("readme", "README"));
            Assert.Equal(0, FileSort.CompareNames("same", "same"));
        }

        [Fact]
        public void AccentsSortNextToTheirBaseLetter()
        {
            Assert.Equal(["eclair", "éclair", "fig"], SortPaths("fig", "éclair", "eclair"));
        }

        [Fact]
        public void LeadingZerosAreNumericallyEqualButTieBrokenDeterministically()
        {
            var sorted = SortPaths("f10", "f02", "f2", "f1");
            Assert.Equal("f1", sorted[0]);
            Assert.Equal("f10", sorted[3]);
            Assert.Equal(sorted, SortPaths("f1", "f2", "f02", "f10"));
        }

        [Fact]
        public void EmptyAndEqualInputs()
        {
            Assert.Equal(0, FileSort.ComparePaths("", ""));
            Assert.True(FileSort.ComparePaths("", "a") < 0);
            Assert.Empty(SortPaths());
        }

        [Fact]
        public void DeepPathsCompareComponentByComponent()
        {
            // a plain string compare would put "a-b/x" before "a/x" ('-' < '/'); component-wise "a" < "a-b".
            Assert.Equal(["a/x", "a/y", "a-b/x"], SortPaths("a-b/x", "a/y", "a/x"));
            Assert.Equal(["d2/z", "d10/a"], SortPaths("d10/a", "d2/z"));
            Assert.Equal(["a/b/c", "a/b/c/d"], SortPaths("a/b/c/d", "a/b/c"));
        }

        [Fact]
        public void OnlyForwardSlashSplitsComponents()
        {
            // git paths always use '/'; on Linux a file name may legally contain a backslash.
            Assert.NotEqual(0, FileSort.ComparePaths("a/b", "a\\b"));
            // one component "a\\b" sits after the folder "a" (prefix) and before "b"
            Assert.Equal(["a/z", "a\\b", "b"], SortPaths("b", "a\\b", "a/z"));
        }

        [Fact]
        public void CaseOnlyAndLeadingZeroSiblingsDecideAtTheirOwnLevel()
        {
            // the sibling tie-break must win before deeper components are looked at
            Assert.Equal(["A/y", "a/x"], SortPaths("a/x", "A/y"));
            Assert.Equal(["01/z", "1/a"], SortPaths("1/a", "01/z"));
        }

        [Fact]
        public void AllocationsStayNegligible()
        {
            var a = "src/very/deep/folder/File10.cs";
            var b = "src/very/deep/folder/file2.cs";
            FileSort.ComparePaths(a, b); // warm up (culture data, probe)
            var before = GC.GetAllocatedBytesForCurrentThread();
            for (var i = 0; i < 10000; i++)
                FileSort.ComparePaths(a, b);
            var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
            _output.WriteLine($"allocated {allocated} bytes for 10000 compares");
            Assert.True(allocated < 64 * 1024, $"allocated {allocated} bytes");
        }

        [Fact]
        public void ParallelSortsWithDifferentCulturesAgreeAndNeverThrow()
        {
            string[] sample = ["file10", "File2", "a/b/x", "A/y", "01/z", "1/a", "é/a", "e/b", "d10/a", "d2/z"];
            var expected = sample.ToList();
            using (new FinderScope(true))
            {
                expected.Sort(FileSort.ComparePaths);

                var cultures = new[] { "en-US", "de-DE", "fr-FR", "en-US" };
                var results = new System.Collections.Concurrent.ConcurrentBag<List<string>>();
                var errors = new System.Collections.Concurrent.ConcurrentBag<Exception>();
                using var gate = new System.Threading.ManualResetEventSlim(false);
                var threads = new List<System.Threading.Thread>();
                for (var t = 0; t < 16; t++)
                {
                    var culture = cultures[t % cultures.Length];
                    var thread = new System.Threading.Thread(() =>
                    {
                        try
                        {
                            System.Globalization.CultureInfo.CurrentCulture = new System.Globalization.CultureInfo(culture);
                            gate.Wait();
                            for (var i = 0; i < 200; i++)
                            {
                                var list = sample.Reverse().ToList();
                                list.Sort(FileSort.ComparePaths);
                                if (i == 199)
                                    results.Add(list);
                            }
                        }
                        catch (Exception e)
                        {
                            errors.Add(e);
                        }
                    });
                    threads.Add(thread);
                    thread.Start();
                }

                gate.Set();
                foreach (var t in threads)
                    t.Join();

                Assert.Empty(errors);
                Assert.Equal(16, results.Count);
                foreach (var r in results)
                    Assert.Equal(expected, r);
            }
        }

        [Fact]
        public void SortingTwentyThousandPathsIsReasonable()
        {
            var rnd = new Random(42);
            var paths = new List<string>();
            for (var i = 0; i < 20000; i++)
                paths.Add($"dir{rnd.Next(50)}/Sub{rnd.Next(30)}/File{rnd.Next(5000)}.cs");

            var sw = System.Diagnostics.Stopwatch.StartNew();
            paths.Sort(FileSort.ComparePaths);
            sw.Stop();
            _output.WriteLine($"sorted 20000 paths in {sw.ElapsedMilliseconds} ms"); // informational only, never asserted
            for (var i = 1; i < paths.Count; i++)
                Assert.True(FileSort.ComparePaths(paths[i - 1], paths[i]) <= 0);
        }

        [Fact]
        public void DispatchersFollowTheSwitch()
        {
            using (new FinderScope(false))
            {
                Assert.Equal(NumericSort.Compare("b", "a/x") > 0, FileSort.CompareChangePaths("b", "a/x") > 0);
                Assert.True(FileSort.CompareTreeEntries("z.txt", "z.txt", false, "a", "a", true) > 0); // folders first
            }

            using (new FinderScope(true))
            {
                Assert.True(FileSort.CompareTreeEntries("b.txt", "b.txt", false, "c", "c", true) < 0);
                Assert.True(FileSort.CompareTreeEntries("a", "a", true, "b.txt", "b.txt", false) < 0);
            }
        }
    }

    [Collection("FileSort")]
    public class FileSortBuilderTests
    {
        private static List<Change> Changes(params string[] paths) => Changes((IEnumerable<string>)paths);

        private static List<Change> Changes(IEnumerable<string> paths)
        {
            return paths.Select(p => new Change { Path = p, WorkTree = ChangeState.Modified }).ToList();
        }

        private static List<string> Flatten(List<ChangeTreeNode> nodes)
        {
            var result = new List<string>();
            foreach (var n in nodes)
            {
                result.Add(n.IsFolder ? n.DisplayName + "/" : n.DisplayName);
                if (n.IsFolder)
                    result.AddRange(Flatten(n.Children));
            }
            return result;
        }

        [Fact]
        public void TreeKeepsFoldersFirstWhenOff()
        {
            var old = FileSort.FinderStyle;
            try
            {
                FileSort.FinderStyle = false;
                var tree = ChangeTreeNode.Build(Changes("a.txt", "b/x.txt", "c.txt"), new HashSet<string>(), false);
                Assert.Equal(["b/", "x.txt", "a.txt", "c.txt"], Flatten(tree));
            }
            finally { FileSort.FinderStyle = old; }
        }

        [Fact]
        public void TreeInterleavesFoldersAndSortsNaturallyWhenOn()
        {
            var old = FileSort.FinderStyle;
            try
            {
                FileSort.FinderStyle = true;
                var tree = ChangeTreeNode.Build(Changes("file10", "File2", "b/x.txt", "a.txt", "b/Sub2/f", "b/sub10/f"), new HashSet<string>(), false);
                Assert.Equal(["a.txt", "b/", "Sub2/", "f", "sub10/", "f", "x.txt", "File2", "file10"], Flatten(tree));
            }
            finally { FileSort.FinderStyle = old; }
        }

        [Fact]
        public void TreeCompactFoldersStillWorkWhenOn()
        {
            var old = FileSort.FinderStyle;
            try
            {
                FileSort.FinderStyle = true;
                var tree = ChangeTreeNode.Build(Changes("z.txt", "a/b/c.txt"), new HashSet<string>(), true);
                Assert.Equal(["a / b/", "c.txt", "z.txt"], Flatten(tree));
            }
            finally { FileSort.FinderStyle = old; }
        }

        private static void Leaves(List<ChangeTreeNode> nodes, List<string> into)
        {
            foreach (var n in nodes)
            {
                if (n.IsFolder)
                    Leaves(n.Children, into);
                else
                    into.Add(n.FullPath);
            }
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void FlatListOrderEqualsDepthFirstTreeOrder(bool compact)
        {
            using var _ = new FinderScope(true);
            string[] paths =
            [
                "a/b/x.txt", "a b.txt", "a-x", "A/y", "a/x", "01/z", "1/a", "File10", "file2", "File2",
                "d10/a", "d2/z", "d2/Z", "z", "Z", "a/b/c/d.txt", "é/a", "e/b", "10", "9"
            ];
            var tree = ChangeTreeNode.Build(Changes(paths), new HashSet<string>(), compact);
            var treeOrder = new List<string>();
            Leaves(tree, treeOrder);

            var flat = paths.ToList();
            flat.Sort(FileSort.ComparePaths);
            Assert.Equal(flat, treeOrder);
        }

        [Fact]
        public void CompactedFolderSortsByItsRealPathAmongSiblings()
        {
            using var _ = new FinderScope(true);
            var tree = ChangeTreeNode.Build(Changes("a/b/x.txt", "a b.txt", "a-x"), new HashSet<string>(), true);
            Assert.Equal(["a / b/", "x.txt", "a b.txt", "a-x"], Flatten(tree));
        }

        [Fact]
        public void CaseOnlyAndLeadingZeroSiblingsMatchTheFlatTieBreak()
        {
            using var _ = new FinderScope(true);
            var tree = ChangeTreeNode.Build(Changes("a/x", "A/y", "1/a", "01/z"), new HashSet<string>(), false);
            Assert.Equal(["01/", "z", "1/", "a", "A/", "y", "a/", "x"], Flatten(tree));
        }

        [Fact]
        public void ListSortUsesTheSharedComparer()
        {
            var old = FileSort.FinderStyle;
            try
            {
                var changes = Changes("d/y", "c", "b/x", "a");
                FileSort.FinderStyle = true;
                changes.Sort((l, r) => FileSort.CompareChangePaths(l.Path, r.Path));
                Assert.Equal(["a", "b/x", "c", "d/y"], changes.Select(c => c.Path));
            }
            finally { FileSort.FinderStyle = old; }
        }
    }
}

namespace SourceGit.Tests.Sorting
{
    [Collection("FileSort")]
    public class FileSortPreferenceTests
    {
        // JsonCodeGen is internal to the app; reach the source-generated type info by reflection.
        private static System.Text.Json.Serialization.Metadata.JsonTypeInfo<Preferences> TypeInfo()
        {
            var ctx = typeof(Preferences).Assembly.GetType("SourceGit.JsonCodeGen")!;
            var def = ctx.GetProperty("Default")!.GetValue(null)!;
            return (System.Text.Json.Serialization.Metadata.JsonTypeInfo<Preferences>)ctx.GetProperty("Preferences")!.GetValue(def)!;
        }

        [Fact]
        public void OptionRoundTripsThroughPreferencesJson()
        {
            var old = FileSort.FinderStyle;
            try
            {
                var prefs = new Preferences();
                prefs.SortFilesLikeFinder = true;
                var json = System.Text.Json.JsonSerializer.Serialize(prefs, TypeInfo());
                Assert.Contains("\"SortFilesLikeFinder\":true", json.Replace(" ", "").Replace("\n", "").Replace("\r", ""));

                FileSort.FinderStyle = false;
                var back = System.Text.Json.JsonSerializer.Deserialize(json, TypeInfo());
                Assert.True(back.SortFilesLikeFinder);
                Assert.True(FileSort.FinderStyle);
            }
            finally { FileSort.FinderStyle = old; }
        }

        [Fact]
        public void NewPreferencesDefaultToOff()
        {
            var old = FileSort.FinderStyle;
            try
            {
                FileSort.FinderStyle = false;
                var json = "{}";
                var back = System.Text.Json.JsonSerializer.Deserialize(json, TypeInfo());
                Assert.False(back.SortFilesLikeFinder);
            }
            finally { FileSort.FinderStyle = old; }
        }
    }
}
