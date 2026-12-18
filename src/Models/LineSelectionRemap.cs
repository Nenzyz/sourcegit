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
                var found = raw.Lines.FindIndex(l => l.Type == line.Type &&
                    (line.Type == TextDiffLineType.Added ? l.NewLineNumber == line.NewLineNumber : l.OldLineNumber == line.OldLineNumber) &&
                    l.Content == line.Content);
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
