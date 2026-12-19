using SourceGit.Tests;

namespace SourceGit.UiTests
{
    internal static class Fixtures
    {
        // Two hunks: line 2 and line 30 change (4 context lines each side keeps them apart).
        public static string Numbered(int n = 40, params (int line, string text)[] edits)
        {
            var lines = new string[n];
            for (var i = 0; i < n; i++)
                lines[i] = $"line{i + 1}";
            foreach (var (line, text) in edits)
                lines[line - 1] = text;
            return string.Join("\n", lines) + "\n";
        }

        /// <summary>Committed 40-line file "f.txt"; working copy then edited by <paramref name="edits"/>.</summary>
        public static TempRepo WithEdits(params (int line, string text)[] edits)
        {
            var repo = new TempRepo();
            repo.Write("f.txt", Numbered());
            repo.Commit("base");
            repo.Write("f.txt", Numbered(40, edits));
            return repo;
        }

        /// <summary>Committed file "f.txt" of <paramref name="count"/> numbered lines; the working copy then replaces lines [from..to] (1-based) by <paramref name="replacement"/>.</summary>
        public static TempRepo WithReplacedBlock(int from, int to, string[] replacement, int count = 40)
        {
            var repo = new TempRepo();
            var lines = new System.Collections.Generic.List<string>();
            for (var i = 1; i <= count; i++)
                lines.Add($"line{i}");
            repo.Write("f.txt", string.Join("\n", lines) + "\n");
            repo.Commit("base");
            lines.RemoveRange(from - 1, to - from + 1);
            lines.InsertRange(from - 1, replacement);
            repo.Write("f.txt", string.Join("\n", lines) + "\n");
            return repo;
        }

        /// <summary>"f.txt" with line 2 staged and line 30 still unstaged (a partially staged file).</summary>
        public static TempRepo WithPartialFile()
        {
            var repo = new TempRepo();
            repo.Write("f.txt", Numbered());
            repo.Commit("base");
            repo.Write("f.txt", Numbered(40, (2, "staged edit")));
            repo.Git("add", "f.txt");
            repo.Write("f.txt", Numbered(40, (2, "staged edit"), (30, "unstaged edit")));
            return repo;
        }

        /// <summary>Committed a.txt, d/b.txt, d/c.txt, all modified; only d/b.txt staged (folder "d" is partly staged).</summary>
        public static TempRepo WithFolderMix()
        {
            var repo = new TempRepo();
            repo.Write("a.txt", "a1\n");
            repo.Write("d/b.txt", "b1\n");
            repo.Write("d/c.txt", "c1\n");
            repo.Commit("base");
            repo.Write("a.txt", "a2\n");
            repo.Write("d/b.txt", "b2\n");
            repo.Write("d/c.txt", "c2\n");
            repo.Git("add", "d/b.txt");
            return repo;
        }

        /// <summary>A merge conflict on c.txt (UU).</summary>
        public static TempRepo WithConflict()
        {
            var repo = new TempRepo();
            repo.MakeMergeConflict();
            return repo;
        }
    }
}
