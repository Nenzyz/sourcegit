using System;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;

namespace SourceGit.Commands
{
    public class TempIndex : Command, IDisposable
    {
        public string IndexFile { get; }

        public TempIndex(string repo)
        {
            WorkingDirectory = repo;
            Context = repo;
            RaiseError = false;
            IndexFile = Path.Combine(Path.GetTempPath(), $"sourcegit-undo-{Guid.NewGuid():N}.index");
        }

        public async Task<bool> InitFromRepoIndexAsync()
        {
            Args = "rev-parse --git-path index";
            var rs = await ReadToEndAsync().ConfigureAwait(false);
            if (!rs.IsSuccess)
                return false;

            var path = rs.StdOut.Trim();
            if (!Path.IsPathRooted(path))
                path = Path.Combine(WorkingDirectory, path);
            if (File.Exists(path))
                File.Copy(path, IndexFile, true);
            return true; // no index yet (unborn repo): git creates the temp index on first add
        }

        public async Task<Result> RunAsync(string args)
        {
            Args = args;
            var start = CreateGitStartInfo(true);
            start.Environment["GIT_INDEX_FILE"] = IndexFile;

            using var proc = new Process();
            proc.StartInfo = start;
            try
            {
                proc.Start();
            }
            catch (Exception e)
            {
                return Result.Failed(e.Message);
            }

            var stdout = proc.StandardOutput.ReadToEndAsync();
            var stderr = proc.StandardError.ReadToEndAsync();
            await proc.WaitForExitAsync().ConfigureAwait(false);
            return new Result
            {
                IsSuccess = proc.ExitCode == 0,
                StdOut = await stdout.ConfigureAwait(false),
                StdErr = await stderr.ConfigureAwait(false),
            };
        }

        public void Dispose()
        {
            try
            {
                if (File.Exists(IndexFile))
                    File.Delete(IndexFile);
            }
            catch
            {
                // ignore
            }
        }
    }
}
