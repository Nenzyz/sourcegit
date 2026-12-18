using System;
using System.Threading.Tasks;

namespace SourceGit.ViewModels.Undo
{
    /// <summary>
    ///     Thin glue between the git-operation call sites and the per-repository <see cref="UndoStack"/>.
    ///     Must be called on the UI thread (the stack is UI-thread-affine).
    /// </summary>
    public static class UndoRecorder
    {
        public static void Record(Repository repo, Models.UndoableAction action)
        {
            repo.UndoStack.Record(action);
        }

        public static void NotRecorded(Repository repo, string name, string reasonKey)
        {
            repo.SendNotification(App.Text("Undo.NotRecorded", name, App.Text(reasonKey)));
        }

        /// <summary>Runs <paramref name="capture"/>; a null result means "cannot be undone" and notifies the user.</summary>
        public static async Task<Models.UndoableAction> CaptureOrWarnAsync(Repository repo, string name, Func<Task<Models.UndoableAction>> capture)
        {
            var action = await capture();
            if (action == null)
                NotRecorded(repo, name, "Undo.Reason.SnapshotFailed");
            return action;
        }

        /// <summary>
        ///     Records a successful checkout. A null result from <see cref="CheckoutAction.TryCreateAsync"/> has already
        ///     released the snapshot, so nothing else must be released here.
        /// </summary>
        public static async Task RecordCheckoutAsync(Repository repo, string name, (string Ref, bool Detached) prev, string target,
            bool targetDetached, Models.DealWithLocalChanges mode, Models.WorkingTreeSnapshot snapshot)
        {
            var action = await CheckoutAction.TryCreateAsync(repo.FullPath, name, prev.Ref, prev.Detached, target, targetDetached, mode, snapshot);
            if (action != null)
                Record(repo, action);
            else
                NotRecorded(repo, name, "Undo.Reason.Unrecordable");
        }

        public static Task<bool> TrackIndexChangeAsync(Repository repo, string name, Func<Task<bool>> op)
        {
            return TrackIndexChangeAsync(repo.FullPath, op, a => Record(repo, a), name, () => NotRecorded(repo, name, "Undo.Reason.Unrecordable"));
        }

        /// <summary>Testable core: records an <see cref="IndexChangeAction"/> only when the op succeeded and the index really changed.</summary>
        public static Task<bool> TrackIndexChangeAsync(string repoPath, Func<Task<bool>> op, Action<IndexChangeAction> record, string name)
        {
            return TrackIndexChangeAsync(repoPath, op, record, name, null);
        }

        /// <summary>
        ///     Captures the hunk BEFORE <paramref name="op"/> (the patch file must still exist), runs the op and
        ///     records on success; releases the captured snapshot when the op fails.
        /// </summary>
        public static Task<bool> TrackHunkDiscardAsync(Repository repo, string name, string path, string patchFile, Func<Task<bool>> op, string redoApplyArgs = "--reverse")
        {
            return TrackHunkDiscardAsync(repo.FullPath, name, path, patchFile, op, redoApplyArgs, a => Record(repo, a),
                () => NotRecorded(repo, name, "Undo.Reason.SnapshotFailed"));
        }

        /// <summary>Testable core of <see cref="TrackHunkDiscardAsync(Repository, string, string, string, Func{Task{bool}}, string)"/>; also releases the snapshot when <paramref name="op"/> throws.</summary>
        public static async Task<bool> TrackHunkDiscardAsync(string repoPath, string name, string path, string patchFile, Func<Task<bool>> op,
            string redoApplyArgs, Action<DiscardAction> record, Action notRecorded)
        {
            var action = await DiscardAction.CaptureHunkAsync(repoPath, name, path, patchFile, redoApplyArgs);
            if (action == null)
                notRecorded?.Invoke();

            bool succ;
            try
            {
                succ = await op();
            }
            catch
            {
                if (action != null)
                    await action.ReleaseAsync(repoPath);
                throw;
            }

            if (action == null)
                return succ;

            if (succ)
                record(action);
            else
                await action.ReleaseAsync(repoPath);
            return succ;
        }

        /// <summary>
        ///     Settles a captured discard. Undo of a discard is an idempotent restore of the captured state, so an
        ///     ATTEMPTED discard (git ran, even if it reported failure or threw) is recorded; the snapshot is
        ///     released only when nothing ran. A null <paramref name="action"/> is a no-op.
        /// </summary>
        public static async Task SettleDiscardAsync(string repoPath, DiscardAction action, bool attempted, Action<DiscardAction> record)
        {
            if (action == null)
                return;

            if (attempted)
                record(action);
            else
                await action.ReleaseAsync(repoPath);
        }

        /// <summary>
        ///     Runs a history-rewriting operation (merge, rebase, cherry-pick, revert) and records it when it took effect:
        ///     completed, left in progress (conflicts), or left uncommitted changes. Nothing-happened is not recorded.
        ///     The pre-HEAD is pinned before the operation runs.
        /// </summary>
        public static Task<bool> TrackHistoryOperationAsync(Repository repo, string name, OperationKind kind, bool interactive, bool noCommit,
            Func<Models.IUndoContext, Task<bool>> rerun, Func<Task<bool>> op)
        {
            return TrackHistoryOperationAsync(repo.FullPath, repo.UndoStack.Operations, name, kind, interactive, noCommit, rerun, op,
                a => Record(repo, a), reason => NotRecorded(repo, name, reason));
        }

        /// <summary>Testable core of <see cref="TrackHistoryOperationAsync(Repository, string, OperationKind, bool, bool, Func{Models.IUndoContext, Task{bool}}, Func{Task{bool}})"/>.</summary>
        public static async Task<bool> TrackHistoryOperationAsync(string repoPath, OperationTracker tracker, string name, OperationKind kind,
            bool interactive, bool noCommit, Func<Models.IUndoContext, Task<bool>> rerun, Func<Task<bool>> op,
            Action<Models.UndoableAction> record, Action<string> notRecorded)
        {
            var hist = await HistoryOperation.BeginAsync(repoPath, kind, name, interactive, noCommit, rerun);
            if (hist == null)
                notRecorded?.Invoke("Undo.Reason.Unrecordable");

            bool succ;
            try
            {
                succ = await op();
            }
            catch
            {
                if (hist != null)
                    await hist.ReleaseRefAsync(repoPath);
                throw;
            }

            if (hist == null)
                return succ;

            var outcome = await hist.ClassifyAsync(repoPath);
            if (outcome == null)
            {
                await hist.ReleaseRefAsync(repoPath); // refcount 0: releases the pins
                return succ;
            }

            var action = new HistoryRewriteAction(hist, outcome.Value, tracker);
            if (outcome == HistoryOutcome.InProgress)
                await tracker.SetActiveAsync(repoPath, hist);
            record(action);
            return succ;
        }

        public static Task<Models.WorkingTreeSnapshot> CaptureStepSnapshotAsync(string repo) => Commands.WorkingTreeSnapshot.CaptureAsync(repo, null, false);

        /// <summary>
        ///     Runs one Continue / Skip / Commit of an operation in progress. <paramref name="step"/> carries the snapshot
        ///     taken BEFORE the step; it is owned by <paramref name="op"/> from here on. A step that changed nothing is dropped.
        ///     Skip is kept as a step (needed for replay) but gets no undo entry of its own.
        /// </summary>
        public static Task<bool> TrackStepAsync(Repository repo, HistoryOperation op, OperationStep step, string name, Func<Task<bool>> run)
        {
            return TrackStepAsync(repo.FullPath, repo.UndoStack.Operations, op, step, name, run, a => Record(repo, a));
        }

        public static async Task<bool> TrackStepAsync(string repoPath, OperationTracker tracker, HistoryOperation op, OperationStep step, string name,
            Func<Task<bool>> run, Action<Models.UndoableAction> record)
        {
            await op.AppendStepAsync(repoPath, step);
            var index = op.Steps.Count - 1;
            var before = await OperationState.FingerprintAsync(repoPath);

            bool succ;
            try
            {
                succ = await run();
            }
            catch
            {
                await op.RemoveStepAsync(repoPath, index);
                throw;
            }

            var kindAfter = await OperationState.DetectAsync(repoPath);
            if (await OperationState.FingerprintAsync(repoPath) == before)
            {
                await op.RemoveStepAsync(repoPath, index);
                return succ;
            }

            step.Progress = await OperationState.ProgressAsync(repoPath);
            op.Position = index + 1;
            if (kindAfter == OperationKind.None && tracker.Active == op)
                await tracker.ClearAsync(repoPath);
            if (step.Kind != StepKind.Skip)
                record(new OperationStepAction(name, op, index, tracker));
            return succ;
        }

        /// <summary>Runs "Abort" of an operation in progress; undo recreates the operation with its partial resolution.</summary>
        public static Task<bool> TrackAbortAsync(Repository repo, HistoryOperation op, string name, Func<Task<bool>> run)
        {
            return TrackAbortAsync(repo.FullPath, repo.UndoStack.Operations, op, name, run, a => Record(repo, a),
                () => NotRecorded(repo, name, "Undo.Reason.SnapshotFailed"));
        }

        public static async Task<bool> TrackAbortAsync(string repoPath, OperationTracker tracker, HistoryOperation op, string name,
            Func<Task<bool>> run, Action<Models.UndoableAction> record, Action notRecorded = null)
        {
            var snapshot = op == null ? null : await CaptureStepSnapshotAsync(repoPath);
            if (snapshot == null)
            {
                if (op != null)
                    notRecorded?.Invoke();
                return await run();
            }

            bool succ;
            try
            {
                succ = await run();
            }
            catch
            {
                await Commands.WorkingTreeSnapshot.ReleaseAsync(repoPath, snapshot);
                throw;
            }

            if (await OperationState.DetectAsync(repoPath) != OperationKind.None)
            {
                await Commands.WorkingTreeSnapshot.ReleaseAsync(repoPath, snapshot);
                return succ;
            }

            var action = new AbortOperationAction(name, op, op.Position, snapshot, tracker);
            if (tracker.Active == op)
                await tracker.ClearAsync(repoPath);
            record(action);
            return succ;
        }

        /// <summary>
        ///     Runs a reset and records it when HEAD moved. The pre-HEAD, the target and (for --hard) a snapshot are
        ///     captured BEFORE the reset; a failed capture runs the reset unrecorded and tells the user.
        /// </summary>
        public static Task<bool> TrackResetAsync(Repository repo, string name, string target, string modeArg, Func<Task<bool>> op)
        {
            return TrackResetAsync(repo.FullPath, name, target, modeArg, op, a => Record(repo, a), () => NotRecorded(repo, name, "Undo.Reason.SnapshotFailed"));
        }

        public static async Task<bool> TrackResetAsync(string repoPath, string name, string target, string modeArg, Func<Task<bool>> op,
            Action<Models.UndoableAction> record, Action notRecorded, Func<ResetAction, Task<bool>> tookEffect = null)
        {
            var action = await ResetAction.CaptureAsync(repoPath, name, target, modeArg);
            if (action == null)
                notRecorded?.Invoke();

            bool succ;
            try
            {
                succ = await op();
            }
            catch
            {
                if (action != null)
                    await action.AbandonAsync(repoPath);
                throw;
            }

            if (action == null)
                return succ;

            try
            {
                if (succ && await (tookEffect?.Invoke(action) ?? action.TookEffectAsync(repoPath)))
                    record(action);
                else
                    await action.AbandonAsync(repoPath);
            }
            catch
            {
                await action.AbandonAsync(repoPath); // never leak the pins
                throw;
            }

            return succ;
        }

        private static async Task<bool> TrackIndexChangeAsync(string repoPath, Func<Task<bool>> op, Action<IndexChangeAction> record, string name, Action onConflict)
        {
            var before = await IndexChangeAction.CaptureAsync(repoPath);
            if (before == null)
                onConflict?.Invoke();

            bool succ;
            try
            {
                succ = await op();
            }
            catch
            {
                if (before != null)
                    await before.ReleaseAsync(repoPath);
                throw;
            }

            if (before == null)
                return succ;
            if (!succ)
            {
                await before.ReleaseAsync(repoPath);
                return succ;
            }

            var after = await IndexChangeAction.CaptureAsync(repoPath);
            if (after == null)
            {
                onConflict?.Invoke();
                await before.ReleaseAsync(repoPath);
            }
            else if (after.SameAs(before))
            {
                await before.ReleaseAsync(repoPath);
                await after.ReleaseAsync(repoPath);
            }
            else
            {
                record(new IndexChangeAction(name, before, after));
            }
            return succ;
        }
    }
}
