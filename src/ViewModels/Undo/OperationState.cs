using System.IO;
using System.Text;
using System.Threading.Tasks;

namespace SourceGit.ViewModels.Undo
{
    public enum OperationKind { None, Merge, Rebase, CherryPick, Revert, Am }

    /// <summary>
    ///     In-progress detection in the same order as WorkingCopy.UpdateInProgressState, and the abort/continue/skip
    ///     commands with the same arguments as InProgressContexts.cs.
    /// </summary>
    public static class OperationState
    {
        public static OperationKind Detect(string gitDir)
        {
            if (File.Exists(Path.Combine(gitDir, "CHERRY_PICK_HEAD")))
                return OperationKind.CherryPick;
            if (Directory.Exists(Path.Combine(gitDir, "rebase-merge")))
                return OperationKind.Rebase;
            if (Directory.Exists(Path.Combine(gitDir, "rebase-apply")) && File.Exists(Path.Combine(gitDir, "rebase-apply", "applying")))
                return OperationKind.Am;
            if (File.Exists(Path.Combine(gitDir, "REVERT_HEAD")))
                return OperationKind.Revert;
            if (File.Exists(Path.Combine(gitDir, "MERGE_HEAD")))
                return OperationKind.Merge;
            return OperationKind.None;
        }

        public static string GitDir(string repo)
        {
            var dir = new Commands.QueryGitDir(repo).GetResult();
            if (string.IsNullOrEmpty(dir))
                return Path.Combine(repo, ".git");
            return Path.IsPathRooted(dir) ? dir : Path.GetFullPath(Path.Combine(repo, dir));
        }

        /// <summary>
        ///     "Did that step take effect": HEAD, the kind in progress and git's own progress markers (rebase step number,
        ///     stopped commit, pending pick, sequencer length, merge/cherry-pick/revert heads). A skip that lands on the next
        ///     conflicting commit leaves HEAD and kind unchanged but moves these.
        /// </summary>
        public static Task<string> FingerprintAsync(string repo) => FingerprintAsync(repo, true);

        /// <summary>
        ///     The part of the fingerprint that survives a replay (new shas): kind, rebase msgnum/next, todo/done lengths and
        ///     which of the *_HEAD markers exist. Compared after a replayed step to catch a stop on a different commit.
        /// </summary>
        public static Task<string> ProgressAsync(string repo) => FingerprintAsync(repo, false);

        private static async Task<string> FingerprintAsync(string repo, bool withShas)
        {
            var head = withShas ? await CommitAction.QueryHeadAsync(repo) : "";
            return await Task.Run(() =>
            {
                var gitDir = GitDir(repo);
                var sb = new StringBuilder();
                sb.Append(head).Append('|').Append(Detect(gitDir));
                foreach (var f in new[] { "rebase-merge/msgnum", "rebase-merge/stopped-sha", "rebase-merge/done", "rebase-merge/git-rebase-todo",
                    "rebase-apply/next", "REBASE_HEAD", "CHERRY_PICK_HEAD", "REVERT_HEAD", "MERGE_HEAD", "sequencer/todo" })
                {
                    var path = Path.Combine(gitDir, f.Replace('/', Path.DirectorySeparatorChar));
                    sb.Append('|');
                    try
                    {
                        if (!File.Exists(path))
                            continue;
                        // todo/done lists: their length is the progress marker; a one-line file is its own content
                        sb.Append(f).Append('=');
                        if (!withShas && (f.EndsWith("sha") || f.EndsWith("HEAD")))
                            continue; // existence only; the content is a sha
                        var text = File.ReadAllText(path);
                        sb.Append(f.EndsWith("todo") || f.EndsWith("done") ? text.Split('\n', System.StringSplitOptions.RemoveEmptyEntries).Length.ToString() : text.Trim());
                    }
                    catch (IOException)
                    {
                        sb.Append("?");
                    }
                }

                return sb.ToString();
            });
        }

        public static Task<OperationKind> DetectAsync(string repo) => Task.Run(() => Detect(GitDir(repo)));

        public static Commands.Command Abort(string repo, OperationKind k) => Make(repo, k switch
        {
            OperationKind.Merge => "merge --abort",
            OperationKind.Rebase => "rebase --abort",
            OperationKind.CherryPick => "cherry-pick --abort",
            OperationKind.Revert => "revert --abort",
            OperationKind.Am => "am --abort",
            _ => null,
        }, Commands.Command.EditorType.None);

        public static Commands.Command Continue(string repo, OperationKind k) => k switch
        {
            OperationKind.Rebase => Make(repo, "-c core.commentChar=\"^\" -c core.commentString=\"±\" rebase --continue", Commands.Command.EditorType.RebaseEditor),
            OperationKind.Merge => Make(repo, "-c core.commentChar=\"^\" -c core.commentString=\"±\" merge --continue", Commands.Command.EditorType.None),
            OperationKind.CherryPick => Make(repo, "-c core.commentChar=\"^\" -c core.commentString=\"±\" cherry-pick --continue", Commands.Command.EditorType.None),
            OperationKind.Revert => Make(repo, "-c core.commentChar=\"^\" -c core.commentString=\"±\" revert --continue", Commands.Command.EditorType.None),
            OperationKind.Am => Make(repo, "am --continue", Commands.Command.EditorType.None),
            _ => null,
        };

        public static Commands.Command Skip(string repo, OperationKind k) => Make(repo, k switch
        {
            OperationKind.Rebase => "rebase --skip",
            OperationKind.CherryPick => "cherry-pick --skip",
            OperationKind.Revert => "revert --skip",
            OperationKind.Am => "am --skip",
            _ => null,
        }, Commands.Command.EditorType.None);

        private static Commands.Command Make(string repo, string args, Commands.Command.EditorType editor)
        {
            if (args == null)
                return null;
            return new Commands.Command { WorkingDirectory = repo, Context = repo, Editor = editor, Args = args, RaiseError = false };
        }
    }
}
