# WC-T — Tower-style single-list Working Copy & status icon colors: implementation plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** (1) The colors of the change-status badges become theme resources, with presets and per-status pickers under Preferences → Appearance. (2) An opt-in "single list" Working Copy layout shows every changed path once, with a three-state staging checkbox, and a `Unstaged | Staged` tab strip above the diff. With default preferences the app looks and behaves exactly as today.

**Architecture:** `Models.StatusIconPalette` (pure) resolves a preset id plus custom overrides into 9 colors. `App.SetStatusIconColors` writes them into a dedicated `ResourceDictionary` as `Color.ChangeStatus.*`, merged before the ThemeOverrides dictionary so a ThemeOverrides file still wins. `ChangeStatusIcon` looks its color up in resources. `ViewModels.WorkingCopyEntries` (pure) builds the single list and the `StagingState` of each file. `ChangeTreeNode` gains an aggregated folder state. `WorkingCopy` gains the single-list selection, `DiffSide` and `ToggleStagingAsync`, which routes to the existing `StageChangesAsync` / `UnstageChangesAsync`. Every toggle therefore records exactly one ⌘Z entry. The diff tabs only choose the `isUnstaged` flag passed to `SetDetail`, so line-level staging is untouched.

**Tech Stack:** C# / .NET 10, Avalonia 11.3, CommunityToolkit.Mvvm, Native AOT (source-generated JSON `App.JsonCodeGen`), xUnit unit tests against temporary git repos (`tests/SourceGit.Tests`), Avalonia.Headless UI tests (`tests/SourceGit.UiTests`).

**Spec:** `docs/superpowers/specs/2026-12-19-tower-working-copy-and-status-colors-design.md`. Approved by the operator 2026-12-19, with every §7 decision as recommended: P1–P4, C1–C2, T1–T2, K2, L1–L2.

**Milestone mapping.** This plan's M3 combines the spec's M3 (single-list UI) and M4 (diff tabs). The spec's M5 (Tower commit-box placement) is **optional and deferred**: it is not in this plan and needs a new operator go-ahead.

| Plan milestone | Tasks | Spec § |
|---|---|---|
| M1 — status icon color palette | 0–4 | §3 |
| M2 — single-list view model | 5–8 | §4.2, §4.3, §4.6 (selection translation) |
| M3 — single-list view, layout toggle, diff tabs | 9–13 | §4.4–§4.7 |
| M4 — integration polish & full gate | 14–18 | §4.5, §5, §8 |
| M5 — commit box under the file list (optional, deferred) | — | §4.6 L2-B |

## Global Constraints

- **Default = unchanged.** With `WorkingCopyLayout = Split` and palette `Default`, every pixel and behaviour matches `962fb0de`. The existing 72 UiTests and 396 unit tests must stay green, unmodified.
- **Approved decisions are binding:**
  - P1: the palette is a separate Appearance setting that works in both layouts.
  - P2: presets plus one custom color per status, shared by light and dark.
  - P3: the "Tower" preset values are picked by eye, and the operator confirms them in QA.
  - P4: only the status badges and the change-tree folder glyph are recolored. The conflict marker and `RevisionFileTreeView` folders are not.
  - C1: clicking a partially staged (▣) file stages the rest.
  - C2: clicking a ▣ folder stages all of it.
  - T1: a ▣ file opens on Unstaged; a one-sided file opens on its side.
  - T2: the tab auto-switches when the shown side empties.
  - K2: no tab shortcut.
  - L1: the layout toggle lives in Preferences and in the Working Copy toolbar.
  - L2: the commit box stays in the right column.
- **No new git operations.** Staging goes only through `WorkingCopy.StageChangesAsync` / `UnstageChangesAsync`, and discard only through the `Discard` popup. Do not add new `UndoRecorder` calls.
- **Checkbox clicks do not toggle optimistically.** The box state comes only from the next `SetData` refresh.
- **Upstream-merge friendliness.** Put new logic in new files. In existing files, limit edits to property additions, template additions and extracting helpers.
- **AOT.** No reflection JSON and nothing marked `RequiresDynamicCode`. New preference types need a `[JsonSerializable]` entry in `src/App.JsonCodeGen.cs` when they are not a primitive or enum.
- **Localization.** New strings go into `src/Resources/Locales/en_US.axaml` only, in alphabetical key order.
- **Tests per task.** Implementors run only their task's targeted tests:
  - `dotnet test tests/SourceGit.Tests --filter "FullyQualifiedName~<Class>"` (unit).
  - `dotnet test tests/SourceGit.UiTests --filter "FullyQualifiedName~<Class>"` (headless).
  - View-only steps may run one `dotnet build src/SourceGit.csproj -c Debug`.
- **Workhorse-only gates.** Full Release builds, full suites, `dotnet format` and the l10n check are WORKHORSE tasks.
- **One build at a time.** Never build or test two things at once in one worktree: they collide on `SourceGit.pdb`. Recovery is `dotnet build-server shutdown` and retry.
- **Commits.** Commit after every task with message `wct: <what>`. Do not push. Do not touch `docs/superpowers/MASTER_PLAN.md` or `.mcp.json`.
- **Review checkpoints.** The coordinator dispatches a REVIEWER after Tasks 3, 7, 12 and 17. The reviewer sees the diff since the previous checkpoint plus the latest workhorse gate evidence, and gives APPROVE / REQUEST CHANGES before the next milestone starts.

## File Map

| File | Status | Responsibility |
|---|---|---|
| `src/Models/StatusIconPalette.cs` | new | preset table, `Resolve(presetId, custom)`, `#AARRGGBB` parse/format |
| `src/Models/WorkingCopyLayout.cs` | new | `enum WorkingCopyLayout { Split, Single }` |
| `src/Models/StagingState.cs` | new | `enum StagingState { Unstaged, Staged, Partial, Unstageable }` |
| `src/Resources/Themes.axaml` | modify | 9 `Color.ChangeStatus.*` keys per variant (today's colors) |
| `src/App.axaml.cs` | modify | `SetStatusIconColors(...)`, dictionary ordering vs ThemeOverrides, startup call |
| `src/App.JsonCodeGen.cs` | modify | `Dictionary<string,string>` entry if needed |
| `src/ViewModels/Preferences.cs` | modify | `StatusIconPalette`, `StatusIconColors`, `WorkingCopyLayout`; static `WorkingCopyLayoutChanged` event |
| `src/Views/ChangeStatusIcon.cs` | modify | resource lookup instead of the `COLOR[]` table; `Mode` (Unstaged/Staged/Auto) |
| `src/Views/ChangeCollectionView.axaml(.cs)` | modify | folder glyph color key; `ShowStagingCheckBox`; checkbox column; `StagingToggleRequested` event |
| `src/Views/StatusIconPaletteEditor.axaml(.cs)` | new | Appearance section: preset combo, 8 swatches, reset, preview |
| `src/Views/Preferences.axaml` | modify | host the editor; layout radio buttons |
| `src/ViewModels/WorkingCopyEntries.cs` | new | single list build, filter, FS order, `StagingState Of(...)`, amend side, default tab |
| `src/ViewModels/ChangeTreeNode.cs` | modify | `StagingState` property + bottom-up aggregation |
| `src/ViewModels/WorkingCopy.cs` | modify | `IsSingleList`, `VisibleAll`, `SelectedAll`, `DiffSide`, `ToggleStagingAsync`, selection translation |
| `src/Views/WorkingCopy.axaml(.cs)` | modify | single-list layout, toolbar toggle, diff tab strip, keyboard, merged context menu |
| `src/Views/WorkingCopyContextMenus.cs` | new | item factories extracted from the two existing menu builders |
| `src/Resources/Locales/en_US.axaml` | modify | new `Text.*` keys (Task 15) |
| `tests/SourceGit.Tests/Models/StatusIconPaletteTests.cs` | new | presets, resolve, parse |
| `tests/SourceGit.Tests/ViewModels/PreferencesWctJsonTests.cs` | new | JSON round-trip via `JsonCodeGen` |
| `tests/SourceGit.Tests/ViewModels/WorkingCopyEntriesTests.cs` | new | staging states, filter, sort, amend, default tab |
| `tests/SourceGit.Tests/ViewModels/ChangeTreeNodeStagingTests.cs` | new | folder aggregation |
| `tests/SourceGit.Tests/ViewModels/WorkingCopyToggleTests.cs` | new | real-repo toggles + one undo entry each + selection translation |
| `tests/SourceGit.UiTests/StatusIconColorTests.cs` | new | pixel probe per status, light/dark, palette change |
| `tests/SourceGit.UiTests/SingleListTests.cs` | new | checkbox states, click → stage, selection unchanged |
| `tests/SourceGit.UiTests/DiffTabsTests.cs` | new | default tab, disabled tab, auto-switch, LS in both tabs |
| `tests/SourceGit.UiTests/WorkingCopyHarness.cs` | new | hosts a real `Views.WorkingCopy` on a `Fixtures` repo (modeled on `DiffHarness`) |

---

## M1 — Status icon color palette

### Task 0 (WORKHORSE): Baseline gate on `feature/line-staging`

**Files:** none changed.

- [ ] **Step 1:** `cd /Users/yan.valuyskiy/Temp/sourcegit && git status --short && git log --oneline -3`. Expect the WC-T spec/plan commit on top of `962fb0de`. The only dirty paths allowed are `docs/superpowers/MASTER_PLAN.md` and `.mcp.json`.
- [ ] **Step 2:** `dotnet build-server shutdown; dotnet build src/SourceGit.csproj -c Release 2>&1 | tail -5`. Expect `0 Error(s)` and exactly 2 warnings (upstream NU1903). Record the count.
- [ ] **Step 3:** `dotnet test tests/SourceGit.Tests 2>&1 | tail -5` → expect `Passed: 396, Failed: 0`. Then `dotnet test tests/SourceGit.UiTests 2>&1 | tail -5` → expect `Passed: 72, Failed: 0`.
- [ ] **Step 4:** `dotnet format src/SourceGit.csproj --verify-no-changes; echo $?; dotnet format tests/SourceGit.Tests/SourceGit.Tests.csproj --verify-no-changes; echo $?; dotnet format tests/SourceGit.UiTests/SourceGit.UiTests.csproj --verify-no-changes; echo $?`. Expect `0` three times.
- [ ] **Step 5:** Report the warning count, both pass counts and the format exit codes. No commit.

### Task 1: `StatusIconPalette` model (pure)

**Files:** create `src/Models/StatusIconPalette.cs`, `tests/SourceGit.Tests/Models/StatusIconPaletteTests.cs`.

API (no other public surface):

```csharp
namespace SourceGit.Models
{
    public static class StatusIconPalette
    {
        public const string Default = "Default", Tower = "Tower", HighContrast = "HighContrast", Custom = "Custom";
        public static readonly string[] Presets = [Default, Tower, HighContrast];
        // Keys: the ChangeState names Modified, TypeChanged, Added, Deleted, Renamed, Copied, Untracked, Conflicted, plus "Folder".
        public static readonly string[] Keys;
        public static IReadOnlyDictionary<string, Avalonia.Media.Color> Resolve(string presetId, IDictionary<string, string> custom);
        public static bool TryParse(string hex, out Avalonia.Media.Color color);   // "#AARRGGBB" or "#RRGGBB"
        public static string Format(Avalonia.Media.Color color);                   // "#AARRGGBB"
    }
}
```

- `Default` = today's colors exactly:
  - Modified, TypeChanged, Copied = Goldenrod.
  - Added = LimeGreen.
  - Deleted = Tomato.
  - Renamed = Orchid.
  - Untracked = SkyBlue.
  - Conflicted = OrangeRed.
  - Folder = Goldenrod.
- `Tower`: values picked by eye from Tower's working-copy list (P3). Record the source in a code comment.
- `HighContrast`: saturated, clearly distinct hues for all 9 keys.
- `Custom`: start from `Default`, then overlay every valid `custom[key]`. Ignore invalid and unknown keys.
- An unknown or null preset id behaves like `Default`.

Steps:

- [x] **Step 1:** Write the tests:
  - `EveryPresetDefinesAllKeys` (theory over `Presets`).
  - `DefaultMatchesLegacyColors`: assert the 9 `Colors.*` values above.
  - `UnknownPresetFallsBackToDefault`.
  - `CustomOverlaysOnlyValidKnownKeys`: `{Added:"#FF00AA00", Bogus:"#FF000000", Deleted:"nothex"}` → Added changed; Deleted still Tomato; no `Bogus` key.
  - `NonCustomPresetIgnoresCustomDictionary`.
  - `ParseFormatRoundTrip` for `#80112233` and `#112233` (alpha `FF`).
  - `PresetsHaveDistinctAddedDeletedModified`.
- [x] **Step 2:** `dotnet test tests/SourceGit.Tests --filter "FullyQualifiedName~StatusIconPaletteTests"`. Expect a compile failure.
- [x] **Step 3:** Implement `StatusIconPalette.cs`.
- [x] **Step 4:** Re-run the Step 2 command. Expect all pass.
- [x] **Step 5:** Commit `wct: status icon palette model`.

### Task 2: Theme keys, preferences persistence, `ChangeStatusIcon` lookup

**Files:** modify `src/Resources/Themes.axaml`, `src/App.axaml.cs`, `src/App.JsonCodeGen.cs`, `src/ViewModels/Preferences.cs`, `src/Views/ChangeStatusIcon.cs`, `src/Views/ChangeCollectionView.axaml`. Create `tests/SourceGit.Tests/ViewModels/PreferencesWctJsonTests.cs`.

- [x] **Step 1:** Write the tests:
  - `PaletteRoundTrip`: set `StatusIconPalette = "Custom"`, `StatusIconColors = {Added:"#FF00AA00"}`, serialize with `JsonSerializer.Serialize(prefs, App.JsonCodeGen.Default.Preferences)`, deserialize, and assert equal.
  - `LayoutRoundTrip`: `WorkingCopyLayout = Single`.
  - `MissingFieldsDefault`: deserialize `{}` → `"Default"`, an empty dictionary, `Split`.

  The `WorkingCopyLayout` property is added here, so M2 does not touch the JSON again.
- [x] **Step 2:** `dotnet test tests/SourceGit.Tests --filter "FullyQualifiedName~PreferencesWctJsonTests"`. Expect a compile failure.
- [x] **Step 3:** In `Preferences.cs` add:
  - `string StatusIconPalette` (default `"Default"`).
  - `Dictionary<string,string> StatusIconColors` (default empty).
  - `Models.WorkingCopyLayout WorkingCopyLayout` (default `Split`).
  - `public static event Action WorkingCopyLayoutChanged`, raised on change when `!_isLoading`.

  Setters of the two palette properties call `App.SetStatusIconColors(...)` when `!_isLoading`. Create `src/Models/WorkingCopyLayout.cs`. Add `[JsonSerializable(typeof(Dictionary<string, string>))]` to `App.JsonCodeGen.cs` only if the build or test says it is missing.
- [x] **Step 4:** In `App.axaml.cs`:
  - Add `public static void SetStatusIconColors(string preset, IDictionary<string,string> custom)`. It builds a `ResourceDictionary` with `Color.ChangeStatus.<Key>` from `StatusIconPalette.Resolve`, removes the previous one, and inserts it into `MergedDictionaries` **before** `_themeOverrides` (index of `_themeOverrides` if present, else append). It then raises `public static event Action StatusIconColorsChanged`.
  - `SetTheme` must keep that order when it re-adds overrides. Re-insert the palette dictionary before the new overrides dictionary.
  - Call it at startup right after `SetTheme(pref.Theme, pref.ThemeOverrides)`.
- [x] **Step 5:** In `Themes.axaml` add the 9 `Color.ChangeStatus.*` keys to both the Light and Dark dictionaries, using the Default values. These serve as fallback when the palette dictionary is absent, for example in tests or design-time.
- [x] **Step 6:** In `ChangeStatusIcon.cs`:
  - Delete the `COLOR` array.
  - Resolve the color with `this.TryFindResource($"Color.ChangeStatus.{(Models.ChangeState)idx}", ActualThemeVariant, out var v) && v is Color c ? c : Colors.Gray`. `None` stays transparent.
  - Subscribe to `App.StatusIconColorsChanged` in `OnAttachedToVisualTree` and unsubscribe in `OnDetachedFromVisualTree`, so the icon redraws when the palette changes.
- [x] **Step 7:** In `ChangeCollectionView.axaml`, change the folder `ToggleButton` `Foreground="Goldenrod"` to `Foreground="{DynamicResource Brush.ChangeStatus.Folder}"`. Add `<SolidColorBrush x:Key="Brush.ChangeStatus.Folder" Color="{DynamicResource Color.ChangeStatus.Folder}"/>` next to the other `Brush.*` in `Themes.axaml`.
- [x] **Step 8:** Re-run the Step 2 command, plus `--filter "FullyQualifiedName~StatusIconPaletteTests"`. Expect all pass. Then run `dotnet build src/SourceGit.csproj -c Debug 2>&1 | tail -3` and expect `0 Error(s)`.
- [x] **Step 9:** Commit `wct: status icon colors as theme resources + persisted palette`.

### Task 3: Appearance UI — palette editor + headless color tests

**Files:** create `src/Views/StatusIconPaletteEditor.axaml(.cs)`, `tests/SourceGit.UiTests/StatusIconColorTests.cs`. Modify `src/Views/Preferences.axaml` and `src/Resources/Locales/en_US.axaml`. Only the palette keys go into `en_US.axaml` here; the rest come in Task 15.

- [x] **Step 1:** Write the headless tests, using `TestApp` from the existing UiTests project. Render a `ChangeStatusIcon` (14×14) for each `ChangeState` and probe the center-top pixel.
  - `DefaultPaletteMatchesLegacyColorsLight` / `…Dark`: the pixel ≈ the legacy color in that variant's gradient (tolerance ±12 per channel; follow the `HighlightRenderingTests` probe pattern).
  - `CustomColorRepaints`: call `App.SetStatusIconColors("Custom", {Added:"#FF0000FF"})` → the Added icon's pixel turns blue without re-creating the control.
  - `ThemeOverridesStillWin`: load a temp ThemeOverrides file with `BasicColors["ChangeStatus.Added"]`. Its color wins over a Custom palette.
- [x] **Step 2:** `dotnet test tests/SourceGit.UiTests --filter "FullyQualifiedName~StatusIconColorTests"`. Expect red (the editor tests fail, or the probes fail if Task 2 is wrong).
- [x] **Step 3:** Build the editor `UserControl`, bound to `Preferences.Instance`:
  - A preset `ComboBox` (Default / Tower / High contrast / Custom).
  - 8 rows, each with a `ChangeStatusIcon` preview, a label and `v:ColorPicker`. `ColorPicker.Value` is a `uint` ARGB; convert with `Color.FromUInt32`.
  - Editing a picker writes `StatusIconColors[key]` and sets the preset to `Custom`. Replace the dictionary instance so the setter fires.
  - A `Reset` button sets `Default` and clears the dictionary.
  - The Folder color is not exposed as a picker (it is preset-only in v1).
  - Host the editor in the Appearance tab under the Theme Overrides row.
- [x] **Step 4:** Add the keys:
  - `Text.Preferences.Appearance.StatusIconColors`
  - `….StatusIconColors.Preset`
  - `….StatusIconColors.Preset.Default`
  - `….Preset.Tower`
  - `….Preset.HighContrast`
  - `….Preset.Custom`
  - `….StatusIconColors.Reset`

  Reuse `Change.TYPE_DESCS` (via `Models.Change.GetStateDesc` or an equivalent accessor) for the row labels instead of new keys.
- [x] **Step 5:** Re-run the Step 2 command (expect all pass) and the Task 1–2 unit filters.
- [x] **Step 6:** Commit `wct: Appearance status icon color editor`.

### Task 4 (WORKHORSE): M1 gate

- [ ] **Step 1:** Release build as in Task 0 Step 2. Expect the same warning count (no IL2026/IL3050 trimming or AOT warnings).
- [ ] **Step 2:** Full `tests/SourceGit.Tests` and `tests/SourceGit.UiTests`. Expect 0 failures and report both counts:
  - Unit: 396 + 7 + 3 → expect 406 (+1 per preset theory row).
  - UiTests: 72 + 4.
- [ ] **Step 3:** Run the three `dotnet format --verify-no-changes` checks; expect `0`. Then run `node build/scripts/localization-check.js`. Report missing keys but do not commit `TRANSLATION.md` rewrites (`git checkout -- TRANSLATION.md`).
- [ ] **Step 4:** Report. → **REVIEW checkpoint (coordinator):** the reviewer audits Tasks 1–3 together with this gate evidence.
- [ ] **Step 5 (OPERATOR, visual):** both themes, every preset, one custom color. Confirm the Tower preset looks right (P3). M1 may be released on its own after this.

---

## M2 — Single-list view model (no visible UI change)

### Task 5: `StagingState` + `WorkingCopyEntries` (pure)

**Files:** create `src/Models/StagingState.cs`, `src/ViewModels/WorkingCopyEntries.cs`, `tests/SourceGit.Tests/ViewModels/WorkingCopyEntriesTests.cs`.

API:

```csharp
public static class WorkingCopyEntries
{
    // all: WorkingCopy._cached; amendStaged: GetStagedChanges(_cached) when amending, else null.
    public static List<Models.Change> Build(List<Models.Change> all, List<Models.Change> amendStaged, string filter);
    public static Models.StagingState Of(Models.Change c, HashSet<string> amendStagedPaths);
    public static bool DefaultTabIsUnstaged(Models.StagingState s);                       // T1
    public static bool? NextTabAfterRefresh(bool currentIsUnstaged, Models.StagingState s); // T2: null = keep
}
```

Rules (spec §4.2):
- `Staged` = `Index≠None && WorkTree==None`.
- `Unstaged` = `Index==None && WorkTree≠None`.
- `Partial` = both set.
- `Unstageable` = `IsConflicted`.
- **Amend mode:** the index side is "path ∈ amendStagedPaths". `Build` adds amend-only paths (in `amendStaged` but not in `all`) as `Staged` rows.
- **Filter:** case-insensitive `Contains` on `Path`, as in `GetVisibleChanges`.
- **Order:** `Models.FileSort.CompareChangePaths`.

Steps:

- [ ] **Step 1:** Write the tests:
  - A theory over porcelain pairs (`(Index, WorkTree)` → expected state): ` M`, `M `, `MM`, `A `, `AM`, `??`, ` D`, `D `, `R `, `RM`, `UU`.
  - `FilterKeepsMatchingPathsOnly`.
  - `FinderSortOrder`: set `FileSort.FinderStyle` on/off and restore it in `finally` (`file2` before `file10` when on).
  - `AmendOnlyPathAppearsStaged`.
  - `DefaultTab` (T1): Partial → Unstaged; Staged → Staged; Unstaged → Unstaged.
  - `AutoSwitch` (T2): on Unstaged, the file becomes Staged → switch to Staged. On Staged, it becomes Unstaged → switch. On Unstaged, it is still Partial → `null`.
- [ ] **Step 2:** `dotnet test tests/SourceGit.Tests --filter "FullyQualifiedName~WorkingCopyEntriesTests"`. Expect a compile failure.
- [ ] **Step 3:** Implement.
- [ ] **Step 4:** Re-run the Step 2 command. Expect all pass.
- [ ] **Step 5:** Commit `wct: single-list entries and staging state`.

### Task 6: Folder aggregation in `ChangeTreeNode`

**Files:** modify `src/ViewModels/ChangeTreeNode.cs`. Create `tests/SourceGit.Tests/ViewModels/ChangeTreeNodeStagingTests.cs`.

- [ ] **Step 1:** Write the tests, using `ChangeTreeNode.Build(...)` then `ChangeTreeNode.ApplyStagingStates(nodes, Func<Change,StagingState>)`:
  - All children staged → the folder is `Staged`.
  - All unstaged → `Unstaged`.
  - Mixed → `Partial`.
  - One partial child → `Partial`.
  - Nested folders aggregate bottom-up.
  - `compactFolders: true` gives the same results.
  - Unstageable (conflicted) children are ignored. A folder with only unstageable children is `Unstageable`.
- [ ] **Step 2:** `dotnet test tests/SourceGit.Tests --filter "FullyQualifiedName~ChangeTreeNodeStagingTests"`. Expect a compile failure.
- [ ] **Step 3:** Add an observable `StagingState` property and `bool? IsStagedTriState` (`Staged`→true, `Unstaged`→false, `Partial`→null), plus `bool CanToggleStaging`. Implement the static `ApplyStagingStates` as one post-order pass, O(n). Do not change `Build`'s signature or ordering.
- [ ] **Step 4:** Re-run the Step 2 command plus `--filter "FullyQualifiedName~FileSortTests"`. Expect all pass.
- [ ] **Step 5:** Commit `wct: folder staging state aggregation`.

### Task 7: `WorkingCopy` single-list state, `ToggleStagingAsync`, selection translation

**Files:** modify `src/ViewModels/WorkingCopy.cs`. Create `tests/SourceGit.Tests/ViewModels/WorkingCopyToggleTests.cs`. Use `TestSupport/TempRepo.cs` and `TestUndoContext.cs`; see how existing Undo tests construct a `Repository`/`WorkingCopy`, and if a full `Repository` is impractical, test through the same seam the undo tests use.

Add to `WorkingCopy`:
- `bool IsSingleList` → `Preferences.Instance.WorkingCopyLayout == Single`. Refresh on `Preferences.WorkingCopyLayoutChanged`, and unsubscribe where `Repository` unsubscribes `SortOrderChanged`.
- `List<Change> VisibleAll` (from `WorkingCopyEntries.Build` in `SetData`, `Filter`, `UseAmend`), and `HashSet<string> AmendStagedPaths`.
- `ChangeSelection SelectedAll`. When it changes, call `UpdateDetail`. In single mode `UpdateDetail` uses `SelectedAll` and `DiffSide`.
- `bool DiffSideIsUnstaged` (observable):
  - Set by T1 when the single selected file changes.
  - Updated by T2 in `SetData`, when a refresh changes the selected file's state.
  - Set by the tab strip. The setter calls `UpdateDetail()`.
- `bool CanShowStagedTab` / `CanShowUnstagedTab`, for the selected single file.
- `Task ToggleStagingAsync(IList<Change> changes)`. The direction rule (C1/C2) uses the first change:
  - Unstaged or Partial → stage every change that has a working-tree side, via `StageChangesAsync(list, null)`.
  - Staged → unstage all, via `UnstageChangesAsync(list, null)`.
  - Unstageable entries are skipped.
- `Task ToggleFolderAsync(ChangeTreeNode folder)`: collect the descendants. If the folder is Staged → unstage all; otherwise stage all (C2).
- Selection translation on a layout switch (§4.6):
  - Split → Single: `SelectedAll` = union of the two selections.
  - Single → Split: files with a working-tree side go to `SelectedUnstaged`; the rest go to `SelectedStaged`.
- `SetData` keeps `SelectedAll` by path, like `SelectedUnstaged`. When nothing is selected and there are conflicts, select the first conflict (as today).

Steps:

- [ ] **Step 1:** Write the tests, each on a real temp repo:
  - `UnstagedToStaged`
  - `StagedToUnstaged`
  - `PartialStagesRest` (C1): `MM` → after the toggle the file is `M ` (`git status --porcelain`).
  - `FolderPartialStagesAll` (C2)
  - `MultiSelectionUsesFirstRowDirection`
  - `ConflictedSkipped`
  - `EachToggleIsOneUndoEntry`: after each toggle the undo stack depth goes up by exactly 1, and undo restores the previous `git diff --cached --name-status`.
  - `SelectionTranslationSplitToSingle` / `SingleToSplit`
  - `DefaultTabFollowsT1`
  - `AutoSwitchAfterStagingLastUnstagedHunk` (T2)
- [ ] **Step 2:** `dotnet test tests/SourceGit.Tests --filter "FullyQualifiedName~WorkingCopyToggleTests"`. Expect a compile failure.
- [ ] **Step 3:** Implement. Do not change the behaviour of the existing Split properties.
- [ ] **Step 4:** Re-run the Step 2 command plus `--filter "FullyQualifiedName~WorkingCopyEntriesTests|FullyQualifiedName~ChangeTreeNodeStagingTests|FullyQualifiedName~IndexChange"`. Expect all pass.
- [ ] **Step 5:** Commit `wct: WorkingCopy single-list state and staging toggle`.

### Task 8 (WORKHORSE): M2 gate

- [ ] **Step 1:** Release build (warning count unchanged), the full unit suite and the full UiTests suite (expect 72 + M1's 4 unchanged), then the three format checks.
- [ ] **Step 2:** Report counts. → **REVIEW checkpoint (coordinator)** on Tasks 5–7 + this evidence, before any M3 view work.

---

## M3 — Single-list view, layout toggle, diff tabs

### Task 9: Headless `WorkingCopyHarness`

**Files:** create `tests/SourceGit.UiTests/WorkingCopyHarness.cs`, plus fixture helpers in `tests/SourceGit.UiTests/Fixtures.cs`: `WithPartialFile`, `WithFolderMix`, `WithConflict`.

- [ ] **Step 1:** Model the harness on `DiffHarness.cs`:
  - It builds `ViewModels.Repository(false, path, gitDir)`, loads the working copy and hosts `Views.WorkingCopy` in a headless `Window`.
  - It exposes `SetLayout(WorkingCopyLayout)`, `Rows`, `CheckBoxOf(path)`, `ClickCheckBox(path)`, `Select(path)`, `DiffTabs`, `CurrentDiffIsUnstaged`, `WaitForRefreshAsync()`, `Dispose` (restores preferences).
- [ ] **Step 2:** Add a smoke test `HarnessHostsSplitWorkingCopy` (Split layout shows two `ChangeCollectionView`s). `dotnet test tests/SourceGit.UiTests --filter "FullyQualifiedName~WorkingCopyHarness"`. Expect a pass.
- [ ] **Step 3:** Commit `wct: headless WorkingCopy harness`.

### Task 10: Checkbox column in `ChangeCollectionView`

**Files:** modify `src/Views/ChangeCollectionView.axaml(.cs)` and `src/Views/ChangeStatusIcon.cs`. Create `tests/SourceGit.UiTests/SingleListTests.cs`. The first tests here only use the control and do not need Task 11.

- [ ] **Step 1:** Write the tests:
  - `CheckBoxHiddenByDefault`
  - `CheckBoxStatesRenderTriState`: a list of `M `, ` M`, `MM` and `UU` changes, with `ShowStagingCheckBox=true` and a `StagingStateProvider`, shows `true` / `false` / `null` / hidden.
  - `ClickRaisesToggleAndKeepsSelection`
  - `AutoIconShowsWorktreeStateWhenPresent`
- [ ] **Step 2:** `dotnet test tests/SourceGit.UiTests --filter "FullyQualifiedName~SingleListTests"`. Expect a compile failure.
- [ ] **Step 3:** Implement:
  - `ShowStagingCheckBox` (bool) and `StagingStateProvider` (`Func<Change, StagingState>`) direct properties.
  - A routed `StagingToggleRequested` event with args `(IList<Change> changes, ChangeTreeNode folder)`.
  - In the three DataTemplates, a leading 16 px `CheckBox` with `IsThreeState="True"`, `Focusable="False"` and `IsVisible` = `ShowStagingCheckBox && canToggle`.
    - For tree rows, `IsChecked` binds one-way to `IsStagedTriState`.
    - For list and grid rows, use a small `StagingRow` wrapper or a `FuncMultiValueConverter`.
  - `PointerPressed` on the checkbox is handled. It raises `StagingToggleRequested` and does not change selection. When the clicked row is part of a multi-selection, the event carries the whole selection.
  - `ChangeStatusIcon.Mode` enum `{Unstaged, Staged, Auto}`, defaulting to the existing `IsUnstagedChange` mapping. `Auto` uses `WorkTree` if it is not `None`, else `Index`.
- [ ] **Step 4:** Re-run the Step 2 command. Expect all pass. The existing 72 UiTests filter `FullyQualifiedName~Smoke` must still pass.
- [ ] **Step 5:** Commit `wct: staging checkbox column in change lists`.

### Task 11: Single-list layout + toggles (Preferences and toolbar)

**Files:** modify `src/Views/WorkingCopy.axaml(.cs)`, `src/Views/Preferences.axaml` and `src/Resources/Locales/en_US.axaml`. Add the layout keys now:
- `Text.Preferences.General.WorkingCopyLayout`
- `.Split`
- `.Single`
- `Text.WorkingCopy.Changes`
- `Text.WorkingCopy.LayoutToggle`

- [ ] **Step 1:** Extend `SingleListTests` (they use the harness):
  - `SingleLayoutShowsOneListWithAllPaths`
  - `ToolbarToggleSwitchesLayoutAndPersists`
  - `ClickingCheckboxStagesFile`: after `WaitForRefreshAsync`, the checkbox is `true` and `git diff --cached --name-only` lists the file.
  - `FolderCheckboxStagesAll`
  - `SplitLayoutUnchanged`: two lists with the same row counts as before.
- [ ] **Step 2:** Run the targeted filter → red.
- [ ] **Step 3:** In `WorkingCopy.axaml`, wrap the existing Unstaged/Splitter/Staged rows in a panel visible when `!IsSingleList`, and add a sibling panel visible when `IsSingleList`. The sibling panel contains:
  - A toolbar: icon, `Text.WorkingCopy.Changes` + count, loading icon, and the existing assume-unchanged, include-untracked, `Stage All` and `Unstage All` buttons. The hotkeys move with them: `Stage All` keeps its current hotkey and `Unstage All` keeps ⌘⇧U. Each hotkey is bound only on the visible panel, so there is no double binding.
  - One `ChangeCollectionView` with `ShowStagingCheckBox=True`, `Changes={Binding VisibleAll}` and `Selection={Binding SelectedAll}`.

  Add a `ToggleButton` (layout icon) next to `ChangeViewModeSwitcher`, bound to `Preferences.Instance.WorkingCopyLayout` via a converter (L1). In `Preferences.axaml` (General tab), add two `RadioButton`s for the layout.
- [ ] **Step 4:** In `WorkingCopy.axaml.cs`, handle `StagingToggleRequested`: a folder goes to `vm.ToggleFolderAsync`, otherwise `vm.ToggleStagingAsync`. Supply `StagingStateProvider = c => WorkingCopyEntries.Of(c, vm.AmendStagedPaths)`, and apply `ChangeTreeNode.ApplyStagingStates` after every tree rebuild (`UpdateDataSource`).
- [ ] **Step 5:** Re-run the targeted filter → green. Run `dotnet build src/SourceGit.csproj -c Debug` → 0 errors.
- [ ] **Step 6:** Commit `wct: single-list Working Copy layout and toggles`.

### Task 12: Diff `Unstaged | Staged` tabs

**Files:** modify `src/Views/WorkingCopy.axaml(.cs)` and `en_US.axaml` (`Text.WorkingCopy.DiffTab.Staged`, `Text.WorkingCopy.DiffTab.Unstaged`). Create `tests/SourceGit.UiTests/DiffTabsTests.cs`.

- [ ] **Step 1:** Write the tests:
  - `PartialFileOpensOnUnstaged` (T1)
  - `StagedOnlyFileOpensOnStagedAndUnstagedTabDisabled`
  - `SwitchingTabShowsStagedHunk`
  - `TabsHiddenInSplitLayout`
  - `TabsHiddenForConflict`
  - `AutoSwitchWhenLastUnstagedHunkStaged` (T2)
  - `LineStagingInUnstagedTab`: gutter-select a `+` line. The popup reads "Stage Line" / "Discard Line", and Stage moves exactly that line.
  - `LineUnstagingInStagedTab`: the popup reads "Unstage Line" and moves exactly that line back.

  Reuse the `DiffHarness` gutter and popup helpers by looking up the `TextDiffView` inside the hosted `WorkingCopy`.
- [ ] **Step 2:** `dotnet test tests/SourceGit.UiTests --filter "FullyQualifiedName~DiffTabsTests"` → red.
- [ ] **Step 3:** In the right column of `WorkingCopy.axaml`, above the `ContentControl` for `DetailContext`, add a 26 px row with two tab-styled `RadioButton`s. It is visible when `IsSingleList && DetailContext is DiffContext`, which a `ShowDiffTabs` VM property exposes.
  - `IsChecked` binds to `DiffSideIsUnstaged`, two-way through a bool/inverse converter.
  - `IsEnabled` binds to `CanShowUnstagedTab` / `CanShowStagedTab`.
  - No hotkeys (K2).

  `DiffView.axaml` is **not** modified.
- [ ] **Step 4:** Re-run the targeted filter → green. Then run `dotnet test tests/SourceGit.UiTests --filter "FullyQualifiedName~LineActionTests|FullyQualifiedName~PopupLabelTests"` (LS regressions) → green.
- [ ] **Step 5:** Commit `wct: Staged/Unstaged diff tabs in single-list layout`.
- [ ] **Step 6 → REVIEW checkpoint (coordinator):** first a WORKHORSE runs the Task 8 Step 1 gate; then a reviewer audits Tasks 9–12 together with that gate evidence.

### Task 13 (OPERATOR, visual): M3 look & feel

- [ ] Both themes in single layout: checkbox alignment in list/grid/tree, tri-state glyph legible, tab strip spacing, toolbar toggle icon. Split layout looks unchanged.

---

## M4 — Integration polish & full gate

### Task 14: Keyboard + merged context menu

**Files:** create `src/Views/WorkingCopyContextMenus.cs`. Modify `src/Views/WorkingCopy.axaml.cs` and `tests/SourceGit.UiTests/SingleListTests.cs`.

- [ ] **Step 1:** Write the tests:
  - `SpaceTogglesSelection` (C1 direction).
  - `EnterTogglesSelection`.
  - `DeleteOpensDiscardOnlyForRowsWithWorktreeSide`: for a staged-only selection the discard is not offered.
  - `ContextMenuUnionItems`:
    - Staged-only row → `Unstage`, no `Stage`.
    - Unstaged-only row → `Stage` + `Discard`.
    - Partial row → `Stage`, `Unstage` and `Discard`.
    - Common items present: Open, Reveal, History, Copy Path.
  - `CmdF_FocusesFilter`.
- [ ] **Step 2:** Run the targeted filter → red.
- [ ] **Step 3:** Move the menu-item factories into `WorkingCopyContextMenus` (static helpers taking `repo, vm, changes`). Factor them out of `CreateContextMenuForUnstagedChanges` / `CreateContextMenuForStagedChanges`, **without** changing the item order or content of the existing two menus. The split-layout tests in Step 4 prove this. Add `CreateContextMenuForSingleList(repo, vm, selection)` per spec §4.5, and an `OnSingleListKeyDown` mirroring `OnUnstagedKeyDown`.
- [ ] **Step 4:** Re-run the targeted filter → green. Add one split-layout UiTest, `SplitMenusUnchanged`, asserting the headers of both existing menus for a fixed fixture. Capture the expected header lists **before** Step 3 by running the test against the unmodified code.
- [ ] **Step 5:** Commit `wct: single-list keyboard and context menu`.

### Task 15: Localization keys audit

**Files:** modify `src/Resources/Locales/en_US.axaml`.

- [ ] **Step 1:** `grep -rhoE 'Text\.[A-Za-z0-9_.]+' src/Views src/ViewModels | sort -u > /tmp/used; grep -oE 'x:Key="Text\.[^"]+"' src/Resources/Locales/en_US.axaml | sed 's/x:Key="//;s/"//' | sort -u > /tmp/defined; comm -23 /tmp/used /tmp/defined`. The keys in the comparison have the `Text.` prefix and `App.Text` uses names without it, so normalise both sides before comparing. Expect no WC-T key to be missing.
- [ ] **Step 2:** Check that every key added in Tasks 3, 11 and 12 is in alphabetical order inside its block. Fix the order if not. Commit `wct: localization keys`, but only if something changed.

### Task 16: Integration regression tests (LS, FS, undo, amend, conflicts)

**Files:** extend `tests/SourceGit.UiTests/SingleListTests.cs` and `tests/SourceGit.Tests/ViewModels/WorkingCopyToggleTests.cs`.

- [ ] **Step 1:** Add the tests:
  - `UndoAfterCheckboxRestoresUncheckedBox`: UI, ⌘Z through the repository undo command.
  - `UndoAfterFolderToggleRestoresPartial`
  - `FinderSortAppliesToSingleList`: UI, on/off.
  - `AmendModeShowsCommitFilesChecked`
  - `ConflictRowHasNoCheckboxAndShowsConflictPanel`
  - `FilterAppliesToSingleList`
  - `LayoutSwitchKeepsSelection`
- [ ] **Step 2:** Run the targeted filters (`SingleListTests`, `WorkingCopyToggleTests`). Fix any production bug the tests expose inside WC-T files only. If a fix needs LS, FS or undo code changed, stop and escalate to the coordinator.
- [ ] **Step 3:** Commit `wct: integration regression tests`.

### Task 17 (WORKHORSE): Final gate

- [ ] **Step 1:** `dotnet build-server shutdown; dotnet build src/SourceGit.csproj -c Release 2>&1 | tail -5` → 0 errors and the Task 0 warning count (AOT-clean: no IL2026/IL3050/IL2104).
- [ ] **Step 2:** Run the full `tests/SourceGit.Tests` and full `tests/SourceGit.UiTests` → 0 failures. Report both counts and the delta vs Task 0 (396 / 72).
- [ ] **Step 3:** Run the three `dotnet format --verify-no-changes` checks → `0`. Then run `node build/scripts/localization-check.js`: report the WC-T keys missing per locale (expected; en_US only) and discard the `TRANSLATION.md` rewrite.
- [ ] **Step 4:** Optional AOT smoke: `dotnet publish src/SourceGit.csproj -c Release -r osx-arm64` (needs the AvaloniaEdit submodule initialised) → exit 0.
- [ ] **Step 5:** Report. → **REVIEW checkpoint (coordinator):** final reviewer audit of the whole WC-T diff (`git diff 962fb0de..HEAD -- src tests`) with this evidence, and a Gate verdict.

### Task 18 (OPERATOR / agent QA on the real app)

Agent-driven through orca computer-use with screenshots, as for LS. The operator reviews only the visual items.

- [ ] Palette: each preset + a custom color in light and dark. A ThemeOverrides file still wins.
- [ ] Split layout: identical to before (screens side by side with v2026.25+undo.4).
- [ ] Single layout: checkbox ☐→☑, ☑→☐, ▣→☑, folder ▣→☑. ⌘Z after each restores the previous box.
- [ ] Diff tabs: T1 defaults, the disabled tab, T2 auto-switch, and line stage/unstage/discard in the right tab.
- [ ] Finder sort on/off in single list, amend mode, a merge-conflict repo, and the filter box.
- [ ] Keyboard: Space/Enter/Delete/⌘O/⌘C/⌘F, ⌘⇧U, and Stage All.

---

## Deferred

- **M5 — Tower commit-box placement (spec §4.6 L2-B):** optional and not scheduled. Needs a new operator go-ahead and its own plan addendum.
- Folder color as a user picker. Per-variant (light/dark) custom colors (spec P2-C).
