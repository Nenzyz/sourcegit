using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;

namespace SourceGit.Commands
{
    public static class WorkingTreeSnapshot
    {
        public const string RefPrefix = "refs/sourcegit/undo/";

        public static async Task<Models.WorkingTreeSnapshot> CaptureAsync(string repo, List<string> paths, bool includeIgnored)
        {
            if (paths is { Count: 0 })
                return null; // an empty list is invalid; null means "everything"

            var unmerged = await new QueryUnmergedEntries(repo).GetResultAsync().ConfigureAwait(false);
            string indexTree = null;
            if (unmerged.Count == 0)
            {
                indexTree = await new WriteTree(repo) { RaiseError = false }.GetResultAsync().ConfigureAwait(false);
                if (string.IsNullOrEmpty(indexTree))
                    return null;
            }

            var nestedPaths = (await new QueryUntrackedFiles(repo, includeIgnored).GetResultAsync().ConfigureAwait(false))
                .FindAll(f => f.EndsWith('/') && IsInPaths(f.TrimEnd('/'), paths))
                .ConvertAll(f => f.TrimEnd('/'));

            string worktreeTree;
            using (var tmp = new TempIndex(repo))
            {
                if (!await tmp.InitFromRepoIndexAsync().ConfigureAwait(false))
                    return null;

                if (unmerged.Count > 0)
                {
                    // Index tree without the conflicted paths; their stages travel in UnmergedCommit.
                    var removal = ViewModels.Undo.IndexState.RemovalLines(unmerged);
                    if (!await new UpdateIndexEntries(repo, removal) { IndexFile = tmp.IndexFile }.ExecAsync().ConfigureAwait(false))
                        return null;
                    var it = await tmp.RunAsync("write-tree").ConfigureAwait(false);
                    if (!it.IsSuccess)
                        return null;
                    indexTree = it.StdOut.Trim();
                }

                string pathspecFile = null;
                try
                {
                    pathspecFile = await WritePathspecAsync(paths).ConfigureAwait(false);
                    var force = includeIgnored ? "-f " : string.Empty;
                    var spec = pathspecFile == null ? "-- ." : $"--pathspec-from-file={pathspecFile.Quoted()}";
                    var add = await tmp.RunAsync($"--literal-pathspecs add -A {force}{spec}").ConfigureAwait(false);
                    if (!add.IsSuccess)
                        return null;
                }
                finally
                {
                    if (pathspecFile != null)
                        File.Delete(pathspecFile);
                }

                // Untracked nested repositories ('/'-suffixed) are backed up as directories (Tower's backup volume);
                // keep their embedded gitlinks out of W.
                if (nestedPaths.Count > 0)
                {
                    var nestedFile = Path.Combine(UndoTempFiles.Root, $"sourcegit-undo-{Guid.NewGuid():N}.pathspec");
                    try
                    {
                        await File.WriteAllLinesAsync(nestedFile, nestedPaths).ConfigureAwait(false);
                        var rm = await tmp.RunAsync($"--literal-pathspecs rm --cached -f -q -r --ignore-unmatch --pathspec-from-file={nestedFile.Quoted()}").ConfigureAwait(false);
                        if (!rm.IsSuccess)
                            return null;
                    }
                    finally
                    {
                        if (File.Exists(nestedFile))
                            File.Delete(nestedFile);
                    }
                }

                var wt = await tmp.RunAsync("write-tree").ConfigureAwait(false);
                if (!wt.IsSuccess)
                    return null;
                worktreeTree = wt.StdOut.Trim();
            }

            var head = await new QueryRevisionByRefName(repo, "HEAD") { RaiseError = false }.GetResultAsync().ConfigureAwait(false);
            var indexCommit = await new CommitTree(repo, indexTree, head).GetResultAsync().ConfigureAwait(false);
            var worktreeCommit = await new CommitTree(repo, worktreeTree, head).GetResultAsync().ConfigureAwait(false);
            if (indexCommit == null || worktreeCommit == null)
                return null;

            string unmergedCommit = null;
            if (unmerged.Count > 0)
            {
                unmergedCommit = await ViewModels.Undo.IndexState.BuildUnmergedCommitAsync(repo, unmerged).ConfigureAwait(false);
                if (unmergedCommit == null)
                    return null;
            }

            var id = UndoSession.NewActionId(repo);
            List<Models.NestedRepoBackup> backups = null;
            if (nestedPaths.Count > 0)
            {
                backups = [];
                for (var i = 0; i < nestedPaths.Count; i++)
                {
                    Models.NestedRepoBackup backup = null;
                    try
                    {
                        backup = await UndoBackup.BackupAsync(repo, id, i, nestedPaths[i]).ConfigureAwait(false);
                    }
                    catch
                    {
                        await UndoBackup.ReleaseAsync(id).ConfigureAwait(false);
                        throw;
                    }

                    if (backup == null)
                    {
                        await UndoBackup.ReleaseAsync(id).ConfigureAwait(false);
                        return null;
                    }

                    backups.Add(backup);
                }
            }

            var snapshot = new Models.WorkingTreeSnapshot
            {
                Id = id,
                IndexCommit = indexCommit,
                WorktreeCommit = worktreeCommit,
                UnmergedCommit = unmergedCommit,
                Paths = paths,
                IncludeIgnored = includeIgnored,
                Backups = backups,
            };

            try
            {
                var updater = new UpdateRef(repo);
                if (!await updater.SetAsync(IndexRef(snapshot), indexCommit).ConfigureAwait(false) ||
                    !await updater.SetAsync(WorktreeRef(snapshot), worktreeCommit).ConfigureAwait(false) ||
                    (unmergedCommit != null && !await updater.SetAsync(UnmergedRef(snapshot), unmergedCommit).ConfigureAwait(false)))
                {
                    await ReleaseAsync(repo, snapshot).ConfigureAwait(false);
                    return null;
                }
            }
            catch
            {
                await ReleaseAsync(repo, snapshot).ConfigureAwait(false);
                throw;
            }

            return snapshot;
        }

        public static async Task<bool> RestoreAsync(string repo, Models.WorkingTreeSnapshot snapshot, Models.ICommandLog log)
        {
            if (snapshot.Paths is { Count: 0 })
            {
                log?.AppendLine("Snapshot has an empty path list; refusing to restore");
                return false;
            }

            if (!await new ReadTree(repo, snapshot.IndexCommit).Use(log).ExecAsync().ConfigureAwait(false))
                return false;

            if (snapshot.UnmergedCommit != null &&
                !await ViewModels.Undo.IndexState.RecreateUnmergedAsync(repo, snapshot.UnmergedCommit, log).ConfigureAwait(false))
                return false;

            string pathspecFile = null;
            try
            {
                pathspecFile = await WritePathspecAsync(snapshot.Paths).ConfigureAwait(false);
                if (!await new RestoreFromSource(repo, snapshot.WorktreeCommit, pathspecFile).Use(log).ExecAsync().ConfigureAwait(false))
                    return false;
            }
            finally
            {
                if (pathspecFile != null)
                    File.Delete(pathspecFile);
            }

            var ok = true;
            if (snapshot.Backups != null)
            {
                foreach (var b in snapshot.Backups)
                {
                    if (!await UndoBackup.RestoreAsync(repo, b, log).ConfigureAwait(false))
                        ok = false;
                }
            }

            // Delete untracked files (inside the snapshot's paths) that did not exist at capture time.
            var inSnapshot = new HashSet<string>(
                await new QueryRevisionFileNames(repo, snapshot.WorktreeCommit).GetResultAsync().ConfigureAwait(false),
                StringComparer.Ordinal);
            var untracked = await new QueryUntrackedFiles(repo, snapshot.IncludeIgnored).GetResultAsync().ConfigureAwait(false);
            foreach (var file in untracked)
            {
                // A trailing '/' marks a nested git repository: never delete those.
                if (file.EndsWith('/') || inSnapshot.Contains(file) || !IsInPaths(file, snapshot.Paths))
                    continue;

                try
                {
                    var full = Path.Combine(repo, file);
                    File.Delete(full);
                    log?.AppendLine($"Removed '{file}' (created after snapshot)");
                    DeleteEmptyParents(repo, Path.GetDirectoryName(full));
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    log?.AppendLine($"Failed to remove '{file}': {e.Message}");
                    ok = false;
                }
            }

            if (!await RestoreSubmodulesAsync(repo, snapshot, log).ConfigureAwait(false))
                ok = false;

            return ok;
        }

        // Tower parity: submodule commits recorded in the snapshot are checked out again, never forced.
        private static async Task<bool> RestoreSubmodulesAsync(string repo, Models.WorkingTreeSnapshot snapshot, Models.ICommandLog log)
        {
            var ok = true;
            foreach (var e in await new QueryTreeEntries(repo, snapshot.WorktreeCommit).GetResultAsync().ConfigureAwait(false))
            {
                if (e.Mode != "160000" || !IsInPaths(e.Path, snapshot.Paths))
                    continue;

                var dir = Path.Combine(repo, e.Path);
                if (!Directory.Exists(Path.Combine(dir, ".git")) && !File.Exists(Path.Combine(dir, ".git")))
                    continue; // not initialised

                var head = await new QueryRevisionByRefName(dir, "HEAD") { RaiseError = false }.GetResultAsync().ConfigureAwait(false);
                if (head == e.Sha)
                    continue;

                if (!await new SubmoduleCheckout(dir, e.Sha) { RaiseError = false }.Use(log).ExecAsync().ConfigureAwait(false))
                {
                    log?.AppendLine($"Submodule '{e.Path}' could not be moved back to {e.Sha} (local changes?)");
                    ok = false;
                }
            }

            return ok;
        }

        public static async Task ReleaseAsync(string repo, Models.WorkingTreeSnapshot snapshot)
        {
            if (snapshot == null)
                return;

            var updater = new UpdateRef(repo) { RaiseError = false };
            await updater.DeleteAsync(IndexRef(snapshot)).ConfigureAwait(false);
            await updater.DeleteAsync(WorktreeRef(snapshot)).ConfigureAwait(false);
            if (snapshot.UnmergedCommit != null)
                await updater.DeleteAsync(UnmergedRef(snapshot)).ConfigureAwait(false);
            if (snapshot.Backups is { Count: > 0 })
                await UndoBackup.ReleaseAsync(snapshot.Id).ConfigureAwait(false);
        }

        /// <summary>True when index, worktree and unmerged trees of both snapshots are identical.</summary>
        public static async Task<bool> SameContentAsync(string repo, Models.WorkingTreeSnapshot a, Models.WorkingTreeSnapshot b)
        {
            async Task<string> TreeOf(string commit) => commit == null ? null
                : await new QueryRevisionByRefName(repo, $"{commit}^{{tree}}") { RaiseError = false }.GetResultAsync().ConfigureAwait(false);

            return await TreeOf(a.IndexCommit).ConfigureAwait(false) == await TreeOf(b.IndexCommit).ConfigureAwait(false)
                && await TreeOf(a.WorktreeCommit).ConfigureAwait(false) == await TreeOf(b.WorktreeCommit).ConfigureAwait(false)
                && await TreeOf(a.UnmergedCommit).ConfigureAwait(false) == await TreeOf(b.UnmergedCommit).ConfigureAwait(false);
        }

        private static string IndexRef(Models.WorkingTreeSnapshot s) => $"{RefPrefix}{s.Id}/index";
        private static string WorktreeRef(Models.WorkingTreeSnapshot s) => $"{RefPrefix}{s.Id}/worktree";
        private static string UnmergedRef(Models.WorkingTreeSnapshot s) => $"{RefPrefix}{s.Id}/unmerged";

        private static async Task<string> WritePathspecAsync(List<string> paths)
        {
            if (paths == null)
                return null;

            var file = Path.Combine(UndoTempFiles.Root, $"sourcegit-undo-{Guid.NewGuid():N}.pathspec");
            try
            {
                await File.WriteAllLinesAsync(file, paths).ConfigureAwait(false);
                return file;
            }
            catch
            {
                if (File.Exists(file))
                    File.Delete(file);
                throw;
            }
        }

        private static bool IsInPaths(string file, List<string> paths)
        {
            if (paths == null)
                return true;

            foreach (var p in paths)
            {
                var norm = p.TrimEnd('/');
                if (file.Equals(norm, StringComparison.Ordinal) || file.StartsWith(norm + "/", StringComparison.Ordinal))
                    return true;
            }

            return false;
        }

        private static void DeleteEmptyParents(string repo, string dir)
        {
            var root = Path.GetFullPath(repo).TrimEnd(Path.DirectorySeparatorChar);
            while (!string.IsNullOrEmpty(dir))
            {
                var full = Path.GetFullPath(dir).TrimEnd(Path.DirectorySeparatorChar);
                if (full.Length <= root.Length || Directory.EnumerateFileSystemEntries(full).GetEnumerator().MoveNext())
                    return;
                Directory.Delete(full);
                dir = Path.GetDirectoryName(full);
            }
        }
    }
}
