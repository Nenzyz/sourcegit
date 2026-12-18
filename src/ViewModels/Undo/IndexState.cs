using System.Collections.Generic;
using System.Threading.Tasks;

namespace SourceGit.ViewModels.Undo
{
    /// <summary>
    ///     The index as "stage-0 tree + unmerged entries". The unmerged entries are stored as a tree whose paths are
    ///     "&lt;stage&gt;/&lt;path&gt;" (original mode and blob), wrapped in a commit and pinned so its blobs survive gc.
    ///     Tower: snapshots record unmerged entries and recreateUnmergedEntriesFromSnapshot re-creates them.
    /// </summary>
    public class IndexState
    {
        public string Tree { get; init; }
        public string UnmergedTree { get; init; }
        public string UnmergedCommit { get; init; }

        public static async Task<IndexState> CaptureAsync(string repo)
        {
            var unmerged = await new Commands.QueryUnmergedEntries(repo).GetResultAsync();
            if (unmerged.Count == 0)
            {
                var tree = await new Commands.WriteTree(repo) { RaiseError = false }.GetResultAsync();
                return string.IsNullOrEmpty(tree) ? null : new IndexState { Tree = tree };
            }

            // Stage-0 tree: a temp copy of the index without the conflicted paths.
            string stage0;
            using (var tmp = new Commands.TempIndex(repo))
            {
                if (!await tmp.InitFromRepoIndexAsync())
                    return null;
                if (!await new Commands.UpdateIndexEntries(repo, RemovalLines(unmerged)) { IndexFile = tmp.IndexFile }.ExecAsync())
                    return null;
                var wt = await tmp.RunAsync("write-tree");
                if (!wt.IsSuccess)
                    return null;
                stage0 = wt.StdOut.Trim();
            }

            var commit = await BuildUnmergedCommitAsync(repo, unmerged);
            if (commit == null)
                return null;

            var pinId = Commands.UndoSession.NewActionId(repo);
            if (!await new Commands.UpdateRef(repo) { RaiseError = false }.SetAsync(PinRef(pinId), commit))
                return null;

            var unmergedTree = await new Commands.QueryRevisionByRefName(repo, $"{commit}^{{tree}}") { RaiseError = false }.GetResultAsync();
            return new IndexState { Tree = stage0, UnmergedTree = unmergedTree, UnmergedCommit = commit, _pinId = pinId };
        }

        /// <summary>
        ///     update-index lines that drop every unmerged path (stage 0 and all conflict stages) from an index.
        ///     Shared with the snapshot service.
        /// </summary>
        public static List<string> RemovalLines(List<Models.UnmergedEntry> unmerged)
        {
            const string zero = "0000000000000000000000000000000000000000";
            var lines = new List<string>();
            var seen = new HashSet<string>();
            foreach (var e in unmerged)
                if (seen.Add(e.Path))
                    lines.Add($"0 {zero}\t{e.Path}");
            foreach (var e in unmerged)
                lines.Add($"0 {zero} {e.Stage}\t{e.Path}");
            return lines;
        }

        /// <summary>Tree "&lt;stage&gt;/&lt;path&gt;" of the given entries, wrapped in a parentless commit. Null on failure.</summary>
        public static async Task<string> BuildUnmergedCommitAsync(string repo, List<Models.UnmergedEntry> entries)
        {
            using var tmp = new Commands.TempIndex(repo);
            var lines = new List<string>();
            foreach (var e in entries)
                lines.Add($"{e.Mode} {e.Sha}\t{e.Stage}/{e.Path}");
            if (!await new Commands.UpdateIndexEntries(repo, lines) { IndexFile = tmp.IndexFile }.ExecAsync())
                return null;
            var wt = await tmp.RunAsync("write-tree");
            if (!wt.IsSuccess)
                return null;
            return await new Commands.CommitTree(repo, wt.StdOut.Trim(), null).GetResultAsync();
        }

        /// <summary>Adds the stage entries stored in <paramref name="unmergedCommit"/> to the repository index.</summary>
        public static async Task<bool> RecreateUnmergedAsync(string repo, string unmergedCommit, Models.ICommandLog log)
        {
            var entries = await new Commands.QueryTreeEntries(repo, unmergedCommit).GetResultAsync();
            var lines = new List<string>();
            foreach (var e in entries)
            {
                var slash = e.Path.IndexOf('/');
                if (slash <= 0)
                    continue;
                lines.Add($"{e.Mode} {e.Sha} {e.Path.Substring(0, slash)}\t{e.Path.Substring(slash + 1)}");
            }
            return lines.Count == 0 || await new Commands.UpdateIndexEntries(repo, lines).ExecAsync(log);
        }

        public async Task<bool> RestoreAsync(string repo, Models.ICommandLog log)
        {
            if (!await new Commands.ReadTree(repo, Tree).Use(log).ExecAsync())
                return false;
            return UnmergedCommit == null || await RecreateUnmergedAsync(repo, UnmergedCommit, log);
        }

        public bool SameAs(IndexState other) =>
            other != null && Tree == other.Tree && UnmergedTree == other.UnmergedTree &&
            // a failed tree query (null) says nothing about the content: never equal unless both had no unmerged entries
            (UnmergedTree != null || (UnmergedCommit == null && other.UnmergedCommit == null));

        public async Task ReleaseAsync(string repo)
        {
            if (_pinId != null)
                await new Commands.UpdateRef(repo) { RaiseError = false }.DeleteAsync(PinRef(_pinId));
        }

        private static string PinRef(string id) => $"{Commands.WorkingTreeSnapshot.RefPrefix}{id}/unmerged";

        private string _pinId;
    }
}
