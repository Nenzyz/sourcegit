using System.Collections.Generic;
using System.Threading.Tasks;

namespace SourceGit.ViewModels
{
    public class DeleteMultipleTags : Popup
    {
        public List<Models.Tag> Tags
        {
            get;
        }

        public bool DeleteFromRemote
        {
            get;
            set;
        } = false;

        public DeleteMultipleTags(Repository repo, List<Models.Tag> tags)
        {
            _repo = repo;
            Tags = tags;
        }

        public override async Task<bool> Sure()
        {
            using var lockWatcher = _repo.LockWatcher();
            ProgressDescription = "Deleting multiple tags...";

            var log = _repo.CreateLog("Delete Multiple Tags");
            Use(log);

            var undoDeleted = new List<Undo.DeletedTag>();
            var undoRemoteDeleted = false;
            var undoUnrecorded = 0;
            foreach (var tag in Tags)
            {
                var undoObj = await Undo.DeleteTagsAction.QueryTagObjectAsync(_repo.FullPath, tag.Name);
                var succ = await new Commands.Tag(_repo.FullPath, tag.Name)
                .Use(log)
                .DeleteAsync();

                if (succ)
                {
                    if (string.IsNullOrEmpty(undoObj))
                        undoUnrecorded++;
                    else
                        undoDeleted.Add(new Undo.DeletedTag(tag.Name, undoObj));
                }

                if (succ && DeleteFromRemote && _repo.Remotes is { Count: > 0 } remotes)
                {
                    var fullname = $"refs/tags/{tag.Name}";
                    foreach (var r in remotes)
                    {
                        if (await new Commands.Push(_repo.FullPath, r, fullname, true)
                            .Use(log)
                            .ExecAsync())
                            undoRemoteDeleted = true;
                    }
                }
            }

            if (undoDeleted.Count > 0)
            {
                var undoName = Undo.DeleteTagsAction.MakeName(App.Text("Undo.Name.DeleteTags", undoDeleted.Count, string.Empty), undoRemoteDeleted);
                var undoAction = Undo.DeleteTagsAction.TryCreate(undoName, undoDeleted);
                if (undoAction != null)
                    Undo.UndoRecorder.Record(_repo, undoAction);
                else
                    Undo.UndoRecorder.NotRecorded(_repo, undoName, "Undo.Reason.Unrecordable");
            }
            else if (undoUnrecorded > 0)
            {
                Undo.UndoRecorder.NotRecorded(_repo, App.Text("Undo.Name.DeleteTags", undoUnrecorded, string.Empty), "Undo.Reason.Unrecordable");
            }

            log.Complete();
            _repo.MarkTagsDirtyManually();
            return true;
        }

        private readonly Repository _repo;
    }
}
