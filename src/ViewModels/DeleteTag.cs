using System.Threading.Tasks;

namespace SourceGit.ViewModels
{
    public class DeleteTag : Popup
    {
        public Models.Tag Target
        {
            get;
            private set;
        }

        public bool PushToRemotes
        {
            get => _repo.UIStates.PushToRemoteWhenDeleteTag;
            set => _repo.UIStates.PushToRemoteWhenDeleteTag = value;
        }

        public DeleteTag(Repository repo, Models.Tag tag)
        {
            _repo = repo;
            Target = tag;
        }

        public override async Task<bool> Sure()
        {
            using var lockWatcher = _repo.LockWatcher();
            ProgressDescription = $"Deleting tag '{Target.Name}' ...";

            var log = _repo.CreateLog("Delete Tag");
            Use(log);

            var undoObj = await Undo.DeleteTagsAction.QueryTagObjectAsync(_repo.FullPath, Target.Name);
            var undoRemoteDeleted = false;

            var succ = await new Commands.Tag(_repo.FullPath, Target.Name)
                .Use(log)
                .DeleteAsync();

            if (succ && PushToRemotes && _repo.Remotes is { Count: > 0 } remotes)
            {
                var fullname = $"refs/tags/{Target.Name}";
                foreach (var r in remotes)
                {
                    if (await new Commands.Push(_repo.FullPath, r, fullname, true)
                        .Use(log)
                        .ExecAsync())
                        undoRemoteDeleted = true;
                }
            }

            if (succ)
            {
                var undoName = Undo.DeleteTagsAction.MakeName(App.Text("Undo.Name.DeleteTag", Target.Name, string.Empty), undoRemoteDeleted);
                var undoAction = string.IsNullOrEmpty(undoObj) ? null : Undo.DeleteTagsAction.TryCreate(undoName, [new Undo.DeletedTag(Target.Name, undoObj)]);
                if (undoAction != null)
                    Undo.UndoRecorder.Record(_repo, undoAction);
                else
                    Undo.UndoRecorder.NotRecorded(_repo, undoName, "Undo.Reason.Unrecordable");
            }

            log.Complete();
            _repo.UIStates.RemoveHistoryFilter(Target.Name, Models.FilterType.Tag);
            _repo.MarkTagsDirtyManually();
            return succ;
        }

        private readonly Repository _repo = null;
    }
}
