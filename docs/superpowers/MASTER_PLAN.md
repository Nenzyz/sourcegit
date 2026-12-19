# Master Plan — Tower-style Undo (Cmd+Z / ⇧Cmd+Z) for SourceGit

Fork: `Nenzyz/sourcegit` (origin); upstream `sourcegit-org/sourcegit` tracked as `upstream`.
Own implementation, fork-only (not upstreamed). Tower 18.0 behaviour is the reference.

## Portfolio-wide constraints

- Per-repository undo/redo history, **30 steps** (Tower parity; changed from 5 on 2026-12-18), in memory only (cleared on restart / repo close).
- Redo supported (⇧Cmd+Z / Ctrl+Shift+Z).
- **No stale-state check** before undo — the reverse runs as recorded (Tower parity; operator decision).
- Undo/redo disabled while a repository popup action or another undo/redo is running.
- An entry is recorded only after its action succeeds; a failed undo/redo drops the entry.
- Per-action undo records + shared working-tree snapshot service; snapshot objects pinned under `refs/sourcegit/undo/<id>` and released when the entry leaves the history.
- Changes kept self-contained (new files + small record calls) to ease merging upstream releases.
- Cmd+Z must not hijack text-editing undo inside text inputs.
- Clone and init are out of scope for every phase.

## Reference material

- Tower behaviour (IDA reverse-read of Tower 18.0): per-repo `GTUndoController`, cap 30, redo, lock while running, invalidate on failure, patch+backup snapshots, merge undo = abort or `reset --hard` with autostash.
- Prior art (inspiration only, no code reuse): upstream PR #2875 (reflog undo), forks lyh-ADT (undoable discard), CreamelStudio (recovery refs).

## Plans

### P1 — Undo foundation + everyday actions
- **Outcome:** Cmd+Z / ⇧Cmd+Z undo and redo, per repository, for: commit/amend, stage/unstage (files, hunks, all), discard (files, hunks, all), create branch, delete branch(es) (local part), delete tag(s) (local part), checkout (branch/detached), stash save / drop / apply-pop.
- **Status:** done — T19 operator manual QA passed 2026-12-18; T0–T18 done, all reviews approved. Since then: depth 30 (Tower parity, 7574d274) and checkout undo/redo never forces — auto-stash incl. untracked, pop by sha (1ea4436e, f81683a4, 69db1480). Final gate at 69db1480: Release 0 errors, 2 upstream NU1903 warnings (also on master), tests 138/138, formats clean. Waiting on T19 operator manual QA.
- **Spec:** `docs/superpowers/specs/2026-12-17-undo-phase1-design.md` (approved; commit d5538f97 on `feature/undo-p1`)
- **Plan:** `docs/superpowers/plans/2026-12-17-undo-phase1.md` (commit 60ff0fb2 on `feature/undo-p1`) — T0–T19; T0/T18 workhorse, T19 operator manual QA.
- **Prerequisites:** done in T0 — .NET SDK 10.0.400 (asdf, home level), AvaloniaEdit submodule initialised. Test project `tests/SourceGit.Tests` (xUnit, temp git repos) created in T1.
- **Known traps:** two workers building/testing in the same worktree collide on `SourceGit.pdb` (run `dotnet build-server shutdown` and retry), and temp-file tests (`FailedCaptureLeavesNoTempFiles`) see the other worker's files in the shared system temp dir — never run a gate while another worker is building or testing in the same worktree — and the system temp dir is shared ACROSS worktrees too, so temp-file tests must only count their own files.
- **Limitations:** remote side of branch/tag deletion not undone (P4); dropped stash returns at top of list; stage/unstage not recordable during an in-progress merge conflict.

### P2 — History-rewriting undo
- **Outcome:** undo/redo for merge, rebase / interactive rebase, cherry-pick, revert, reset, reword/squash/fixup, and Continue/Commit/Abort of an in-progress operation — all exactly as Tower does them (operator 2026-12-18: "make same as Tower"). Fast-forward and reset-without-checkout dropped (Tower does not undo them); pull not undoable.
- **Status:** in progress — T0–T16 done, all reviews approved (2026-12-18); final gate at 7afed7ba: Release 0 errors (only the 2 upstream NU1903 warnings — AOT-clean), tests 232/232, formats clean, l10n check OK. Waiting on T17 operator manual QA. Operator: no size cap on nested-repo backups (Tower parity).
- **Spec:** `docs/superpowers/specs/2026-12-18-undo-phase2-design.md` (ff4ba50f, 01c73773; Tower evidence in Appendix A)
- **Plan:** `docs/superpowers/plans/2026-12-18-undo-phase2.md` (ee4ca751) — T0–T17; T0/T12/T16 workhorse gates, T17 operator manual QA.
- **Limitations:** replay-based undo/redo fails (entry dropped) if git does not stop where it did originally; nested-repo backups copy whole directories into the SourceGit cache dir (can be large).
- **Also in scope (from the Tower comparison, `docs/superpowers/research/2026-12-17-tower-undo-comparison.md`):** keep stage/discard undoable during a merge conflict (snapshot + recreate unmerged entries, as Tower does); submodule state in snapshots; protect nested-repository contents on restore.

### P3 — Refs, files & config undo
- **Outcome:** undo/redo for rename branch, create tag, remove/move file, set upstream, edit branch description, add/delete/edit remote, clear stashes, assume-unchanged / ignore.
- **Status:** preparation — not started; depends on P1.

### P4 — Remote-affecting undo
- **Outcome:** undo/redo for publish branch, push tag, delete remote tag/branch — including restoring the remote branch (push back + re-set upstream) when undoing a single-branch delete that also deleted its remote, as Tower does; requires confirmation since it changes the remote.
- **Status:** preparation — not started; depends on P1.

### P5 — Beyond Tower
- **Outcome:** undo/redo for submodules, worktrees, LFS track/lock, git-flow, plus non-Tower extras: fetch (ref restore), push of existing commits (force-with-lease), export outputs.
- **Status:** preparation — not started; depends on P1.

---

# Other fork features (outside the undo portfolio)

### LS — Line-level staging (Tower parity)
- **Outcome:** in the diff view, the user can select individual lines: in an unstaged diff the selected lines are staged or discarded (buttons read "Stage Line(s)" / "Discard Line(s)"); in a staged diff the selected lines are unstaged ("Unstage Line(s)"). With no line selection, the existing hunk/block behaviour is unchanged. Behaviour mirrors Git Tower.
- **Status:** in progress — code complete at e0f7b3fc (2026-12-18): line stage/unstage/discard + all review fixes, K no-EOL bug and the SAME upstream whole-hunk bug fixed (raw-diff route when ignore prefs on, all-or-nothing, one undo entry per action), headless UI tests (tests/SourceGit.UiTests, 58) merged, slnx fixed. Gates: Release 0 errors (2 upstream NU1903), SourceGit.Tests 372/372, UiTests 58/58, formats clean. Agent QA on the real app: all click-path rows PASS; keyboard-chord rows covered by headless tests. Pending: real-app re-check of K (operator must quit SourceGit) or operator waives it. Side finds: upstream race in Command.cs fixed (dcb2b5c1, 48a6c4ca).
- **Plan:** `docs/superpowers/plans/2026-12-18-line-staging.md` (281c2ba0) — T0–T8; T0/T7 workhorse, T8 operator QA; reviews after T2, T4, T6.
- **Spec:** `docs/superpowers/specs/2026-12-18-line-staging-design.md` (be051b5a, e428b979, 6b784d30)
- **Verification (operator 2026-12-18):** manual QA is delegated to agents — an agent drives the real built app via orca computer-use through the LS (A–O) and undo P2 (T17) checklists with git + screenshot evidence; plus Avalonia headless UI tests for line staging (branch `feature/ls-headless-tests`). The operator only reviews visual-only items.
- **Constraints:** Tower parity (operator rule); own implementation (fork prior art such as bertyhell's line-staging commit is inspiration only); line stage/unstage must stay undoable with ⌘Z via the existing undo recording (IndexState); self-contained changes; never run a gate while another worker builds/tests in the same worktree.

### FS — Finder-style file sorting (Appearance option)
- **Outcome:** a Preferences → Appearance option that sorts file and folder entries the way macOS Finder does: one natural, case-insensitive, locale-aware name order (numbers compared by value: "file2" before "file10"), with folders mixed in by name — no "folders first". Off by default; when off, current ordering is unchanged.
- **Status:** code complete 2026-12-18 — `feature/finder-sort` at 5f1461f2 (on line-staging 3b5d0af8), worktree ~/orca/workspaces/sourcegit/finder-sort; reviewed (approved; fixes: tree/list consistency, / only, span-based, Repository event leak via DirHistories fixed, CompareInfo race fixed); gate: Release 0 errors (2 upstream NU1903), SourceGit.Tests 396/396, UiTests 58/58, formats clean. Not pushed. Operator visual check of the toggle + sorted tree still worthwhile.
- **Constraints:** applies to every place SourceGit lists files/folders by path (changes trees and lists, commit/revision file trees, compare views, etc. — implementor inventories them); setting persists with the other preferences and works on all platforms; AOT-clean (preferences JSON uses the source-generated context); self-contained changes.

### WC-T — Tower-style single-tree Working Copy & status icon color palette
- **Outcome:** (1) an opt-in mode that replaces the split Staged/Unstaged panes with a single file tree/list with staging checkboxes (checked / unchecked / indeterminate for partially staged), paired with Staged/Unstaged tabs inside the diff view (same as Tower); (2) a customizable color palette for change-status icons (modified, added, deleted, untracked, renamed, copied, conflicted, etc.).
- **Status:** shipped 2026-12-20 in release `v2026.25+nenz` — WC-T ships Tower single-list mode, `Unstaged | Staged` diff tabs, status/ref icon color palette (Default / Tower / HighContrast presets, compact 3-col popover pickers, exact Tower 11-swatch preset), Tower visual polish (thin hollow chevrons, solid folders, borderless checkbox, non-italic labels), the opt-in `PinStagingStatusColumn` fixed left column, and intent-to-add (`git add -N`, `" A"`) fixes (parsed as `Untracked`; unstaging `Added`/intent-to-add auto-enables `IncludeUntracked` so files never vanish under `-uno`). Final gate at `a3d12a12` PASS: Release 0 errors (2 baseline NU1903), `SourceGit.Tests` 463/463, `SourceGit.UiTests` 124/124, 3x `dotnet format` clean, `localization-check.js` EXIT=0. M5 (Tower commit-box placement) optional/deferred.
- **Plan:** `docs/superpowers/plans/2026-12-19-tower-working-copy-and-status-colors.md` (2a2649d5) — M1 (T0–T4 palette), M2 (T5–T8 single-list VM), M3 (T9–T13 single-list UI + toggle + diff tabs), M4 (T14–T18 integration + final gate + QA); reviews after T4, T8, T12, T17.
- **Spec:** `docs/superpowers/specs/2026-12-19-tower-working-copy-and-status-colors-design.md` (2a2649d5)
- **Constraints:** off by default (split mode unchanged); Tower parity; line-level staging, Finder-style sorting, and undo/redo (⌘Z) must keep working in both modes; preferences persist and stay AOT-clean (source-generated JSON context); self-contained changes; no direct edits to code until spec is approved.

## Releases (fork)
- `v2026.25+undo` (2026-12-18) — undo P1+P2 preview; tag on `feature/undo-p2` + CI workaround commit 542af79f.
- `v2026.25+undo.2` (2026-12-18) — undo + line-level staging + Finder-style sort + two upstream bug fixes; code = `master` adcb1104; tag on branch `release/2026.25-undo.2` (= master + CI workaround e99717f1). https://github.com/Nenzyz/sourcegit/releases/tag/v2026.25%2Bundo.2
- `v2026.25+undo.3` (2026-12-19, removed — superseded by `.4`) — line-mode selection frame round 1 (per-run frames in unified view, operator-verified); code = `master` 5b60ce13; tag on branch `release/2026.25-undo.3` (= master + CI workaround 85935e62).
- `v2026.25+undo.4` (2026-12-19) — line-mode selection frame rounds 1+2 (per-run frames in unified & side-by-side panes, viewport-spanning runs) + `SelectedRowRuns` perf fix (`fab7c7f3`); code = `master` 962fb0de; tag on branch `release/2026.25-undo.4` (= master + CI workaround 0f767a72). https://github.com/Nenzyz/sourcegit/releases/tag/v2026.25%2Bundo.4
- `v2026.25+nenz` (2026-12-20) — WC-T: Tower single-list Working Copy mode with `Unstaged | Staged` diff tabs, status & ref icon color palette (Default / Tower / HighContrast presets, exact Tower 11-swatch preset, compact popover pickers), Tower visual polish, opt-in `PinStagingStatusColumn`, intent-to-add (`" A"`) fixes; code = `master` a3d12a12; tag on branch `release/2026.25-nenz` (= master + CI workaround 85935e62).
- Release mechanics: GitHub macOS arm64 runners were unavailable both times → the release branch drops the Apple Silicon CI job and packages macOS on the Intel runner; the Apple Silicon zip is built locally from the same code (`dotnet publish -r osx-arm64` + `build/scripts/package.osx-app.sh`) and uploaded by hand. Versions must not contain '-' (rpm). "Notify Homebrew Tap" workflow is disabled in the fork's Actions settings.
