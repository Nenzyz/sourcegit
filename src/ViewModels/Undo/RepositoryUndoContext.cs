using System;
using System.Threading.Tasks;

namespace SourceGit.ViewModels.Undo
{
    public class RepositoryUndoContext : Models.IUndoContext
    {
        public string RepoPath => _repo.FullPath;
        public Models.ICommandLog Log => _log;

        public string CommitMessage
        {
            get => _repo.WorkingCopy?.CommitMessage ?? string.Empty;
            set
            {
                if (_repo.WorkingCopy != null)
                    _repo.WorkingCopy.CommitMessage = value;
            }
        }

        public RepositoryUndoContext(Repository repo, string title)
        {
            _repo = repo;
            _log = repo.CreateLog(title);
            _lock = repo.LockWatcher();
        }

        public Task UpdateSubmodulesAsync() => _repo.AutoUpdateSubmodulesAsync(_log);

        public void Complete()
        {
            _log.Complete();
            _lock?.Dispose();
            _repo.RefreshAll();
        }

        private readonly Repository _repo;
        private readonly CommandLog _log;
        private readonly IDisposable _lock;
    }
}
