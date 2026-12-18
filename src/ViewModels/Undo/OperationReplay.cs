using System.IO;
using System.Threading.Tasks;

namespace SourceGit.ViewModels.Undo
{
    /// <summary>
    ///     Tower's GTGitReplayMergeSequenceAction: abort/reset back to the pre-HEAD, re-run the operation, replay the
    ///     recorded steps and restore the last snapshot. If git does not stop where it stopped originally, the replay
    ///     fails (the caller drops the entry). Callers run it inside <see cref="AutoStash"/>.
    /// </summary>
    public static class OperationReplay
    {
        public const string ForeignOperationMessage = "Cannot continue: resolve or abort the current operation first.";

        /// <summary>
        ///     True when nothing is running, or the running operation is exactly this action's own (tracked, same kind):
        ///     it is then aborted. Any other operation in progress is left untouched and the call fails.
        /// </summary>
        public static async Task<bool> AbortOwnRunningAsync(Models.IUndoContext ctx, HistoryOperation op, OperationTracker tracker)
        {
            var running = await OperationState.DetectAsync(ctx.RepoPath);
            if (running == OperationKind.None)
                return true;
            if (tracker.Active != op || running != op.Kind)
            {
                ctx.Log?.AppendLine(ForeignOperationMessage);
                return false;
            }

            if (!await OperationState.Abort(ctx.RepoPath, running).Use(ctx.Log).ExecAsync() ||
                await OperationState.DetectAsync(ctx.RepoPath) != OperationKind.None)
                return Diverged(ctx, "the running operation could not be aborted");
            return true;
        }

        /// <summary>
        ///     <see cref="RunAsync"/> as a user-facing undo/redo: this action's own running operation is aborted first (it
        ///     holds unmerged entries, which the auto-stash refuses; a foreign one fails the call before anything is
        ///     touched), then the rest runs inside <see cref="AutoStash"/> so local changes are never forced away.
        /// </summary>
        public static async Task<bool> RunProtectedAsync(Models.IUndoContext ctx, HistoryOperation op, OperationTracker tracker, int stepCount, Models.WorkingTreeSnapshot final)
        {
            if (!await AbortOwnRunningAsync(ctx, op, tracker))
                return false;

            return await AutoStash.RunAsync(ctx, () => RunAsync(ctx, op, stepCount, final));
        }

        /// <summary>Replays on a repository with no operation in progress (callers abort their own first).</summary>
        public static async Task<bool> RunAsync(Models.IUndoContext ctx, HistoryOperation op, int stepCount, Models.WorkingTreeSnapshot final)
        {
            var repo = ctx.RepoPath;
            if (await OperationState.DetectAsync(repo) != OperationKind.None)
                return Diverged(ctx, "another operation is in progress");

            if (await CommitAction.QueryHeadAsync(repo) != op.PreHead &&
                !await new Commands.Reset(repo, op.PreHead, "--hard").Use(ctx.Log).ExecAsync())
                return false;

            var rerunOk = await op.Rerun(ctx);
            var mustStop = stepCount > 0 || final != null;
            var state = await OperationState.DetectAsync(repo);
            if (mustStop && state == OperationKind.None)
                return Diverged(ctx, "the operation did not stop where it stopped before");
            if (!mustStop && (state != OperationKind.None || !rerunOk))
                return Diverged(ctx, "the operation did not complete as before");

            for (var i = 0; i < stepCount; i++)
            {
                var step = op.Steps[i];
                if (!await StopsOnSameConflictAsync(ctx, step.Before))
                    return Diverged(ctx, $"the operation stopped on a different conflict before step {i + 1}");
                if (!await Commands.WorkingTreeSnapshot.RestoreAsync(repo, step.Before, ctx.Log))
                    return false;
                if (!await RunStepAsync(ctx, op, step))
                    return Diverged(ctx, $"step {i + 1} had no effect");
                var more = i < stepCount - 1 || final != null;
                if (more && await OperationState.DetectAsync(repo) == OperationKind.None)
                    return Diverged(ctx, $"the operation finished early at step {i + 1}");
            }

            if (final != null && !await StopsOnSameConflictAsync(ctx, final))
                return Diverged(ctx, "the operation stopped on a different conflict");
            if (final != null && !await Commands.WorkingTreeSnapshot.RestoreAsync(repo, final, ctx.Log))
                return false;

            op.Position = stepCount;
            return true;
        }

        /// <summary>
        ///     The paths still unmerged in <paramref name="target"/> (the user may have resolved some by then) must be
        ///     unmerged right now too; otherwise git stopped on a different conflict than the one being restored.
        /// </summary>
        private static async Task<bool> StopsOnSameConflictAsync(Models.IUndoContext ctx, Models.WorkingTreeSnapshot target)
        {
            if (target?.UnmergedCommit == null)
                return true;

            var wanted = new System.Collections.Generic.HashSet<string>();
            foreach (var e in await new Commands.QueryTreeEntries(ctx.RepoPath, target.UnmergedCommit).GetResultAsync())
            {
                var slash = e.Path.IndexOf('/');
                if (slash > 0)
                    wanted.Add(e.Path.Substring(slash + 1));
            }

            var current = new System.Collections.Generic.HashSet<string>();
            foreach (var e in await new Commands.QueryUnmergedEntries(ctx.RepoPath).GetResultAsync())
                current.Add(e.Path);
            return wanted.IsSubsetOf(current);
        }

        /// <summary>Runs one step's git command; true when git ran and the repository changed (see <see cref="OperationState.FingerprintAsync"/>).</summary>
        public static async Task<bool> RunStepAsync(Models.IUndoContext ctx, HistoryOperation op, OperationStep step)
        {
            var repo = ctx.RepoPath;
            var before = await OperationState.FingerprintAsync(repo);
            var kindBefore = await OperationState.DetectAsync(repo);

            switch (step.Kind)
            {
                case StepKind.Continue:
                    {
                        var cmd = OperationState.Continue(repo, kindBefore);
                        if (cmd == null)
                            return false;
                        if (op.Kind == OperationKind.Merge && !string.IsNullOrWhiteSpace(step.Message))
                        {
                            var msgFile = Path.Combine(OperationState.GitDir(repo), "MERGE_MSG");
                            if (File.Exists(msgFile))
                                await File.WriteAllTextAsync(msgFile, step.Message);
                        }

                        await cmd.Use(ctx.Log).ExecAsync();
                        break;
                    }
                case StepKind.Skip:
                    {
                        var cmd = OperationState.Skip(repo, kindBefore);
                        if (cmd == null)
                            return false;
                        await cmd.Use(ctx.Log).ExecAsync();
                        break;
                    }
                case StepKind.Commit:
                    await new Commands.Commit(repo, step.Message, step.SignOff, step.NoVerify, step.Amend, false).Use(ctx.Log).RunAsync();
                    break;
            }

            if (await OperationState.FingerprintAsync(repo) == before)
                return false;
            // same progress as the first run (rebase step, todo/done lengths), or git stopped on a different commit
            return step.Progress == null || await OperationState.ProgressAsync(repo) == step.Progress;
        }

        private static bool Diverged(Models.IUndoContext ctx, string why)
        {
            ctx.Log?.AppendLine($"Replay diverged: {why}.");
            return false;
        }
    }
}
