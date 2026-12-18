using System;
using System.Threading.Tasks;

namespace SourceGit.ViewModels.Undo
{
    /// <summary>
    ///     Tower's reset undo: the same-mode reset back to the previous HEAD, then everything is unstaged, then (hard
    ///     resets only) the working tree captured before the reset is restored. Redo re-runs the reset to the target.
    ///     Undo of a working-tree-touching mode runs inside <see cref="AutoStash"/>; redo of a hard reset is protected by a fresh snapshot instead.
    /// </summary>
    public class ResetAction : Models.UndoableAction
    {
        public override string Name => _name;
        public string PreHead => _pre;

        private ResetAction(string name, string modeArg)
        {
            _name = name;
            _mode = modeArg;
        }

        /// <summary>
        ///     Pins the current HEAD and the resolved target (and, for --hard, a snapshot) BEFORE the reset runs.
        ///     Null on any failure, with everything released. A non-null action owns refs: record it or <see cref="AbandonAsync"/>.
        /// </summary>
        public static async Task<ResetAction> CaptureAsync(string repo, string name, string target, string modeArg)
        {
            var pre = await CommitAction.QueryHeadAsync(repo);
            var sha = await new Commands.QueryRevisionByRefName(repo, target) { RaiseError = false }.GetResultAsync();
            if (string.IsNullOrEmpty(pre) || string.IsNullOrEmpty(sha))
                return null;

            var action = new ResetAction(name, modeArg) { _pre = pre, _target = sha, _pinId = Commands.UndoSession.NewActionId(repo) };
            var updater = new Commands.UpdateRef(repo) { RaiseError = false };
            if (!await updater.SetAsync(action.PinRef("pre"), pre) || !await updater.SetAsync(action.PinRef("target"), sha))
            {
                await action.AbandonAsync(repo);
                return null;
            }

            if (modeArg == "--hard")
            {
                action._snapshot = await Commands.WorkingTreeSnapshot.CaptureAsync(repo, null, false);
                if (action._snapshot == null)
                {
                    await action.AbandonAsync(repo);
                    return null;
                }
            }

            return action;
        }

        /// <summary>The reset failed or did not move HEAD: release everything.</summary>
        public Task AbandonAsync(string repo) => ReleaseAsync(repo);

        public override async Task<bool> UndoAsync(Models.IUndoContext ctx)
        {
            var repo = ctx.RepoPath;
            async Task<bool> Body()
            {
                if (!await new Commands.Reset(repo, _pre, _mode).Use(ctx.Log).ExecAsync())
                    return false;
                if (!await new Commands.Command { WorkingDirectory = repo, Context = repo, Args = "reset -q", RaiseError = false }.Use(ctx.Log).ExecAsync())
                    return false;
                // Tower: undoing a hard reset puts back the working tree captured before it. This is inside the auto-stash,
                // so edits made after the reset are re-applied on top; a conflict or a clash with a restored untracked
                // file fails the undo with the stash kept.
                return _snapshot == null || await Commands.WorkingTreeSnapshot.RestoreAsync(repo, _snapshot, ctx.Log);
            }

            if (!await RunAsync(ctx, Body))
                return false;
            await ctx.UpdateSubmodulesAsync();
            return true;
        }

        public override async Task<bool> RedoAsync(Models.IUndoContext ctx)
        {
            var repo = ctx.RepoPath;
            bool ok;
            if (_mode == "--hard")
            {
                // Redo of a hard reset discards the working tree again, exactly as the original did. The protection is
                // the snapshot taken now (the next undo restores it), not an auto-stash that would conflict with the
                // very edits being discarded. Like the auto-stash it refuses to run while unmerged entries exist.
                if ((await new Commands.QueryUnmergedEntries(repo).GetResultAsync()).Count > 0)
                {
                    ctx.Log?.AppendLine("Cannot continue: resolve or abort the conflict first.");
                    return false;
                }

                var fresh = await Commands.WorkingTreeSnapshot.CaptureAsync(repo, null, false);
                if (fresh == null)
                    return false;

                ok = await new Commands.Reset(repo, _target, _mode).Use(ctx.Log).ExecAsync();
                if (!ok)
                {
                    await Commands.WorkingTreeSnapshot.ReleaseAsync(repo, fresh);
                    return false;
                }

                await Commands.WorkingTreeSnapshot.ReleaseAsync(repo, _snapshot);
                _snapshot = fresh;
            }
            else
            {
                ok = await new Commands.Reset(repo, _target, _mode).Use(ctx.Log).ExecAsync();
            }

            if (!ok)
                return false;
            await ctx.UpdateSubmodulesAsync();
            return true;
        }

        public override async Task ReleaseAsync(string repoPath)
        {
            if (_pinId == null)
                return;
            var updater = new Commands.UpdateRef(repoPath) { RaiseError = false };
            await updater.DeleteAsync(PinRef("pre"));
            await updater.DeleteAsync(PinRef("target"));
            await Commands.WorkingTreeSnapshot.ReleaseAsync(repoPath, _snapshot);
            _snapshot = null;
        }

        private Task<bool> RunAsync(Models.IUndoContext ctx, Func<Task<bool>> body)
        {
            // soft/mixed never touch working-tree files: nothing to protect (and a stash round trip would re-stage files)
            return _mode is "--soft" or "--mixed" ? body() : AutoStash.RunAsync(ctx, body);
        }

        private string PinRef(string leaf) => $"{Commands.WorkingTreeSnapshot.RefPrefix}{_pinId}/{leaf}";

        private readonly string _name;
        private readonly string _mode;
        private string _pre;
        private string _target;
        private string _pinId;
        private Models.WorkingTreeSnapshot _snapshot;
    }
}
