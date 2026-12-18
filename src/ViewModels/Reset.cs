using System.Threading.Tasks;

namespace SourceGit.ViewModels
{
    public class Reset : Popup
    {
        public Models.Branch Current
        {
            get;
        }

        public Models.Commit To
        {
            get;
        }

        public Models.ResetMode SelectedMode
        {
            get;
            set;
        }

        public Reset(Repository repo, Models.Branch current, Models.Commit to)
        {
            _repo = repo;
            Current = current;
            To = to;
            SelectedMode = Models.ResetMode.Supported[1];
        }

        public override async Task<bool> Sure()
        {
            using var lockWatcher = _repo.LockWatcher();
            ProgressDescription = $"Reset current branch to {To.SHA} ...";

            var log = _repo.CreateLog($"Reset HEAD to '{To.SHA}'");
            Use(log);

            // The submodule update is part of the tracked operation: the post-reset state recorded for undo must include it.
            var succ = await Undo.UndoRecorder.TrackResetAsync(_repo,
                App.Text("Undo.Name.Reset", To.SHA.Length > 10 ? To.SHA.Substring(0, 10) : To.SHA, SelectedMode.Name),
                To.SHA, SelectedMode.Arg, async () =>
                {
                    var ok = await new Commands.Reset(_repo.FullPath, To.SHA, SelectedMode.Arg).Use(log).ExecAsync();
                    await _repo.AutoUpdateSubmodulesAsync(log);
                    return ok;
                });

            log.Complete();
            return succ;
        }

        private readonly Repository _repo = null;
    }
}
