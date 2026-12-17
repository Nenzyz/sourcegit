using System.Threading.Tasks;
using SourceGit.ViewModels.Undo;
using Xunit;

namespace SourceGit.Tests.Undo
{
    public class UndoRecorderTests
    {
        [Fact]
        public async Task TracksOnlyRealIndexChanges()
        {
            using var repo = new TempRepo();
            repo.Write("a.txt", "1");
            repo.Commit();
            repo.Write("a.txt", "2");
            IndexChangeAction recorded = null;

            var ok = await UndoRecorder.TrackIndexChangeAsync(repo.Path, async () => { repo.Git("add", "a.txt"); return await Task.FromResult(true); }, a => recorded = a, "Stage");
            Assert.True(ok);
            Assert.NotNull(recorded);

            recorded = null;
            await UndoRecorder.TrackIndexChangeAsync(repo.Path, () => Task.FromResult(true), a => recorded = a, "No-op");
            Assert.Null(recorded); // index unchanged -> nothing recorded

            await UndoRecorder.TrackIndexChangeAsync(repo.Path, () => Task.FromResult(false), a => recorded = a, "Failed");
            Assert.Null(recorded); // failed op -> nothing recorded
        }
    }
}
