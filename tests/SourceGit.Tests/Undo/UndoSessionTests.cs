using System.IO;
using System.Threading.Tasks;
using SourceGit.Commands;
using SourceGit.ViewModels;
using SourceGit.ViewModels.Undo;
using Xunit;

namespace SourceGit.Tests.Undo
{
    public class UndoSessionTests
    {
        private static UndoStack NewStack(string path) =>
            new UndoStack(path, _ => new TestUndoContext(path), (_, _) => { });

        private static string Refs(TempRepo repo) => repo.Git("for-each-ref", "--format=%(refname)", "refs/sourcegit/undo/");

        private static async Task<DiscardAction> DiscardSnapshotAsync(TempRepo repo, string path)
        {
            File.WriteAllText(Path.Combine(path, "a.txt"), "edit in " + Path.GetFileName(path));
            var changes = new System.Collections.Generic.List<SourceGit.Models.Change>
            {
                new SourceGit.Models.Change { Path = "a.txt", WorkTree = SourceGit.Models.ChangeState.Modified },
            };
            return await DiscardAction.CaptureChangesAsync(path, "Discard", changes);
        }

        [Fact]
        public async Task ClosingOneStackKeepsAnotherStacksRefsAndUndo()
        {
            using var repo = new TempRepo();
            repo.Write("a.txt", "1");
            repo.Commit();
            var wt2 = Path.Combine(Path.GetTempPath(), "sgundo-wt-" + System.Guid.NewGuid().ToString("N")).Replace('\\', '/');
            repo.Git("worktree", "add", "-q", "-b", "other", wt2);
            try
            {
                var tabA = NewStack(repo.Path);
                var tabB = NewStack(wt2);
                Assert.NotEqual(tabA.SessionId, tabB.SessionId);

                var a = await DiscardSnapshotAsync(repo, repo.Path);
                var b = await DiscardSnapshotAsync(repo, wt2);
                tabA.Record(a);
                tabB.Record(b);
                Assert.Contains($"refs/sourcegit/undo/{tabA.SessionId}/", Refs(repo));
                Assert.Contains($"refs/sourcegit/undo/{tabB.SessionId}/", Refs(repo));

                // close A, "reopen" A (new session + stale sweep): B is untouched and still undoable
                await tabA.CloseAsync();
                var tabA2 = NewStack(repo.Path);
                await UndoSession.SweepStaleAsync(repo.Path);

                var refs = Refs(repo);
                Assert.DoesNotContain($"/{tabA.SessionId}/", refs);
                Assert.Contains($"refs/sourcegit/undo/{tabB.SessionId}/", refs);
                File.WriteAllText(Path.Combine(wt2, "a.txt"), "1");
                Assert.True(await tabB.UndoAsync());
                Assert.Equal("edit in " + Path.GetFileName(wt2), File.ReadAllText(Path.Combine(wt2, "a.txt")));

                await tabB.CloseAsync();
                await tabA2.CloseAsync();
                Assert.Equal(string.Empty, Refs(repo));
            }
            finally
            {
                repo.Git("worktree", "remove", "--force", wt2);
            }
        }

        [Fact]
        public async Task SweepRemovesDeadSessionsButNeverCurrentProcessSessions()
        {
            using var repo = new TempRepo();
            repo.Write("a.txt", "1");
            var head = repo.Commit();
            var stack = NewStack(repo.Path);
            var live = await DiscardSnapshotAsync(repo, repo.Path);
            stack.Record(live);

            var dead = "refs/sourcegit/undo/2147483000-1-deadbeef/x/index";
            var wrongStart = $"refs/sourcegit/undo/{System.Environment.ProcessId}-1-cafebabe/x/index"; // same pid, other start time
            repo.Git("update-ref", dead, head);
            repo.Git("update-ref", wrongStart, head);

            await UndoSession.SweepStaleAsync(repo.Path);
            var refs = Refs(repo);
            Assert.DoesNotContain(dead, refs);
            Assert.DoesNotContain(wrongStart, refs);
            Assert.Contains($"refs/sourcegit/undo/{stack.SessionId}/", refs);

            // even if the liveness probe claims everybody is dead, the current process is never swept
            await UndoSession.SweepStaleAsync(repo.Path, (_, _) => false);
            Assert.Contains($"refs/sourcegit/undo/{stack.SessionId}/", Refs(repo));
            await stack.CloseAsync();
        }

        [Fact]
        public async Task SweepKeepsSessionsOfLiveOtherProcesses()
        {
            using var repo = new TempRepo();
            repo.Write("a.txt", "1");
            var head = repo.Commit();
            var other = "refs/sourcegit/undo/4242-99-aaaaaaaa/x/index";
            repo.Git("update-ref", other, head);

            await UndoSession.SweepStaleAsync(repo.Path, (pid, ticks) => pid == 4242 && ticks == 99);
            Assert.Contains(other, Refs(repo));
            await UndoSession.SweepStaleAsync(repo.Path, (_, _) => false);
            Assert.DoesNotContain(other, Refs(repo));
        }

        [Fact]
        public void StartTimesWithinTenSecondsAreTheSameProcess()
        {
            const long second = System.TimeSpan.TicksPerSecond;
            Assert.True(UndoSession.IsSameStart(1000 * second, 1000 * second + 9 * second));
            Assert.True(UndoSession.IsSameStart(1000 * second + 9 * second, 1000 * second));
            Assert.True(UndoSession.IsSameStart(1000 * second, 1000 * second + 10 * second));
            Assert.False(UndoSession.IsSameStart(1000 * second, 1000 * second + 11 * second));
        }
    }
}
