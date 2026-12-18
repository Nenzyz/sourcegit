using System.IO;
using System.Threading.Tasks;
using Xunit;
using Snap = SourceGit.Commands.WorkingTreeSnapshot;

namespace SourceGit.Tests.Commands
{
    public class SnapshotSubmoduleTests
    {
        [Fact]
        public async Task RestoreMovesSubmoduleBackToRecordedCommit()
        {
            using var repo = new TempRepo();
            repo.Write("a.txt", "a");
            repo.Commit();
            using var src = repo.AddSubmodule("sub");
            var sub = Path.Combine(repo.Path, "sub");
            var tip = GitIn(sub, "rev-parse", "HEAD");

            var s = await Snap.CaptureAsync(repo.Path, null, false);
            GitIn(sub, "checkout", "-q", "HEAD~1");
            Assert.NotEqual(tip, GitIn(sub, "rev-parse", "HEAD"));

            Assert.True(await Snap.RestoreAsync(repo.Path, s, null));
            Assert.Equal(tip, GitIn(sub, "rev-parse", "HEAD"));
            await Snap.ReleaseAsync(repo.Path, s);
        }

        [Fact]
        public async Task RestoreRefusesToClobberDirtySubmodule()
        {
            using var repo = new TempRepo();
            repo.Write("a.txt", "a");
            repo.Commit();
            using var src = repo.AddSubmodule("sub");
            var sub = Path.Combine(repo.Path, "sub");
            var tip = GitIn(sub, "rev-parse", "HEAD");
            var s = await Snap.CaptureAsync(repo.Path, null, false);
            GitIn(sub, "checkout", "-q", "HEAD~1");
            var older = GitIn(sub, "rev-parse", "HEAD");
            File.WriteAllText(Path.Combine(sub, "s.txt"), "dirty");

            Assert.False(await Snap.RestoreAsync(repo.Path, s, null));
            Assert.Equal("dirty", File.ReadAllText(Path.Combine(sub, "s.txt")));
            Assert.Equal(older, GitIn(sub, "rev-parse", "HEAD"));
            Assert.NotEqual(tip, older);
            await Snap.ReleaseAsync(repo.Path, s);
        }

        [Fact]
        public async Task UninitialisedSubmoduleIsSkipped()
        {
            using var repo = new TempRepo();
            repo.Write("a.txt", "a");
            repo.Commit();
            using var src = repo.AddSubmodule("sub");
            repo.Git("submodule", "deinit", "-q", "-f", "sub");
            var s = await Snap.CaptureAsync(repo.Path, null, false);
            Assert.True(await Snap.RestoreAsync(repo.Path, s, null));
            Assert.False(File.Exists(Path.Combine(repo.Path, "sub", "s.txt")));
            await Snap.ReleaseAsync(repo.Path, s);
        }

        private static string GitIn(string dir, params string[] args)
        {
            var start = new System.Diagnostics.ProcessStartInfo("git") { WorkingDirectory = dir, RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
            foreach (var a in args)
                start.ArgumentList.Add(a);
            using var p = System.Diagnostics.Process.Start(start)!;
            var o = p.StandardOutput.ReadToEnd();
            p.StandardError.ReadToEnd();
            p.WaitForExit();
            return o.Trim();
        }
    }
}
