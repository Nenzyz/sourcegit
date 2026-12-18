using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;

namespace SourceGit.Models
{
    /// <summary>What a line patch is for. Stage builds Tower's "index patch"; Unstage and Discard build its "worktree patch".</summary>
    public enum LineAction
    {
        Stage,
        Unstage,
        Discard,
    }

    /// <summary>
    ///     Outcome of <see cref="LinePatchBuilder.TryWrite"/>; <c>HasContext</c> is false when the hunk has no context line,
    ///     <c>HasNoNewlineMarker</c> is true when the emitted patch itself carries a "\ No newline at end of file" line.
    /// </summary>
    public record LinePatchResult(bool HasContext, bool HasNoNewlineMarker = true);

    /// <summary>
    ///     Builds a one-hunk patch that moves exactly the selected added/deleted lines of one hunk
    ///     (line-staging spec §1.3, Tower parity). Never used for block or text-range staging.
    /// </summary>
    public static partial class LinePatchBuilder
    {
        [GeneratedRegex(@"^@@ \-(\d+),?\d* \+(\d+),?\d* @@")]
        private static partial Regex REG_INDICATOR();

        public static bool HasNoNewlineMarker(TextDiff diff)
        {
            foreach (var line in diff.Lines)
            {
                if (line.NoNewLineEndOfFile)
                    return true;
            }

            return false;
        }

        public static string ApplyArgs(LineAction action, TextDiff diff, LinePatchResult patch)
        {
            var args = action switch
            {
                LineAction.Stage => "--cached",
                LineAction.Unstage => "--cached --reverse",
                _ => "--reverse",
            };

            // Tower passes these whenever the diff has an EOF marker, but --inaccurate-eof makes git drop the final
            // newline of the result when the emitted patch has no marker of its own (e.g. only the other side lacked
            // the newline and its line is not part of this patch). So gate it on the emitted patch.
            if (patch.HasNoNewlineMarker && HasNoNewlineMarker(diff))
                args += " --recount --inaccurate-eof";
            if (!patch.HasContext)
                args += " --unidiff-zero";
            return args;
        }

        public static LinePatchResult TryWrite(TextDiff diff, string path, int hunk, IEnumerable<int> selected, LineAction action, string saveTo)
        {
            if (diff == null) // binary, LFS, submodule and empty views have no text diff
                return null;

            var picked = new HashSet<int>(selected);
            var lines = diff.Lines;
            if (hunk < 0 || hunk >= lines.Count || lines[hunk].Type != TextDiffLineType.Indicator)
                return null;

            var match = REG_INDICATOR().Match(lines[hunk].Content);
            if (!match.Success)
                return null;

            var oldStart = int.Parse(match.Groups[1].Value);
            var newStart = int.Parse(match.Groups[2].Value);

            // Unselected lines of the "kept" type are still present in the target (index or worktree): context.
            var keep = action == LineAction.Stage ? TextDiffLineType.Deleted : TextDiffLineType.Added;
            var body = new List<Entry>();
            var hasChange = false;
            for (var i = hunk + 1; i < lines.Count && lines[i].Type != TextDiffLineType.Indicator; i++)
            {
                var line = lines[i];
                if (line.Type == TextDiffLineType.Normal)
                {
                    body.Add(new Entry(' ', line));
                }
                else if (line.Type is TextDiffLineType.Added or TextDiffLineType.Deleted)
                {
                    if (picked.Contains(i))
                    {
                        body.Add(new Entry(line.Type == TextDiffLineType.Added ? '+' : '-', line));
                        hasChange = true;
                    }
                    else if (line.Type == keep)
                    {
                        body.Add(new Entry(' ', line));
                    }
                }
            }

            if (!hasChange)
                return null;

            // A side's last line lacks a newline iff it is that side's last entry and its source line lacked one.
            var lastOld = body.FindLastIndex(e => e.Prefix != '+');
            var lastNew = body.FindLastIndex(e => e.Prefix != '-');
            var output = new List<Entry>(body.Count + 1);
            for (var k = 0; k < body.Count; k++)
            {
                var e = body[k];
                var oldNoNewline = k == lastOld && e.Line.NoNewLineEndOfFile;
                var newNoNewline = k == lastNew && e.Line.NoNewLineEndOfFile;
                if (e.Prefix == ' ' && oldNoNewline != newNoNewline)
                {
                    output.Add(new Entry('-', e.Line) { NoNewline = oldNoNewline });
                    output.Add(new Entry('+', e.Line) { NoNewline = newNoNewline });
                }
                else
                {
                    output.Add(e with { NoNewline = e.Prefix == '+' ? newNoNewline : oldNoNewline });
                }
            }

            var oldCount = 0;
            var newCount = 0;
            var hasContext = false;
            foreach (var e in output)
            {
                if (e.Prefix != '+')
                    oldCount++;
                if (e.Prefix != '-')
                    newCount++;
                if (e.Prefix == ' ')
                    hasContext = true;
            }

            int a, b;
            if (action == LineAction.Stage)
            {
                a = oldStart;
                b = OtherStart(oldStart, oldCount, newCount);
            }
            else
            {
                b = newStart;
                a = OtherStart(newStart, newCount, oldCount);
            }

            using var writer = new StreamWriter(saveTo) { NewLine = "\n" };
            writer.WriteLine($"diff --git {GitPathQuote.Always("a/" + path)} {GitPathQuote.Always("b/" + path)}");
            if (action == LineAction.Stage && diff.OldMode == 0 && diff.NewMode != 0)
            {
                writer.WriteLine($"new file mode {diff.NewMode}");
                writer.WriteLine("--- /dev/null");
            }
            else
            {
                writer.WriteLine($"--- {GitPathQuote.Header("a/" + path)}");
            }

            writer.WriteLine($"+++ {GitPathQuote.Header("b/" + path)}");
            writer.WriteLine($"@@ -{a},{oldCount} +{b},{newCount} @@");
            foreach (var e in output)
            {
                writer.Flush();
                writer.BaseStream.WriteByte((byte)e.Prefix);
                writer.BaseStream.Write(e.Line.RawContent);
                writer.BaseStream.WriteByte((byte)'\n');
                if (e.NoNewline)
                    writer.WriteLine("\\ No newline at end of file");
            }

            return new LinePatchResult(hasContext, output.Exists(e => e.NoNewline));
        }

        // git's convention: an empty range starts at the line before; an insertion into an empty range starts after it.
        private static int OtherStart(int knownStart, int knownCount, int otherCount)
        {
            if (otherCount == 0)
                return Math.Max(knownStart - 1, 0);
            if (knownCount == 0)
                return knownStart + 1;
            return knownStart;
        }

        private record Entry(char Prefix, TextDiffLine Line)
        {
            public bool NoNewline { get; init; }
        }
    }
}
