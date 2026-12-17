using System.Threading.Tasks;

namespace SourceGit.Models
{
    public abstract class UndoableAction
    {
        public abstract string Name { get; }
        public abstract Task<bool> UndoAsync(IUndoContext ctx);
        public abstract Task<bool> RedoAsync(IUndoContext ctx);

        /// <summary>Drop resources (snapshot refs) once the entry leaves the history.</summary>
        public virtual Task ReleaseAsync(string repoPath) => Task.CompletedTask;
    }
}
