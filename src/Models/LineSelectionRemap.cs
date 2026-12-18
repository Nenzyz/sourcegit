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
        ///     For a whole-block action: also takes the raw changed lines the shown diff hides because only a trailing CR or
        ///     the end-of-file newline differs (a "-c / +c" pair with equal content) that sit directly against the selection,
        ///     so acting on a whole hunk really moves the whole hunk. Whitespace edits and anything the user did not see are
        ///     never taken.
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

            // Contiguous runs of hidden changes against either end of the selection.
            var before = new List<int>();
            for (var i = lo - 1; i >= 0 && IsHiddenChange(raw, i, visible); i--)
                before.Add(i);
            var after = new List<int>();
            for (var i = hi + 1; i < raw.Lines.Count && IsHiddenChange(raw, i, visible); i++)
                after.Add(i);

            foreach (var run in new[] { before, after })
            {
                foreach (var i in run)
                {
                    if (HasEofOrCrCounterpart(raw, i, run))
                        all.Add(i);
                }
            }

            return new RawSelection(selection.Hunk, [.. all]);
        }

        // A hidden Added line pairs with a hidden Deleted line of equal content (ignoring a trailing CR), and vice versa.
        private static bool HasEofOrCrCounterpart(TextDiff raw, int i, List<int> run)
        {
            var line = raw.Lines[i];
            var wanted = line.Type == TextDiffLineType.Added ? TextDiffLineType.Deleted : TextDiffLineType.Added;
            var content = line.Content.TrimEnd('\r');
            foreach (var j in run)
            {
                var other = raw.Lines[j];
                if (other.Type == wanted && other.Content.TrimEnd('\r') == content)
                    return true;
            }

            return false;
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
