using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using SourceGit.Commands;
using Xunit;
using Snap = SourceGit.Commands.WorkingTreeSnapshot;

namespace SourceGit.Tests.Commands
{
    [Collection("UndoBackupRoot")]
    public class UndoBackupTests
    {
        [Fact]
        public async Task SnapshotBacksUpAndRestoresNestedRepo()
        {
            var old = UndoBackup.Root;
            UndoBackup.Root = Directory.CreateTempSubdirectory("sgbak-").FullName;
            try
            {
                using var repo = new TempRepo();
                repo.Write("a.txt", "a");
                repo.Commit();
                repo.MakeNestedRepo("nested");
                var nestedHead = File.ReadAllText(Path.Combine(repo.Path, "nested/.git/HEAD"));

                var s = await Snap.CaptureAsync(repo.Path, null, false);
                Assert.NotNull(s);
                Assert.Single(s.Backups);
                Assert.Equal("nested", s.Backups[0].Path);
                Assert.DoesNotContain(await new QueryTreeEntries(repo.Path, s.WorktreeCommit).GetResultAsync(), e => e.Path == "nested");

                Directory.Delete(Path.Combine(repo.Path, "nested"), true);
                Assert.True(await Snap.RestoreAsync(repo.Path, s, null));
                Assert.Equal("untracked", File.ReadAllText(Path.Combine(repo.Path, "nested/u.txt")));
                Assert.Equal(nestedHead, File.ReadAllText(Path.Combine(repo.Path, "nested/.git/HEAD")));

                await Snap.ReleaseAsync(repo.Path, s);
                Assert.False(Directory.Exists(s.Backups[0].Folder));
            }
            finally
            {
                UndoBackup.Root = old;
            }
        }

        [Fact]
        public async Task RestoreReplacesChangedNestedRepo()
        {
            var old = UndoBackup.Root;
            UndoBackup.Root = Directory.CreateTempSubdirectory("sgbak-").FullName;
            try
            {
                using var repo = new TempRepo();
                repo.Write("a.txt", "a");
                repo.Commit();
                repo.MakeNestedRepo("nested");
                var s = await Snap.CaptureAsync(repo.Path, null, false);
                File.WriteAllText(Path.Combine(repo.Path, "nested/u.txt"), "changed");
                File.WriteAllText(Path.Combine(repo.Path, "nested/extra.txt"), "extra");
                Assert.True(await Snap.RestoreAsync(repo.Path, s, null));
                Assert.Equal("untracked", File.ReadAllText(Path.Combine(repo.Path, "nested/u.txt")));
                Assert.False(File.Exists(Path.Combine(repo.Path, "nested/extra.txt")));
            }
            finally
            {
                UndoBackup.Root = old;
            }
        }

        [Fact]
        public async Task BackupLivesUnderSessionActionFolderAndIsRemovedOnRelease()
        {
            var old = UndoBackup.Root;
            UndoBackup.Root = Directory.CreateTempSubdirectory("sgbak-").FullName;
            try
            {
                using var repo = new TempRepo();
                repo.Write("a.txt", "a");
                repo.Commit();
                repo.MakeNestedRepo("nested");
                var s = await Snap.CaptureAsync(repo.Path, null, false);
                var expected = Path.Combine(UndoBackup.Root, s.Id.Replace('/', Path.DirectorySeparatorChar), "0");
                Assert.Equal(expected, s.Backups[0].Folder);
                Assert.Equal("untracked", File.ReadAllText(Path.Combine(expected, "u.txt")));
                Assert.True(Directory.Exists(Path.Combine(expected, ".git")));

                await Snap.ReleaseAsync(repo.Path, s);
                Assert.False(Directory.Exists(Path.Combine(UndoBackup.Root, s.Id.Replace('/', Path.DirectorySeparatorChar))));
            }
            finally
            {
                UndoBackup.Root = old;
            }
        }

        [Fact]
        public async Task RestoreHandlesReadOnlyFilesInNestedGit()
        {
            var old = UndoBackup.Root;
            UndoBackup.Root = Directory.CreateTempSubdirectory("sgbak-").FullName;
            try
            {
                using var repo = new TempRepo();
                repo.Write("a.txt", "a");
                repo.Commit();
                repo.MakeNestedRepo("nested");
                var s = await Snap.CaptureAsync(repo.Path, null, false);
                foreach (var f in Directory.GetFiles(Path.Combine(repo.Path, "nested", ".git"), "*", SearchOption.AllDirectories))
                    File.SetAttributes(f, FileAttributes.ReadOnly);
                File.WriteAllText(Path.Combine(repo.Path, "nested/extra.txt"), "extra");

                Assert.True(await Snap.RestoreAsync(repo.Path, s, null));
                Assert.False(File.Exists(Path.Combine(repo.Path, "nested/extra.txt")));
                Assert.Equal("untracked", File.ReadAllText(Path.Combine(repo.Path, "nested/u.txt")));
                Assert.Equal("nested", File.ReadAllText(Path.Combine(repo.Path, "nested/n.txt")));
                await Snap.ReleaseAsync(repo.Path, s);
                Assert.False(Directory.Exists(s.Backups[0].Folder));
            }
            finally
            {
                UndoBackup.Root = old;
            }
        }

        [Fact]
        public async Task FailedCopyLeavesTargetAndBackupIntact()
        {
            if (OperatingSystem.IsWindows())
                return; // relies on an unreadable file (Unix mode bits)

            var old = UndoBackup.Root;
            UndoBackup.Root = Directory.CreateTempSubdirectory("sgbak-").FullName;
            string blocked = null;
            try
            {
                using var repo = new TempRepo();
                repo.Write("a.txt", "a");
                repo.Commit();
                repo.MakeNestedRepo("nested");
                var s = await Snap.CaptureAsync(repo.Path, null, false);
                File.WriteAllText(Path.Combine(repo.Path, "nested/u.txt"), "changed");
                blocked = Path.Combine(s.Backups[0].Folder, "u.txt");
                File.SetUnixFileMode(blocked, UnixFileMode.None);

                var log = new LogCapture();
                Assert.False(await UndoBackup.RestoreAsync(repo.Path, s.Backups[0], log));

                Assert.Equal("changed", File.ReadAllText(Path.Combine(repo.Path, "nested/u.txt")));
                Assert.Equal("nested", File.ReadAllText(Path.Combine(repo.Path, "nested/n.txt")));
                Assert.True(Directory.Exists(Path.Combine(repo.Path, "nested/.git")));
                Assert.Equal(new[] { "nested" }, Directory.GetFileSystemEntries(repo.Path).Select(Path.GetFileName).Where(n => n.StartsWith("nested")).ToArray());

                File.SetUnixFileMode(blocked, UnixFileMode.UserRead | UnixFileMode.UserWrite);
                Assert.Equal("untracked", File.ReadAllText(blocked));
                Assert.True(await UndoBackup.RestoreAsync(repo.Path, s.Backups[0], null));
                Assert.Equal("untracked", File.ReadAllText(Path.Combine(repo.Path, "nested/u.txt")));
            }
            finally
            {
                if (blocked != null && File.Exists(blocked) && !OperatingSystem.IsWindows())
                    File.SetUnixFileMode(blocked, UnixFileMode.UserRead | UnixFileMode.UserWrite);
                UndoBackup.Root = old;
            }
        }

        [Fact]
        public void SweepRemovesOnlyStaleSessions()
        {
            var old = UndoBackup.Root;
            UndoBackup.Root = Directory.CreateTempSubdirectory("sgbak-").FullName;
            try
            {
                var live = UndoSession.NewSessionId();
                Directory.CreateDirectory(Path.Combine(UndoBackup.Root, live, "x"));
                Directory.CreateDirectory(Path.Combine(UndoBackup.Root, "1-1-deadbeef", "x"));
                UndoBackup.SweepStale(s => s == "1-1-deadbeef");
                Assert.True(Directory.Exists(Path.Combine(UndoBackup.Root, live)));
                Assert.False(Directory.Exists(Path.Combine(UndoBackup.Root, "1-1-deadbeef")));
            }
            finally
            {
                UndoBackup.Root = old;
            }
        }

        [Fact]
        public void RecoverInterruptedRenamesAsideCopyBackAndDropsStaging()
        {
            using var repo = new TempRepo();
            Directory.CreateDirectory(Path.Combine(repo.Path, "sub/nested.sgundo-old-abc12345"));
            File.WriteAllText(Path.Combine(repo.Path, "sub/nested.sgundo-old-abc12345/f.txt"), "kept");
            Directory.CreateDirectory(Path.Combine(repo.Path, "sub/nested.sgundo-restore-abc12345"));
            // target present again: the aside copy is only a leftover and must not be touched
            Directory.CreateDirectory(Path.Combine(repo.Path, "other"));
            Directory.CreateDirectory(Path.Combine(repo.Path, "other.sgundo-old-def67890"));
            File.WriteAllText(Path.Combine(repo.Path, "other/mine.txt"), "mine");

            UndoBackup.RecoverInterrupted(repo.Path);

            Assert.Equal("kept", File.ReadAllText(Path.Combine(repo.Path, "sub/nested/f.txt")));
            Assert.False(Directory.Exists(Path.Combine(repo.Path, "sub/nested.sgundo-old-abc12345")));
            Assert.False(Directory.Exists(Path.Combine(repo.Path, "sub/nested.sgundo-restore-abc12345")));
            Assert.Equal("mine", File.ReadAllText(Path.Combine(repo.Path, "other/mine.txt")));
            Assert.True(Directory.Exists(Path.Combine(repo.Path, "other.sgundo-old-def67890")));
        }

        [Fact]
        public async Task RestoreWithUnexpectedExceptionLeavesTargetUntouched()
        {
            using var repo = new TempRepo();
            repo.Write("a.txt", "a");
            repo.Commit();
            repo.MakeNestedRepo("nested");
            var log = new LogCapture();

            // a NUL in the folder makes the copy throw ArgumentException (not an IOException)
            var bad = new Models.NestedRepoBackup { Path = "nested", Folder = "bad\0folder" };
            Assert.False(await UndoBackup.RestoreAsync(repo.Path, bad, log));
            Assert.Equal("untracked", File.ReadAllText(Path.Combine(repo.Path, "nested/u.txt")));
            Assert.Equal(new[] { "nested" }, Directory.GetFileSystemEntries(repo.Path).Select(Path.GetFileName).Where(n => n.StartsWith("nested")).ToArray());
            Assert.Contains(log.Lines, l => l.Contains("Failed to restore"));
        }
    }
}
