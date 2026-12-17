using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading.Tasks;

namespace SourceGit.Commands
{
    /// <summary>Files in the index under the given paths (literal pathspecs). Empty set on any failure.</summary>
    public class QueryIndexFileNames : Command
    {
        public QueryIndexFileNames(string repo, List<string> paths)
        {
            WorkingDirectory = repo;
            Context = repo;
            RaiseError = false;
            _paths = paths;
        }

        public async Task<HashSet<string>> GetResultAsync()
        {
            var files = new HashSet<string>(StringComparer.Ordinal);
            if (_paths == null || _paths.Count == 0)
                return files;

            var pathspecFile = Path.GetTempFileName();
            try
            {
                await File.WriteAllLinesAsync(pathspecFile, _paths).ConfigureAwait(false);
                Args = $"--literal-pathspecs ls-files --cached -z --pathspec-from-file={pathspecFile.Quoted()}";
                var rs = await ReadToEndAsync().ConfigureAwait(false);
                if (rs.IsSuccess)
                {
                    foreach (var f in rs.StdOut.Split('\0', StringSplitOptions.RemoveEmptyEntries))
                        files.Add(f);
                }
            }
            finally
            {
                File.Delete(pathspecFile);
            }

            return files;
        }

        private readonly List<string> _paths;
    }
}
