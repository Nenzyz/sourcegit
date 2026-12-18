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
                string journal = null;
                try
                {
                    // Journal first (NUL-separated session, target, aside, staging: paths may contain newlines; AOT-safe, no reflection):
                    // a crash mid-copy or after the rename-aside is recoverable at the next start.
                    var session = SessionOf(b.Folder);
                    Directory.CreateDirectory(JournalDir);
                    journal = Path.Combine(JournalDir, $"{session}-{Guid.NewGuid():N}");
                    File.WriteAllText(journal, FormatJournal(session, target, aside, staging));
                    BeforeCopyHook?.Invoke(staging);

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

                    TryDelete(aside, log); // best effort; the old copy is not needed any more
                    if (!Directory.Exists(aside))
                        TryDeleteFile(journal);
                    log?.AppendLine($"Restored nested repository '{b.Path}' from backup");
                    return true;
                }
                catch (Exception e)
                {
                    // Any failure: drop the staging copy and make sure the original is back at its real path.
                    TryDelete(staging);
                    try
                    {
                        if (!Directory.Exists(target) && Directory.Exists(aside))
                            Directory.Move(aside, target);
                    }
                    catch (Exception e2) when (e2 is IOException or UnauthorizedAccessException)
                    {
                        log?.AppendLine($"Could not move '{aside}' back to '{b.Path}': {e2.Message}");
                    }

                    if (!Directory.Exists(aside))
                        TryDeleteFile(journal);
                    log?.AppendLine($"Failed to restore nested repository '{b.Path}': {e.Message}");
                    return false;
                }
            });
        }

        /// <summary>The journal file content: fields separated by NUL, which no path can contain.</summary>
        public static string FormatJournal(params string[] fields) => string.Join('\0', fields);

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

        /// <summary>
        ///     Startup recovery for a crash inside <see cref="RestoreAsync"/>. Every swap is journaled under
        ///     &lt;Root&gt;/journal before anything is renamed; only journals of dead sessions are replayed (a live
        ///     session, including another running instance, may be mid-restore): an aside copy whose target is missing is
        ///     renamed back, a leftover staging copy is deleted. No scan of the repository tree.
        /// </summary>
        public static void RecoverInterrupted(Func<string, bool> isStaleSession = null)
        {
            isStaleSession ??= s => UndoSession.IsStaleSession(s);
            var dir = JournalDir;
            try
            {
                if (!Directory.Exists(dir))
                    return;

                foreach (var file in Directory.GetFiles(dir))
                {
                    try
                    {
                        var lines = File.ReadAllText(file).Split('\0');
                        if (lines.Length != 4)
                            continue;
                        var session = lines[0];
                        var target = lines[1];
                        var aside = lines[2];
                        var staging = lines[3];
                        if (string.IsNullOrEmpty(session) || !isStaleSession(session))
                            continue;

                        TryDelete(staging);
                        if (Directory.Exists(aside))
                        {
                            if (!Directory.Exists(target) && !File.Exists(target))
                                Directory.Move(aside, target); // crashed between rename-aside and move-in
                            else
                                TryDelete(aside); // the swap had completed; only the old copy is left
                        }

                        if (!Directory.Exists(aside))
                            File.Delete(file);
                    }
                    catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                    {
                        // unreadable journal or a failed rename: leave it for the next start
                    }
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // best effort at startup
            }
        }

        private static string JournalDir => Path.Combine(Root, "journal");

        private static string SessionOf(string folder)
        {
            var rel = Path.GetRelativePath(Root, folder);
            var first = rel.Split(Path.DirectorySeparatorChar)[0];
            return first is "" or ".." ? "unknown" : first;
        }

        private static void TryDeleteFile(string file)
        {
            try
            {
                if (file != null)
                    File.Delete(file);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // a stale journal is harmless: recovery finds nothing to do and removes it
            }
        }

        private static void TryDelete(string dir, Models.ICommandLog log = null)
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
                log?.AppendLine($"Could not delete '{dir}': {e.Message}. It can be removed manually.");
            }
        }

        /// <summary>Test seam: called after the journal is written, before the staging copy starts.</summary>
        public static Action<string> BeforeCopyHook { get; set; }

        private static string _root;
    }
}
