using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace SourceGit.Commands
{
    /// <summary>`git ls-files -u -z`: "&lt;mode&gt; &lt;sha&gt; &lt;stage&gt;\t&lt;path&gt;" per stage-1/2/3 entry.</summary>
    public class QueryUnmergedEntries : Command
    {
        public QueryUnmergedEntries(string repo)
        {
            WorkingDirectory = repo;
            Context = repo;
            RaiseError = false;
            Args = "ls-files -u -z";
        }

        public async Task<List<Models.UnmergedEntry>> GetResultAsync()
        {
            var rs = await ReadToEndAsync().ConfigureAwait(false);
            var list = new List<Models.UnmergedEntry>();
            if (!rs.IsSuccess)
                return list;

            foreach (var rec in rs.StdOut.Split('\0', StringSplitOptions.RemoveEmptyEntries))
            {
                var tab = rec.IndexOf('\t');
                if (tab < 0)
                    continue;
                var meta = rec.Substring(0, tab).Split(' ');
                if (meta.Length != 3 || !int.TryParse(meta[2], out var stage))
                    continue;
                list.Add(new Models.UnmergedEntry { Mode = meta[0], Sha = meta[1], Stage = stage, Path = rec.Substring(tab + 1) });
            }

            return list;
        }
    }
}
