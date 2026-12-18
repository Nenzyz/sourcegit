using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;

namespace SourceGit.ViewModels
{
    /// <summary>
    /// Per-repository undo/redo history. UI-thread-affine: not thread-safe, call every member from the UI thread.
    /// </summary>
    public class UndoStack : ObservableObject
    {
        public const int Capacity = 30;

        public bool CanUndo => !_isBusy && _undo.Count > 0;
        public bool CanRedo => !_isBusy && _redo.Count > 0;
        public string UndoName => _undo.Count > 0 ? _undo[^1].Name : string.Empty;
        public string RedoName => _redo.Count > 0 ? _redo[^1].Name : string.Empty;

        public bool IsBusy
        {
            get => _isBusy;
            private set
            {
                if (SetProperty(ref _isBusy, value))
                    NotifyState();
            }
        }

        /// <summary>Completes when every release started so far has finished (exceptions are logged, never thrown).</summary>
        public Task WaitForReleasesAsync() => _releases;

        /// <summary>Owner of this stack's pinned refs: refs/sourcegit/undo/&lt;SessionId&gt;/...</summary>
        public string SessionId { get; }

        /// <summary>The history operation (merge/rebase/cherry-pick/revert) currently in progress, if recorded.</summary>
        public Undo.OperationTracker Operations { get; } = new();

        public UndoStack(string repoPath, Func<string, Models.IUndoContext> beginRun, Action<string, bool> notify)
        {
            SessionId = Commands.UndoSession.NewSessionId();
            Commands.UndoSession.Register(repoPath, SessionId);
            _repoPath = repoPath;
            _beginRun = beginRun;
            _notify = notify;
        }

        public void Record(Models.UndoableAction action)
        {
            if (action == null)
                return;

            if (_isBusy)
            {
                // A record racing with a running undo/redo is discarded (documented limitation).
                Release(action);
                return;
            }

            Push(_undo, action);
            foreach (var r in _redo)
                Release(r);
            _redo.Clear();
            NotifyState();
        }

        public Task<bool> UndoAsync() => RunAsync(true);
        public Task<bool> RedoAsync() => RunAsync(false);

        public void Clear()
        {
            foreach (var a in _undo)
                Release(a);
            foreach (var a in _redo)
                Release(a);
            _undo.Clear();
            _redo.Clear();
            _releases = Task.WhenAll(_releases, Operations.ClearAsync(_repoPath));
            NotifyState();
        }

        /// <summary>
        ///     Repository close: releases every entry, waits for the releases, then deletes ONLY this stack's own
        ///     session prefix (also the refs kept after a failed undo). Other sessions' refs are never touched.
        /// </summary>
        public async Task CloseAsync()
        {
            Clear();
            await _releases.ConfigureAwait(false);
            Commands.UndoSession.Unregister(_repoPath, SessionId);
            try
            {
                await Commands.UndoSession.RemoveSessionAsync(_repoPath, SessionId).ConfigureAwait(false);
            }
            catch (Exception e)
            {
                Trace.TraceError($"Undo: removing session refs failed: {e}");
            }

            await Commands.UndoBackup.ReleaseAsync(SessionId).ConfigureAwait(false); // nested-repo backups of this session
        }

        private async Task<bool> RunAsync(bool undo)
        {
            var from = undo ? _undo : _redo;
            if (_isBusy || from.Count == 0)
                return false;

            var action = from[^1];
            from.RemoveAt(from.Count - 1);
            IsBusy = true;

            try
            {
                var title = App.Text(undo ? "Undo.Undone" : "Undo.Redone", action.Name);

                Models.IUndoContext ctx;
                try
                {
                    ctx = _beginRun(title);
                }
                catch (Exception e)
                {
                    // Nothing ran: keep the entry exactly where it was.
                    from.Add(action);
                    Trace.TraceError($"Undo: cannot begin run: {e}");
                    Notify(App.Text(undo ? "Undo.UndoFailed" : "Undo.RedoFailed", action.Name), true);
                    return false;
                }

                bool succ;
                try
                {
                    succ = undo ? await action.UndoAsync(ctx) : await action.RedoAsync(ctx);
                }
                catch (Exception e)
                {
                    TryLog(ctx, e.Message);
                    succ = false;
                }

                try
                {
                    ctx.Complete();
                }
                catch (Exception e)
                {
                    Trace.TraceError($"Undo: Complete failed: {e}");
                }

                if (succ)
                {
                    Push(undo ? _redo : _undo, action);
                    Notify(title, false);
                }
                else
                {
                    // The entry is dropped, but its snapshot refs are kept for manual
                    // recovery; closing the repository removes them.
                    Notify(App.Text(undo ? "Undo.UndoFailed" : "Undo.RedoFailed", action.Name), true);
                }

                return succ;
            }
            finally
            {
                IsBusy = false;
            }
        }

        private void Push(List<Models.UndoableAction> list, Models.UndoableAction action)
        {
            list.Add(action);
            while (list.Count > Capacity)
            {
                Release(list[0]);
                list.RemoveAt(0);
            }
        }

        private void Release(Models.UndoableAction action)
        {
            _releases = Task.WhenAll(_releases, ReleaseSafeAsync(action));
        }

        private async Task ReleaseSafeAsync(Models.UndoableAction action)
        {
            try
            {
                await action.ReleaseAsync(_repoPath);
            }
            catch (Exception e)
            {
                Trace.TraceError($"Undo: release of '{action.Name}' failed: {e}");
            }
        }

        private void Notify(string message, bool isError)
        {
            try
            {
                _notify(message, isError);
            }
            catch (Exception e)
            {
                Trace.TraceError($"Undo: notify failed: {e}");
            }
        }

        private static void TryLog(Models.IUndoContext ctx, string line)
        {
            try
            {
                ctx.Log?.AppendLine(line);
            }
            catch
            {
                // logging must never break undo
            }
        }

        private void NotifyState()
        {
            OnPropertyChanged(nameof(CanUndo));
            OnPropertyChanged(nameof(CanRedo));
            OnPropertyChanged(nameof(UndoName));
            OnPropertyChanged(nameof(RedoName));
        }

        private readonly string _repoPath;
        private readonly Func<string, Models.IUndoContext> _beginRun;
        private readonly Action<string, bool> _notify;
        private readonly List<Models.UndoableAction> _undo = [];
        private readonly List<Models.UndoableAction> _redo = [];
        private Task _releases = Task.CompletedTask;
        private bool _isBusy = false;
    }
}
