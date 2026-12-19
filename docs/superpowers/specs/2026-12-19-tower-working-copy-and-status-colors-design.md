# WC-T — Tower-style single-tree Working Copy & status icon colors — design

Status: **approved by the operator 2026-12-19** — all §7 decisions accepted as recommended. Plan: `docs/superpowers/plans/2026-12-19-tower-working-copy-and-status-colors.md`.
Package: MASTER_PLAN "WC-T". Base: `feature/line-staging` @ 962fb0de.
Reference: Tower (installed at `/Applications/Tower.app`; read-only evidence in Appendix A).

Operator request (verbatim):
> can we also add an option to work as tower — instead of two windows staged/unstaged, single tree with
> checkboxes what is staged but this mode will require a separate tab in diff window to see staged and
> unstaged same as Tower — together with this i want a color palette to make different icons on deleted,
> modified, untracked etc icons

---

## 1. Goals / non-goals

**Goals**

- G1 **Single-list mode** (opt-in): the Working Copy sidebar shows ONE file list/tree of every changed path.
  Each file row has a staging checkbox: ☐ nothing staged, ☑ fully staged, ▣ (indeterminate) partially staged.
  Folder rows (tree view) aggregate their children the same way.
- G2 **Diff tabs**: in single-list mode the diff panel gets a `Staged | Unstaged` tab strip (Tower's
  segmented control). The tab picks which side of the file the existing `DiffView` shows; line-level staging
  works on whichever tab is shown, exactly as it does in the two split panes today.
- G3 **Status icon palette**: the colors of the change-status badges (M, T, +, −, ➜, ❏, ?, !) become theme
  resources with light and dark defaults, selectable presets, and per-status overrides in Preferences.
- G4 Both features off / default by default: with nothing changed in Preferences the app looks and behaves
  exactly like today (same split panes, same colors).

**Non-goals**

- No change to commit-detail, stash, compare or revision trees other than G3's colors (they never show staging).
- No new git operations: stage/unstage/discard keep using today's commands and undo recording.
- No Tower-style "commit only checked files without touching the index" — the checkbox *is* the index
  (Tower does the same: checking a file runs `git add`).
- No per-repository mode setting (global preference only, like `ChangeViewMode`).
- No redesign of the commit message box, amend, sign-off, or in-progress (merge/rebase) banners.

## 2. Current state (survey)

| Concern | Where | Notes |
|---|---|---|
| Changes model | `Models/Change.cs` | one `Change` per path with `Index` and `WorkTree` (`ChangeState` enum: None, Modified, TypeChanged, Added, Deleted, Renamed, Copied, Untracked, Conflicted). A partially staged file already is a single object with both fields set. |
| Split lists | `ViewModels/WorkingCopy.cs` `SetData` | `_cached` → `Unstaged` (WorkTree≠None) and `Staged` (`GetStagedChanges`; in amend mode staged is recomputed against `HEAD^`). `Visible*` apply the text filter. |
| Selection | `WorkingCopy.SelectedUnstaged` / `SelectedStaged` (`ChangeSelection`) | mutually exclusive; `UpdateDetail` → `SetDetail(change, isUnstaged)` → `DiffContext(new DiffOption(change, isUnstaged))` or `Conflict`. |
| Stage / unstage | `WorkingCopy.StageChangesAsync` / `UnstageChangesAsync` | both wrapped in `Undo.UndoRecorder.TrackIndexChangeAsync` → one ⌘Z entry each; unstage uses `update-index --index-info` in amend mode. |
| Discard | `ViewModels/Discard.cs` popup | records `Undo.DiscardAction`. |
| Views | `Views/WorkingCopy.axaml(.cs)` | two `ChangeCollectionView`s with toolbars (Stage / Stage All / Unstage / Unstage All, ⌘⇧U), separate context menus `CreateContextMenuForUnstagedChanges` / `…StagedChanges`, key handlers `OnUnstagedKeyDown` / `OnStagedKeyDown` (Space/Enter stage-toggle, Delete/Back discard, ⌘O, ⌘C, ⌘F). |
| List widget | `Views/ChangeCollectionView.axaml(.cs)`, `ViewModels/ChangeTreeNode.cs` | List / Grid / Tree (`Preferences.ChangeViewMode`), compact folders, `IsUnstagedChange` decides which `ChangeState` the status icon shows. |
| Diff | `Views/DiffView.axaml`, `Views/TextDiffView.axaml.cs`, `ViewModels/DiffContext.cs` | hunk popup / line staging (LS) branch on `option.IsUnstaged` (Stage+Discard vs Unstage). |
| Sorting (FS) | `Models/FileSort.cs` | used by `WorkingCopy` (`CompareChangePaths`), `ChangeTreeNode.Build` (`CompareTreeEntries`); `Preferences.SortOrderChanged` → `Repository.RefreshWorkingCopyChanges`. |
| Status colors | `Views/ChangeStatusIcon.cs` lines 14–25 | **hard-coded** `Color[]`: Modified/TypeChanged/Copied = Goldenrod, Added = LimeGreen, Deleted = Tomato, Renamed = Orchid, Untracked = SkyBlue, Conflicted = OrangeRed; gradient to ±10 % lightness by theme; white glyph. Folder icon `Goldenrod` in `ChangeCollectionView.axaml` + `RevisionFileTreeView.axaml.cs`; conflict marker `DarkOrange`. Used by `ChangeCollectionView` (3 templates) and `CommitDetail.axaml`. |
| Theme | `Resources/Themes.axaml`, `App.SetTheme`, `Models/ThemeOverrides.cs` | `Color.*` keys per Light/Dark variant; a ThemeOverrides JSON file's `BasicColors["X"]` overrides resource `Color.X`. |
| Preferences | `ViewModels/Preferences.cs` | serialized via `JsonCodeGen` (`[JsonSerializable(typeof(ViewModels.Preferences))]`, source-generated, AOT). New public properties are picked up automatically; new *types* need a `[JsonSerializable]` entry. |
| Undo | `ViewModels/Undo/*`, `UndoStack` | index changes captured as `IndexState`; hunks/lines via `HunkUndo` / `TrackHunkDiscardAsync`. |

## 3. Status icon color palette (G3)

### 3.1 Model

- Nine new theme color keys, defined for **both** variants in `Resources/Themes.axaml`:
  `Color.ChangeStatus.Modified`, `.TypeChanged`, `.Added`, `.Deleted`, `.Renamed`, `.Copied`, `.Untracked`,
  `.Conflicted`, plus `Color.ChangeStatus.Folder` (folder glyph in change trees).
  Defaults = today's colors, so G4 holds. (Light and dark may start identical; they are separate so a preset
  can differ per variant.)
- `ChangeStatusIcon.Render` looks the color up via `this.TryFindResource($"Color.ChangeStatus.{state}", ActualThemeVariant, …)`
  (cached per variant; invalidated on `ActualThemeVariant` change — already handled — and on a palette change
  event). Gradient + white glyph unchanged.
- Because they are `Color.*` keys, a ThemeOverrides JSON can already override them with
  `"BasicColors": { "ChangeStatus.Added": "#FF00AA00" }` — zero extra code for power users.

### 3.2 Preferences UI (Appearance)

`Preferences → Appearance → Status Icon Colors`:

- **Preset** combo: `Default (SourceGit)`, `Tower`, `High contrast`, `Custom`.
- A row of 8 swatches (one per status, labelled with its glyph + name) using the existing `v:ColorPicker`
  (`Views/ColorPicker`, already used by ConfigureWorkspace). Editing a swatch switches the preset to Custom.
- `Reset` button → back to Default.
- Live preview: a mini list with one row per status, rendered with the real `ChangeStatusIcon`.

Persistence: `Preferences.StatusIconPalette` (string preset id) and `Preferences.StatusIconColors`
(`Dictionary<string,string>` of `#AARRGGBB` per status, only for Custom). `Dictionary<string,string>` is
AOT-safe in `JsonCodeGen` (add `[JsonSerializable(typeof(Dictionary<string,string>))]` if not already
generated). On load/change, `App.SetStatusIconColors(...)` writes the keys into a dedicated
`ResourceDictionary` merged **before** the ThemeOverrides dictionary, so a ThemeOverrides file still wins.

Presets are a static table in `Models/StatusIconPalette.cs` (pure, unit-testable). Custom colors apply to
both variants (Option P2-A below).

### 3.3 Decisions

- **P1 — where the palette lives.** A: separate Appearance setting, independent of single-list mode
  (**recommended**: the operator asked for it "together", but it is useful in split mode too and is the
  safest first milestone). B: only active in Tower mode.
- **P2 — custom granularity.** A: built-in presets + per-status color pickers, one color per status for both
  themes (**recommended**). B: presets only. C: separate light/dark pickers (16 swatches; heavy UI).
- **P3 — "Tower" preset colors.** Tower's own file-status colors are defined in code/asset catalogs
  (`displayColorForFileStatus:`, `textColorForFileStatus:`, `backgroundColorForFileStatus:`). Recommended:
  planner picks the values by eye from a Tower screenshot during implementation (operator confirms in QA),
  no deep RE needed.
- **P4 — scope of recolor.** A: status badges + change-tree folder glyph (**recommended**). B: also the
  conflict marker text and `RevisionFileTreeView` folders. Glyph letters stay as they are.

## 4. Single-list ("Tower") Working Copy (G1, G2)

### 4.1 Setting

`Preferences.WorkingCopyLayout` enum `{ Split, Single }` (default `Split`), shown in Preferences → General (or
Appearance) as "Working copy layout: Separate staged/unstaged lists | Single list with staging checkboxes
(Tower)". Also a quick toggle in the Working Copy toolbar next to `ChangeViewModeSwitcher` (decision L1).
Switching takes effect immediately in every open repository (selection is translated, §4.6).

### 4.2 View model

New `ViewModels/WorkingCopyEntries.cs` (pure, no Avalonia) — owned by `WorkingCopy`, rebuilt in `SetData`
alongside `Unstaged`/`Staged`:

- `List<Models.Change> All` — every path in `_cached` (one per path), filtered by `Filter`, sorted with
  `FileSort.CompareChangePaths` (FS honoured automatically).
- `StagingState Of(Change c)` → `Unstaged | Staged | Partial | Unstageable`, where
  `Staged` = `Index≠None && WorkTree==None`, `Unstaged` = `Index==None && WorkTree≠None`,
  `Partial` = both set, `Unstageable` = conflicted (checkbox hidden — Tower `isStageable`=false; conflicts are
  resolved via the existing Conflict panel / Use Mine / Use Theirs).
- Amend mode: `Index` side is taken from the amend-staged list (`GetStagedChanges`), so ☑ means "part of the
  amended commit". Files only in the amended commit (no working change) appear as ☑ rows (they are in today's
  Staged pane too).
- Folder state = aggregate of descendants (all ☑ → ☑, all ☐ → ☐, else ▣); computed in `ChangeTreeNode`
  as a new `StagingState` property set after `Build` (one bottom-up pass; O(n)).
- `SelectedEntries` (`ChangeSelection`) — one selection replaces the two in this mode.

`WorkingCopy` gains `IsSingleList`, `VisibleAll`, `SelectedAll`, `DiffSide` (`Unstaged|Staged`), and
`ToggleStagingAsync(ChangeSelection)`. Existing `Unstaged`/`Staged` lists keep being computed (commit button
counts, ⌘⇧U, "Stage all and commit", conflict detection rely on them).

### 4.3 Checkbox behaviour

| Row state | Click checkbox | Undo label |
|---|---|---|
| ☐ unstaged | `StageChangesAsync([c])` | "Stage 1 file" (existing) |
| ☑ staged | `UnstageChangesAsync([c])` | "Unstage 1 file" (existing) |
| ▣ partial | **decision C1** | |
| folder | applies to all descendants (C2) | one entry |
| multi-selection + Space | applies to whole selection, direction from the clicked/first row (C1 rule) | one entry |

Clicking the checkbox does **not** change the row selection (Tower). Checkbox is a `CheckBox` with
`IsThreeState` and a one-way bound `IsChecked` (`true/false/null`); the click handler calls the VM, and the
next `SetData` refresh sets the real state — no optimistic toggle, so a failed git command leaves the box
truthful.

**C1 — partial file click.** A: stage the rest (▣ → ☑) (**recommended**; matches the usual macOS
mixed-checkbox convention — Tower's exact behaviour not verified, see Appendix A). B: unstage everything (▣ → ☐). C: cycle.
**C2 — partial folder click.** A: stage all descendants (▣ → ☑) (**recommended**, consistent with C1). B:
if any child staged → unstage all.

### 4.4 Diff tabs

`DiffView` gets an optional header row, visible only when `WorkingCopy.IsSingleList` and the selected file is
a non-conflicted local change: a segmented `Unstaged | Staged` control (RadioButtons styled as tabs). Each tab
is disabled when that side has no changes (`WorkTree==None` / `Index==None`). Changing the tab sets
`WorkingCopy.DiffSide` → `SetDetail(change, isUnstaged: DiffSide==Unstaged)` — the existing `DiffContext`
and all LS machinery receive the same `DiffOption` they get today from the split panes, so stage/unstage/
discard of hunks and lines behaves identically. After a hunk/line action the file may change state; the tab
then follows rule T2.

The control lives in `WorkingCopy.axaml` above the `ContentControl` (not inside `DiffView`), so commit-detail
and compare diffs are untouched.

**T1 — default tab when a file is selected.**
A: unstaged-only → Unstaged; staged-only → Staged; partial → **Unstaged** (**recommended**: Tower shows the
working-tree side first; the user can still stage from there). B: remember the last chosen tab when both
sides exist.
**T2 — after an action empties the shown side** (e.g. last unstaged hunk staged): switch to the other side
automatically (recommended) vs. show "no changes" placeholder.

Keyboard: `⌘1` / `⌘2`? — **K2**, see 4.5.

### 4.5 Keyboard & context menu (single-list)

- `Space` / `Enter`: toggle staging of the selection (rule C1). `Delete`/`Back`: discard (only rows with
  unstaged changes; for ☑-only rows the item is disabled, as the staged pane does today). `⌘O`, `⌘C`, `⌘F`
  unchanged. Arrow keys / tree folding unchanged (`ChangeCollectionContainer`).
- Toolbar: one row with `Stage All` and `Unstage All` buttons (existing hotkeys kept; ⌘⇧U stays).
- Context menu: **built from the existing two builders** — for a selection, show the union:
  `Stage` (if any ☐/▣), `Unstage` (if any ☑/▣), `Discard` (if any unstaged side), then the rest of the
  unstaged-menu items (open, reveal, history, blame, ignore, LFS, patch, custom actions, copy path).
  Implementation: factor the item factories out of `CreateContextMenuForUnstagedChanges/StagedChanges` into
  small helpers so both layouts call them (keeps upstream merge diff small).
- **K2 — diff tab shortcut.** A: none in v1 (**recommended**; avoid clashing with ⌘1…⌘9 repository tabs).
  B: `⌥⌘←/→`.

### 4.6 Layout

Left column in single-list mode: filter/toolbar row → one `ChangeCollectionView` (with checkbox column) →
no splitter. Right column unchanged: diff (with tabs) on top, commit message box + buttons below.

**L1 — where the toggle lives.** A: Preferences + toolbar toggle (**recommended**). B: Preferences only.
**L2 — commit message panel placement.** A: keep SourceGit's placement (right column under the diff)
(**recommended**; least churn, works for split mode). B: Tower placement (commit box under the file list,
left column) — larger layout change, also moves the commit buttons; could be a later milestone.

Selection translation on layout switch: `Split → Single`: union of the two selections. `Single → Split`:
selected files go to the Unstaged selection if they have unstaged changes, else Staged.

### 4.7 Row rendering

`ChangeCollectionView` gets `ShowStagingCheckBox` (bool). The three DataTemplates add a leading 16 px
`CheckBox` bound to the node/change `StagingState` (tree: `ChangeTreeNode.StagingState`; list/grid: a tiny
wrapper or converter `StagingStateConverter(change, amendStaged)`). Status icon: show the **unstaged** state
if `WorkTree≠None`, else the staged state (Tower shows one badge reflecting the overall entry); a partial
file shows the working-tree badge. `IsUnstagedChange` is replaced in single mode by a per-row decision
(`ChangeStatusIcon.Mode = Auto`).

## 5. Interaction with existing features

- **LS (line-level staging):** unchanged. It only reads `DiffOption.IsUnstaged`; the tab supplies it.
  `TextDiffContext` selection is cleared when the tab changes (a new `DiffContext` is created). Headless tests
  cover LS in both tabs.
- **FS (Finder sort):** `VisibleAll` sorted with `FileSort.CompareChangePaths`; tree built by
  `ChangeTreeNode.Build` (already FS-aware); `SortOrderChanged` refresh path unchanged.
- **Undo (⌘Z):** every checkbox / Space / folder toggle goes through `StageChangesAsync` /
  `UnstageChangesAsync` → exactly one undo entry per user action. A mixed multi-selection (C1 makes direction
  uniform) is one `git add` or one `git reset` → one entry. `CanUndo` locking already covers `IsStaging`.
  After undo, `SetData` refresh recomputes checkboxes.
- **Themes:** palette keys per variant; checkbox uses Fluent's `CheckBox` theme (works in both).
- **AOT JSON:** new prefs are an enum (`WorkingCopyLayout`) and strings/dictionary → covered by the existing
  source-generated context; verify the Release AOT build has no new trimming warnings.
- **Localization:** new `Text.*` keys only in `en_US.axaml` (other locales fall back; the l10n check will list
  them as missing, as with Undo keys). Keys: `Text.Preferences.Appearance.StatusIconColors(.Preset|.Reset|.Custom)`,
  `Text.Preferences.Appearance.StatusIconColors.Preset.{Default,Tower,HighContrast}`,
  `Text.Preferences.General.WorkingCopyLayout(.Split|.Single)`, `Text.WorkingCopy.DiffTab.Staged`,
  `Text.WorkingCopy.DiffTab.Unstaged`, `Text.WorkingCopy.Changes` (single list header),
  `Text.ChangeStatus.{Modified,…}` (swatch labels; may reuse `Change.TYPE_DESCS`).
- **Conflicts / in-progress ops:** conflicted rows have no checkbox, selecting one shows the existing
  `Conflict` panel (no tabs). Commit button logic unchanged.
- **Upstream merges:** all new code in new files where possible (`WorkingCopyEntries.cs`,
  `StatusIconPalette.cs`, `WorkingCopyDiffTabs`); edits to existing files kept to property additions,
  template additions and the context-menu helper extraction.

## 6. Milestones

1. **M1 — Status icon palette** (independent; can land first). Theme keys + `ChangeStatusIcon` lookup +
   presets + Appearance UI + persistence. Smallest, low risk, immediately visible.
2. **M2 — Single-list VM** (no UI change yet): `WorkingCopyEntries`, `StagingState`, folder aggregation,
   `ToggleStagingAsync`, selection translation, `Preferences.WorkingCopyLayout`. Pure unit tests.
3. **M3 — Single-list UI**: checkbox column, single list layout, toolbar, keyboard, merged context menu.
4. **M4 — Diff tabs**: tab strip, default-tab / auto-switch rules, LS in both tabs.
5. **M5 — (optional, only if L2=B)** commit panel under the file list.

Each milestone: implementor (targeted tests) → reviewer → workhorse gate (Release build, SourceGit.Tests,
UiTests, `dotnet format --verify-no-changes`, l10n check) → operator visual QA for M1, M3, M4.

## 7. Operator decision checklist

Operator approved every row as recommended on 2026-12-19 (P1–P4, C1–C2, T1–T2, K2, L1–L2). M5 (Tower commit-box placement) stays optional and deferred.

| # | Question | Decision (approved 2026-12-19) |
|---|---|---|
| P1 | Palette independent of Tower mode? | A — yes, separate Appearance setting, lands first (M1) |
| P2 | Presets + per-status pickers (one color for both themes)? | A |
| P3 | "Tower" preset colors picked by eye from Tower UI? | yes |
| P4 | Recolor badges + change-tree folder glyph only? | A |
| C1 | Click on a partially staged file → stage the rest? | A |
| C2 | Click on a partially staged folder → stage all? | A |
| T1 | Default diff tab: partial → Unstaged; single-side → that side? | A |
| T2 | Auto-switch tab when the shown side becomes empty? | yes |
| K2 | Keyboard shortcut for diff tabs? | A — none in v1 |
| L1 | Layout toggle in Preferences and in the Working Copy toolbar? | A |
| L2 | Commit message box stays in the right column? | A (Tower placement = optional M5) |

## 8. Test plan

**Unit (`tests/SourceGit.Tests`, xUnit, temp git repos):**
- `StatusIconPalette`: every preset defines all 8 statuses; Custom overrides only given keys; parse/format
  `#AARRGGBB` round-trip; invalid strings fall back to default.
- `Preferences` JSON round-trip for `WorkingCopyLayout`, `StatusIconPalette`, `StatusIconColors` through
  `JsonCodeGen` (AOT path).
- `WorkingCopyEntries`: `StagingState` for each `XY` porcelain combination (` M`, `M `, `MM`, `A `, `AM`,
  `??`, ` D`, `D `, `R `, `RM`, `UU`); filter; Finder-sort order on/off; amend mode (file only in HEAD commit
  → ☑).
- Folder aggregation: all/none/mixed, nested, compact folders.
- `ToggleStagingAsync` on real repos: ☐→☑, ☑→☐, ▣→☑ (C1), folder ▣→all ☑, multi-selection; each produces
  exactly one undo entry and ⌘Z restores the prior index (`IndexState` equality).
- Selection translation Split↔Single.
- Default tab (T1) and auto-switch (T2) decisions as a pure function.

**Headless UI (`tests/SourceGit.UiTests`, Avalonia.Headless):**
- `ChangeStatusIcon` picks the resource color for each status in Light and Dark; changing the palette
  invalidates rendering (render-to-bitmap pixel probe, like `HighlightRenderingTests`).
- Single-list tree: checkbox states rendered (true/false/null) for a fixture with partial files and folders;
  clicking a checkbox calls stage/unstage and does not change selection.
- Diff tabs: selecting a partial file shows Unstaged tab; switching to Staged shows the staged hunk; disabled
  tab for missing side; LS gutter selection + "Unstage Line" works in the Staged tab and "Stage Line" /
  "Discard Line" in the Unstaged tab (reuse `DiffHarness`).
- Split mode regression: existing 72 UiTests still pass unchanged (G4).

**Operator / agent QA (real app):** both themes × both layouts; palette presets + custom; ⌘Z after checkbox
toggles and folder toggles; Finder sort on/off in single list; merge-conflict repo in single list.

## Appendix A — Tower evidence (read-only, `/Applications/Tower.app`)

- Nibs: `GTWorkingCopyFileListViewController`, `GTWorkingCopyStagingCellView` (bindings
  `value: objectValue.stagingStatus`, `hidden: objectValue.isStageable` negated, `enabled: locked` negated) →
  one list with a per-row staging checkbox, hidden for non-stageable entries.
- `GTWorkingCopyFileDetailViewController` / `GTWorkingCopyFileDiffViewController` host the per-file diff
  with the staged/unstaged switch; binary strings `stagedRevision`, `unstagedRevision`,
  `stagedWorkingTreeEntryForPath:`, `unstagedWorkingTreeEntryForPath:`, "Working copy has no staged changes.",
  "Working copy has no unstaged changes.", `Stage All`, `Unstage All`.
- `GTGitWorkingTreeEntryStatusToAttributesMap.json` maps each porcelain `XY` to `canBeStaged` /
  `canBeUnstaged` / `isUntracked` … — matches §4.2's `StagingState` derivation.
- Colors per status come from code (`displayColorForFileStatus:`, `textColorForFileStatus:`,
  `backgroundColorForFileStatus:`, `borderColorForFileStatus:`); exact RGB not extracted (see P3).
- Not verified (no RE done): Tower's click-on-mixed behaviour (C1) and default tab (T1); recommendations
  follow Tower's observed UI, operator to confirm in QA.
