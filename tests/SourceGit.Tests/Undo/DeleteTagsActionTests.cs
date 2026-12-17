using System.Collections.Generic;
using System.Threading.Tasks;
using SourceGit.ViewModels.Undo;
using Xunit;

namespace SourceGit.Tests.Undo
{
    public class DeleteTagsActionTests
    {
        [Fact]
        public async Task UndoRestoresLightweightAndAnnotatedTags()
        {
            using var repo = new TempRepo();
            repo.Commit("base");
            repo.Git("tag", "light");
            repo.Git("tag", "-a", "ann", "-m", "annotated message");
            var lightObj = await DeleteTagsAction.QueryTagObjectAsync(repo.Path, "light");
            var annObj = await DeleteTagsAction.QueryTagObjectAsync(repo.Path, "ann");
            Assert.Equal("tag", repo.Git("cat-file", "-t", annObj));
            repo.Git("tag", "-d", "light", "ann");

            var action = new DeleteTagsAction("Delete 2 tags", new List<DeletedTag> { new("light", lightObj), new("ann", annObj) });
            var ctx = new TestUndoContext(repo.Path);
            Assert.True(await action.UndoAsync(ctx));
            Assert.Equal(annObj, repo.Git("rev-parse", "refs/tags/ann"));
            Assert.Equal("annotated message", repo.Git("tag", "-l", "--format=%(contents:subject)", "ann"));

            Assert.True(await action.RedoAsync(ctx));
            Assert.Equal(string.Empty, repo.Git("tag", "-l"));
        }

        [Fact]
        public async Task QueryReturnsNullForMissingTag()
        {
            using var repo = new TempRepo();
            repo.Commit("base");
            Assert.Null(await DeleteTagsAction.QueryTagObjectAsync(repo.Path, "nope"));
        }

        [Fact]
        public async Task UndoAndRedoReportRealOutcome()
        {
            using var repo = new TempRepo();
            var sha = repo.Commit("base");
            var action = new DeleteTagsAction("Delete", new List<DeletedTag> { new("t", sha) });
            var ctx = new TestUndoContext(repo.Path);

            Assert.False(await action.RedoAsync(ctx)); // tag does not exist
            Assert.True(await action.UndoAsync(ctx));
            Assert.Equal(sha, repo.Git("rev-parse", "refs/tags/t"));
            Assert.True(await action.RedoAsync(ctx));

            var bad = new DeleteTagsAction("Delete", new List<DeletedTag> { new("t", "0000000000000000000000000000000000000001") });
            Assert.False(await bad.UndoAsync(ctx)); // object does not exist
        }

        [Fact]
        public void TryCreateContractAndLabel()
        {
            var one = new List<DeletedTag> { new("t", "abc") };
            Assert.NotNull(DeleteTagsAction.TryCreate("d", one));
            Assert.Null(DeleteTagsAction.TryCreate("d", new List<DeletedTag>()));
            Assert.Null(DeleteTagsAction.TryCreate("d", null));
            Assert.Null(DeleteTagsAction.TryCreate("d", new List<DeletedTag> { new("t", null) })); // object could not be read
            Assert.Equal("Delete tag 't'" + App.Text("Undo.Name.LocalSuffix"), DeleteTagsAction.MakeName("Delete tag 't'", true));
            Assert.Equal("Delete tag 't'", DeleteTagsAction.MakeName("Delete tag 't'", false));
        }
    }
}
