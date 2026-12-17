using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using Xunit;
using Snap = SourceGit.Commands.WorkingTreeSnapshot;

namespace SourceGit.Tests.Commands
{
    [Collection("TempFiles")]
    public class WorkingTreeSnapshotTests
    {
        private static TempRepo Base()
        {
            var repo = new TempRepo();
            repo.Write(".gitignore", "*.log\n");
            repo.Write("tracked.txt", "v1");
            repo.Write("gone.txt", "will be deleted");
            repo.Write("bin.dat", "\u0000\u0001\u0002binary");
            repo.Commit("base");
            return repo;
        }

        [Fact]
        public async Task RestoresModifiedDeletedUntrackedAndIndex()
        {
            using var repo = Base();
            repo.Write("tracked.txt", "v2-staged");
            repo.Git("add", "tracked.txt");
            repo.Write("tracked.txt", "v3-worktree");
            File.Delete(Path.Combine(repo.Path, "gone.txt"));
            repo.Write("new/untracked.txt", "u");
            var indexBefore = repo.Git("write-tree");

            var s = await Snap.CaptureAsync(repo.Path, null, false);
            Assert.NotNull(s);

            repo.Git("reset", "-q", "--hard");
            repo.Git("clean", "-fdq");

            Assert.True(await Snap.RestoreAsync(repo.Path, s, null));
            Assert.Equal("v3-worktree", repo.Read("tracked.txt"));
            Assert.False(repo.Exists("gone.txt"));
            Assert.Equal("u", repo.Read("new/untracked.txt"));
            Assert.Equal(indexBefore, repo.Git("write-tree"));
        }

        [Fact]
        public async Task RestoreDeletesFilesCreatedAfterCapture()
        {
            using var repo = Base();
            var s = await Snap.CaptureAsync(repo.Path, null, false);
            repo.Write("later.txt", "created later");

            Assert.True(await Snap.RestoreAsync(repo.Path, s, null));
            Assert.False(repo.Exists("later.txt"));
        }

        [Fact]
        public async Task PathScopedRestoreLeavesOtherFilesAlone()
        {
            using var repo = Base();
            repo.Write("tracked.txt", "changed");
            repo.Write("bin.dat", "other change");
            var s = await Snap.CaptureAsync(repo.Path, new List<string> { "tracked.txt" }, false);

            repo.Git("checkout", "--", "tracked.txt");
            repo.Write("bin.dat", "changed again");

            Assert.True(await Snap.RestoreAsync(repo.Path, s, null));
            Assert.Equal("changed", repo.Read("tracked.txt"));
            Assert.Equal("changed again", repo.Read("bin.dat"));
        }

        [Fact]
        public async Task IgnoredFilesOnlyWhenRequested()
        {
            using var repo = Base();
            repo.Write("debug.log", "log");
            var s = await Snap.CaptureAsync(repo.Path, null, true);
            repo.Git("clean", "-fdxq");
            Assert.False(repo.Exists("debug.log"));

            Assert.True(await Snap.RestoreAsync(repo.Path, s, null));
            Assert.Equal("log", repo.Read("debug.log"));
        }

        [Fact]
        public async Task BinaryAndExecutableBitSurvive()
        {
            using var repo = Base();
            repo.Write("bin.dat", "\u0000\u0005changed");
            if (!System.OperatingSystem.IsWindows())
                File.SetUnixFileMode(Path.Combine(repo.Path, "tracked.txt"), UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            var s = await Snap.CaptureAsync(repo.Path, null, false);
            repo.Git("reset", "-q", "--hard");

            Assert.True(await Snap.RestoreAsync(repo.Path, s, null));
            Assert.Equal("\u0000\u0005changed", repo.Read("bin.dat"));
            if (!System.OperatingSystem.IsWindows())
                Assert.True(File.GetUnixFileMode(Path.Combine(repo.Path, "tracked.txt")).HasFlag(UnixFileMode.UserExecute));
        }

        [Fact]
        public async Task CaptureFailsDuringConflict()
        {
            using var repo = Base();
            repo.Git("checkout", "-q", "-b", "other");
            repo.Write("tracked.txt", "other");
            repo.Commit();
            repo.Git("checkout", "-q", "main");
            repo.Write("tracked.txt", "main");
            repo.Commit();
            try
            { repo.Git("merge", "other"); }
            catch { }

            Assert.Null(await Snap.CaptureAsync(repo.Path, null, false));
        }

        [Fact]
        public async Task CaptureWorksInUnbornRepo()
        {
            using var repo = new TempRepo();
            repo.Write("a.txt", "a");
            var s = await Snap.CaptureAsync(repo.Path, null, false);
            Assert.NotNull(s);
            File.Delete(Path.Combine(repo.Path, "a.txt"));
            Assert.True(await Snap.RestoreAsync(repo.Path, s, null));
            Assert.Equal("a", repo.Read("a.txt"));
        }

        [Fact]
        public async Task NestedIgnoredFilesFollowIncludeIgnoredFlag()
        {
            using var repo = Base();
            repo.Write("sub/.gitignore", "*.tmp\n");
            repo.Commit("nested ignore");
            repo.Write("sub/cache.tmp", "cached");
            repo.Write("sub/keep.txt", "keep");

            var without = await Snap.CaptureAsync(repo.Path, null, false);
            var with = await Snap.CaptureAsync(repo.Path, null, true);
            repo.Git("clean", "-fdxq");

            Assert.True(await Snap.RestoreAsync(repo.Path, without, null));
            Assert.Equal("keep", repo.Read("sub/keep.txt"));
            Assert.False(repo.Exists("sub/cache.tmp"));

            Assert.True(await Snap.RestoreAsync(repo.Path, with, null));
            Assert.Equal("cached", repo.Read("sub/cache.tmp"));
        }

        [Fact]
        public async Task LfsPointerFilesAreRestoredAsPlainText()
        {
            using var repo = Base();
            var pointer = "version https://git-lfs.github.com/spec/v1\noid sha256:4d7a214614ab2935c943f9e0ff69d22eadbb8f32b1258daaa5e2ca24d17e2393\nsize 12345\n";
            repo.Write("big.bin", pointer);
            repo.Commit("pointer");
            repo.Write("big.bin", pointer.Replace("12345", "54321"));
            var s = await Snap.CaptureAsync(repo.Path, new List<string> { "big.bin" }, false);
            repo.Git("checkout", "--", "big.bin");

            Assert.True(await Snap.RestoreAsync(repo.Path, s, null));
            Assert.Contains("size 54321", repo.Read("big.bin"));
        }

        [Fact]
        public async Task RefsArePinnedReleasedAndCleanedUp()
        {
            using var repo = Base();
            var s1 = await Snap.CaptureAsync(repo.Path, null, false);
            var s2 = await Snap.CaptureAsync(repo.Path, null, false);
            Assert.Equal(4, repo.Git("for-each-ref", "refs/sourcegit/undo/").Split('\n').Length);

            await Snap.ReleaseAsync(repo.Path, s1);
            Assert.Equal(2, repo.Git("for-each-ref", "refs/sourcegit/undo/").Split('\n').Length);

            await SourceGit.Commands.UndoSession.RemoveSessionAsync(repo.Path, SourceGit.Commands.UndoSession.SessionOf(repo.Path));
            Assert.Equal(string.Empty, repo.Git("for-each-ref", "refs/sourcegit/undo/"));
        }
        private static int TempLeftovers() => Directory.GetFiles(Path.GetTempPath(), "sourcegit-undo-*").Length;

        [Fact]
        public async Task NestedRepositoryIsSkippedNotDeleted()
        {
            using var repo = Base();
            var s = await Snap.CaptureAsync(repo.Path, null, false);
            repo.Write("inner/f.txt", "x");
            repo.Git("-C", "inner", "init", "-q");
            Assert.EndsWith("/", repo.Git("ls-files", "--others", "--exclude-standard").Split('\n')[^1]);

            Assert.True(await Snap.RestoreAsync(repo.Path, s, null));
            Assert.True(Directory.Exists(Path.Combine(repo.Path, "inner", ".git")));
            Assert.Equal("x", repo.Read("inner/f.txt"));
        }

        [Fact]
        public async Task DeleteFailureReturnsFalseButProcessesOtherFiles()
        {
            if (System.OperatingSystem.IsWindows())
                return;

            using var repo = Base();
            var s = await Snap.CaptureAsync(repo.Path, null, false);
            repo.Write("locked/a.txt", "a");
            repo.Write("free.txt", "f");
            var locked = Path.Combine(repo.Path, "locked");
            File.SetUnixFileMode(locked, UnixFileMode.UserRead | UnixFileMode.UserExecute);
            try
            {
                var log = new StringLog();
                Assert.False(await Snap.RestoreAsync(repo.Path, s, log));
                Assert.Contains("locked/a.txt", log.Text);
                Assert.False(repo.Exists("free.txt"));
            }
            finally
            {
                File.SetUnixFileMode(locked, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            }
        }

        [Fact]
        public async Task EmptyPathListIsInvalid()
        {
            using var repo = Base();
            Assert.Null(await Snap.CaptureAsync(repo.Path, new List<string>(), false));

            var s = await Snap.CaptureAsync(repo.Path, null, false);
            var empty = new SourceGit.Models.WorkingTreeSnapshot
            {
                Id = s.Id,
                IndexCommit = s.IndexCommit,
                WorktreeCommit = s.WorktreeCommit,
                Paths = new List<string>(),
            };
            Assert.False(await Snap.RestoreAsync(repo.Path, empty, null));
        }

        [Fact]
        public async Task PathsWithGlobCharactersAreLiteral()
        {
            if (System.OperatingSystem.IsWindows())
                return;

            using var repo = Base();
            repo.Write("a[1]*.txt", "base");
            repo.Write("a1x.txt", "base");
            repo.Commit("globs");
            repo.Write("a[1]*.txt", "lit-mod");
            var s = await Snap.CaptureAsync(repo.Path, new List<string> { "a[1]*.txt" }, false);
            Assert.NotNull(s);

            repo.Write("a[1]*.txt", "base");
            repo.Write("a1x.txt", "x-changed");
            Assert.True(await Snap.RestoreAsync(repo.Path, s, null));
            Assert.Equal("lit-mod", repo.Read("a[1]*.txt"));
            Assert.Equal("x-changed", repo.Read("a1x.txt"));
        }

        [Fact]
        public async Task FailedCaptureLeavesNoTempFiles()
        {
            using var repo = Base();
            var before = TempLeftovers();

            // a path that exists nowhere makes `git add` fail after the temp files exist
            Assert.Null(await Snap.CaptureAsync(repo.Path, new List<string> { "no-such-file.txt" }, false));
            Assert.Equal(before, TempLeftovers());
        }

        [Fact]
        public async Task ScopedRestoreDeletesNewFileInsideScopedDirectoryOnly()
        {
            using var repo = Base();
            repo.Write("dir/old.txt", "old");
            repo.Commit("dir");
            var s = await Snap.CaptureAsync(repo.Path, new List<string> { "dir" }, false);
            repo.Write("dir/new.txt", "new");
            repo.Write("outside.txt", "keep");

            Assert.True(await Snap.RestoreAsync(repo.Path, s, null));
            Assert.False(repo.Exists("dir/new.txt"));
            Assert.Equal("old", repo.Read("dir/old.txt"));
            Assert.Equal("keep", repo.Read("outside.txt"));
        }

        [Fact]
        public async Task RestoreFailingAfterReadTreeReturnsFalse()
        {
            using var repo = Base();
            repo.Write("tracked.txt", "staged");
            repo.Git("add", "tracked.txt");
            var indexTree = repo.Git("write-tree");
            var s = await Snap.CaptureAsync(repo.Path, null, false);
            repo.Git("reset", "-q", "--hard");

            var broken = new SourceGit.Models.WorkingTreeSnapshot
            {
                Id = s.Id,
                IndexCommit = s.IndexCommit,
                WorktreeCommit = new string('d', 40),
                Paths = null,
            };
            Assert.False(await Snap.RestoreAsync(repo.Path, broken, null));
            Assert.Equal(indexTree, repo.Git("write-tree")); // read-tree had already run
        }

        private class StringLog : SourceGit.Models.ICommandLog
        {
            public string Text => _sb.ToString();
            public void AppendLine(string line) => _sb.AppendLine(line);
            private readonly System.Text.StringBuilder _sb = new();
        }
    }
}
