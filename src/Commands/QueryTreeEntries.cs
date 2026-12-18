using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace SourceGit.Commands
{
    public class QueryTreeEntries : Command
    {
        public record Entry(string Mode, string Type, string Sha, string Path);

        public QueryTreeEntries(string repo, string treeish)
        {
            WorkingDirectory = repo;
            Context = repo;
            RaiseError = false;
            Args = $"ls-tree -r -z --full-tree {treeish}";
        }

        public async Task<List<Entry>> GetResultAsync()
        {
            var rs = await ReadToEndAsync().ConfigureAwait(false);
            var list = new List<Entry>();
            if (!rs.IsSuccess)
                return list;

            foreach (var rec in rs.StdOut.Split('\0', StringSplitOptions.RemoveEmptyEntries))
            {
                var tab = rec.IndexOf('\t');
                if (tab < 0)
                    continue;
                var meta = rec.Substring(0, tab).Split(' ');
                if (meta.Length == 3)
                    list.Add(new Entry(meta[0], meta[1], meta[2], rec.Substring(tab + 1)));
            }

            return list;
        }
    }
}
