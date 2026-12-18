using System;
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
        // Caller contract: a non-null action owns pinned refs under refs/sourcegit/undo/. Either hand it to the
        // UndoStack, or (e.g. the discard itself failed) call ReleaseAsync() on it.

        public static async Task<DiscardAction> CaptureChangesAsync(string repo, string name, List<Models.Change> changes)
        {
            // Only paths that still exist in the worktree or the index can be snapshotted: the old name of a
            // staged rename and a staged delete are gone from both and would make `git add` fail.
            var candidates = new List<string>();
            foreach (var c in changes)
            {
                candidates.Add(c.Path);
                if (!string.IsNullOrEmpty(c.OriginalPath))
                    candidates.Add(c.OriginalPath);
            }

            var inIndex = await new Commands.QueryIndexFileNames(repo).GetResultAsync();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            var paths = new List<string>();
            foreach (var p in candidates)
            {
                if (!seen.Add(p))
                    continue;

                var full = Path.Combine(repo, p);
                if (File.Exists(full) || Directory.Exists(full) || inIndex.Contains(p.TrimEnd('/')))
                    paths.Add(p);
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

        /// <remarks>Reads the patch bytes immediately (the caller deletes the file afterwards) and keeps them raw, so non-UTF-8 and CRLF content survives redo.</remarks>
        public static async Task<DiscardAction> CaptureHunkAsync(string repo, string name, string path, string patchFile, string applyArgs = "--reverse")
        {
            byte[] patch;
            try
            {
                patch = await File.ReadAllBytesAsync(patchFile);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                return null;
            }

            var snapshot = await Commands.WorkingTreeSnapshot.CaptureAsync(repo, new List<string> { path }, false);
            return snapshot == null ? null : new DiscardAction(name, snapshot) { _patch = patch, _applyArgs = applyArgs };
        }

        public override async Task<bool> UndoAsync(Models.IUndoContext ctx)
        {
            return await Commands.WorkingTreeSnapshot.RestoreAsync(ctx.RepoPath, _snapshot, ctx.Log);
        }

        public override async Task<bool> RedoAsync(Models.IUndoContext ctx)
        {
            if (_isAll)
                return await Commands.Discard.AllAsync(ctx.RepoPath, _includeModified, _includeUntracked, _includeIgnored, ctx.Log);

            if (_patch != null)
            {
                var tmp = Path.GetTempFileName();
                try
                {
                    await File.WriteAllBytesAsync(tmp, _patch);
                    return await new Commands.Apply(ctx.RepoPath, tmp, true, "nowarn", _applyArgs).Use(ctx.Log).ExecAsync();
                }
                finally
                {
                    File.Delete(tmp);
                }
            }

            return await Commands.Discard.ChangesAsync(ctx.RepoPath, _changes, ctx.Log);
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
        private byte[] _patch;
        private string _applyArgs = "--reverse";
        private bool _isAll, _includeModified, _includeUntracked, _includeIgnored;
    }
}
