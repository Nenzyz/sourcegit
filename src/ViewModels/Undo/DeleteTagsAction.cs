using System.Collections.Generic;
using System.Threading.Tasks;

namespace SourceGit.ViewModels.Undo
{
    public record DeletedTag(string Name, string Object);

    public class DeleteTagsAction : Models.UndoableAction
    {
        public override string Name => _name;

        public DeleteTagsAction(string name, List<DeletedTag> tags)
        {
            _name = name;
            _tags = tags;
        }

        /// <summary>The unpeeled object (the tag object for annotated tags), or null if the tag does not exist.</summary>
        public static Task<string> QueryTagObjectAsync(string repo, string tag)
        {
            return new Commands.QueryRevisionByRefName(repo, $"refs/tags/{tag}") { RaiseError = false }.GetResultAsync();
        }

        /// <summary>Appends the localized " (local)" suffix when the remote tag was deleted too (the remote part is not undone).</summary>
        public static string MakeName(string name, bool remoteAlsoDeleted)
        {
            return remoteAlsoDeleted ? name + App.Text("Undo.Name.LocalSuffix") : name;
        }

        /// <summary>
        ///     Returns null (the delete stands but is not recorded: "cannot be undone") when there is nothing to
        ///     restore or a tag object could not be read before deletion (query it BEFORE deleting).
        ///     Holds no pinned refs, so there is nothing to release on any path.
        /// </summary>
        public static DeleteTagsAction TryCreate(string name, List<DeletedTag> tags)
        {
            if (tags == null || tags.Count == 0)
                return null;
            foreach (var t in tags)
            {
                if (string.IsNullOrEmpty(t.Name) || string.IsNullOrEmpty(t.Object))
                    return null;
            }

            return new DeleteTagsAction(name, tags);
        }

        public override async Task<bool> UndoAsync(Models.IUndoContext ctx)
        {
            foreach (var t in _tags)
            {
                if (!await new Commands.UpdateRef(ctx.RepoPath).Use(ctx.Log).SetAsync($"refs/tags/{t.Name}", t.Object))
                    return false;
            }

            return true;
        }

        public override async Task<bool> RedoAsync(Models.IUndoContext ctx)
        {
            foreach (var t in _tags)
            {
                if (!await new Commands.Tag(ctx.RepoPath, t.Name).Use(ctx.Log).DeleteAsync())
                    return false;
            }

            return true;
        }

        private readonly string _name;
        private readonly List<DeletedTag> _tags;
    }
}
