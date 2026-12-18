using System.Collections.Generic;

namespace SourceGit.ViewModels
{
    /// <summary>Everything needed to apply one line / block action: one patch file, one apply, one undo entry.</summary>
    public record LinePlan(string ApplyArgs);

    /// <summary>
    ///     Builds the single patch of a line / block action BEFORE anything is applied, so an action is all-or-nothing:
    ///     when any hunk cannot be mapped or built, no patch is produced.
    /// </summary>
    public static class LinePlanner
    {
        /// <param name="shown">The diff the user acted on.</param>
        /// <param name="raw">The same file's diff without ignore flags, or null when <paramref name="shown"/> already is raw.</param>
        /// <param name="parts">One chunk per hunk, each with LineIndexes and Hunk set (indexes into <paramref name="shown"/>).</param>
        /// <param name="includeHidden">Block actions also take the CR / end-of-file-newline changes the shown diff hides next to the selection.</param>
        public static LinePlan Build(Models.TextDiff shown, Models.TextDiff raw, string path, IReadOnlyList<TextDiffSelectedChunk> parts,
            Models.LineAction action, bool includeHidden, string saveTo)
        {
            if (parts.Count == 0)
                return null;

            var target = raw ?? shown;
            var hunks = new List<(int, IEnumerable<int>)>();
            foreach (var part in parts)
            {
                if (part.LineIndexes is not { Count: > 0 })
                    return null;

                if (raw == null)
                {
                    hunks.Add((part.Hunk, part.LineIndexes));
                    continue;
                }

                var map = Models.LineSelectionRemap.ToRaw(shown, part.LineIndexes, raw);
                if (map == null)
                    return null;
                if (includeHidden)
                    map = Models.LineSelectionRemap.IncludeAdjacentHidden(shown, map, raw);
                hunks.Add((map.Hunk, map.Lines));
            }

            var result = Models.LinePatchBuilder.TryWriteMany(target, path, hunks, action, saveTo);
            return result == null ? null : new LinePlan(Models.LinePatchBuilder.ApplyArgs(action, target, result));
        }
    }
}
