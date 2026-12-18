using System.Collections.Generic;

namespace SourceGit.Models
{
    /// <summary>The selected lines of one hunk, as indexes into a particular <see cref="TextDiff.Lines"/>.</summary>
    public record RawSelection(int Hunk, List<int> Lines);

    /// <summary>
    ///     Maps a gutter selection made on the SHOWN diff (which may hide whitespace / CR-at-EOL / end-of-file newline
    ///     changes as context) onto the RAW diff of the same file. A line patch must be built from the raw diff:
    ///     its context lines and "\ No newline" markers are what the index really contains.
    /// </summary>
    public static class LineSelectionRemap
    {
        /// <returns>The selection in <paramref name="raw"/>, or null when a line cannot be found or the lines no longer share a hunk.</returns>
        public static RawSelection ToRaw(TextDiff shown, IEnumerable<int> selected, TextDiff raw)
        {
            var mapped = new List<int>();
            foreach (var idx in selected)
            {
                if (idx < 0 || idx >= shown.Lines.Count)
                    return null;

                var line = shown.Lines[idx];
                var found = FindRaw(raw, line);
                if (found < 0)
                    return null;

                mapped.Add(found);
            }

            if (mapped.Count == 0)
                return null;

            mapped.Sort();
            var hunk = HunkOf(raw, mapped[0]);
            foreach (var m in mapped)
            {
                if (HunkOf(raw, m) != hunk)
                    return null;
            }

            return new RawSelection(hunk, mapped);
        }

        /// <summary>
        ///     For a block / range action: also takes the raw changed lines the shown diff hides (a CR-at-EOL, whitespace or
        ///     end-of-file newline change) that sit directly against the selection, so acting on a whole hunk really moves
        ///     the whole hunk.
        /// </summary>
        public static RawSelection IncludeAdjacentHidden(TextDiff shown, RawSelection selection, TextDiff raw)
        {
            var visible = new HashSet<int>();
            foreach (var line in shown.Lines)
            {
                if (line.Type is not (TextDiffLineType.Added or TextDiffLineType.Deleted))
                    continue;

                var found = FindRaw(raw, line);
                if (found >= 0)
                    visible.Add(found);
            }

            var all = new SortedSet<int>(selection.Lines);
            var lo = selection.Lines[0];
            var hi = selection.Lines[^1];
            for (var i = lo - 1; i >= 0 && IsHiddenChange(raw, i, visible); i--)
                all.Add(i);
            for (var i = hi + 1; i < raw.Lines.Count && IsHiddenChange(raw, i, visible); i++)
                all.Add(i);

            return new RawSelection(selection.Hunk, [.. all]);
        }

        private static bool IsHiddenChange(TextDiff raw, int i, HashSet<int> visible)
        {
            return raw.Lines[i].Type is TextDiffLineType.Added or TextDiffLineType.Deleted && !visible.Contains(i);
        }

        private static int FindRaw(TextDiff raw, TextDiffLine line)
        {
            return raw.Lines.FindIndex(l => l.Type == line.Type &&
                (line.Type == TextDiffLineType.Added ? l.NewLineNumber == line.NewLineNumber : l.OldLineNumber == line.OldLineNumber) &&
                l.Content == line.Content);
        }

        private static int HunkOf(TextDiff diff, int idx)
        {
            for (var i = idx; i >= 0; i--)
            {
                if (diff.Lines[i].Type == TextDiffLineType.Indicator)
                    return i;
            }

            return -1;
        }
    }
}
