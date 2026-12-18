using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace SourceGit.ViewModels.Undo
{
    public enum HistoryOutcome { InProgress, Completed, Uncommitted }
    public enum StepKind { Continue, Skip, Commit }

    /// <summary>One Continue / Skip / Commit taken while an operation was in progress, with the state just before it.</summary>
    public class OperationStep
    {
        public StepKind Kind { get; init; }
        public Models.WorkingTreeSnapshot Before { get; init; }
        public string Message { get; init; }
        public bool SignOff { get; init; }
        public bool NoVerify { get; init; }
        public bool Amend { get; init; }

        /// <summary>Sha-free progress markers right after the step (see <see cref="OperationState.ProgressAsync"/>); a replayed step must end the same way.</summary>
        public string Progress { get; set; }
    }

    /// <summary>
    ///     Tower's "merge process info": how to re-run a history operation, its pre-HEAD (pinned) and the snapshots
    ///     taken before every step. Shared (ref-counted) by all undo entries that belong to the operation; the pins
    ///     are released when the last holder lets go.
    /// </summary>
    public class HistoryOperation
    {
        public OperationKind Kind { get; }
        public string Name { get; }
        public bool IsInteractive { get; }
        public bool NoCommit { get; }
        public string PreHead { get; }
        public Func<Models.IUndoContext, Task<bool>> Rerun { get; }
        public Models.WorkingTreeSnapshot S0 => _s0;
        public IReadOnlyList<OperationStep> Steps => _steps;
        public int Position { get; set; }

        private HistoryOperation(OperationKind kind, string name, bool interactive, bool noCommit, string preHead, Func<Models.IUndoContext, Task<bool>> rerun)
        {
            Kind = kind;
            Name = name;
            IsInteractive = interactive;
            NoCommit = noCommit;
            PreHead = preHead;
            Rerun = rerun;
        }

        /// <summary>
        ///     Pins the current HEAD (and, for no-commit variants, a snapshot) before the operation runs.
        ///     Null when that is impossible (unborn branch, pin failure): the caller runs the operation unrecorded.
        ///     A non-null result owns refs; hand it to the tracker or call <see cref="ReleaseRefAsync"/>.
        /// </summary>
        public static async Task<HistoryOperation> BeginAsync(string repo, OperationKind kind, string name, bool interactive, bool noCommit,
            Func<Models.IUndoContext, Task<bool>> rerun)
        {
            var head = await CommitAction.QueryHeadAsync(repo);
            if (string.IsNullOrEmpty(head))
                return null;

            var op = new HistoryOperation(kind, name, interactive, noCommit, head, rerun) { _pinId = Commands.UndoSession.NewActionId(repo) };
            if (!await new Commands.UpdateRef(repo) { RaiseError = false }.SetAsync(op.PinRef, head))
                return null;

            if (noCommit)
            {
                op._s0 = await Commands.WorkingTreeSnapshot.CaptureAsync(repo, null, false);
                if (op._s0 == null)
                {
                    await op.ReleaseAllAsync(repo);
                    return null;
                }
            }

            return op;
        }

        /// <summary>What the operation left behind: in progress, completed (HEAD moved), uncommitted (no-commit variants) or nothing (null).</summary>
        public async Task<HistoryOutcome?> ClassifyAsync(string repo)
        {
            if (await OperationState.DetectAsync(repo) != OperationKind.None)
                return HistoryOutcome.InProgress;
            if (await CommitAction.QueryHeadAsync(repo) != PreHead)
                return HistoryOutcome.Completed;
            if (_s0 == null)
                return null;

            var s1 = await Commands.WorkingTreeSnapshot.CaptureAsync(repo, null, false);
            if (s1 == null)
                return null;
            var same = await Commands.WorkingTreeSnapshot.SameContentAsync(repo, _s0, s1);
            await Commands.WorkingTreeSnapshot.ReleaseAsync(repo, s1);
            return same ? null : HistoryOutcome.Uncommitted;
        }

        /// <summary>Drops steps at or after <see cref="Position"/> (releasing their snapshots) and appends <paramref name="step"/>; Position is not advanced.</summary>
        public async Task AppendStepAsync(string repo, OperationStep step)
        {
            while (_steps.Count > Position)
            {
                var dropped = _steps[^1];
                _steps.RemoveAt(_steps.Count - 1);
                await Commands.WorkingTreeSnapshot.ReleaseAsync(repo, dropped.Before);
            }

            _steps.Add(step);
        }

        public async Task RemoveStepAsync(string repo, int index)
        {
            if (index < 0 || index >= _steps.Count)
                return;
            var step = _steps[index];
            _steps.RemoveAt(index);
            if (Position > index)
                Position--;
            await Commands.WorkingTreeSnapshot.ReleaseAsync(repo, step.Before);
        }

        public void AddRef() => _refs++;

        public async Task ReleaseRefAsync(string repo)
        {
            if (--_refs <= 0)
                await ReleaseAllAsync(repo);
        }

        private async Task ReleaseAllAsync(string repo)
        {
            if (_released)
                return;
            _released = true;
            await new Commands.UpdateRef(repo) { RaiseError = false }.DeleteAsync(PinRef);
            await Commands.WorkingTreeSnapshot.ReleaseAsync(repo, _s0);
            foreach (var s in _steps)
                await Commands.WorkingTreeSnapshot.ReleaseAsync(repo, s.Before);
            _steps.Clear();
        }

        private string PinRef => $"{Commands.WorkingTreeSnapshot.RefPrefix}{_pinId}/prehead";

        private readonly List<OperationStep> _steps = new();
        private Models.WorkingTreeSnapshot _s0;
        private string _pinId;
        private int _refs;
        private bool _released;
    }
}
