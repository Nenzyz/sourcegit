using System.Threading.Tasks;

namespace SourceGit.ViewModels
{
    public class ApplyStash : Popup
    {
        public Models.Stash Stash
        {
            get;
            private set;
        }

        public bool RestoreIndex
        {
            get;
            set;
        } = true;

        public bool DropAfterApply
        {
            get;
            set;
        } = false;

        public ApplyStash(Repository repo, Models.Stash stash)
        {
            _repo = repo;
            Stash = stash;
        }

        public override async Task<bool> Sure()
        {
            using var lockWatcher = _repo.LockWatcher();
            ProgressDescription = $"Applying stash: {Stash.Name}";

            var log = _repo.CreateLog("Apply Stash");
            Use(log);

            var undoBefore = await Commands.WorkingTreeSnapshot.CaptureAsync(_repo.FullPath, null, false);
            var succ = await new Commands.Stash(_repo.FullPath)
                .Use(log)
                .ApplyAsync(Stash.Name, RestoreIndex);

            if (succ)
            {
                _repo.MarkWorkingCopyDirtyManually();

                if (DropAfterApply)
                {
                    await new Commands.Stash(_repo.FullPath)
                        .Use(log)
                        .DropAsync(Stash.Name);

                    _repo.MarkStashesDirtyManually();
                }

                var undoName = App.Text(DropAfterApply ? "Undo.Name.StashPop" : "Undo.Name.StashApply", Stash.Subject);
                var undoAfter = undoBefore == null ? null : await Commands.WorkingTreeSnapshot.CaptureAsync(_repo.FullPath, null, false);
                var undoAction = await Undo.StashApplyAction.TryCreateAsync(_repo.FullPath, undoName, undoBefore, undoAfter, Stash.SHA, Stash.Message, DropAfterApply);
                if (undoAction != null)
                    Undo.UndoRecorder.Record(_repo, undoAction);
                else
                    Undo.UndoRecorder.NotRecorded(_repo, undoName, "Undo.Reason.SnapshotFailed");
            }
            else
            {
                await Undo.StashHelper.ReleaseSnapshotsAsync(_repo.FullPath, undoBefore, null);
            }

            log.Complete();
            return true;
        }

        private readonly Repository _repo;
    }
}
