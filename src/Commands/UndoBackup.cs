using System;
using System.IO;
using System.Threading.Tasks;

namespace SourceGit.Commands
{
    /// <summary>
    ///     Tower's GTBackupManager for nested repositories: whole-directory copies in app-managed storage,
    ///     restored by swapping the copy in place of the target (removeTargetFiles:1), never deleting before the copy is complete. Layout: &lt;Root&gt;/&lt;session&gt;/&lt;actionGuid&gt;/&lt;n&gt;/.
    /// </summary>
    public static class UndoBackup
    {
        public static string Root
        {
            get => _root ??= Path.Combine(Native.OS.BasicDirectories?.CacheDir ?? Path.GetTempPath(), "undo-backups");
            set => _root = value;
        }

        public static Task<Models.NestedRepoBackup> BackupAsync(string repo, string snapshotId, int index, string relPath)
        {
            return Task.Run(() =>
            {
                var folder = Path.Combine(SnapshotFolder(snapshotId), index.ToString());
                try
                {
                    CopyDirectory(Path.Combine(repo, relPath.TrimEnd('/')), folder);
                    return new Models.NestedRepoBackup { Path = relPath.TrimEnd('/'), Folder = folder };
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    TryDelete(folder);
                    return null;
                }
            });
        }

        public static Task<bool> RestoreAsync(string repo, Models.NestedRepoBackup b, Models.ICommandLog log)
        {
            return Task.Run(() =>
            {
                var target = Path.Combine(repo, b.Path);
                var suffix = Guid.NewGuid().ToString("N").Substring(0, 8);
                var staging = $"{target}.sgundo-restore-{suffix}";
                var aside = $"{target}.sgundo-old-{suffix}";
                try
                {
                    // Safe swap: nothing is deleted until the full copy exists next to the target.
                    CopyDirectory(b.Folder, staging);

                    var hadTarget = Directory.Exists(target);
                    if (hadTarget)
                        Directory.Move(target, aside);

                    try
                    {
                        Directory.Move(staging, target);
                    }
                    catch
                    {
                        if (hadTarget && !Directory.Exists(target))
                            Directory.Move(aside, target);
                        throw;
                    }

                    TryDelete(aside); // best effort; the old copy is not needed any more
                    log?.AppendLine($"Restored nested repository '{b.Path}' from backup");
                    return true;
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    TryDelete(staging);
                    log?.AppendLine($"Failed to restore nested repository '{b.Path}': {e.Message}");
                    return false;
                }
            });
        }

        public static Task ReleaseAsync(string snapshotId) => Task.Run(() => TryDelete(SnapshotFolder(snapshotId)));

        public static void SweepStale(Func<string, bool> isStaleSession = null)
        {
            isStaleSession ??= s => UndoSession.IsStaleSession(s);
            if (!Directory.Exists(Root))
                return;
            foreach (var dir in Directory.GetDirectories(Root))
                if (isStaleSession(Path.GetFileName(dir)))
                    TryDelete(dir);
        }

        private static string SnapshotFolder(string snapshotId) =>
            Path.Combine(Root, snapshotId.Replace('/', Path.DirectorySeparatorChar));

        private static void CopyDirectory(string src, string dst)
        {
            Directory.CreateDirectory(dst);
            foreach (var entry in new DirectoryInfo(src).EnumerateFileSystemInfos())
            {
                var to = Path.Combine(dst, entry.Name);
                if (entry.LinkTarget != null)
                {
                    if (entry is DirectoryInfo)
                        Directory.CreateSymbolicLink(to, entry.LinkTarget);
                    else
                        File.CreateSymbolicLink(to, entry.LinkTarget);
                }
                else if (entry is DirectoryInfo d)
                {
                    CopyDirectory(d.FullName, to);
                }
                else
                {
                    File.Copy(entry.FullName, to, true);
                    if (!OperatingSystem.IsWindows())
                        File.SetUnixFileMode(to, File.GetUnixFileMode(entry.FullName));
                }
            }
        }

        private static void TryDelete(string dir)
        {
            try
            {
                if (Directory.Exists(dir))
                {
                    foreach (var f in Directory.GetFiles(dir, "*", SearchOption.AllDirectories))
                        File.SetAttributes(f, FileAttributes.Normal); // git object files are read-only
                    Directory.Delete(dir, true);
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // best effort; the stale sweep retries on a later start
            }
        }

        private static string _root;
    }
}
