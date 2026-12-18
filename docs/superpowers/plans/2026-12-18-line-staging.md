# Line-level Staging (LS) Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** In working-copy diffs the user selects changed lines in the line-number gutter (Tower gesture) and the hunk popup then stages (unstaged diff), unstages (staged diff) or discards (unstaged diff) exactly those lines. With no line selection the popup behaves exactly as today. Every line action is undoable with ⌘Z through the existing undo recording.

**Architecture:** `Models.LinePatchBuilder` (pure) turns one hunk plus a set of selected line indexes into a one-hunk patch: Tower's "index patch" for stage, its "worktree patch" for unstage/discard. `ViewModels.DiffLineSelection` (pure) holds the per-hunk gutter selection and implements Tower's click/drag/shift gestures. `TextDiffContext` owns one selection and maps side-by-side rows to diff lines. The views draw the selection, route gutter pointer events, put the popup into "line mode" (Stage/Unstage/Discard Line(s)) and apply the patch through `HunkUndo`, which records via `UndoRecorder.TrackIndexChangeAsync` / `TrackHunkDiscardAsync`.

**Tech Stack:** C# / .NET 10, Avalonia 11.3 + AvaloniaEdit, CommunityToolkit.Mvvm, git CLI via `SourceGit.Commands.Command`; xUnit tests against temporary git repositories (`tests/SourceGit.Tests`).

**Spec:** `docs/superpowers/specs/2026-12-18-line-staging-design.md`. Approved by the operator 2026-12-18 with discard-lines INCLUDED (commits be051b5a, e428b979, 6b784d30). Tower evidence is in its Appendix A.

## Global Constraints

- Tower parity is the rule. The spec's §1 behaviour is binding; do not add gestures, buttons or confirmations it does not list.
- With **no** gutter-selected lines in the hovered hunk, the popup, its patches and its hotkeys behave exactly as before this plan, including upstream's text-selection range staging (`Models.PatchGenerator`). Do not modify `src/Models/PatchGenerator.cs`.
- Gutter selection exists only for working-copy diffs (`DiffOption.IsLocalChange`), and never for a staged deleted file (`!IsUnstaged && OldMode != 0 && NewMode == 0`).
- Only `Added` / `Deleted` lines are selectable. Selection is per hunk (the `@@` indicator line index). Indexes always refer to `TextDiff.Lines` ("combined indexes"), including in side-by-side view.
- Apply arguments: stage `--cached`, unstage `--cached --reverse`, discard `--reverse`. Add ` --recount --inaccurate-eof` when any diff line has `NoNewLineEndOfFile` (Tower). Add ` --unidiff-zero` when the emitted hunk has no context line. Every call passes `ignoreWhitespace: true, whitespaceMode: "nowarn"` to `Commands.Apply`, like today's hunk path.
- Undo: stage/unstage lines → `UndoRecorder.TrackIndexChangeAsync` (no new undo semantics); discard lines → `UndoRecorder.TrackHunkDiscardAsync`. Undo names "Stage lines" / "Unstage lines" / "Discard lines".
- New strings go into `src/Resources/Locales/en_US.axaml` only, in alphabetical order inside their `Text.Hunk.*` / `Text.Undo.Name.*` blocks.
- Release builds are Native AOT: no reflection-based JSON, nothing that needs `RequiresDynamicCode`.
- Implementors run only their task's targeted tests (`dotnet test tests/SourceGit.Tests --filter "FullyQualifiedName~<Class>"`). View-only tasks may run one `dotnet build src/SourceGit.csproj -c Debug`. Full Release builds, the full suite and format checks are WORKHORSE tasks. Never build or test two things at once in one worktree (they collide on `SourceGit.pdb`; recovery is `dotnet build-server shutdown` and retry), and never run a gate while another worker builds or tests here.
- Commit after every task with message `ls: <what>`. Do not push. Do not touch `docs/superpowers/MASTER_PLAN.md` or `.mcp.json`.
- The coordinator dispatches a reviewer after Tasks 2, 4 and 6, and before Task 7.

## File Map

| File | Status | Responsibility |
|---|---|---|
| `src/Models/LinePatchBuilder.cs` | new | `LineAction`, `LinePatchResult`, one-hunk line patch + apply args |
| `src/ViewModels/DiffLineSelection.cs` | new | per-hunk gutter selection + Tower gestures (pure) |
| `src/ViewModels/TextDiffContext.cs` | modify | `TextDiffSelectedChunk.LineIndexes/Hunk`; `LineSelection`; row↔combined mapping |
| `src/ViewModels/Undo/HunkUndo.cs` | modify | `StageLinesAsync`, `UnstageLinesAsync`, `DiscardLinesAsync` |
| `src/ViewModels/Undo/UndoRecorder.cs` | modify | `TrackHunkDiscardAsync` optional `redoApplyArgs` |
| `src/ViewModels/Undo/DiscardAction.cs` | modify | `CaptureHunkAsync` optional `applyArgs`, used by redo |
| `src/Views/TextDiffView.axaml.cs` | modify | gutter gestures, highlight, hover line mode, popup labels, line actions |
| `src/Resources/Locales/en_US.axaml` | modify | 6 `Text.Hunk.*` + 3 `Text.Undo.Name.*` keys |
| `tests/SourceGit.Tests/Models/LinePatchBuilderTests.cs` | new | builder + real `git apply` |
| `tests/SourceGit.Tests/Undo/LineUndoTests.cs` | new | undo/redo of line stage/unstage/discard |
| `tests/SourceGit.Tests/ViewModels/DiffLineSelectionTests.cs` | new | gestures |
| `tests/SourceGit.Tests/ViewModels/TextDiffContextLineSelectionTests.cs` | new | context wiring + mapping |

---

### Task 0 (WORKHORSE): Baseline on `feature/line-staging`

**Files:** none changed.

- [x] **Step 1:** `cd /Users/yan.valuyskiy/Temp/sourcegit && git checkout feature/line-staging && git log --oneline -4`. Expect the three `docs(ls)` commits on top of `5ab5175b`.
- [x] **Step 2:** `dotnet build-server shutdown; dotnet build src/SourceGit.csproj -c Release 2>&1 | tail -5`. Expect `0 Error(s)` and exactly 2 warnings (upstream NU1903). Note the count.
- [x] **Step 3:** `dotnet test tests/SourceGit.Tests 2>&1 | tail -5`. Expect `Passed: 232, Failed: 0`.
- [x] **Step 4:** `dotnet format src/SourceGit.csproj --verify-no-changes; echo $?; dotnet format tests/SourceGit.Tests/SourceGit.Tests.csproj --verify-no-changes; echo $?`. Expect `0` twice.
- [x] **Step 5:** Report the warning count, the pass count and both format exit codes to the coordinator. No commit.

---

### Task 1: `LinePatchBuilder` — one-hunk line patches

**Files:**
- Create: `src/Models/LinePatchBuilder.cs`
- Test: `tests/SourceGit.Tests/Models/LinePatchBuilderTests.cs`

**Interfaces:**
- Produces:
  - `enum Models.LineAction { Stage, Unstage, Discard }`
  - `record Models.LinePatchResult(bool HasContext)`
  - `static Models.LinePatchResult Models.LinePatchBuilder.TryWrite(Models.TextDiff diff, string path, int hunk, IEnumerable<int> selected, Models.LineAction action, string saveTo)`. Returns null (and writes nothing) when `hunk` is not an indicator line or no selected Added/Deleted line lies inside the hunk.
  - `static bool Models.LinePatchBuilder.HasNoNewlineMarker(Models.TextDiff diff)`
  - `static string Models.LinePatchBuilder.ApplyArgs(Models.LineAction action, Models.TextDiff diff, Models.LinePatchResult patch)`: the `extra` string for `Commands.Apply`.

Rules (spec §1.3; validated against real git for all cases below):
- Stage = index patch. Selected lines keep their `+`/`-`. Unselected `-` → context. Unselected `+` → omitted. The header's old start is the hunk's old start.
- Unstage/Discard = worktree patch. Selected lines keep their `+`/`-`. Unselected `+` → context. Unselected `-` → omitted. The header's new start is the hunk's new start.
- The other start is derived as `otherCount == 0 ? max(known − 1, 0) : knownCount == 0 ? known + 1 : known`.
- EOF: let O = the entries that are not `+` and N = the entries that are not `-`. An entry lacks a newline on a side iff it is that side's last entry and its line has `NoNewLineEndOfFile`. A context entry whose two sides disagree is emitted as `-x` (with its old marker) followed by `+x` (with its new marker).
- File header: for Stage of a new file (`OldMode == 0 && NewMode != 0`) write `new file mode <NewMode>` and `--- /dev/null`. Otherwise write `--- a/<path>`. Always write `+++ b/<path>`. Line bytes come from `RawContent` (like `PatchGenerator.Append`).

- [x] **Step 1: Write the failing tests** (`tests/SourceGit.Tests/Models/LinePatchBuilderTests.cs`):

```csharp
using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using SourceGit.Models;
using Xunit;

namespace SourceGit.Tests.Models
{
    public class LinePatchBuilderTests
    {
        // Real working-copy diff of one file, exactly as the diff view gets it (4 context lines, SourceGit's minimum).
        internal static async Task<TextDiff> DiffAsync(TempRepo repo, string file, bool unstaged, ChangeState state = ChangeState.Modified)
        {
            var change = new Change { Path = file };
            if (unstaged)
                change.WorkTree = state;
            else
                change.Index = state;
            var result = await new SourceGit.Commands.Diff(repo.Path, new DiffOption(change, unstaged), 4, false, false).ReadAsync();
            return result.TextDiff;
        }

        // "+text" / "-text" → index of that Added / Deleted line.
        internal static List<int> Pick(TextDiff diff, params string[] picks)
        {
            var result = new List<int>();
            foreach (var p in picks)
            {
                var type = p[0] == '+' ? TextDiffLineType.Added : TextDiffLineType.Deleted;
                var idx = diff.Lines.FindIndex(l => l.Type == type && l.Content == p.Substring(1));
                Assert.True(idx >= 0, $"line {p} not in diff");
                result.Add(idx);
            }
            return result;
        }

        internal static int HunkOf(TextDiff diff, int idx)
        {
            for (var i = idx; i >= 0; i--)
                if (diff.Lines[i].Type == TextDiffLineType.Indicator)
                    return i;
            return -1;
        }

        // Builds the patch for the picked lines (all in one hunk) and applies it with the production command.
        internal static async Task<bool> ApplyAsync(TempRepo repo, TextDiff diff, string file, LineAction action, params string[] picks)
        {
            var selected = Pick(diff, picks);
            var tmp = Path.Combine(Path.GetTempPath(), "ls-test-" + Guid.NewGuid().ToString("N") + ".patch");
            try
            {
                var patch = LinePatchBuilder.TryWrite(diff, file, HunkOf(diff, selected[0]), selected, action, tmp);
                Assert.NotNull(patch);
                var args = LinePatchBuilder.ApplyArgs(action, diff, patch);
                return await new SourceGit.Commands.Apply(repo.Path, tmp, true, "nowarn", args).ExecAsync();
            }
            finally
            {
                File.Delete(tmp);
            }
        }

        // Exact index content of a file (TempRepo.Git trims output, but trailing newlines are what the EOF cases check).
        private static string ExactIndex(TempRepo repo, string file)
        {
            var start = new System.Diagnostics.ProcessStartInfo("git") { WorkingDirectory = repo.Path, RedirectStandardOutput = true, UseShellExecute = false };
            start.ArgumentList.Add("cat-file");
            start.ArgumentList.Add("blob");
            start.ArgumentList.Add(":" + file);
            using var proc = System.Diagnostics.Process.Start(start)!;
            var text = proc.StandardOutput.ReadToEnd();
            proc.WaitForExit();
            Assert.Equal(0, proc.ExitCode);
            return text;
        }

        private static async Task<string> StageAsync(string baseText, string work, params string[] picks)
        {
            using var repo = new TempRepo();
            repo.Write("f", baseText);
            repo.Commit();
            repo.Write("f", work);
            var diff = await DiffAsync(repo, "f", true);
            Assert.True(await ApplyAsync(repo, diff, "f", LineAction.Stage, picks));
            Assert.Equal(work, repo.Read("f")); // worktree never changes on stage
            return ExactIndex(repo, "f");
        }

        private static async Task<string> UnstageAsync(string baseText, string staged, params string[] picks)
        {
            using var repo = new TempRepo();
            repo.Write("f", baseText);
            repo.Commit();
            repo.Write("f", staged);
            repo.Git("add", "f");
            var diff = await DiffAsync(repo, "f", false);
            Assert.True(await ApplyAsync(repo, diff, "f", LineAction.Unstage, picks));
            Assert.Equal(staged, repo.Read("f")); // worktree never changes on unstage
            return ExactIndex(repo, "f");
        }

        private static async Task<string> DiscardAsync(string baseText, string work, params string[] picks)
        {
            using var repo = new TempRepo();
            repo.Write("f", baseText);
            repo.Commit();
            repo.Write("f", work);
            var diff = await DiffAsync(repo, "f", true);
            Assert.True(await ApplyAsync(repo, diff, "f", LineAction.Discard, picks));
            Assert.Equal(baseText, ExactIndex(repo, "f")); // index never changes on discard
            return repo.Read("f");
        }

        [Theory]
        [InlineData("a\nb\n", "a\nx\nb\ny\n", new[] { "+y" }, "a\nb\ny\n")]
        [InlineData("a\nb\nc\n", "a\nc\n", new[] { "-b" }, "a\nc\n")]
        [InlineData("a\nb\nc\n", "a\nB\nc\n", new[] { "+B" }, "a\nb\nB\nc\n")]
        [InlineData("a\nb\nc\n", "a\nB\nc\n", new[] { "-b" }, "a\nc\n")]
        [InlineData("1\n2\n3\n4\n5\n", "1\nA\n2\n3\nB\n4\nC\n5\n", new[] { "+A", "+C" }, "1\nA\n2\n3\n4\nC\n5\n")]
        [InlineData("a\nx", "a\nx\ny", new[] { "+y" }, "a\nx\ny")]
        [InlineData("a\nx", "a\ny", new[] { "+y" }, "a\nx\ny")]
        [InlineData("a\nx", "a\ny", new[] { "-x" }, "a\n")]
        [InlineData("a\nb", "a\nb\n", new[] { "+b" }, "a\nb\nb\n")]
        [InlineData("a\nx", "a\nx\ny\n", new[] { "+y" }, "a\nx\ny\n")]
        [InlineData("a\nb\n", "", new[] { "-a", "-b" }, "")]
        public async Task StageMovesExactlyTheSelectedLines(string baseText, string work, string[] picks, string expectedIndex)
        {
            Assert.Equal(expectedIndex, await StageAsync(baseText, work, picks));
        }

        [Theory]
        [InlineData("a\nb\nc\n", "a\nB\nc\n", new[] { "+B" }, "a\nc\n")]
        [InlineData("a\nb\nc\n", "a\nB\nc\n", new[] { "-b" }, "a\nb\nB\nc\n")]
        [InlineData("a\nx", "a\ny", new[] { "+y" }, "a\n")]
        [InlineData("a\nx", "a\ny", new[] { "-x" }, "a\nx\ny")]
        public async Task UnstageMovesExactlyTheSelectedLines(string baseText, string staged, string[] picks, string expectedIndex)
        {
            Assert.Equal(expectedIndex, await UnstageAsync(baseText, staged, picks));
        }

        [Theory]
        [InlineData("a\nb\nc\n", "a\nB\nc\n", new[] { "+B" }, "a\nc\n")]
        [InlineData("a\nx", "a\ny", new[] { "-x" }, "a\nx\ny")]
        [InlineData("a\nx", "a\ny", new[] { "+y" }, "a\n")]
        public async Task DiscardRevertsExactlyTheSelectedLinesInTheWorktree(string baseText, string work, string[] picks, string expectedFile)
        {
            Assert.Equal(expectedFile, await DiscardAsync(baseText, work, picks));
        }

        private static string Numbers()
        {
            var sb = new System.Text.StringBuilder();
            for (var i = 1; i <= 20; i++)
                sb.Append(i).Append('\n');
            return sb.ToString();
        }

        [Fact]
        public async Task SecondHunkIsStagedAndUnstagedAtTheRightPlace()
        {
            var baseText = Numbers();
            var work = baseText.Replace("2\n", "2\nX\n").Replace("18\n", "18\nY\n");
            Assert.Equal(baseText.Replace("18\n", "18\nY\n"), await StageAsync(baseText, work, "+Y"));
            Assert.Equal(baseText.Replace("2\n", "2\nX\n"), await UnstageAsync(baseText, work, "+Y"));
        }

        [Fact]
        public async Task UntrackedFileStagesOnlyTheSelectedLines()
        {
            using var repo = new TempRepo();
            repo.Write("z", "z\n");
            repo.Commit();
            repo.Write("f", "a\nb\nc\n");
            var diff = await DiffAsync(repo, "f", true, ChangeState.Untracked);
            Assert.True(await ApplyAsync(repo, diff, "f", LineAction.Stage, "+a", "+c"));
            Assert.Equal("a\nc\n", ExactIndex(repo, "f"));
            Assert.Equal("a\nb\nc\n", repo.Read("f"));
        }

        [Fact]
        public async Task StagedNewFileUnstagesSelectedLinesAndUnstagedDeletionStagesSelectedLines()
        {
            using (var added = new TempRepo())
            {
                added.Write("z", "z\n");
                added.Commit();
                added.Write("f", "a\nb\nc\n");
                added.Git("add", "f");
                var staged = await DiffAsync(added, "f", false, ChangeState.Added); // "new file mode" diff
                Assert.True(await ApplyAsync(added, staged, "f", LineAction.Unstage, "+b"));
                Assert.Equal("a\nc\n", ExactIndex(added, "f"));
                Assert.Equal("a\nb\nc\n", added.Read("f"));
            }

            using var repo = new TempRepo();
            repo.Write("f", "a\nb\nc\n");
            repo.Commit();
            File.Delete(Path.Combine(repo.Path, "f"));
            var diff = await DiffAsync(repo, "f", true, ChangeState.Deleted);
            Assert.True(await ApplyAsync(repo, diff, "f", LineAction.Stage, "-b"));
            Assert.Equal("a\nc\n", ExactIndex(repo, "f"));
        }

        [Fact]
        public void NothingSelectedInTheHunkWritesNothing()
        {
            var diff = new TextDiff();
            diff.Lines.Add(new TextDiffLine(TextDiffLineType.Indicator, "@@ -1,2 +1,2 @@", null, 0, 0));
            diff.Lines.Add(new TextDiffLine(TextDiffLineType.Normal, "a", "a"u8.ToArray(), 1, 1));
            diff.Lines.Add(new TextDiffLine(TextDiffLineType.Deleted, "b", "b"u8.ToArray(), 2, 0));
            diff.Lines.Add(new TextDiffLine(TextDiffLineType.Added, "B", "B"u8.ToArray(), 0, 2));
            var tmp = Path.Combine(Path.GetTempPath(), "ls-test-" + Guid.NewGuid().ToString("N"));

            Assert.Null(LinePatchBuilder.TryWrite(diff, "f", 0, new[] { 1 }, LineAction.Stage, tmp)); // context only
            Assert.Null(LinePatchBuilder.TryWrite(diff, "f", 1, new[] { 2 }, LineAction.Stage, tmp)); // not an indicator
            Assert.False(File.Exists(tmp));
        }

        [Fact]
        public void ApplyArgsFollowTower()
        {
            var plain = new TextDiff();
            plain.Lines.Add(new TextDiffLine(TextDiffLineType.Added, "a", "a"u8.ToArray(), 0, 1));
            var eof = new TextDiff();
            eof.Lines.Add(new TextDiffLine(TextDiffLineType.Added, "a", "a"u8.ToArray(), 0, 1) { NoNewLineEndOfFile = true });
            var ctx = new LinePatchResult(true);

            Assert.Equal("--cached", LinePatchBuilder.ApplyArgs(LineAction.Stage, plain, ctx));
            Assert.Equal("--cached --reverse", LinePatchBuilder.ApplyArgs(LineAction.Unstage, plain, ctx));
            Assert.Equal("--reverse", LinePatchBuilder.ApplyArgs(LineAction.Discard, plain, ctx));
            Assert.Equal("--cached --recount --inaccurate-eof", LinePatchBuilder.ApplyArgs(LineAction.Stage, eof, ctx));
            Assert.Equal("--reverse --unidiff-zero", LinePatchBuilder.ApplyArgs(LineAction.Discard, plain, new LinePatchResult(false)));
            Assert.True(LinePatchBuilder.HasNoNewlineMarker(eof));
            Assert.False(LinePatchBuilder.HasNoNewlineMarker(plain));
        }
    }
}
```

- [x] **Step 2:** `dotnet test tests/SourceGit.Tests --filter "FullyQualifiedName~LinePatchBuilderTests"`. Expect a compile failure (`LinePatchBuilder` does not exist).

- [x] **Step 3: Implement** `src/Models/LinePatchBuilder.cs`:

```csharp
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

    /// <summary>Outcome of <see cref="LinePatchBuilder.TryWrite"/>; <c>HasContext</c> is false when the hunk has no context line.</summary>
    public record LinePatchResult(bool HasContext);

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

            if (HasNoNewlineMarker(diff))
                args += " --recount --inaccurate-eof";
            if (!patch.HasContext)
                args += " --unidiff-zero";
            return args;
        }

        public static LinePatchResult TryWrite(TextDiff diff, string path, int hunk, IEnumerable<int> selected, LineAction action, string saveTo)
        {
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
            writer.WriteLine($"diff --git \"a/{path}\" \"b/{path}\"");
            if (action == LineAction.Stage && diff.OldMode == 0 && diff.NewMode != 0)
            {
                writer.WriteLine($"new file mode {diff.NewMode}");
                writer.WriteLine("--- /dev/null");
            }
            else
            {
                writer.WriteLine($"--- a/{path}");
            }

            writer.WriteLine($"+++ b/{path}");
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

            return new LinePatchResult(hasContext);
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
```

- [x] **Step 4:** `dotnet test tests/SourceGit.Tests --filter "FullyQualifiedName~LinePatchBuilderTests"`. Expect all pass. If an EOF case fails *only* with `--inaccurate-eof` present, stop and report to the coordinator (a spec deviation needs the operator); do not drop the flag yourself.
- [x] **Step 5:** Commit: `git add src/Models/LinePatchBuilder.cs tests/SourceGit.Tests/Models/LinePatchBuilderTests.cs && git commit -m "ls: LinePatchBuilder — Tower index/worktree line patches"`.

---

### Task 2: Undo-recorded line apply (`HunkUndo`, discard redo args, undo names)

**Files:**
- Modify: `src/ViewModels/Undo/HunkUndo.cs`, `src/ViewModels/Undo/UndoRecorder.cs:60-75`, `src/ViewModels/Undo/DiscardAction.cs:60-98`, `src/Resources/Locales/en_US.axaml` (the `Text.Undo.Name.*` block, ~line 1045-1067)
- Test: `tests/SourceGit.Tests/Undo/LineUndoTests.cs`

**Interfaces:**
- Consumes: `Models.LinePatchBuilder.TryWrite/ApplyArgs`, `Models.LineAction` (Task 1); test helpers `LinePatchBuilderTests.DiffAsync/Pick/HunkOf` (internal static, Task 1).
- Produces:
  - `Task<bool> HunkUndo.StageLinesAsync(Repository repo, string patchFile, string applyArgs)`
  - `Task<bool> HunkUndo.UnstageLinesAsync(Repository repo, string patchFile, string applyArgs)`
  - `Task<bool> HunkUndo.DiscardLinesAsync(Repository repo, string path, string patchFile, string applyArgs)`
  - `UndoRecorder.TrackHunkDiscardAsync(Repository repo, string name, string path, string patchFile, Func<Task<bool>> op, string redoApplyArgs = "--reverse")`
  - `DiscardAction.CaptureHunkAsync(string repo, string name, string path, string patchFile, string applyArgs = "--reverse")`. Redo applies the saved patch with `applyArgs`.
  - Locale keys `Text.Undo.Name.DiscardLines` = "Discard lines", `Text.Undo.Name.StageLines` = "Stage lines", `Text.Undo.Name.UnstageLines` = "Unstage lines".

- [x] **Step 1: Write the failing tests** (`tests/SourceGit.Tests/Undo/LineUndoTests.cs`):

```csharp
using System;
using System.IO;
using System.Threading.Tasks;
using SourceGit.Models;
using SourceGit.Tests.Models;
using SourceGit.ViewModels.Undo;
using Xunit;

namespace SourceGit.Tests.Undo
{
    public class LineUndoTests
    {
        private static string NewPatchPath() => Path.Combine(Path.GetTempPath(), "ls-test-" + Guid.NewGuid().ToString("N") + ".patch");

        [Fact]
        public async Task StageLinesIsRecordedUndoneAndRedone()
        {
            using var repo = new TempRepo();
            repo.Write("f", "a\nb\nc\n");
            repo.Commit();
            repo.Write("f", "a\nB\nc\nd\n");
            var diff = await LinePatchBuilderTests.DiffAsync(repo, "f", true);
            var sel = LinePatchBuilderTests.Pick(diff, "+d");
            var tmp = NewPatchPath();
            try
            {
                var patch = LinePatchBuilder.TryWrite(diff, "f", LinePatchBuilderTests.HunkOf(diff, sel[0]), sel, LineAction.Stage, tmp);
                var args = LinePatchBuilder.ApplyArgs(LineAction.Stage, diff, patch);
                IndexChangeAction recorded = null;
                var ok = await UndoRecorder.TrackIndexChangeAsync(repo.Path,
                    () => new SourceGit.Commands.Apply(repo.Path, tmp, true, "nowarn", args).ExecAsync(), a => recorded = a, "Stage lines");
                Assert.True(ok);
                Assert.NotNull(recorded);
                Assert.Equal("a\nb\nc\nd", repo.Git("show", ":f"));

                var ctx = new TestUndoContext(repo.Path);
                Assert.True(await recorded.UndoAsync(ctx));
                Assert.Equal("a\nb\nc", repo.Git("show", ":f"));
                Assert.True(await recorded.RedoAsync(ctx));
                Assert.Equal("a\nb\nc\nd", repo.Git("show", ":f"));
                Assert.Equal("a\nB\nc\nd\n", repo.Read("f"));
            }
            finally
            {
                File.Delete(tmp);
            }
        }

        [Fact]
        public async Task UnstageLinesIsRecordedUndoneAndRedone()
        {
            using var repo = new TempRepo();
            repo.Write("f", "a\nb\nc\n");
            repo.Commit();
            repo.Write("f", "a\nB\nc\n");
            repo.Git("add", "f");
            var diff = await LinePatchBuilderTests.DiffAsync(repo, "f", false);
            var sel = LinePatchBuilderTests.Pick(diff, "+B");
            var tmp = NewPatchPath();
            try
            {
                var patch = LinePatchBuilder.TryWrite(diff, "f", LinePatchBuilderTests.HunkOf(diff, sel[0]), sel, LineAction.Unstage, tmp);
                var args = LinePatchBuilder.ApplyArgs(LineAction.Unstage, diff, patch);
                IndexChangeAction recorded = null;
                Assert.True(await UndoRecorder.TrackIndexChangeAsync(repo.Path,
                    () => new SourceGit.Commands.Apply(repo.Path, tmp, true, "nowarn", args).ExecAsync(), a => recorded = a, "Unstage lines"));
                Assert.Equal("a\nc", repo.Git("show", ":f"));

                var ctx = new TestUndoContext(repo.Path);
                Assert.True(await recorded.UndoAsync(ctx));
                Assert.Equal("a\nB\nc", repo.Git("show", ":f"));
                Assert.True(await recorded.RedoAsync(ctx));
                Assert.Equal("a\nc", repo.Git("show", ":f"));
            }
            finally
            {
                File.Delete(tmp);
            }
        }

        [Fact]
        public async Task DiscardLinesIsUndoneAndRedoneWithTheSameApplyArgs()
        {
            using var repo = new TempRepo();
            repo.Write("f", "a\nx");
            repo.Commit();
            repo.Write("f", "a\ny"); // EOF case: needs --recount --inaccurate-eof on redo too
            var diff = await LinePatchBuilderTests.DiffAsync(repo, "f", true);
            var sel = LinePatchBuilderTests.Pick(diff, "-x");
            var tmp = NewPatchPath();
            try
            {
                var patch = LinePatchBuilder.TryWrite(diff, "f", LinePatchBuilderTests.HunkOf(diff, sel[0]), sel, LineAction.Discard, tmp);
                var args = LinePatchBuilder.ApplyArgs(LineAction.Discard, diff, patch);
                Assert.Contains("--inaccurate-eof", args);

                var action = await DiscardAction.CaptureHunkAsync(repo.Path, "Discard lines", "f", tmp, args);
                Assert.NotNull(action);
                Assert.True(await new SourceGit.Commands.Apply(repo.Path, tmp, true, "nowarn", args).ExecAsync());
                Assert.Equal("a\nx\ny", repo.Read("f"));

                var ctx = new TestUndoContext(repo.Path);
                Assert.True(await action.UndoAsync(ctx));
                Assert.Equal("a\ny", repo.Read("f"));
                Assert.True(await action.RedoAsync(ctx));
                Assert.Equal("a\nx\ny", repo.Read("f"));
                await action.ReleaseAsync(repo.Path);
            }
            finally
            {
                File.Delete(tmp);
            }
        }
    }
}
```

(Check `DiscardActionTests` for how actions are released at the end of a test, and mirror it. If `ReleaseAsync` has a different name there, use that one.)

- [x] **Step 2:** `dotnet test tests/SourceGit.Tests --filter "FullyQualifiedName~LineUndoTests"`. Expect a compile failure (no 5-argument `CaptureHunkAsync`).

- [x] **Step 3: `DiscardAction`**: add the parameter and the field, and use it in redo:

```csharp
        public static async Task<DiscardAction> CaptureHunkAsync(string repo, string name, string path, string patchFile, string applyArgs = "--reverse")
        {
            // ... unchanged body ...
            return snapshot == null ? null : new DiscardAction(name, snapshot) { _patch = patch, _applyArgs = applyArgs };
        }
```
In `RedoAsync`, replace `"--reverse"` in `new Commands.Apply(ctx.RepoPath, tmp, true, "nowarn", "--reverse")` with `_applyArgs`. Next to `_patch`, add the field `private string _applyArgs = "--reverse";`.

- [x] **Step 4: `UndoRecorder.TrackHunkDiscardAsync`**: add the optional parameter and pass it through:

```csharp
        public static async Task<bool> TrackHunkDiscardAsync(Repository repo, string name, string path, string patchFile, Func<Task<bool>> op, string redoApplyArgs = "--reverse")
        {
            var action = await DiscardAction.CaptureHunkAsync(repo.FullPath, name, path, patchFile, redoApplyArgs);
            // ... rest unchanged ...
```

- [x] **Step 5: `HunkUndo`**: add the three methods below the existing ones:

```csharp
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
```

- [x] **Step 6: Locale** (`en_US.axaml`). Insert alphabetically: after `Text.Undo.Name.DiscardHunk` add `<x:String x:Key="Text.Undo.Name.DiscardLines" xml:space="preserve">Discard lines</x:String>`; after `Text.Undo.Name.StageHunk` add `...StageLines` → `Stage lines`; after `Text.Undo.Name.UnstageHunk` add `...UnstageLines` → `Unstage lines`.
- [x] **Step 7:** `dotnet test tests/SourceGit.Tests --filter "FullyQualifiedName~LineUndoTests|FullyQualifiedName~DiscardActionTests|FullyQualifiedName~UndoRecorderTests"`. Expect all pass (the existing discard tests prove the default `--reverse` is unchanged).
- [x] **Step 8:** Commit: `git add -A src/ViewModels/Undo src/Resources/Locales/en_US.axaml tests/SourceGit.Tests/Undo/LineUndoTests.cs && git commit -m "ls: undo-recorded stage/unstage/discard lines"`.

---

### Task 3: `DiffLineSelection` — Tower's gutter gestures (pure)

**Files:**
- Create: `src/ViewModels/DiffLineSelection.cs`
- Test: `tests/SourceGit.Tests/ViewModels/DiffLineSelectionTests.cs`

**Interfaces:**
- Produces `ViewModels.DiffLineSelection`:
  - `DiffLineSelection(Models.TextDiff diff)`, `event Action Changed`, `bool IsEmpty`
  - `bool IsSelectable(int idx)`, `bool IsSelected(int idx)`, `int HunkOf(int idx)` (indicator index or −1), `List<int> SelectedInHunk(int hunk)` (ascending)
  - `void Press(int idx, bool shift)`, `void Drag(int idx)`, `void Release()`, `void ClearHunk(int hunk)`, `void Clear()`

Gesture rules (spec §1.1, Appendix A.6–A.8):
- Press on a non-selectable index: ignored.
- Press (no shift) on an unselected line selects it; mode = Select, anchor = that line, drag start = that line.
- Press (no shift) on a selected line deselects it; mode = Deselect, anchor cleared, drag start = that line.
- Shift+Press: anchor = the current anchor if it is in the same hunk, else the hunk's last selected line, else the hunk's first line. Select every selectable line between anchor and idx (keeping the rest). Mode = None. The anchor stays.
- Drag(idx): ignored if idx is not selectable. If mode is None, mode = (idx selected ? Deselect : Select) and drag start = idx. Ignored if idx is in another hunk than the drag start. Apply the mode to every selectable line in [min(start, idx), max(start, idx)] (additive: lines are never reverted when dragging back).
- Release: mode = None, drag start cleared.
- `Changed` fires after every call that changed the set.

- [x] **Step 1: Write the failing tests:**

```csharp
using System.Collections.Generic;
using SourceGit.Models;
using SourceGit.ViewModels;
using Xunit;

namespace SourceGit.Tests.ViewModels
{
    public class DiffLineSelectionTests
    {
        // rows: "@..." indicator, " x" context, "+x" added, "-x" deleted
        internal static TextDiff Make(params string[] rows)
        {
            var d = new TextDiff();
            foreach (var r in rows)
            {
                var type = r[0] switch
                {
                    '@' => TextDiffLineType.Indicator,
                    '+' => TextDiffLineType.Added,
                    '-' => TextDiffLineType.Deleted,
                    _ => TextDiffLineType.Normal,
                };
                d.Lines.Add(new TextDiffLine(type, r.Substring(1), System.Text.Encoding.UTF8.GetBytes(r.Substring(1)), 0, 0));
            }
            return d;
        }

        //                0                  1     2     3     4     5     6                  7     8
        private static readonly string[] Rows = { "@@ -1,4 +1,4 @@", " a", "-b", "+B", " c", "+d", "@@ -9,2 +9,3 @@", " e", "+f" };

        [Fact]
        public void ClickTogglesOnlyChangedLines()
        {
            var s = new DiffLineSelection(Make(Rows));
            var changes = 0;
            s.Changed += () => changes++;

            s.Press(1, false); s.Release();          // context: ignored
            s.Press(0, false); s.Release();          // indicator: ignored
            Assert.True(s.IsEmpty);
            Assert.Equal(0, changes);

            s.Press(2, false); s.Release();
            Assert.True(s.IsSelected(2));
            s.Press(2, false); s.Release();
            Assert.False(s.IsSelected(2));
            Assert.Equal(2, changes);
        }

        [Fact]
        public void DragSelectsOrDeselectsFromTheStartLineAndSkipsContext()
        {
            var s = new DiffLineSelection(Make(Rows));
            s.Press(2, false);
            s.Drag(3);
            s.Drag(4);                               // context under the pointer: ignored
            s.Drag(5);
            s.Release();
            Assert.Equal(new List<int> { 2, 3, 5 }, s.SelectedInHunk(0));

            s.Press(5, false);                        // starts on a selected line → deselect mode
            s.Drag(3);
            s.Release();
            Assert.Equal(new List<int> { 2 }, s.SelectedInHunk(0));
        }

        [Fact]
        public void DragNeverCrossesIntoAnotherHunk()
        {
            var s = new DiffLineSelection(Make(Rows));
            s.Press(5, false);
            s.Drag(8);
            s.Release();
            Assert.Equal(new List<int> { 5 }, s.SelectedInHunk(0));
            Assert.Empty(s.SelectedInHunk(6));
        }

        [Fact]
        public void ShiftClickExtendsFromTheAnchorOrTheLastSelectedLine()
        {
            var s = new DiffLineSelection(Make(Rows));
            s.Press(2, false); s.Release();
            s.Press(5, true); s.Release();
            Assert.Equal(new List<int> { 2, 3, 5 }, s.SelectedInHunk(0));

            var t = new DiffLineSelection(Make(Rows));
            t.Press(3, false); t.Release();
            t.Press(3, false); t.Release();           // deselect clears the anchor
            t.Press(2, false); t.Release();
            t.Press(2, false); t.Release();           // empty, no anchor
            t.Press(5, true); t.Release();            // falls back to the hunk start
            Assert.Equal(new List<int> { 2, 3, 5 }, t.SelectedInHunk(0));
        }

        [Fact]
        public void HunksAreIndependentAndClearable()
        {
            var s = new DiffLineSelection(Make(Rows));
            s.Press(3, false); s.Release();
            s.Press(8, false); s.Release();
            Assert.Equal(0, s.HunkOf(3));
            Assert.Equal(6, s.HunkOf(8));
            Assert.Equal(new List<int> { 3 }, s.SelectedInHunk(0));
            Assert.Equal(new List<int> { 8 }, s.SelectedInHunk(6));

            s.ClearHunk(0);
            Assert.Empty(s.SelectedInHunk(0));
            Assert.False(s.IsEmpty);
            s.Clear();
            Assert.True(s.IsEmpty);
        }
    }
}
```

- [x] **Step 2:** `dotnet test tests/SourceGit.Tests --filter "FullyQualifiedName~DiffLineSelectionTests"`. Expect a compile failure.

- [x] **Step 3: Implement** `src/ViewModels/DiffLineSelection.cs`:

```csharp
using System;
using System.Collections.Generic;

namespace SourceGit.ViewModels
{
    /// <summary>
    ///     Gutter line selection of one text diff: Tower's per-chunk line selection (line-staging spec §1.1).
    ///     Pure model; indexes are positions in <see cref="Models.TextDiff.Lines"/>.
    /// </summary>
    public class DiffLineSelection
    {
        public event Action Changed;

        public bool IsEmpty => _selected.Count == 0;

        public DiffLineSelection(Models.TextDiff diff)
        {
            _lines = diff.Lines;
        }

        public bool IsSelectable(int idx)
        {
            return idx >= 0 && idx < _lines.Count &&
                (_lines[idx].Type is Models.TextDiffLineType.Added or Models.TextDiffLineType.Deleted);
        }

        public bool IsSelected(int idx) => _selected.Contains(idx);

        public int HunkOf(int idx)
        {
            for (var i = Math.Min(idx, _lines.Count - 1); i >= 0; i--)
            {
                if (_lines[i].Type == Models.TextDiffLineType.Indicator)
                    return i;
            }

            return -1;
        }

        public List<int> SelectedInHunk(int hunk)
        {
            var result = new List<int>();
            if (hunk < 0)
                return result;

            for (var i = hunk + 1; i < _lines.Count && _lines[i].Type != Models.TextDiffLineType.Indicator; i++)
            {
                if (_selected.Contains(i))
                    result.Add(i);
            }

            return result;
        }

        public void Press(int idx, bool shift)
        {
            if (!IsSelectable(idx))
                return;

            if (shift)
            {
                var hunk = HunkOf(idx);
                var anchor = _anchor >= 0 && HunkOf(_anchor) == hunk ? _anchor : -1;
                if (anchor < 0)
                {
                    var picked = SelectedInHunk(hunk);
                    anchor = picked.Count > 0 ? picked[^1] : hunk + 1;
                }

                _anchor = anchor;
                _mode = Mode.None;
                _dragStart = -1;
                Apply(Math.Min(anchor, idx), Math.Max(anchor, idx), true);
                return;
            }

            if (_selected.Contains(idx))
            {
                _mode = Mode.Deselect;
                _anchor = -1;
            }
            else
            {
                _mode = Mode.Select;
                _anchor = idx;
            }

            _dragStart = idx;
            Apply(idx, idx, _mode == Mode.Select);
        }

        public void Drag(int idx)
        {
            if (!IsSelectable(idx))
                return;

            if (_mode == Mode.None)
            {
                _mode = _selected.Contains(idx) ? Mode.Deselect : Mode.Select;
                _dragStart = idx;
            }

            if (_dragStart < 0 || HunkOf(idx) != HunkOf(_dragStart))
                return;

            Apply(Math.Min(_dragStart, idx), Math.Max(_dragStart, idx), _mode == Mode.Select);
        }

        public void Release()
        {
            _mode = Mode.None;
            _dragStart = -1;
        }

        public void ClearHunk(int hunk)
        {
            var changed = false;
            foreach (var idx in SelectedInHunk(hunk))
                changed |= _selected.Remove(idx);

            if (changed)
                Changed?.Invoke();
        }

        public void Clear()
        {
            if (_selected.Count == 0)
                return;

            _selected.Clear();
            _anchor = -1;
            Changed?.Invoke();
        }

        private void Apply(int from, int to, bool select)
        {
            var changed = false;
            for (var i = from; i <= to; i++)
            {
                if (!IsSelectable(i))
                    continue;

                changed |= select ? _selected.Add(i) : _selected.Remove(i);
            }

            if (changed)
                Changed?.Invoke();
        }

        private enum Mode
        {
            None,
            Select,
            Deselect,
        }

        private readonly List<Models.TextDiffLine> _lines;
        private readonly HashSet<int> _selected = [];
        private Mode _mode = Mode.None;
        private int _anchor = -1;
        private int _dragStart = -1;
    }
}
```

- [x] **Step 4:** `dotnet test tests/SourceGit.Tests --filter "FullyQualifiedName~DiffLineSelectionTests"`. Expect all pass.
- [x] **Step 5:** Commit: `git add src/ViewModels/DiffLineSelection.cs tests/SourceGit.Tests/ViewModels/DiffLineSelectionTests.cs && git commit -m "ls: DiffLineSelection with Tower gutter gestures"`.

---

### Task 4: Wire the selection into `TextDiffContext` and `TextDiffSelectedChunk`

**Files:**
- Modify: `src/ViewModels/TextDiffContext.cs` (record at lines 8-25; `TextDiffContext` members; both subclass constructors)
- Test: `tests/SourceGit.Tests/ViewModels/TextDiffContextLineSelectionTests.cs`

**Interfaces:**
- Consumes: `DiffLineSelection` (Task 3), `DiffLineSelectionTests.Make` (Task 3, internal static).
- Produces:
  - `TextDiffSelectedChunk.LineIndexes : IReadOnlyList<int>` (init; null = block/text-range mode) and `TextDiffSelectedChunk.Hunk : int` (init; −1 default). `IsChanged` also compares `LineIndexes` element-wise.
  - `TextDiffContext.LineSelection : DiffLineSelection` (null when not allowed)
  - `virtual int TextDiffContext.CombinedOfRow(int row, bool isOldSide)` (combined: `row` if in range else −1)
  - `virtual int TextDiffContext.RowOfCombined(int idx)` (combined: `idx`)
  - `TwoSideTextDiff` overrides both (reference maps; filler rows → −1)
  - `SwitchMode()` carries the same `LineSelection` object over; a new diff (reload) gets a fresh one.

- [x] **Step 1: Write the failing tests:**

```csharp
using System.Collections.Generic;
using SourceGit.Models;
using SourceGit.ViewModels;
using Xunit;

namespace SourceGit.Tests.ViewModels
{
    public class TextDiffContextLineSelectionTests
    {
        private static DiffOption Local(bool unstaged) =>
            new DiffOption(new Change { Path = "f", WorkTree = unstaged ? ChangeState.Modified : ChangeState.None, Index = unstaged ? ChangeState.None : ChangeState.Modified }, unstaged);

        //                                   0                   1     2     3     4
        private static TextDiff Diff() => DiffLineSelectionTests.Make("@@ -1,3 +1,3 @@", " a", "-b", "+B", " c");

        [Fact]
        public void OnlyWorkingCopyDiffsExceptStagedDeletionsGetASelection()
        {
            Assert.NotNull(new CombinedTextDiff(Local(true), Diff()).LineSelection);
            Assert.NotNull(new CombinedTextDiff(Local(false), Diff()).LineSelection);
            Assert.Null(new CombinedTextDiff(new DiffOption("HEAD~1", "HEAD", new Change { Path = "f" }), Diff()).LineSelection);

            var deletion = Diff();
            deletion.OldMode = 100644;
            deletion.NewMode = 0;
            Assert.Null(new CombinedTextDiff(Local(false), deletion).LineSelection);
            Assert.NotNull(new CombinedTextDiff(Local(true), deletion).LineSelection); // unstaged deletion is fine
        }

        [Fact]
        public void SwitchModeKeepsTheSelectionAndANewDiffDoesNot()
        {
            var option = Local(true);
            var data = Diff();
            var combined = new CombinedTextDiff(option, data);
            combined.LineSelection.Press(3, false);
            combined.LineSelection.Release();

            var twoSides = combined.SwitchMode();
            Assert.Same(combined.LineSelection, twoSides.LineSelection);
            Assert.True(twoSides.LineSelection.IsSelected(3));

            var reloaded = new CombinedTextDiff(option, Diff(), combined);
            Assert.NotSame(combined.LineSelection, reloaded.LineSelection);
            Assert.True(reloaded.LineSelection.IsEmpty);
        }

        [Fact]
        public void SideBySideRowsMapToCombinedIndexes()
        {
            var two = new TwoSideTextDiff(Local(true), Diff());
            // Old: @ a b c   New: @ a B c   (same rows)
            Assert.Equal(2, two.CombinedOfRow(2, true));
            Assert.Equal(3, two.CombinedOfRow(2, false));
            Assert.Equal(4, two.CombinedOfRow(3, true));
            Assert.Equal(-1, two.CombinedOfRow(9, true));
            Assert.Equal(2, two.RowOfCombined(2));
            Assert.Equal(2, two.RowOfCombined(3));
            Assert.Equal(3, two.RowOfCombined(4));

            var combined = new CombinedTextDiff(Local(true), Diff());
            Assert.Equal(3, combined.CombinedOfRow(3, true));
            Assert.Equal(-1, combined.CombinedOfRow(5, false));
            Assert.Equal(3, combined.RowOfCombined(3));
        }

        [Fact]
        public void ChunkChangeDetectionSeesLineIndexes()
        {
            var a = new TextDiffSelectedChunk(0, 10, 2, 3, true, false) { LineIndexes = new List<int> { 2, 3 }, Hunk = 0 };
            var same = new TextDiffSelectedChunk(0, 10, 2, 3, true, false) { LineIndexes = new List<int> { 2, 3 }, Hunk = 0 };
            var fewer = new TextDiffSelectedChunk(0, 10, 2, 3, true, false) { LineIndexes = new List<int> { 3 }, Hunk = 0 };
            var block = new TextDiffSelectedChunk(0, 10, 2, 3, true, false);
            Assert.False(TextDiffSelectedChunk.IsChanged(a, same));
            Assert.True(TextDiffSelectedChunk.IsChanged(a, fewer));
            Assert.True(TextDiffSelectedChunk.IsChanged(a, block));
            Assert.Equal(-1, block.Hunk);
        }
    }
}
```

- [x] **Step 2:** `dotnet test tests/SourceGit.Tests --filter "FullyQualifiedName~TextDiffContextLineSelectionTests"`. Expect a compile failure.

- [x] **Step 3: `TextDiffSelectedChunk`**: add inside the record (keep the positional parameters as they are):

```csharp
        /// <summary>Gutter-selected lines (indexes into TextDiff.Lines) the popup acts on; null = block / text-range mode.</summary>
        public IReadOnlyList<int> LineIndexes { get; init; } = null;

        /// <summary>Index of the hunk's "@@" line when <see cref="LineIndexes"/> is set; -1 otherwise.</summary>
        public int Hunk { get; init; } = -1;
```
At the end of the `IsChanged` return expression add `|| !SameLines(oldValue.LineIndexes, newValue.LineIndexes)`, and add:

```csharp
        private static bool SameLines(IReadOnlyList<int> a, IReadOnlyList<int> b)
        {
            if (a == null || b == null)
                return a == null && b == null;
            if (a.Count != b.Count)
                return false;
            for (var i = 0; i < a.Count; i++)
            {
                if (a[i] != b[i])
                    return false;
            }

            return true;
        }
```

- [x] **Step 4: `TextDiffContext`**: add members:

```csharp
        public DiffLineSelection LineSelection => _lineSelection;

        /// <summary>Maps a presenter row to its index in Data.Lines (-1 for filler rows / out of range).</summary>
        public virtual int CombinedOfRow(int row, bool isOldSide)
        {
            return row >= 0 && row < _data.Lines.Count ? row : -1;
        }

        /// <summary>Maps an index in Data.Lines to its presenter row.</summary>
        public virtual int RowOfCombined(int idx)
        {
            return idx;
        }

        protected void InitLineSelection(TextDiffContext prev)
        {
            if (prev != null && ReferenceEquals(prev._data, _data) && ReferenceEquals(prev._option, _option))
            {
                _lineSelection = prev._lineSelection;
                return;
            }

            var stagedDeletion = !_option.IsUnstaged && _data.OldMode != 0 && _data.NewMode == 0;
            if (_option.IsLocalChange && !stagedDeletion)
                _lineSelection = new DiffLineSelection(_data);
        }
```
and the field `private DiffLineSelection _lineSelection = null;` next to `_selectedChunk`.

- [x] **Step 5: Constructors**: in `CombinedTextDiff(...)` add `InitLineSelection(previous);` after `TryKeepPrevState(previous, _data.Lines);`. In `TwoSideTextDiff(...)`, after the final `FillEmptyLines();` (before `TryKeepPrevState`), build the maps, then call `InitLineSelection(previous);` after `TryKeepPrevState(previous, Old);`:

```csharp
            for (var i = 0; i < diff.Lines.Count; i++)
                _combinedOf[diff.Lines[i]] = i;
            for (var i = 0; i < Old.Count; i++)
            {
                if (Old[i].Type != Models.TextDiffLineType.None)
                    _rowOf.TryAdd(Old[i], i);
            }
            for (var i = 0; i < New.Count; i++)
            {
                if (New[i].Type != Models.TextDiffLineType.None)
                    _rowOf.TryAdd(New[i], i);
            }
```
Add the overrides and fields to `TwoSideTextDiff`:

```csharp
        public override int CombinedOfRow(int row, bool isOldSide)
        {
            var side = isOldSide ? Old : New;
            if (row < 0 || row >= side.Count)
                return -1;
            return _combinedOf.TryGetValue(side[row], out var idx) ? idx : -1;
        }

        public override int RowOfCombined(int idx)
        {
            if (idx < 0 || idx >= _data.Lines.Count)
                return -1;
            return _rowOf.TryGetValue(_data.Lines[idx], out var row) ? row : -1;
        }

        private readonly Dictionary<Models.TextDiffLine, int> _combinedOf = new(ReferenceEqualityComparer.Instance);
        private readonly Dictionary<Models.TextDiffLine, int> _rowOf = new(ReferenceEqualityComparer.Instance);
```

- [x] **Step 6:** `dotnet test tests/SourceGit.Tests --filter "FullyQualifiedName~TextDiffContextLineSelectionTests|FullyQualifiedName~DiffLineSelectionTests"`. Expect all pass.
- [x] **Step 7:** Commit: `git add src/ViewModels/TextDiffContext.cs tests/SourceGit.Tests/ViewModels/TextDiffContextLineSelectionTests.cs && git commit -m "ls: line selection on TextDiffContext, side-by-side row mapping"`.

---

### Task 5: Gutter gestures, hand cursor and selected-line highlight (views)

**Files:**
- Modify: `src/Views/TextDiffView.axaml.cs`: `ThemedTextDiffPresenter` (helpers, selection subscription), `LineNumberMargin` (pointer + highlight), `LineBackgroundRenderer.Draw` (highlight)

**Interfaces:**
- Consumes: `TextDiffContext.LineSelection/CombinedOfRow` (Task 4), `DiffLineSelection.Press/Drag/Release/IsSelectable/IsSelected/Changed` (Task 3).
- Produces on `ThemedTextDiffPresenter` (used by Task 6):
  - `internal int CombinedIndexAtVisualTop(double visualTop)`
  - `internal bool IsRowLineSelected(int row)`
  - `internal IBrush SelectedLineBrush`
  - `internal void RefreshSelectedChunkAt(double visualTop)` (calls the virtual `UpdateSelectedChunk`)

No unit tests: there is no UI test harness. Verify with a Debug build and the operator's QA (Task 8).

- [ ] **Step 1: Presenter helpers.** Add to `ThemedTextDiffPresenter`:

```csharp
        internal IBrush SelectedLineBrush =>
            new SolidColorBrush(this.FindResource("SystemAccentColor") is Color c ? c : Colors.DodgerBlue, 0.3);

        internal int CombinedIndexAtVisualTop(double visualTop)
        {
            if (DataContext is not ViewModels.TextDiffContext ctx)
                return -1;

            var view = TextArea.TextView;
            if (!view.VisualLinesValid)
                return -1;

            var line = view.GetVisualLineFromVisualTop(visualTop);
            if (line == null || line.IsDisposed || line.FirstDocumentLine == null || line.FirstDocumentLine.IsDeleted)
                return -1;

            return ctx.CombinedOfRow(line.FirstDocumentLine.LineNumber - 1, IsOld);
        }

        internal bool IsRowLineSelected(int row)
        {
            return DataContext is ViewModels.TextDiffContext { LineSelection: { } sel } ctx && sel.IsSelected(ctx.CombinedOfRow(row, IsOld));
        }

        internal void RefreshSelectedChunkAt(double visualTop)
        {
            UpdateSelectedChunk(visualTop);
        }

        private void OnLineSelectionChanged()
        {
            TextArea.TextView.InvalidateLayer(KnownLayer.Background);
            foreach (var margin in TextArea.LeftMargins)
                margin.InvalidateVisual();
        }

        private ViewModels.DiffLineSelection _observedSelection = null;
```
`CombinedTextDiffPresenter.IsOld` is false, and the combined `CombinedOfRow` ignores the side, so one helper serves both presenters.

- [ ] **Step 2: Subscribe.** At the very top of `ThemedTextDiffPresenter.OnDataContextChanged`, right after `base.OnDataContextChanged(e);` and before its early returns:

```csharp
            if (_observedSelection != null)
                _observedSelection.Changed -= OnLineSelectionChanged;
            _observedSelection = (DataContext as ViewModels.TextDiffContext)?.LineSelection;
            if (_observedSelection != null)
                _observedSelection.Changed += OnLineSelectionChanged;
```
In `OnUnloaded`, after `base.OnUnloaded(e);`, add `if (_observedSelection != null) { _observedSelection.Changed -= OnLineSelectionChanged; _observedSelection = null; }` (expanded to the repository's brace style).

- [ ] **Step 3: Highlight in the text area.** In `LineBackgroundRenderer.Draw`, inside the `foreach`, right after `endY` is computed and before `var bg = ...`, add:

```csharp
                    if (_presenter.IsRowLineSelected(index - 1))
                        drawingContext.DrawRectangle(_presenter.SelectedLineBrush, null, new Rect(0, startY, width, endY - startY));
```

- [ ] **Step 4: Gutter highlight + hit-testability.** In `LineNumberMargin.Render`, first draw a transparent background so the whole margin receives pointer events (an undrawn area is not hit-testable in Avalonia):

```csharp
                context.DrawRectangle(Brushes.Transparent, null, new Rect(Bounds.Size));
```
Inside its `foreach`, before `context.DrawText(...)` (and before the `IsNullOrEmpty(lineNumber)` `continue`, so filler-free selected rows are tinted too), add:

```csharp
                        if (presenter.IsRowLineSelected(index - 1))
                        {
                            var top = line.GetTextLineVisualYPosition(line.TextLines[0], VisualYPosition.LineTop) - view.VerticalOffset;
                            var bottom = line.GetTextLineVisualYPosition(line.TextLines[^1], VisualYPosition.LineBottom) - view.VerticalOffset;
                            context.DrawRectangle(presenter.SelectedLineBrush, null, new Rect(0, top, Bounds.Width, bottom - top));
                        }
```

- [ ] **Step 5: Gutter pointer handling.** Add to `LineNumberMargin`:

```csharp
            protected override void OnPointerPressed(PointerPressedEventArgs e)
            {
                base.OnPointerPressed(e);

                var presenter = this.FindAncestorOfType<ThemedTextDiffPresenter>();
                if (presenter?.DataContext is not ViewModels.TextDiffContext { LineSelection: { } sel } || TextView == null)
                    return;
                if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
                    return;

                var idx = presenter.CombinedIndexAtVisualTop(e.GetPosition(TextView).Y + TextView.VerticalOffset);
                if (!sel.IsSelectable(idx))
                    return;

                presenter.TextArea.ClearSelection(); // gutter selection replaces a text selection (spec §1.6)
                sel.Press(idx, e.KeyModifiers.HasFlag(KeyModifiers.Shift));
                e.Pointer.Capture(this);
                _dragging = true;
                e.Handled = true;
            }

            protected override void OnPointerMoved(PointerEventArgs e)
            {
                base.OnPointerMoved(e);

                var presenter = this.FindAncestorOfType<ThemedTextDiffPresenter>();
                if (presenter?.DataContext is not ViewModels.TextDiffContext { LineSelection: { } sel } || TextView == null)
                {
                    Cursor = null;
                    return;
                }

                var idx = presenter.CombinedIndexAtVisualTop(e.GetPosition(TextView).Y + TextView.VerticalOffset);
                _handCursor ??= new Cursor(StandardCursorType.Hand);
                Cursor = sel.IsSelectable(idx) ? _handCursor : null;
                if (_dragging)
                    sel.Drag(idx);
            }

            protected override void OnPointerReleased(PointerReleasedEventArgs e)
            {
                base.OnPointerReleased(e);
                if (!_dragging)
                    return;

                _dragging = false;
                e.Pointer.Capture(null);
                var presenter = this.FindAncestorOfType<ThemedTextDiffPresenter>();
                if (presenter?.DataContext is ViewModels.TextDiffContext { LineSelection: { } sel } && TextView != null)
                {
                    sel.Release();
                    presenter.RefreshSelectedChunkAt(e.GetPosition(TextView).Y + TextView.VerticalOffset);
                }

                e.Handled = true;
            }

            protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
            {
                base.OnPointerCaptureLost(e);
                if (!_dragging)
                    return;

                _dragging = false;
                if (this.FindAncestorOfType<ThemedTextDiffPresenter>()?.DataContext is ViewModels.TextDiffContext { LineSelection: { } sel })
                    sel.Release();
            }

            private static Cursor _handCursor;
            private bool _dragging;
```

- [ ] **Step 6:** `dotnet build src/SourceGit.csproj -c Debug 2>&1 | tail -3`. Expect `0 Error(s)`. Then run `dotnet test tests/SourceGit.Tests --filter "FullyQualifiedName~DiffLineSelectionTests|FullyQualifiedName~TextDiffContextLineSelectionTests"` (must stay green).
- [ ] **Step 7:** Commit: `git add src/Views/TextDiffView.axaml.cs && git commit -m "ls: gutter line selection gestures and highlight"`.

---

### Task 6: Popup line mode — Stage / Unstage / Discard Line(s)

**Files:**
- Modify: `src/Views/TextDiffView.axaml.cs`: `ThemedTextDiffPresenter` (new `TrySetLineSelectionChunk`), `CombinedTextDiffPresenter.UpdateSelectedChunk`, `SingleSideTextDiffPresenter.UpdateSelectedChunk`, `TextDiffView` (`OnPropertyChanged`, `OnStageChunk`, `OnUnstageChunk`, `OnDiscardChunk`, new helpers)
- Modify: `src/Resources/Locales/en_US.axaml` (`Text.Hunk.*` block, ~line 581)

**Interfaces:**
- Consumes: Task 1 (`LinePatchBuilder`, `LineAction`), Task 2 (`HunkUndo.*LinesAsync`), Task 4 (`TextDiffSelectedChunk.LineIndexes/Hunk`, `LineSelection`, `RowOfCombined`, `CombinedOfRow`), Task 5 (`RefreshSelectedChunkAt`).
- Produces: locale keys `Text.Hunk.DiscardLine` "Discard Line", `Text.Hunk.DiscardLines` "Discard Lines", `Text.Hunk.StageLine` "Stage Line", `Text.Hunk.StageLines` "Stage Lines", `Text.Hunk.UnstageLine` "Unstage Line", `Text.Hunk.UnstageLines` "Unstage Lines".

- [ ] **Step 1: Locale.** Insert alphabetically in the `Text.Hunk.*` block:

```xml
  <x:String x:Key="Text.Hunk.Discard" xml:space="preserve">Discard</x:String>
  <x:String x:Key="Text.Hunk.DiscardLine" xml:space="preserve">Discard Line</x:String>
  <x:String x:Key="Text.Hunk.DiscardLines" xml:space="preserve">Discard Lines</x:String>
  <x:String x:Key="Text.Hunk.Stage" xml:space="preserve">Stage</x:String>
  <x:String x:Key="Text.Hunk.StageLine" xml:space="preserve">Stage Line</x:String>
  <x:String x:Key="Text.Hunk.StageLines" xml:space="preserve">Stage Lines</x:String>
  <x:String x:Key="Text.Hunk.Unstage" xml:space="preserve">Unstage</x:String>
  <x:String x:Key="Text.Hunk.UnstageLine" xml:space="preserve">Unstage Line</x:String>
  <x:String x:Key="Text.Hunk.UnstageLines" xml:space="preserve">Unstage Lines</x:String>
```

- [ ] **Step 2: Hover rule** (spec §1.2, §1.6 precedence). Add to `ThemedTextDiffPresenter`:

```csharp
        /// <summary>
        ///     When the hunk under <paramref name="visualTop"/> has gutter-selected lines, shows the popup in line mode
        ///     for them and returns true; otherwise returns false and the caller keeps its text-range / block logic.
        /// </summary>
        protected bool TrySetLineSelectionChunk(double visualTop)
        {
            if (DataContext is not ViewModels.TextDiffContext { LineSelection: { IsEmpty: false } sel } ctx)
                return false;

            var view = TextArea.TextView;
            if (!view.VisualLinesValid)
                return false;

            var visual = view.GetVisualLineFromVisualTop(visualTop);
            if (visual == null || visual.IsDisposed || visual.FirstDocumentLine == null || visual.FirstDocumentLine.IsDeleted)
                return false;

            var row = visual.FirstDocumentLine.LineNumber - 1;
            var idx = ctx.CombinedOfRow(row, IsOld);
            if (idx < 0)
                idx = ctx.CombinedOfRow(row, !IsOld); // filler row in side-by-side: use the other pane's line
            if (idx < 0)
                return false;

            var hunk = sel.HunkOf(idx);
            var picked = sel.SelectedInHunk(hunk);
            if (picked.Count == 0)
                return false;

            var startLine = view.GetVisualLine(ctx.RowOfCombined(picked[0]) + 1);
            var endLine = view.GetVisualLine(ctx.RowOfCombined(picked[^1]) + 1);
            var top = startLine != null ?
                startLine.GetTextLineVisualYPosition(startLine.TextLines[0], VisualYPosition.LineTop) - view.VerticalOffset :
                0;
            var bottom = endLine != null ?
                endLine.GetTextLineVisualYPosition(endLine.TextLines[^1], VisualYPosition.LineBottom) - view.VerticalOffset :
                view.Bounds.Height;

            TrySetChunk(new ViewModels.TextDiffSelectedChunk(top, bottom - top, picked[0], picked[^1], !ctx.IsSideBySide(), IsOld)
            {
                LineIndexes = picked,
                Hunk = hunk,
            });
            return true;
        }
```
In **both** `CombinedTextDiffPresenter.UpdateSelectedChunk` and `SingleSideTextDiffPresenter.UpdateSelectedChunk`, right after the `if (!view.VisualLinesValid) return;` guard, add:

```csharp
            if (TrySetLineSelectionChunk(y))
                return;
```

- [ ] **Step 3: Popup labels.** Add `using Avalonia.Controls.Documents;` to the file. In `TextDiffView.OnPropertyChanged`, inside `if (SelectedChunk is { } chunk)`, after the hotkeys are set, add:

```csharp
                    var n = chunk.LineIndexes?.Count ?? 0;
                    SetButtonLabel(BtnStageChunk, n == 0 ? "Hunk.Stage" : n == 1 ? "Hunk.StageLine" : "Hunk.StageLines");
                    SetButtonLabel(BtnUnstageChunk, n == 0 ? "Hunk.Unstage" : n == 1 ? "Hunk.UnstageLine" : "Hunk.UnstageLines");
                    SetButtonLabel(BtnDiscardChunk, n == 0 ? "Hunk.Discard" : n == 1 ? "Hunk.DiscardLine" : "Hunk.DiscardLines");
```
and add to `TextDiffView`:

```csharp
        // The first Run of each popup button holds its label (the second is a space, the third the hotkey hint).
        private static void SetButtonLabel(Button button, string key)
        {
            if (button.Content is TextBlock { Inlines: { Count: > 0 } inlines } && inlines[0] is Run run)
                run.Text = App.Text(key);
        }
```

- [ ] **Step 4: Line actions.** Add to `TextDiffView`:

```csharp
        private async Task ApplyLinesAsync(ViewModels.TextDiffContext vm, Models.TextDiff diff, Models.DiffOption option,
            ViewModels.TextDiffSelectedChunk chunk, Models.LineAction action)
        {
            if (this.FindAncestorOfType<Repository>()?.DataContext is not ViewModels.Repository repo)
                return;

            var tmpFile = Path.GetTempFileName();
            try
            {
                var patch = Models.LinePatchBuilder.TryWrite(diff, option.Path, chunk.Hunk, chunk.LineIndexes, action, tmpFile);
                if (patch == null)
                    return;

                var args = Models.LinePatchBuilder.ApplyArgs(action, diff, patch);
                bool ok;
                using (repo.LockWatcher())
                {
                    ok = action switch
                    {
                        Models.LineAction.Stage => await ViewModels.Undo.HunkUndo.StageLinesAsync(repo, tmpFile, args),
                        Models.LineAction.Unstage => await ViewModels.Undo.HunkUndo.UnstageLinesAsync(repo, tmpFile, args),
                        _ => await ViewModels.Undo.HunkUndo.DiscardLinesAsync(repo, option.Path, tmpFile, args),
                    };
                }

                if (ok)
                    vm.LineSelection?.ClearHunk(chunk.Hunk); // Tower clears the chunk's selection after the action
                vm.BlockNavigation.UpdateByChunk(chunk);
                repo.MarkWorkingCopyDirtyManually();
            }
            finally
            {
                File.Delete(tmpFile);
            }
        }
```
In `OnStageChunk`, right after the `if (!option.IsLocalChange || !option.IsUnstaged) return;` guard, add:

```csharp
            if (chunk.LineIndexes is { Count: > 0 })
            {
                await ApplyLinesAsync(vm, diff, option, chunk, Models.LineAction.Stage);
                return;
            }
```
Add the same block to `OnUnstageChunk` with `Models.LineAction.Unstage` (after its `option.IsUnstaged` guard) and to `OnDiscardChunk` with `Models.LineAction.Discard` (after its guard). The block paths below stay unchanged.

- [ ] **Step 5:** `dotnet build src/SourceGit.csproj -c Debug 2>&1 | tail -3`. Expect `0 Error(s)`. Then run `dotnet test tests/SourceGit.Tests --filter "FullyQualifiedName~LinePatchBuilderTests|FullyQualifiedName~LineUndoTests|FullyQualifiedName~DiffLineSelectionTests|FullyQualifiedName~TextDiffContextLineSelectionTests"`. Expect all pass.
- [ ] **Step 6: Smoke run (implementor, 2 minutes).** `dotnet run --project src/SourceGit.csproj -c Debug` on a scratch repository with a modified file. Click a `+` line number: the line is tinted, hovering its hunk shows "Stage Line", ⌘S / Ctrl+S stages it, and the file's staged diff shows only that line. Report what you saw; the full QA is Task 8.
- [ ] **Step 7:** Commit: `git add src/Views/TextDiffView.axaml.cs src/Resources/Locales/en_US.axaml && git commit -m "ls: popup line mode — stage/unstage/discard selected lines"`.

---

### Task 7 (WORKHORSE): Full gate

**Files:** none changed.

- [ ] **Step 1:** `cd /Users/yan.valuyskiy/Temp/sourcegit && git status --short && git log --oneline -8`. Confirm that no other worker is building or testing in this worktree.
- [ ] **Step 2:** `dotnet build-server shutdown; dotnet build src/SourceGit.csproj -c Release 2>&1 | tail -5`. Expect 0 errors and exactly the Task 0 warning count (2 × upstream NU1903, i.e. AOT-clean). Any new warning (in particular IL2026/IL3050 trim/AOT warnings) fails the gate.
- [ ] **Step 3:** `dotnet test tests/SourceGit.Tests 2>&1 | tail -5`. Expect 0 failures; report the pass count (Task 0 count + 35 LS tests: 23 builder cases, 3 undo, 5 selection, 4 context → expect 267 if Task 0 was 232).
- [ ] **Step 4:** `dotnet format src/SourceGit.csproj --verify-no-changes; echo $?; dotnet format tests/SourceGit.Tests/SourceGit.Tests.csproj --verify-no-changes; echo $?`. Expect `0` and `0`.
- [ ] **Step 5:** `git status --short`. It must be clean except the coordinator's files (`.mcp.json`, `docs/superpowers/MASTER_PLAN.md`).
- [ ] **Step 6:** Report the commit sha, the build/test counts, both format exit codes and any failure log (last 40 lines) to the coordinator. No commit.

---

### Task 8 (OPERATOR): Manual QA on a built app

Build: `dotnet run --project src/SourceGit.csproj -c Release` on a scratch repository (never on real work). Use a file with two hunks, each with several added and removed lines.

- [ ] Unstaged diff, unified view: the hand cursor appears only over the line numbers of `+`/`−` lines, never over context or `@@` lines.
- [ ] Click a `+` line number → tinted; click again → untinted. Drag from an unselected line over several lines → all changed lines tinted, context skipped. Drag starting on a tinted line → untints. Shift+click → extends from the last clicked line.
- [ ] Hover that hunk: the popup spans the selected lines and reads "Stage Line" (1) / "Stage Lines" (2+) and "Discard Line(s)". Hover the *other* hunk (no selection): the popup shows the usual block with "Stage" / "Discard".
- [ ] Stage Lines → only those lines appear in the staged diff, the rest stay unstaged, and the selection is gone. ⌘Z → staged diff back as before ("Undo: Stage lines"). ⇧⌘Z → staged again.
- [ ] Staged diff: select lines → "Unstage Line(s)" → only those lines leave the index. ⌘Z / ⇧⌘Z work ("Unstage lines").
- [ ] Unstaged diff: select lines → "Discard Lines" → only those lines revert in the file; ⌘Z restores them ("Undo: Discard lines"); ⇧⌘Z discards them again.
- [ ] Select only the `+` half of a modified line (`−old` / `+new`) and stage it: the index holds both lines (Tower line semantics).
- [ ] File without a trailing newline: change its last line, stage only the `+` line, then only the `−` line (fresh file each time). The staged result matches what you selected, and the file is never corrupted.
- [ ] Side-by-side view: removed lines are selectable on the left and added lines on the right; both count for one hunk; staging works; switching to unified keeps the selection.
- [ ] Untracked file: select two lines → Stage Lines → only those two lines are staged.
- [ ] A staged deleted file: the gutter is not selectable and the popup works as before.
- [ ] Commit/stash/compare diffs: no hand cursor, no selection.
- [ ] Text selection (drag over text, no gutter selection) still stages the selected text range as before. Clicking the gutter clears the text selection.
- [ ] ⌘S / ⌘U / ⌘D act on the selected lines while the popup is in line mode.
- [ ] Report pass/fail per row to the coordinator.
