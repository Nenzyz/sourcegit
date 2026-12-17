using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading.Tasks;

namespace SourceGit.Commands
{
    /// <summary>
    ///     Every file in the index plus all of their ancestor directories (no trailing slash), from ONE
    ///     `ls-files --cached -z` run. Lets callers test "does this path exist in the index" in memory, for files
    ///     and directories alike. Empty set on any failure.
    /// </summary>
    public class QueryIndexFileNames : Command
    {
        public QueryIndexFileNames(string repo)
        {
            WorkingDirectory = repo;
            Context = repo;
            RaiseError = false;
            Args = "--literal-pathspecs ls-files --cached -z";
        }

        public async Task<HashSet<string>> GetResultAsync()
        {
            var names = new HashSet<string>(StringComparer.Ordinal);
            var rs = await ReadToEndAsync().ConfigureAwait(false);
            if (!rs.IsSuccess)
            {
                Trace.TraceWarning($"QueryIndexFileNames: git ls-files failed in '{WorkingDirectory}': {rs.StdErr?.Trim()}");
                return names;
            }

            foreach (var f in rs.StdOut.Split('\0', StringSplitOptions.RemoveEmptyEntries))
            {
                names.Add(f);

                var slash = f.LastIndexOf('/');
                while (slash > 0 && names.Add(f.Substring(0, slash)))
                    slash = f.LastIndexOf('/', slash - 1);
            }

            return names;
        }
    }
}
