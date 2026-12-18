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
        /// <summary>
        ///     <see cref="RunAsync"/> as a user-facing undo/redo: a running operation is aborted first (it holds unmerged
        ///     entries, which the auto-stash refuses), then the rest runs inside <see cref="AutoStash"/> so local
        ///     changes are never forced away.
        /// </summary>
        public static async Task<bool> RunProtectedAsync(Models.IUndoContext ctx, HistoryOperation op, int stepCount, Models.WorkingTreeSnapshot final)
        {
            var current = await OperationState.DetectAsync(ctx.RepoPath);
            if (current != OperationKind.None &&
                (!await OperationState.Abort(ctx.RepoPath, current).Use(ctx.Log).ExecAsync() ||
                 await OperationState.DetectAsync(ctx.RepoPath) != OperationKind.None))
                return Diverged(ctx, "the running operation could not be aborted");

            return await AutoStash.RunAsync(ctx, () => RunAsync(ctx, op, stepCount, final));
        }

        public static async Task<bool> RunAsync(Models.IUndoContext ctx, HistoryOperation op, int stepCount, Models.WorkingTreeSnapshot final)
        {
            var repo = ctx.RepoPath;
            var current = await OperationState.DetectAsync(repo);
            if (current != OperationKind.None)
                await OperationState.Abort(repo, current).Use(ctx.Log).ExecAsync();
            if (await OperationState.DetectAsync(repo) != OperationKind.None)
                return Diverged(ctx, "the running operation could not be aborted");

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
                if (!await Commands.WorkingTreeSnapshot.RestoreAsync(repo, step.Before, ctx.Log))
                    return false;
                if (!await RunStepAsync(ctx, op, step))
                    return Diverged(ctx, $"step {i + 1} had no effect");
                var more = i < stepCount - 1 || final != null;
                if (more && await OperationState.DetectAsync(repo) == OperationKind.None)
                    return Diverged(ctx, $"the operation finished early at step {i + 1}");
            }

            if (final != null && !await Commands.WorkingTreeSnapshot.RestoreAsync(repo, final, ctx.Log))
                return false;

            op.Position = stepCount;
            return true;
        }

        /// <summary>Runs one step's git command; true when git ran and the repository changed (HEAD or in-progress kind).</summary>
        public static async Task<bool> RunStepAsync(Models.IUndoContext ctx, HistoryOperation op, OperationStep step)
        {
            var repo = ctx.RepoPath;
            var headBefore = await CommitAction.QueryHeadAsync(repo);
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

            return await CommitAction.QueryHeadAsync(repo) != headBefore || await OperationState.DetectAsync(repo) != kindBefore;
        }

        private static bool Diverged(Models.IUndoContext ctx, string why)
        {
            ctx.Log?.AppendLine($"Replay diverged: {why}.");
            return false;
        }
    }
}
