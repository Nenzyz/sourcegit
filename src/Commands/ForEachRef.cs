using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace SourceGit.Commands
{
    public class ForEachRef : Command
    {
        public ForEachRef(string repo, string prefix)
        {
            WorkingDirectory = repo;
            Context = repo;
            Args = $"for-each-ref --format=%(refname) {prefix}";
        }

        public async Task<List<string>> GetResultAsync()
        {
            var rs = await ReadToEndAsync().ConfigureAwait(false);
            var outs = new List<string>();
            if (rs.IsSuccess)
                outs.AddRange(rs.StdOut.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries));
            return outs;
        }
    }
}
