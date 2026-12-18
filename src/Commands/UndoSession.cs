using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading.Tasks;

namespace SourceGit.Commands
{
    /// <summary>
    ///     Ref layout of the undo pins: <c>refs/sourcegit/undo/&lt;pid&gt;-&lt;processStartTicks&gt;-&lt;shortGuid&gt;/&lt;actionId&gt;/...</c>.
    ///     Refs live in the git common dir, so linked worktrees opened as separate tabs and other SourceGit
    ///     processes share them. Every UndoStack owns one session prefix; closing a repository removes only its own
    ///     prefix, and the stale-session sweep removes only prefixes of processes that are no longer running.
    /// </summary>
    public static class UndoSession
    {
        public static readonly string ProcessKey;

        static UndoSession()
        {
            using var me = Process.GetCurrentProcess();
            ProcessKey = $"{me.Id}-{me.StartTime.ToUniversalTime().Ticks}";
            _defaultSession = NewSessionId();
        }

        /// <summary>A fresh session id for the current process.</summary>
        public static string NewSessionId() => $"{ProcessKey}-{Guid.NewGuid().ToString("N").Substring(0, 8)}";

        public static void Register(string repoPath, string sessionId)
        {
            lock (_lock)
                _sessions[Normalize(repoPath)] = sessionId;
        }

        public static void Unregister(string repoPath, string sessionId)
        {
            lock (_lock)
            {
                var key = Normalize(repoPath);
                if (_sessions.TryGetValue(key, out var cur) && cur == sessionId)
                    _sessions.Remove(key);
            }
        }

        public static string SessionOf(string repoPath)
        {
            lock (_lock)
                return _sessions.TryGetValue(Normalize(repoPath), out var s) ? s : _defaultSession;
        }

        /// <summary>Id for a new pinned action: &lt;session&gt;/&lt;guid&gt; (so the refs nest under the session prefix).</summary>
        public static string NewActionId(string repoPath) => $"{SessionOf(repoPath)}/{Guid.NewGuid():N}";

        /// <summary>Deletes every ref of one session. Used when its repository closes.</summary>
        public static async Task RemoveSessionAsync(string repo, string sessionId)
        {
            var refs = await new ForEachRef(repo, $"{WorkingTreeSnapshot.RefPrefix}{sessionId}/") { RaiseError = false }.GetResultAsync().ConfigureAwait(false);
            var updater = new UpdateRef(repo) { RaiseError = false };
            foreach (var r in refs)
                await updater.DeleteAsync(r).ConfigureAwait(false);
        }

        /// <summary>
        ///     Deletes the refs of sessions whose process is gone (pid not running, or running with another start
        ///     time). Sessions of the current process are never touched; refs that do not parse are left alone.
        /// </summary>
        public static async Task SweepStaleAsync(string repo, Func<int, long, bool> isAlive = null)
        {
            isAlive ??= IsProcessAlive;
            var refs = await new ForEachRef(repo, WorkingTreeSnapshot.RefPrefix) { RaiseError = false }.GetResultAsync().ConfigureAwait(false);
            var verdict = new Dictionary<string, bool>();
            var updater = new UpdateRef(repo) { RaiseError = false };
            foreach (var r in refs)
            {
                var rest = r.Substring(WorkingTreeSnapshot.RefPrefix.Length);
                var slash = rest.IndexOf('/');
                if (slash <= 0)
                    continue;

                var session = rest.Substring(0, slash);
                if (!verdict.TryGetValue(session, out var stale))
                {
                    stale = IsStale(session, isAlive);
                    verdict[session] = stale;
                }

                if (stale)
                    await updater.DeleteAsync(r).ConfigureAwait(false);
            }
        }

        public static bool IsStaleSession(string session, Func<int, long, bool> isAlive = null) => IsStale(session, isAlive ?? IsProcessAlive);

        private static bool IsStale(string session, Func<int, long, bool> isAlive)
        {
            var parts = session.Split('-');
            if (parts.Length != 3 || !int.TryParse(parts[0], out var pid) || !long.TryParse(parts[1], out var ticks))
                return false;

            if ($"{parts[0]}-{parts[1]}" == ProcessKey)
                return false;

            return !isAlive(pid, ticks);
        }

        /// <summary>
        ///     Start times of another process are compared with a tolerance: on Linux StartTime is derived from
        ///     btime + jiffies and can shift after a clock step / NTP adjustment.
        /// </summary>
        public static bool IsSameStart(long a, long b) => Math.Abs(a - b) <= StartTimeTolerance.Ticks;

        private static readonly TimeSpan StartTimeTolerance = TimeSpan.FromSeconds(10);

        private static bool IsProcessAlive(int pid, long ticks)
        {
            try
            {
                using var p = Process.GetProcessById(pid);
                return IsSameStart(p.StartTime.ToUniversalTime().Ticks, ticks);
            }
            catch (ArgumentException)
            {
                return false; // no such process
            }
            catch
            {
                return true; // cannot tell (e.g. access denied): never delete
            }
        }

        private static string Normalize(string path) => path.Replace('\\', '/').TrimEnd('/');

        private static readonly object _lock = new();
        private static readonly Dictionary<string, string> _sessions = new(StringComparer.Ordinal);
        private static readonly string _defaultSession;
    }
}
