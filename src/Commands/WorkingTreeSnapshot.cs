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
            var indexTree = await new WriteTree(repo) { RaiseError = false }.GetResultAsync().ConfigureAwait(false);
            if (string.IsNullOrEmpty(indexTree))
                return null;

            string worktreeTree;
            using (var tmp = new TempIndex(repo))
            {
                if (!await tmp.InitFromRepoIndexAsync().ConfigureAwait(false))
                    return null;

                var pathspecFile = await WritePathspecAsync(paths).ConfigureAwait(false);
                try
                {
                    var force = includeIgnored ? "-f " : string.Empty;
                    var spec = pathspecFile == null ? "-- ." : $"--pathspec-from-file={pathspecFile.Quoted()}";
                    var add = await tmp.RunAsync($"add -A {force}{spec}").ConfigureAwait(false);
                    if (!add.IsSuccess)
                        return null;
                }
                finally
                {
                    if (pathspecFile != null)
                        File.Delete(pathspecFile);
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

            var snapshot = new Models.WorkingTreeSnapshot
            {
                Id = Guid.NewGuid().ToString("N"),
                IndexCommit = indexCommit,
                WorktreeCommit = worktreeCommit,
                Paths = paths,
                IncludeIgnored = includeIgnored,
            };

            var updater = new UpdateRef(repo);
            if (!await updater.SetAsync(IndexRef(snapshot), indexCommit).ConfigureAwait(false) ||
                !await updater.SetAsync(WorktreeRef(snapshot), worktreeCommit).ConfigureAwait(false))
            {
                await ReleaseAsync(repo, snapshot).ConfigureAwait(false);
                return null;
            }

            return snapshot;
        }

        public static async Task<bool> RestoreAsync(string repo, Models.WorkingTreeSnapshot snapshot, Models.ICommandLog log)
        {
            if (!await new ReadTree(repo, snapshot.IndexCommit).Use(log).ExecAsync().ConfigureAwait(false))
                return false;

            var pathspecFile = await WritePathspecAsync(snapshot.Paths).ConfigureAwait(false);
            try
            {
                if (!await new RestoreFromSource(repo, snapshot.WorktreeCommit, pathspecFile).Use(log).ExecAsync().ConfigureAwait(false))
                    return false;
            }
            finally
            {
                if (pathspecFile != null)
                    File.Delete(pathspecFile);
            }

            // Delete untracked files (inside the snapshot's paths) that did not exist at capture time.
            var inSnapshot = new HashSet<string>(
                await new QueryRevisionFileNames(repo, snapshot.WorktreeCommit).GetResultAsync().ConfigureAwait(false),
                StringComparer.Ordinal);
            var untracked = await new QueryUntrackedFiles(repo, snapshot.IncludeIgnored).GetResultAsync().ConfigureAwait(false);
            foreach (var file in untracked)
            {
                if (inSnapshot.Contains(file) || !IsInPaths(file, snapshot.Paths))
                    continue;

                var full = Path.Combine(repo, file);
                File.Delete(full);
                log?.AppendLine($"Removed '{file}' (created after snapshot)");
                DeleteEmptyParents(repo, Path.GetDirectoryName(full));
            }

            return true;
        }

        public static async Task ReleaseAsync(string repo, Models.WorkingTreeSnapshot snapshot)
        {
            if (snapshot == null)
                return;

            var updater = new UpdateRef(repo) { RaiseError = false };
            await updater.DeleteAsync(IndexRef(snapshot)).ConfigureAwait(false);
            await updater.DeleteAsync(WorktreeRef(snapshot)).ConfigureAwait(false);
        }

        public static async Task CleanupAllAsync(string repo)
        {
            var refs = await new ForEachRef(repo, RefPrefix) { RaiseError = false }.GetResultAsync().ConfigureAwait(false);
            var updater = new UpdateRef(repo) { RaiseError = false };
            foreach (var r in refs)
                await updater.DeleteAsync(r).ConfigureAwait(false);
        }

        private static string IndexRef(Models.WorkingTreeSnapshot s) => $"{RefPrefix}{s.Id}/index";
        private static string WorktreeRef(Models.WorkingTreeSnapshot s) => $"{RefPrefix}{s.Id}/worktree";

        private static async Task<string> WritePathspecAsync(List<string> paths)
        {
            if (paths == null)
                return null;

            var file = Path.GetTempFileName();
            await File.WriteAllLinesAsync(file, paths).ConfigureAwait(false);
            return file;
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
