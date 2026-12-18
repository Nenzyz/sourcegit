using System;
using System.IO;
using System.Threading;

namespace SourceGit.Commands
{
    /// <summary>Where the undo machinery (temp indexes, pathspec files) puts its transient files; the system temp dir unless overridden.</summary>
    public static class UndoTempFiles
    {
        public static string Root => _override.Value ?? Path.GetTempPath();

        /// <summary>Redirects the root for the current async flow (tests give each test a directory of its own).</summary>
        public static IDisposable UseRoot(string dir)
        {
            var previous = _override.Value;
            _override.Value = dir;
            return new Restore(previous);
        }

        private sealed class Restore(string previous) : IDisposable
        {
            public void Dispose() => _override.Value = previous;
        }

        private static readonly AsyncLocal<string> _override = new();
    }
}
