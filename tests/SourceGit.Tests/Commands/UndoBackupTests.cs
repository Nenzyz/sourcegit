using System.IO;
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
    }
}
