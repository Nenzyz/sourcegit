using System.Threading.Tasks;

namespace SourceGit.ViewModels.Undo
{
    /// <summary>The history operation currently in progress in a repository (one at a time; git allows only one).</summary>
    public class OperationTracker
    {
        public HistoryOperation Active { get; private set; }

        public async Task SetActiveAsync(string repo, HistoryOperation op)
        {
            var old = Active;
            op?.AddRef();
            Active = op;
            if (old != null)
                await old.ReleaseRefAsync(repo);
        }

        public Task ClearAsync(string repo) => SetActiveAsync(repo, null);

        /// <summary>The active operation, only while git still reports that same kind of operation in progress.</summary>
        public async Task<HistoryOperation> TryGetAsync(string repo)
        {
            var active = Active;
            if (active == null)
                return null;
            return await OperationState.DetectAsync(repo) == active.Kind ? active : null;
        }
    }
}
