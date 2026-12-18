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

        /// <summary>Leaves main mid-merge of `other` with the given kind of conflict on <paramref name="file"/>.</summary>
        public void MakeConflict(string kind, string file = "c.txt")
        {
            var baseText = kind == "binary" ? "base\0bin\n" : "base\nline2\nline3\n";
            Write(file, baseText);
            Commit("base");
            Git("checkout", "-q", "-b", "other");
            switch (kind)
            {
                case "UD": // deleted by them, modified by us
                    Git("rm", "-q", file);
                    break;
                case "DU": // modified by them, deleted by us
                    Write(file, "other change\nline2\nline3\n");
                    break;
                case "binary":
                    Write(file, "other\0bin\n");
                    break;
                case "rename": // renamed + edited by them, edited by us
                    Git("mv", file, "renamed.txt");
                    Write("renamed.txt", "base\nline2 theirs\nline3\n");
                    break;
                default:
                    Write(file, "other\n");
                    break;
            }
            Commit("other");
            Git("checkout", "-q", "main");
            switch (kind)
            {
                case "DU":
                    Git("rm", "-q", file);
                    break;
                case "binary":
                    Write(file, "main\0bin\n");
                    break;
                case "rename":
                    Write(file, "base\nline2 ours\nline3\n");
                    break;
                default:
                    Write(file, "main\n");
                    break;
            }
            Commit("main");
            GitAllowFail("merge", "--no-edit", "other");
        }

        /// <summary>Creates a separate repo with two commits and adds it as submodule at <paramref name="path"/>. Caller disposes the returned source repo.</summary>
        public TempRepo AddSubmodule(string path)
        {
            var src = new TempRepo();
            src.Write("s.txt", "one");
            src.Commit("s1");
            src.Write("s.txt", "two");
            src.Commit("s2");
            Git("-c", "protocol.file.allow=always", "submodule", "add", "-q", src.Path, path);
            Commit("add submodule");
            return src;
        }

        /// <summary>git init inside <paramref name="rel"/> with one committed file n.txt plus an untracked u.txt.</summary>
        public void MakeNestedRepo(string rel)
        {
            var dir = System.IO.Path.Combine(Path, rel);
            Directory.CreateDirectory(dir);
            void G(params string[] a)
            {
                var start = new ProcessStartInfo("git") { WorkingDirectory = dir, RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
                foreach (var x in a)
                    start.ArgumentList.Add(x);
                using var p = Process.Start(start)!;
                p.StandardOutput.ReadToEnd();
                p.StandardError.ReadToEnd();
                p.WaitForExit();
            }
            G("init", "-q");
            G("config", "user.name", "T");
            G("config", "user.email", "t@e.com");
            G("config", "commit.gpgsign", "false");
            File.WriteAllText(System.IO.Path.Combine(dir, "n.txt"), "nested");
            G("add", "n.txt");
            G("commit", "-q", "-m", "n");
            File.WriteAllText(System.IO.Path.Combine(dir, "u.txt"), "untracked");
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
