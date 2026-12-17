using System.Threading.Tasks;

namespace SourceGit.ViewModels
{
    public class DropStash : Popup
    {
        public Models.Stash Stash { get; }

        public DropStash(Repository repo, Models.Stash stash)
        {
            _repo = repo;
            Stash = stash;
        }

        public override async Task<bool> Sure()
        {
            using var lockWatcher = _repo.LockWatcher();
            ProgressDescription = $"Dropping stash: {Stash.Name}";

            var log = _repo.CreateLog("Drop Stash");
            Use(log);

            // Undo: the stash commit stays in the object store after the drop; its sha is read from the model.
            var succ = await new Commands.Stash(_repo.FullPath)
                .Use(log)
                .DropAsync(Stash.Name);

            if (succ)
            {
                var undoName = App.Text("Undo.Name.StashDrop", Stash.Subject);
                var undoAction = await Undo.StashDropAction.TryCreateAsync(_repo.FullPath, undoName, Stash.SHA, Stash.Message);
                if (undoAction != null)
                    Undo.UndoRecorder.Record(_repo, undoAction);
                else
                    Undo.UndoRecorder.NotRecorded(_repo, undoName, "Undo.Reason.Unrecordable");
            }

            log.Complete();
            _repo.MarkStashesDirtyManually();
            return true;
        }

        private readonly Repository _repo;
    }
}
