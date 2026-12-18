using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Text;
using System.Threading.Tasks;

namespace SourceGit.Commands
{
    /// <summary>`git update-index --index-info` fed with raw "&lt;mode&gt; &lt;sha&gt; [&lt;stage&gt;]\t&lt;path&gt;" lines.</summary>
    public class UpdateIndexEntries
    {
        /// <summary>When set, runs against this index file (GIT_INDEX_FILE) instead of the repository index.</summary>
        public string IndexFile { get; set; }

        public UpdateIndexEntries(string repo, IEnumerable<string> lines)
        {
            _repo = repo;
            foreach (var l in lines)
                _input.Append(l).Append('\n');
        }

        public async Task<bool> ExecAsync(Models.ICommandLog log = null)
        {
            var starter = new ProcessStartInfo
            {
                WorkingDirectory = _repo,
                FileName = Native.OS.GitExecutable,
                Arguments = "update-index --index-info",
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardInput = true,
                RedirectStandardError = true,
                StandardInputEncoding = new UTF8Encoding(false),
                StandardErrorEncoding = Encoding.UTF8,
            };
            if (!string.IsNullOrEmpty(IndexFile))
                starter.Environment["GIT_INDEX_FILE"] = IndexFile;

            log?.AppendLine("$ git update-index --index-info\n");
            try
            {
                using var proc = Process.Start(starter)!;
                await proc.StandardInput.WriteAsync(_input.ToString()).ConfigureAwait(false);
                proc.StandardInput.Close();
                var err = await proc.StandardError.ReadToEndAsync().ConfigureAwait(false);
                await proc.WaitForExitAsync().ConfigureAwait(false);
                if (proc.ExitCode != 0)
                    log?.AppendLine(err);
                return proc.ExitCode == 0;
            }
            catch (Exception e)
            {
                log?.AppendLine(e.Message);
                return false;
            }
        }

        private readonly string _repo;
        private readonly StringBuilder _input = new();
    }
}
