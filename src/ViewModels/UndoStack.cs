using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;

namespace SourceGit.ViewModels
{
    public class UndoStack : ObservableObject
    {
        public const int Capacity = 5;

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

        public UndoStack(string repoPath, Func<string, Models.IUndoContext> beginRun, Action<string, bool> notify)
        {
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
                _ = action.ReleaseAsync(_repoPath);
                return;
            }

            Push(_undo, action);
            foreach (var r in _redo)
                _ = r.ReleaseAsync(_repoPath);
            _redo.Clear();
            NotifyState();
        }

        public Task<bool> UndoAsync() => RunAsync(true);
        public Task<bool> RedoAsync() => RunAsync(false);

        public void Clear()
        {
            foreach (var a in _undo)
                _ = a.ReleaseAsync(_repoPath);
            foreach (var a in _redo)
                _ = a.ReleaseAsync(_repoPath);
            _undo.Clear();
            _redo.Clear();
            NotifyState();
        }

        private async Task<bool> RunAsync(bool undo)
        {
            var from = undo ? _undo : _redo;
            if (_isBusy || from.Count == 0)
                return false;

            var action = from[^1];
            from.RemoveAt(from.Count - 1);
            IsBusy = true;

            var title = App.Text(undo ? "Undo.Undone" : "Undo.Redone", action.Name);
            var ctx = _beginRun(title);
            bool succ;
            try
            {
                succ = undo ? await action.UndoAsync(ctx) : await action.RedoAsync(ctx);
            }
            catch (Exception e)
            {
                ctx.Log?.AppendLine(e.Message);
                succ = false;
            }

            ctx.Complete();

            if (succ)
            {
                Push(undo ? _redo : _undo, action);
                _notify(title, false);
            }
            else
            {
                _ = action.ReleaseAsync(_repoPath);
                _notify(App.Text(undo ? "Undo.UndoFailed" : "Undo.RedoFailed", action.Name), true);
            }

            IsBusy = false;
            return succ;
        }

        private void Push(List<Models.UndoableAction> list, Models.UndoableAction action)
        {
            list.Add(action);
            while (list.Count > Capacity)
            {
                _ = list[0].ReleaseAsync(_repoPath);
                list.RemoveAt(0);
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
        private bool _isBusy = false;
    }
}
