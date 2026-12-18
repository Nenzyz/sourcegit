# Line-level staging (LS) — design

**Status:** approved by the operator 2026-12-18 ("line stage/unstage pls"): veto 2–5 kept as written. Veto 1 was first resolved to exclude discard-lines, then the operator changed it the same day: **discard selected lines is INCLUDED** (Tower parity). Branch `feature/line-staging` (from `feature/undo-p2`).
**Operator request:** "we need to enable staging per lines, like Tower does, in unstaged line goes to staged and in staged lines goes to unstaged, when not selected acts as a regular block based".
**Rule:** Tower parity wherever Tower answers the question (Appendix A has the evidence). Choices Tower cannot answer, because SourceGit's diff view is built differently, are marked **(impl. decision)**.

## 1. What the user sees

### 1.1 Selecting lines (Tower: line-number gutter)
- In a **working-copy diff** (an unstaged or a staged file), the line-number gutter is a line selector. Over a changed line (added or removed) the cursor becomes a pointing hand. Over context lines, hunk headers and filler rows it stays normal, and those lines cannot be selected (A.7, A.8).
- **Click** an unselected changed line to select it; that line becomes the anchor. **Click** a selected line to deselect it; the anchor is cleared (A.6).
- **Drag**: the line where the drag starts decides the mode. If it was unselected, the drag *selects*; if it was selected, the drag *deselects*. Every changed line between the start line and the pointer gets that mode. Context lines in the range are skipped (A.6, A.8). When the pointer moves back, lines that leave the start..pointer range return to their pre-drag state **(impl. decision: Tower's shrink behaviour is undetermined in the evidence)**.
- **Shift+click** selects every changed line from the anchor to the clicked line and keeps the existing selection. With no anchor, the last selected line is used, or the first line of the hunk if there is none (A.6).
- Selected lines get a highlight across the gutter and the text (accent colour, the same tint as the current hunk highlight) **(impl. decision: colour)**.
- The selection is **per hunk**, as in Tower, where each chunk has its own selection (A.5, A.9). Several hunks can hold selections at the same time. Each hunk's button acts only on its own selection.
- No selection is possible in commit/stash/compare diffs (Tower: only editable diffs are selectable, A.10).

### 1.2 Staging / unstaging (Tower: chunk header button)
SourceGit shows hunk actions in a floating popup over the hovered block, not in a fixed chunk header. The popup keeps its place and behaviour, with one change:
- When the hovered hunk **has selected lines**, the popup acts on that hunk's selected lines. Its highlight rectangle spans the hunk's first to last selected line, and the button labels follow Tower (A.4):
  - unstaged diff: **Stage Line** (1 line) / **Stage Lines** (2 or more), and **Discard Line** / **Discard Lines**
  - staged diff: **Unstage Line** / **Unstage Lines**
- When the hovered hunk has **no** selected lines, everything stays exactly as today: block highlight, "Stage" / "Unstage" / "Discard", same patch, same hotkeys. This is the operator's "when not selected acts as a regular block based" and Tower's fallback (A.1).
- The ⌘S / ⌘U hotkeys (Ctrl on Windows/Linux) act on whatever the popup acts on.
- After a line stage/unstage the hunk's selection is cleared (A.1). The diff reloads, as it does after a hunk stage.
- Applying a partial patch never changes the working-tree file. Staging lines changes only the index; unstaging lines changes only the index (A.2, A.3).

### 1.3 Which lines move
- **Stage (unstaged diff):** a selected `+` line is added to the index. A selected `−` line is removed from the index. An unselected `+` line stays unstaged. An unselected `−` line stays in the index (it becomes context in the patch). This is Tower's "index patch" (A.2).
- **Unstage (staged diff):** a selected `+` line is taken out of the index. A selected `−` line is put back into the index. An unselected `+` line stays in the index (context). An unselected `−` line stays removed. This is Tower's "worktree patch", applied in reverse (A.3).
- **Discard (unstaged diff):** a selected `+` line is removed from the working-tree file. A selected `−` line is put back into it. Unselected lines are untouched. The index is unchanged. This is Tower's "worktree patch" applied in reverse to the working tree, without `--cached` (A.12). There is no confirmation dialog, the same as today's block discard.
- **Context lines** are never selectable. They go into the patch unchanged.
- **No newline at end of file:** the resulting index content equals the base content with exactly the selected line changes applied. It ends without a trailing newline iff its last line is a line that had no trailing newline on its own side. A no-newline line that stops being last gains a newline; the patch expresses this as `−x` / `+x`. The patch is applied with `--recount --inaccurate-eof` whenever the diff contains a "No newline" marker, as Tower does (A.2, A.3).
- **Whitespace:** applied with `--ignore-whitespace`, exactly like today's hunk staging. Tower adds it only when "ignore whitespace" is on; SourceGit's hunk path always passes it, and we keep the existing hunk behaviour **(impl. decision)**.

### 1.4 File kinds
| Kind | Behaviour |
|---|---|
| Modified text file | full feature |
| New / untracked file (unstaged) | selectable. Staging lines creates the index entry with only the selected lines (same patch header as today's hunk staging of a new file). |
| New file (staged) | selectable. Unstaging lines removes them from the staged content. Unstaging every line leaves an empty staged file, so use the file list's Unstage to drop the file **(impl. decision)**. |
| Deleted file (unstaged) | selectable. Staging some `−` lines stages a shortened file, not a deletion. |
| Deleted file (staged) | **not selectable** (no index entry to patch). The popup keeps its block behaviour **(impl. decision)**. |
| Renamed (staged) | same patch header as today's hunk unstage. Selectable. |
| Binary, image, LFS, submodule, conflict, "no text diff" views | no gutter selection (no text diff), as in Tower |

### 1.5 Side-by-side view (impl. decision: Tower has only a unified diff)
Both panes have a selectable gutter. Removed lines are selectable in the **old** (left) pane and added lines in the **new** (right) pane. Both panes share one selection, so a line selected on the left counts in the same hunk as lines selected on the right. Switching between unified and side-by-side keeps the selection.

### 1.6 SourceGit's existing text-selection staging
Upstream SourceGit already stages a *text* selection (drag-select text, and the popup acts on the contiguous selected range). That stays unchanged. Precedence:
1. hovered hunk has gutter-selected lines → line staging (this spec)
2. otherwise a non-empty text selection → upstream range staging
3. otherwise → block staging.

Starting a gutter selection clears any text selection **(impl. decision)**.

### 1.7 When the selection is cleared
After a line stage/unstage/discard of that hunk (Tower, A.1, A.12); after a block Discard on that hunk; whenever the diff data reloads (any index/worktree refresh, file switch, context-lines or whitespace toggle). A reload produces new hunks, so the old indexes are meaningless (Tower: the items are rebuilt).

## 2. Undo (⌘Z)
Line discard goes through `UndoRecorder.TrackHunkDiscardAsync`, exactly like block discard: the file's working-tree snapshot is taken before, undo restores it, and redo re-applies the saved patch. Line stage and line unstage go through `UndoRecorder.TrackIndexChangeAsync` exactly like hunk stage/unstage (IndexState snapshot before/after, recorded only when the index really changed). There is no new undo semantics. New undo names: "Stage lines" / "Unstage lines" / "Discard lines" (`Text.Undo.Name.StageLines` / `UnstageLines` / `DiscardLines`). Tower records every patch apply under one "Apply Patch" name (A.11). SourceGit already names hunk actions separately, so we follow that.

## 3. Architecture
```
LineNumberMargin (Views)  ──pointer──►  DiffLineSelection (ViewModels, pure)
        ▲ redraw                              │ hunk → selected combined-line indexes
ThemedTextDiffPresenter ◄── LinesChanged ─────┘
        │ hover: UpdateSelectedChunk → TextDiffSelectedChunk{ LineIndexes }
TextDiffView popup (Stage/Unstage/Discard Line(s))
        │ OnStageChunk / OnUnstageChunk / OnDiscardChunk
        ▼
Models.LinePatchBuilder ──patch file──► HunkUndo.StageLinesAsync / UnstageLinesAsync / DiscardLinesAsync
                                         ├► UndoRecorder.TrackIndexChangeAsync(Commands.Apply --cached [--reverse] [--recount --inaccurate-eof])
                                         └► UndoRecorder.TrackHunkDiscardAsync(Commands.Apply --reverse [--recount --inaccurate-eof])
```
Units:
- **`Models.LinePatchBuilder`** (new, pure). Input: `TextDiff`, `DiffOption`, a hunk (indicator index), a set of selected combined-line indexes, and a kind (`Index` = index patch, used by stage; `Worktree` = worktree patch, used by unstage and discard). Output: the patch text, plus `NeedsEofFlags` (true when any line of the diff has `NoNewLineEndOfFile`). It builds one hunk only, with correct `@@ -a,b +c,d @@` counts and EOF markers. File headers use the same rules as `PatchGenerator.CreateWriter`. It does not change `PatchGenerator` (upstream text-selection path).
- **`ViewModels.DiffLineSelection`** (new, pure, no Avalonia). Holds the selected indexes into `TextDiff.Lines`, grouped per hunk. Gesture API: `Press(idx, shift)`, `Drag(idx)`, `Release()`, plus `IsSelectable(idx)`, `IsSelected(idx)`, `SelectedInHunk(idx)`, `HunkOf(idx)`, `ClearHunk(hunk)`, `Clear()`, and a `Changed` event. Non-selectable indexes are ignored. Side-by-side panes map their row to the combined index before calling it.
- **`TextDiffContext.LineSelection`**: one `DiffLineSelection` per context. It is null when `!Option.IsLocalChange` or the file is a staged deletion. It is carried over by `SwitchMode()` (same `TextDiff`).
- **`TextDiffSelectedChunk`** gains `IReadOnlyList<int> LineIndexes` (null = block/text range, as today). `IsChanged` compares it.
- **Views** (`TextDiffView.axaml(.cs)`): the gutter pointer handlers, the hand cursor, the selected-line highlight, the hover rule from §1.2, the popup labels, and line-mode branches in `OnStageChunk` / `OnUnstageChunk` / `OnDiscardChunk`.
- **`ViewModels.Undo.HunkUndo`**: + `StageLinesAsync(repo, patchFile, eofFlags)` / `UnstageLinesAsync(...)` / `DiscardLinesAsync(repo, path, patchFile, eofFlags)`. The discard path reuses `UndoRecorder.TrackHunkDiscardAsync` (worktree snapshot of the file before, restore on undo). `DiscardAction.CaptureHunkAsync` gains an optional apply-arguments parameter (default `--reverse`) so that redo re-applies the line patch with the same EOF flags.
- **Locales** (`en_US.axaml` only, P1/P2 practice): `Text.Hunk.StageLine`, `Text.Hunk.StageLines`, `Text.Hunk.UnstageLine`, `Text.Hunk.UnstageLines`, `Text.Hunk.DiscardLine`, `Text.Hunk.DiscardLines`, `Text.Undo.Name.StageLines`, `Text.Undo.Name.UnstageLines`, `Text.Undo.Name.DiscardLines`.

## 4. Errors
If `git apply` fails, nothing is recorded (existing TrackIndexChangeAsync contract). The failure is shown the way hunk staging shows it today (command log/notification). The selection is kept so the user can retry. An empty or invalid selection (for example only context) makes no patch, so the popup falls back to block mode.

## 5. Veto points (operator)
1. **Discard selected lines — INCLUDED (operator decision 2026-12-18, superseding an earlier "exclude")**. As in Tower, the Discard button becomes "Discard Line(s)" and discards only the selected lines (A.12). With no selection it discards the whole block, as today.
2. Side-by-side support as in §1.5 (Tower has no side-by-side). *Recommendation: keep.*
3. Upstream text-selection staging is kept, with the precedence in §1.6. *Recommendation: keep.*
4. Staged deleted files are not line-selectable (§1.4). *Recommendation: keep.*
5. Undo names "Stage lines" / "Unstage lines" / "Discard lines", rather than Tower's generic "Apply Patch". *Recommendation: keep.*

## 6. Testing
- `LinePatchBuilder`: table tests applied with real `git apply --cached [--reverse]` in a `TempRepo`. Cases: add-only, delete-only, a mixed `−`/`+` pair with only one side selected, non-contiguous picks, the first and last lines of a hunk, a second hunk whose offsets are shifted by the first, every EOF combination (old no-NL / new no-NL / both, selecting either side), a new file, a deleted file (unstaged), and a renamed staged file. Assertion: `git show :file` equals the expected content, and the worktree is unchanged.
- `DiffLineSelection`: gesture unit tests (click toggle, anchor, shift range, drag-select, drag-deselect, context skipped, per-hunk counts, clear).
- `HunkUndo` lines: stage lines → undo → index back → redo, via the testable `TrackIndexChangeAsync` core. Discard lines: `git apply --reverse` of a worktree patch changes only the selected lines in the file; `DiscardAction` captured with the line patch → undo restores the file → redo discards the same lines again (including an EOF case).
- Views: build plus the operator's manual QA (no UI test harness in the repo).

## Appendix A — Tower evidence (Tower 18.0 arm64, IDA decompilation; behaviour only)
| # | Function @ address | Fact used |
|---|---|---|
| A.1 | `-[GTWorkingCopyFileDiffViewController stageChunk:]` @0x100196404, `unstageChunk:` @0x10019654c | Header button: if the chunk item has `selectedLineIndexes` with count > 0, call `stage/unstageLinesAtIndexes:ofChunkAtIndex:` and then set the selection to nil. Otherwise stage/unstage the whole chunk. Guarded by diffMode 1 (unstaged) / 2 (staged). |
| A.2 | `stageLinesAtIndexes:ofChunkAtIndex:` @0x100196cbc | `diff.indexPatchForChunkAtIndex:linesWithIndexes:` → `applyPatch:options:` with options 1 (index only), `|0x60` if `containsNoNewlineAtEOFWarning`, `|0x10` if ignoring whitespace. |
| A.3 | `unstageLinesAtIndexes:ofChunkAtIndex:` @0x100196dd8 | `worktreePatchForChunkAtIndex:linesWithIndexes:` with options 5 (index + reverse), same extras. |
| A.4 | `GTDiffChunkHeaderCellView reload` → sub_10084A100 | Labels by `numberOfSelectedLines`: 0 → "Stage Chunk"/"Unstage Chunk"/"Discard Chunk"; 1 → "Stage Line"/"Unstage Line"/"Discard Line"; >1 → "Stage Lines"/"Unstage Lines"/"Discard Lines". Staged mode shows only the Unstage button. Unstaged mode shows Discard + Stage. |
| A.5 | `diffChunkContentCellView:didChangeLineSelection:` @0x1001953d4 | The selection is stored on that chunk's items, and that chunk's header gets the count. |
| A.6 | `DiffChunkLineNumbersView mouseDown:` → sub_1006A72E4, `mouseDragged:` → sub_1006A75A8, `mouseUp:` → sub_1006A94E0 | Click toggles (selected → deselect mode, unselected → select mode). The anchor `lastClickedLineIndex` is set on select and cleared on deselect. Shift (modifier 0x20000) selects anchor..clicked, and without an anchor uses `lineSelection.last` (or 0). Drag applies the mouse-down mode to start..current. Mouse-up resets the mode and reports `didChangeLineSelection`. |
| A.7 | sub_1006A6300 (hit test), sub_1006A641C | A line is selectable iff `!isContextLine`. |
| A.8 | sub_1006A5DD0 (select range) | Range select inserts only non-context lines. |
| A.9 | sub_1006A6C94 (`resetCursorRects`) | Pointing-hand cursor rects only over selectable lines. |
| A.10 | `-[GTDiffChunkContentCellView setIsEditable:]` @0x10061f4b4 calls `setSelectable:` | Gutter selection only in editable (working-copy) diffs. |
| A.11 | `-[GTGitRepositoryController applyPatch:options:]` @0x1002fd830 | Every patch apply registers an undo named "Apply Patch". |
| A.12 | `performDiscardChunkAction:` @0x1001968ac, `discardLinesAtIndexes:ofChunkAtIndex:` @0x100196ef8 | Discard with a selection → worktree patch, options 4 (reverse, worktree) `|0x60/0x10`, then clear the selection. |
| A.13 | `GTGitApplyPatchOperation` @0x100410f50… | Option bits: 1 `--cached`, 2 `--index`, 4 `--reverse`, 8 `--unidiff-zero`, 0x10 ignore whitespace, 0x20 `--recount`, 0x40 `--inaccurate-eof`. |
| A.14 | strings: no side-by-side diff in Tower | Tower's working-copy diff is unified only. §1.5 is our own. |
