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

            if (modeArg is "--hard" or "--mixed")
            {
                // --mixed: only needed when HEAD does not move but the index changes; dropped by KeepIfEffectiveAsync otherwise
                action._snapshot = await Commands.WorkingTreeSnapshot.CaptureAsync(repo, null, false);
                if (action._snapshot == null)
                {
                    await action.AbandonAsync(repo);
                    return null;
                }
            }

            return action;
        }

        /// <summary>
        ///     After a successful reset: true when it took effect and must be recorded. HEAD moved: always (a --mixed
        ///     snapshot is not needed then and is released). HEAD unmoved: only when the index or working tree changed
        ///     (compared with the pre-reset snapshot), e.g. "reset --hard HEAD" discarding edits.
        /// </summary>
        public async Task<bool> TookEffectAsync(string repo)
        {
            if (await CommitAction.QueryHeadAsync(repo) != _pre)
            {
                if (_mode == "--mixed")
                {
                    await Commands.WorkingTreeSnapshot.ReleaseAsync(repo, _snapshot);
                    _snapshot = null;
                }
                else if (_mode == "--hard")
                {
                    _after = await Commands.WorkingTreeSnapshot.CaptureAsync(repo, null, false);
                }

                return true;
            }

            if (_snapshot == null)
                return false;
            var now = await Commands.WorkingTreeSnapshot.CaptureAsync(repo, null, false);
            if (now == null)
                return true; // cannot tell: keep the safer side
            if (await Commands.WorkingTreeSnapshot.SameContentAsync(repo, _snapshot, now))
            {
                await Commands.WorkingTreeSnapshot.ReleaseAsync(repo, now);
                return false;
            }

            if (_mode == "--hard")
                _after = now;
            else
                await Commands.WorkingTreeSnapshot.ReleaseAsync(repo, now);
            return true;
        }

        /// <summary>The reset failed or changed nothing: release everything.</summary>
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
                await Commands.WorkingTreeSnapshot.ReleaseAsync(repo, _after);
                _after = await Commands.WorkingTreeSnapshot.CaptureAsync(repo, null, false);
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
            await Commands.WorkingTreeSnapshot.ReleaseAsync(repoPath, _after);
            _snapshot = null;
            _after = null;
        }

        private Task<bool> RunAsync(Models.IUndoContext ctx, Func<Task<bool>> body)
        {
            // soft/mixed never touch working-tree files: nothing to protect (and a stash round trip would re-stage files)
            if (_mode is "--soft" or "--mixed" && _snapshot == null)
                return body();

            return RunWithSnapshotAsync(ctx, body);
        }

        /// <summary>
        ///     Right after the reset (nothing edited since) the restore is exact and needs no auto-stash; stashing would set
        ///     aside untracked files the restore then re-creates, making the pop clash. With edits since, the auto-stash protects them.
        /// </summary>
        private async Task<bool> RunWithSnapshotAsync(Models.IUndoContext ctx, Func<Task<bool>> body)
        {
            if (_after != null && _mode == "--hard")
            {
                var current = await Commands.WorkingTreeSnapshot.CaptureAsync(ctx.RepoPath, null, false);
                if (current != null)
                {
                    var untouched = await Commands.WorkingTreeSnapshot.SameContentAsync(ctx.RepoPath, _after, current);
                    await Commands.WorkingTreeSnapshot.ReleaseAsync(ctx.RepoPath, current);
                    if (untouched && (await new Commands.QueryUnmergedEntries(ctx.RepoPath).GetResultAsync()).Count == 0)
                        return await body();
                }
            }

            return await AutoStash.RunAsync(ctx, body);
        }

        private string PinRef(string leaf) => $"{Commands.WorkingTreeSnapshot.RefPrefix}{_pinId}/{leaf}";

        private readonly string _name;
        private readonly string _mode;
        private string _pre;
        private string _target;
        private string _pinId;
        private Models.WorkingTreeSnapshot _snapshot;
        private Models.WorkingTreeSnapshot _after; // state right after the reset: tells whether anything was edited since
    }
}
