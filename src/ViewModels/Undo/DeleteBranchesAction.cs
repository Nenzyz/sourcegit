using System.Collections.Generic;
using System.Threading.Tasks;

namespace SourceGit.ViewModels.Undo
{
    public record DeletedBranch(string Name, string Sha, string Upstream);

    public class DeleteBranchesAction : Models.UndoableAction
    {
        public override string Name => _name;

        public DeleteBranchesAction(string name, List<DeletedBranch> branches)
        {
            _name = name;
            _branches = branches;
        }

        /// <summary>Appends the localized " (local)" suffix when the remote branch was deleted too (the remote part is not undone).</summary>
        public static string MakeName(string name, bool remoteAlsoDeleted)
        {
            return remoteAlsoDeleted ? name + App.Text("Undo.Name.LocalSuffix") : name;
        }

        /// <summary>
        ///     Returns null (the delete stands but is not recorded: "cannot be undone") when there is nothing to
        ///     restore, a branch sha was not captured, or the delete also removed a worktree.
        ///     Holds no pinned refs, so there is nothing to release on any path.
        /// </summary>
        public static DeleteBranchesAction TryCreate(string name, List<DeletedBranch> branches, bool alsoRemovedWorktree)
        {
            if (alsoRemovedWorktree || branches == null || branches.Count == 0)
                return null;
            foreach (var b in branches)
            {
                if (string.IsNullOrEmpty(b.Name) || string.IsNullOrEmpty(b.Sha))
                    return null;
            }

            return new DeleteBranchesAction(name, branches);
        }

        public override async Task<bool> UndoAsync(Models.IUndoContext ctx)
        {
            foreach (var b in _branches)
            {
                if (!await new Commands.Branch(ctx.RepoPath, b.Name).Use(ctx.Log).CreateAsync(b.Sha, false))
                    return false;

                // A vanished upstream must not fail the undo: the branch itself is back.
                if (!string.IsNullOrEmpty(b.Upstream) &&
                    !await new Commands.BranchUpstream(ctx.RepoPath, b.Name, b.Upstream) { RaiseError = false }.Use(ctx.Log).ExecAsync())
                    ctx.Log?.AppendLine($"Could not restore upstream '{b.Upstream}' of '{b.Name}'");
            }

            return true;
        }

        public override async Task<bool> RedoAsync(Models.IUndoContext ctx)
        {
            foreach (var b in _branches)
            {
                if (!await new Commands.Branch(ctx.RepoPath, b.Name).Use(ctx.Log).DeleteLocalAsync(true))
                    return false;
            }

            return true;
        }

        private readonly string _name;
        private readonly List<DeletedBranch> _branches;
    }
}
