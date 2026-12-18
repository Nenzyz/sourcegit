using System.Collections.Generic;

namespace SourceGit.ViewModels
{
    /// <summary>
    ///     Turns a block / text-range chunk into per-hunk line chunks (every changed line of the chosen side in
    ///     [StartIdx..EndIdx]), so it can be applied through the line-patch path, which is built from the raw diff.
    ///     Hunks come back last-first: applying a later hunk never shifts the line numbers of an earlier one.
    /// </summary>
    public static class BlockLineChunks
    {
        public static List<TextDiffSelectedChunk> Split(Models.TextDiff diff, TextDiffSelectedChunk chunk)
        {
            var result = new List<TextDiffSelectedChunk>();
            var lines = diff.Lines;
            var hunk = -1;
            List<int> picked = null;

            void Flush()
            {
                if (picked is { Count: > 0 })
                    result.Add(chunk with { LineIndexes = picked, Hunk = hunk });
                picked = null;
            }

            var end = System.Math.Min(chunk.EndIdx, lines.Count - 1);
            for (var i = System.Math.Max(chunk.StartIdx, 0); i <= end; i++)
            {
                var type = lines[i].Type;
                if (type == Models.TextDiffLineType.Indicator)
                {
                    Flush();
                    hunk = i;
                    picked = [];
                    continue;
                }

                var wanted = type == Models.TextDiffLineType.Added && (chunk.Combined || !chunk.IsOldSide) ||
                    type == Models.TextDiffLineType.Deleted && (chunk.Combined || chunk.IsOldSide);
                if (!wanted)
                    continue;

                if (picked == null) // the range starts inside a hunk
                {
                    hunk = HunkOf(lines, i);
                    picked = [];
                }

                picked.Add(i);
            }

            Flush();
            result.Reverse();
            return result;
        }

        private static int HunkOf(List<Models.TextDiffLine> lines, int idx)
        {
            for (var i = idx; i >= 0; i--)
            {
                if (lines[i].Type == Models.TextDiffLineType.Indicator)
                    return i;
            }

            return -1;
        }
    }
}
