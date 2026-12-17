using System;
using System.Diagnostics;
using System.IO;

namespace SourceGit.Tests
{
    public sealed class TempRepo : IDisposable
    {
        static TempRepo()
        {
            // SourceGit commands launch Native.OS.GitExecutable; "git" resolves through PATH.
            if (string.IsNullOrEmpty(SourceGit.Native.OS.GitExecutable))
                SourceGit.Native.OS.GitExecutable = "git";
        }

        public string Path { get; }

        public TempRepo()
        {
            Path = Directory.CreateTempSubdirectory("sgundo-").FullName.Replace('\\', '/');
            Git("init", "-q", "-b", "main");
            Git("config", "user.name", "Test");
            Git("config", "user.email", "test@example.com");
            Git("config", "commit.gpgsign", "false");
            Git("config", "core.autocrlf", "false");
        }

        public string Git(params string[] args)
        {
            var start = new ProcessStartInfo("git")
            {
                WorkingDirectory = Path,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
            };
            foreach (var a in args)
                start.ArgumentList.Add(a);

            using var proc = Process.Start(start)!;
            var stdout = proc.StandardOutput.ReadToEnd();
            var stderr = proc.StandardError.ReadToEnd();
            proc.WaitForExit();
            if (proc.ExitCode != 0)
                throw new InvalidOperationException($"git {string.Join(' ', args)} failed: {stderr}");
            return stdout.Trim();
        }

        public void Write(string rel, string content)
        {
            var full = System.IO.Path.Combine(Path, rel);
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(full)!);
            File.WriteAllText(full, content);
        }

        public string Read(string rel) => File.ReadAllText(System.IO.Path.Combine(Path, rel));

        public bool Exists(string rel) => File.Exists(System.IO.Path.Combine(Path, rel));

        public string Commit(string message = "c")
        {
            Git("add", "-A");
            Git("commit", "-q", "--allow-empty", "-m", message);
            return Git("rev-parse", "HEAD");
        }

        public void Dispose()
        {
            try
            {
                foreach (var f in Directory.GetFiles(Path, "*", SearchOption.AllDirectories))
                    File.SetAttributes(f, FileAttributes.Normal);
                Directory.Delete(Path, true);
            }
            catch
            {
                // Best effort cleanup of temp dirs.
            }
        }
    }
}
