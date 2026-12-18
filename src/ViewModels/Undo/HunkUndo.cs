using System.Threading.Tasks;

namespace SourceGit.ViewModels.Undo
{
    /// <summary>
    ///     Applies a hunk patch (stage / unstage / discard) and records it on the repository's undo stack.
    ///     Keeps all undo logic out of <c>Views/TextDiffView.axaml.cs</c>, which only calls these methods.
    ///     The patch file must still exist when these are called; the caller deletes it afterwards.
    /// </summary>
    public static class HunkUndo
    {
        public static Task<bool> StageAsync(Repository repo, string patchFile)
        {
            return UndoRecorder.TrackIndexChangeAsync(repo, App.Text("Undo.Name.StageHunk"),
                () => new Commands.Apply(repo.FullPath, patchFile, true, "nowarn", "--cache --index").ExecAsync());
        }

        public static Task<bool> UnstageAsync(Repository repo, string patchFile)
        {
            return UndoRecorder.TrackIndexChangeAsync(repo, App.Text("Undo.Name.UnstageHunk"),
                () => new Commands.Apply(repo.FullPath, patchFile, true, "nowarn", "--cache --index --reverse").ExecAsync());
        }

        public static Task<bool> DiscardAsync(Repository repo, string path, string patchFile)
        {
            return UndoRecorder.TrackHunkDiscardAsync(repo, App.Text("Undo.Name.DiscardHunk"), path, patchFile,
                () => new Commands.Apply(repo.FullPath, patchFile, true, "nowarn", "--reverse").ExecAsync());
        }

        public static Task<bool> StageLinesAsync(Repository repo, string patchFile, string applyArgs)
        {
            return UndoRecorder.TrackIndexChangeAsync(repo, App.Text("Undo.Name.StageLines"),
                () => new Commands.Apply(repo.FullPath, patchFile, true, "nowarn", applyArgs).ExecAsync());
        }

        public static Task<bool> UnstageLinesAsync(Repository repo, string patchFile, string applyArgs)
        {
            return UndoRecorder.TrackIndexChangeAsync(repo, App.Text("Undo.Name.UnstageLines"),
                () => new Commands.Apply(repo.FullPath, patchFile, true, "nowarn", applyArgs).ExecAsync());
        }

        public static Task<bool> DiscardLinesAsync(Repository repo, string path, string patchFile, string applyArgs)
        {
            return UndoRecorder.TrackHunkDiscardAsync(repo, App.Text("Undo.Name.DiscardLines"), path, patchFile,
                () => new Commands.Apply(repo.FullPath, patchFile, true, "nowarn", applyArgs).ExecAsync(), applyArgs);
        }
    }
}
