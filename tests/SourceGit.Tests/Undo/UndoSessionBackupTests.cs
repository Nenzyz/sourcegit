using System.IO;
using System.Threading.Tasks;
using SourceGit.Commands;
using SourceGit.ViewModels;
using Xunit;

namespace SourceGit.Tests.Undo
{
    [Collection("UndoBackupRoot")]
    public class UndoSessionBackupTests
    {
        [Fact]
        public async Task CloseDeletesOnlyOwnSessionBackups()
        {
            var old = UndoBackup.Root;
            UndoBackup.Root = Directory.CreateTempSubdirectory("sgbak-").FullName;
            try
            {
                using var repo = new TempRepo();
                repo.Write("a.txt", "a");
                repo.Commit();
                var stack = new UndoStack(repo.Path, _ => new TestUndoContext(repo.Path), (_, _) => { });
                var other = new UndoStack(repo.Path + "/other", _ => new TestUndoContext(repo.Path), (_, _) => { });
                var own = Path.Combine(UndoBackup.Root, stack.SessionId, "guid", "0");
                var foreign = Path.Combine(UndoBackup.Root, other.SessionId, "guid", "0");
                Directory.CreateDirectory(own);
                Directory.CreateDirectory(foreign);
                File.WriteAllText(Path.Combine(own, "f"), "x");

                await stack.CloseAsync();

                Assert.False(Directory.Exists(Path.Combine(UndoBackup.Root, stack.SessionId)));
                Assert.True(Directory.Exists(foreign));
                await other.CloseAsync();
                Assert.False(Directory.Exists(Path.Combine(UndoBackup.Root, other.SessionId)));
            }
            finally
            {
                UndoBackup.Root = old;
            }
        }
    }
}
