using System.IO;
using System.Linq;
using System.Threading.Tasks;
using SourceGit.ViewModels.Undo;
using Xunit;

namespace SourceGit.Tests.Undo
{
    public class StageUndoUntrackedTests
    {
        private static async Task<IndexChangeAction> StageAsync(TempRepo repo, params string[] paths)
        {
            var before = await IndexChangeAction.CaptureAsync(repo.Path);
            var args = new string[paths.Length + 1];
            args[0] = "add";
            paths.CopyTo(args, 1);
            repo.Git(args);
            var after = await IndexChangeAction.CaptureAsync(repo.Path);
            return IndexChangeAction.TryCreate("Stage", before, after);
        }

        private static async Task<IndexChangeAction> UnstageAsync(TempRepo repo, string path)
        {
            var before = await IndexChangeAction.CaptureAsync(repo.Path);
            repo.Git("reset", "-q", "--", path);
            var after = await IndexChangeAction.CaptureAsync(repo.Path);
            return IndexChangeAction.TryCreate("Unstage", before, after);
        }

        [Fact]
        public async Task UntrackedStageUndoRedoKeepsFileAndContent()
        {
            using var repo = new TempRepo();
            repo.Write("seed.txt", "s");
            repo.Commit();
            repo.Write("new.txt", "hello");
            var a = await StageAsync(repo, "new.txt");
            var ctx = new TestUndoContext(repo.Path);

            Assert.True(await a.UndoAsync(ctx));
            Assert.Equal("hello", repo.Read("new.txt"));
            Assert.Contains("?? new.txt", repo.Git("status", "--porcelain"));

            Assert.True(await a.RedoAsync(ctx));
            Assert.Equal("hello", repo.Read("new.txt"));
            Assert.Contains("A  new.txt", repo.Git("status", "--porcelain"));
            Assert.Equal("hello", repo.Git("show", ":new.txt"));
        }

        [Fact]
        public async Task StageUnstageUndoRestagesUntracked()
        {
            using var repo = new TempRepo();
            repo.Write("seed.txt", "s");
            repo.Commit();
            repo.Write("new.txt", "hello");
            await StageAsync(repo, "new.txt");
            var un = await UnstageAsync(repo, "new.txt");
            var ctx = new TestUndoContext(repo.Path);

            Assert.True(await un.UndoAsync(ctx));
            Assert.Equal("hello", repo.Read("new.txt"));
            Assert.Contains("A  new.txt", repo.Git("status", "--porcelain"));
            Assert.Equal("hello", repo.Git("show", ":new.txt"));
        }

        [Fact]
        public async Task MixedSubdirBinaryEmptyUndoRedo()
        {
            using var repo = new TempRepo();
            repo.Write("m.txt", "1");
            repo.Commit();
            repo.Write("m.txt", "2");
            repo.Write("d/e/n.txt", "deep");
            repo.Write("empty.txt", "");
            File.WriteAllBytes(Path.Combine(repo.Path, "b.bin"), new byte[] { 0, 1, 2, 0, 255 });
            var a = await StageAsync(repo, "m.txt", "d/e/n.txt", "empty.txt", "b.bin");
            var ctx = new TestUndoContext(repo.Path);

            Assert.True(await a.UndoAsync(ctx));
            Assert.Equal("deep", repo.Read("d/e/n.txt"));
            Assert.Equal("2", repo.Read("m.txt"));
            Assert.True(File.Exists(Path.Combine(repo.Path, "empty.txt")));
            Assert.Equal(new byte[] { 0, 1, 2, 0, 255 }, File.ReadAllBytes(Path.Combine(repo.Path, "b.bin")));
            var st = repo.Git("status", "--porcelain", "-uall");
            Assert.Contains("?? d/e/n.txt", st);
            Assert.Contains("M m.txt", st);

            Assert.True(await a.RedoAsync(ctx));
            st = repo.Git("status", "--porcelain", "-uall");
            Assert.Contains("A  d/e/n.txt", st);
            Assert.Contains("A  empty.txt", st);
            Assert.Contains("A  b.bin", st);
            Assert.Contains("M  m.txt", st);
            Assert.Equal("deep", repo.Git("show", ":d/e/n.txt"));
        }

        [Fact]
        public async Task RecorderPathInRepoWithoutCommitsKeepsUntracked()
        {
            using var repo = new TempRepo();
            repo.Write("new.txt", "hello");
            repo.Write("d/x.txt", "x");
            IndexChangeAction rec = null;
            var ok = await UndoRecorder.TrackIndexChangeAsync(repo.Path,
                () => { repo.Git("add", "--force", "new.txt", "d/x.txt"); return Task.FromResult(true); },
                a => rec = a, "Stage");
            Assert.True(ok);
            Assert.NotNull(rec);
            var ctx = new TestUndoContext(repo.Path);

            Assert.True(await rec.UndoAsync(ctx));
            Assert.Equal("hello", repo.Read("new.txt"));
            Assert.Equal("x", repo.Read("d/x.txt"));
            Assert.Contains("?? new.txt", repo.Git("status", "--porcelain", "-uall"));

            Assert.True(await rec.RedoAsync(ctx));
            Assert.Contains("A  new.txt", repo.Git("status", "--porcelain", "-uall"));
            Assert.Contains("A  d/x.txt", repo.Git("status", "--porcelain", "-uall"));
        }

        [Fact]
        public async Task StatusQueryListsUntrackedAfterUndoAndRedo()
        {
            using var repo = new TempRepo();
            repo.Write("seed.txt", "s");
            repo.Commit();
            repo.Write("new.txt", "hello");
            repo.Write("d/x.txt", "x");

            Assert.Equal(2, (await new SourceGit.Commands.QueryLocalChanges(repo.Path).GetResultAsync()).Count);
            var a = await StageAsync(repo, "new.txt", "d/x.txt");
            Assert.All(await new SourceGit.Commands.QueryLocalChanges(repo.Path).GetResultAsync(), c => Assert.Equal(SourceGit.Models.ChangeState.Added, c.Index));
            var ctx = new TestUndoContext(repo.Path);

            Assert.True(await a.UndoAsync(ctx));
            var list = await new SourceGit.Commands.QueryLocalChanges(repo.Path).GetResultAsync();
            Assert.Equal(new[] { "d/x.txt", "new.txt" }, list.ConvertAll(c => c.Path).OrderBy(x => x).ToArray());
            Assert.All(list, c => Assert.Equal(SourceGit.Models.ChangeState.Untracked, c.WorkTree));

            Assert.True(await a.RedoAsync(ctx));
            list = await new SourceGit.Commands.QueryLocalChanges(repo.Path).GetResultAsync();
            Assert.Equal(2, list.Count);
            Assert.All(list, c => Assert.Equal(SourceGit.Models.ChangeState.Added, c.Index));
        }
    }
}
