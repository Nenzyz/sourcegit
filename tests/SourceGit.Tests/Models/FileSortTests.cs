using System.Collections.Generic;
using System.Linq;
using SourceGit.Models;
using SourceGit.ViewModels;
using Xunit;

namespace SourceGit.Tests.Sorting
{
    [CollectionDefinition("FileSort", DisableParallelization = true)]
    public class FileSortCollection { }

    [Collection("FileSort")]
    public class FileSortComparerTests
    {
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
        public void MixedSeparatorsAreTreatedAsComponentBoundaries()
        {
            Assert.Equal(0, FileSort.ComparePaths("a/b", "a\\b"));
        }

        [Fact]
        public void DispatchersFollowTheSwitch()
        {
            var old = FileSort.FinderStyle;
            try
            {
                FileSort.FinderStyle = false;
                Assert.Equal(NumericSort.Compare("b", "a/x") > 0, FileSort.CompareChangePaths("b", "a/x") > 0);
                Assert.True(FileSort.CompareTreeEntries("z.txt", false, "a", true) > 0); // folders first
                FileSort.FinderStyle = true;
                Assert.True(FileSort.CompareTreeEntries("b.txt", false, "c", true) < 0);
                Assert.True(FileSort.CompareTreeEntries("a", true, "b.txt", false) < 0);
            }
            finally
            {
                FileSort.FinderStyle = old;
            }
        }
    }

    [Collection("FileSort")]
    public class FileSortBuilderTests
    {
        private static List<Change> Changes(params string[] paths)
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
