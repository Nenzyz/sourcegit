using System.Threading.Tasks;

namespace SourceGit.ViewModels.Undo
{
    public static class CheckoutHelper
    {
        /// <summary>Current HEAD: the branch name, or the commit sha with Detached = true.</summary>
        public static async Task<(string Ref, bool Detached)> QueryHeadAsync(string repo)
        {
            var branch = await new Commands.QueryCurrentBranch(repo).GetResultAsync();
            if (!string.IsNullOrEmpty(branch))
                return (branch, false);

            var sha = await new Commands.QueryRevisionByRefName(repo, "HEAD") { RaiseError = false }.GetResultAsync();
            return (sha, true);
        }

        public static async Task<bool> CheckoutAsync(Models.IUndoContext ctx, string target, bool detached, Models.DealWithLocalChanges mode)
        {
            var repo = ctx.RepoPath;
            var force = mode == Models.DealWithLocalChanges.Discard;
            var needPop = false;

            if (mode == Models.DealWithLocalChanges.StashAndReapply &&
                await new Commands.CountLocalChanges(repo, false).GetResultAsync() > 0)
            {
                if (!await new Commands.Stash(repo).Use(ctx.Log).PushAsync("UNDO_AUTO_STASH", false))
                    return false;
                needPop = true;
            }

            var ok = detached
                ? await new Commands.Checkout(repo).Use(ctx.Log).CommitAsync(target, force)
                : await new Commands.Checkout(repo).Use(ctx.Log).BranchAsync(target, force);

            if (needPop)
            {
                if (!await new Commands.Stash(repo).Use(ctx.Log).PopAsync("stash@{0}"))
                {
                    ctx.Log?.AppendLine("Failed to reapply the auto-stashed local changes; they are kept in the stash list (stash@{0}).");
                    return false;
                }
            }

            return ok;
        }
    }
}
