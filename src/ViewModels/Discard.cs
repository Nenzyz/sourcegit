using System.Collections.Generic;
using System.Threading.Tasks;

namespace SourceGit.ViewModels
{
    public class DiscardAllMode
    {
        public bool IncludeModified
        {
            get;
            set;
        } = true;

        public bool IncludeUntracked
        {
            get;
            set;
        } = false;

        public bool IncludeIgnored
        {
            get;
            set;
        } = false;
    }

    public class DiscardSingleFile
    {
        public string Path
        {
            get;
            set;
        } = string.Empty;
    }

    public class DiscardMultipleFiles
    {
        public int Count
        {
            get;
            set;
        } = 0;
    }

    public class Discard : Popup
    {
        public object Mode
        {
            get;
        }

        public Discard(Repository repo)
        {
            _repo = repo;
            Mode = new DiscardAllMode();
        }

        public Discard(Repository repo, List<Models.Change> changes, Models.Change next)
        {
            _repo = repo;
            _changes = changes;
            _next = next;

            if (_changes == null)
                Mode = new DiscardAllMode();
            else if (_changes.Count == 1)
                Mode = new DiscardSingleFile() { Path = _changes[0].Path };
            else
                Mode = new DiscardMultipleFiles() { Count = _changes.Count };
        }

        public override async Task<bool> Sure()
        {
            using var lockWatcher = _repo.LockWatcher();
            ProgressDescription = _changes == null ? "Discard all local changes ..." : $"Discard total {_changes.Count} changes ...";

            var log = _repo.CreateLog("Discard Changes");
            Use(log);

            // Undo: snapshot BEFORE the discard. null => discard anyway, record nothing, tell the user.
            var undoName = Mode is DiscardAllMode
                ? App.Text("Undo.Name.DiscardAll")
                : App.Text("Undo.Name.Discard", _changes.Count);
            var undo = Mode is DiscardAllMode undoAll
                ? await Undo.UndoRecorder.CaptureOrWarnAsync(_repo, undoName, async () => await Undo.DiscardAction.CaptureAllAsync(_repo.FullPath, undoName, undoAll.IncludeModified, undoAll.IncludeUntracked, undoAll.IncludeIgnored))
                : await Undo.UndoRecorder.CaptureOrWarnAsync(_repo, undoName, async () => await Undo.DiscardAction.CaptureChangesAsync(_repo.FullPath, undoName, _changes));

            var succ = false;
            if (Mode is DiscardAllMode all)
            {
                succ = await Commands.Discard.AllAsync(_repo.FullPath, all.IncludeModified, all.IncludeUntracked, all.IncludeIgnored, log);
                _repo.ClearCommitMessage();
            }
            else
            {
                succ = await Commands.Discard.ChangesAsync(_repo.FullPath, _changes, log);
            }

            log.Complete();

            if (undo != null)
            {
                if (succ)
                    Undo.UndoRecorder.Record(_repo, undo);
                else
                    await undo.ReleaseAsync(_repo.FullPath); // the discard failed: free the pinned snapshot
            }

            var selection = new ChangeSelection(null);
            if (_next != null)
                selection.Changes.Add(_next);
            _repo.WorkingCopy.SelectedUnstaged = selection;
            _repo.MarkWorkingCopyDirtyManually();
            return true;
        }

        private readonly Repository _repo = null;
        private readonly List<Models.Change> _changes = null;
        private readonly Models.Change _next = null;
    }
}
