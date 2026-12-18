using System.Threading.Tasks;

namespace SourceGit.ViewModels
{
    public class Revert : Popup
    {
        public Models.Commit Target
        {
            get;
        }

        public bool AutoCommit
        {
            get;
            set;
        }

        public Revert(Repository repo, Models.Commit target)
        {
            _repo = repo;
            Target = target;
            AutoCommit = true;
        }

        public override async Task<bool> Sure()
        {
            using var lockWatcher = _repo.LockWatcher();
            _repo.ClearCommitMessage();
            ProgressDescription = $"Revert commit '{Target.SHA}' ...";

            var log = _repo.CreateLog($"Revert '{Target.SHA}'");
            Use(log);

            var sha = Target.SHA;
            var autoCommit = AutoCommit;
            await Undo.UndoRecorder.TrackHistoryOperationAsync(_repo, App.Text("Undo.Name.Revert", sha.Length > 10 ? sha.Substring(0, 10) : sha),
                Undo.OperationKind.Revert, false, !autoCommit,
                ctx => new Commands.Revert(ctx.RepoPath, sha, autoCommit).Use(ctx.Log).ExecAsync(),
                () => new Commands.Revert(_repo.FullPath, sha, autoCommit).Use(log).ExecAsync());

            log.Complete();
            return true;
        }

        private readonly Repository _repo = null;
    }
}
