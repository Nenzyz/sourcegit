using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace SourceGit.Commands
{
    public class QueryUntrackedFiles : Command
    {
        public QueryUntrackedFiles(string repo, bool includeIgnored)
        {
            WorkingDirectory = repo;
            Context = repo;
            Args = includeIgnored ? "ls-files -z --others" : "ls-files -z --others --exclude-standard";
        }

        public async Task<List<string>> GetResultAsync()
        {
            var rs = await ReadToEndAsync().ConfigureAwait(false);
            var outs = new List<string>();
            if (rs.IsSuccess)
                outs.AddRange(rs.StdOut.Split('\0', StringSplitOptions.RemoveEmptyEntries));
            outs.Sort(StringComparer.Ordinal);
            return outs;
        }
    }
}
