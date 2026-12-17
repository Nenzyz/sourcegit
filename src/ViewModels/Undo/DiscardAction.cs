using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;

namespace SourceGit.ViewModels.Undo
{
    public class DiscardAction : Models.UndoableAction
    {
        public override string Name => _name;

        // Every Capture* factory snapshots BEFORE the discard runs and returns null when no snapshot
        // can be taken (conflict in progress, empty/absent paths, git failure). A null result means:
        // run the discard anyway, record nothing, and tell the user it cannot be undone.
        // When a snapshot was taken but the discard then fails, the caller must ReleaseAsync() the action.

        public static async Task<DiscardAction> CaptureChangesAsync(string repo, string name, List<Models.Change> changes)
        {
            var paths = new List<string>();
            foreach (var c in changes)
            {
                paths.Add(c.Path);
                if (!string.IsNullOrEmpty(c.OriginalPath))
                    paths.Add(c.OriginalPath);
            }

            var snapshot = await Commands.WorkingTreeSnapshot.CaptureAsync(repo, paths, false);
            return snapshot == null ? null : new DiscardAction(name, snapshot) { _changes = new List<Models.Change>(changes) };
        }

        public static async Task<DiscardAction> CaptureAllAsync(string repo, string name, bool includeModified, bool includeUntracked, bool includeIgnored)
        {
            var snapshot = await Commands.WorkingTreeSnapshot.CaptureAsync(repo, null, includeIgnored);
            return snapshot == null ? null : new DiscardAction(name, snapshot)
            {
                _isAll = true,
                _includeModified = includeModified,
                _includeUntracked = includeUntracked,
                _includeIgnored = includeIgnored,
            };
        }

        /// <remarks>Reads the patch text immediately, because the caller deletes the file afterwards.</remarks>
        public static async Task<DiscardAction> CaptureHunkAsync(string repo, string name, string path, string patchFile)
        {
            var patch = await File.ReadAllTextAsync(patchFile);
            var snapshot = await Commands.WorkingTreeSnapshot.CaptureAsync(repo, new List<string> { path }, false);
            return snapshot == null ? null : new DiscardAction(name, snapshot) { _patch = patch };
        }

        public override async Task<bool> UndoAsync(Models.IUndoContext ctx)
        {
            return await Commands.WorkingTreeSnapshot.RestoreAsync(ctx.RepoPath, _snapshot, ctx.Log);
        }

        public override async Task<bool> RedoAsync(Models.IUndoContext ctx)
        {
            if (_isAll)
            {
                await Commands.Discard.AllAsync(ctx.RepoPath, _includeModified, _includeUntracked, _includeIgnored, ctx.Log);
                return true;
            }

            if (_patch != null)
            {
                var tmp = Path.GetTempFileName();
                try
                {
                    await File.WriteAllTextAsync(tmp, _patch);
                    return await new Commands.Apply(ctx.RepoPath, tmp, true, "nowarn", "--reverse").Use(ctx.Log).ExecAsync();
                }
                finally
                {
                    File.Delete(tmp);
                }
            }

            await Commands.Discard.ChangesAsync(ctx.RepoPath, _changes, ctx.Log);
            return true;
        }

        public override Task ReleaseAsync(string repoPath)
        {
            return Commands.WorkingTreeSnapshot.ReleaseAsync(repoPath, _snapshot);
        }

        private DiscardAction(string name, Models.WorkingTreeSnapshot snapshot)
        {
            _name = name;
            _snapshot = snapshot;
        }

        private readonly string _name;
        private readonly Models.WorkingTreeSnapshot _snapshot;
        private List<Models.Change> _changes;
        private string _patch;
        private bool _isAll, _includeModified, _includeUntracked, _includeIgnored;
    }
}
