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
            // Commands built with EditorType.CoreEditor/RebaseEditor point core.editor at the test host;
            // GIT_EDITOR overrides core.editor, so any message editor exits immediately with the default message.
            Environment.SetEnvironmentVariable("GIT_EDITOR", "true");
        }

        public string Path { get; }

        public string GitDir => System.IO.Path.Combine(Path, ".git");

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

        public string GitAllowFail(params string[] args)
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
            proc.StandardError.ReadToEnd();
            proc.WaitForExit();
            return stdout.Trim();
        }

        /// <summary>main: file="base" then "main"; other: file="other"; then `git merge other` on main leaves a conflict.</summary>
        public void MakeMergeConflict(string file = "c.txt")
        {
            Write(file, "base\n");
            Commit("base");
            Git("checkout", "-q", "-b", "other");
            Write(file, "other\n");
            Commit("other");
            Git("checkout", "-q", "main");
            Write(file, "main\n");
            Commit("main");
            GitAllowFail("merge", "--no-edit", "other");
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
