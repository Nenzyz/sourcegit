# Undo Phase 1 — Foundation + Everyday Actions (Design)

- **Date:** 2026-12-17
- **Master plan entry:** P1 in `docs/superpowers/MASTER_PLAN.md`
- **Branch:** `feature/undo-p1` (fork `Nenzyz/sourcegit`, fork-only)
- **Reference behaviour:** Tower 18.0. Standing operator rule: where Tower's behaviour answers a design question we adopt it; implementation-only choices are decided here and marked **(impl. decision)**.

## Goal

Cmd+Z / ⇧Cmd+Z (Ctrl+Z / Ctrl+Shift+Z on Windows/Linux) undo and redo the last repository actions, per repository, for:

commit / amend · stage / unstage (files, hunks, all) · discard (files, hunks, all) · create branch · delete branch(es) (local part) · delete tag(s) (local part) · checkout (branch / detached) · stash save / drop / apply / pop.

Out of scope: clone/init (all phases); everything listed under P2–P5 in the master plan (merge, rebase, cherry-pick, revert, reset, fast-forward, rename branch, create tag, remote-affecting operations, submodules, worktrees, …).

## Behaviour rules (operator decisions, Tower parity)

1. History is per repository, **30 undo steps** (Tower parity, changed 2026-12-18), in memory only — cleared on app restart and on repository close.
2. Redo is supported. Recording a new action clears the redo list.
3. **No stale-state check**: an undo/redo runs the recorded reverse as-is, even if the repository changed since.
4. Undo/redo is unavailable while a repository popup action is running or another undo/redo is running.
5. An entry is recorded only after its action succeeds. If its undo or redo fails, the entry is dropped.
6. Cmd+Z must not hijack text-editing undo inside text inputs.

## Section 1 — Architecture (approved)

| Unit | Location | Purpose |
|---|---|---|
| `UndoableAction` (abstract) | `src/Models/UndoableAction.cs` | `Name`; `Task<bool> UndoAsync(IUndoContext)`, `Task<bool> RedoAsync(IUndoContext)`; `Task ReleaseAsync(IUndoContext)` (deletes pinned snapshot refs; default no-op). |
| `IUndoContext` | `src/Models/IUndoContext.cs` | What an action may touch: `RepoPath`, `GitDir`, `ICommandLog Log`, `void RestoreCommitMessage(string)`, `string CurrentCommitMessage`. **(impl. decision)** — Section 1 said `UndoAsync(repo)`; an interface keeps actions testable against temp repos without a live `ViewModels.Repository`. |
| `UndoStack` | `src/ViewModels/UndoStack.cs` | One per `Repository`. Undo + redo lists, capacity 30 each (drop oldest, releasing its refs). `Record(action)` pushes and clears/releases redo. `UndoAsync()/RedoAsync()` move entries between lists; failure drops the entry. Exposes `CanUndo`, `CanRedo`, `UndoName`, `RedoName`, `IsBusy` (observable). |
| Repository adapter | `src/ViewModels/Undo/RepositoryUndoContext.cs` | Implements `IUndoContext` over `ViewModels.Repository` (commit message ↔ `WorkingCopy.CommitMessage`, log ↔ `repo.CreateLog("Undo: …")`). |
| Action classes | `src/ViewModels/Undo/*.cs` | One class per action family (Section 2). |
| Snapshot service | `src/Commands/WorkingTreeSnapshot.cs` + `src/Models/WorkingTreeSnapshot.cs` | Capture/restore/release (Section 3). |
| Git wrappers | `src/Commands/` | `WriteTree`, `ReadTree`, `CommitTree`, `UpdateRef`, `StashStore`, `ForEachRef` (only what is not already present; existing `Command` pattern). |
| Hotkey router | `src/Views/UndoHotkeys.cs` | Single place for Undo/Redo key handling (Section 4). |

Recording points (each a few lines beside the existing `CreateLog` calls): popup `Sure()` methods of `Discard`, `CreateBranch`, `DeleteBranch`, `DeleteMultipleBranches`, `DeleteTag`, `DeleteMultipleTags`, `Checkout`, `CheckoutDetached`, `StashChanges`, `DropStash`, `ApplyStash` (pop = apply with "drop after apply"); `WorkingCopy.StageChangesAsync / UnstageChangesAsync / CommitAsync`; the three hunk handlers in `Views/TextDiffView.axaml.cs` (`OnStageChunk`, `OnUnstageChunk`, `OnDiscardChunk`), routed through a helper in `src/ViewModels/Undo/UndoRecorder.cs` so the view gains one call each.

Snapshot objects are pinned under `refs/sourcegit/undo/<id>/…` and released when the entry leaves history; leftovers are removed when a repository opens.

## Section 2 — Per-action records (approved)

| Action | Records | Undo | Redo |
|---|---|---|---|
| Commit / amend | HEAD before/after, message, amend flag | `reset --soft <before>`; put the message back in the commit editor if it is empty; initial commit → `update-ref -d HEAD` | `reset --soft <after>`; clear the editor if it still holds that message |
| Stage / unstage (files, hunks, all) | index tree before/after (`write-tree`) | `read-tree <before>` | `read-tree <after>` |
| Discard (files, hunks, all) | working-tree snapshot of affected paths (all paths for "discard all"); the discard parameters (change list / patch text / all-mode flags) | restore snapshot | re-run the same discard |
| Create branch | name, sha, checked-out?, previous HEAD (branch name or sha), local-changes mode + snapshot if discarded | if checked out: checkout previous (+restore snapshot); `branch -D <name>` | `branch <name> <sha>` (+ checkout with recorded mode) |
| Delete branch(es) | per branch: name, sha, upstream | `branch <name> <sha>` + `branch <name> -u <upstream>` | `branch -D <name>` |
| Delete tag(s) | per tag: name + target object (unpeeled; annotated tags keep their tag object) | `update-ref refs/tags/<name> <obj>` | `tag -d <name>` |
| Checkout (branch / detached) | previous HEAD, target, local-changes mode; snapshot when mode = Discard | checkout previous; **never forced** (Tower parity): if the tree/index is dirty at undo/redo time (including edits made after the checkout) it is auto-stashed (including untracked files, excluding ignored; popped later by sha), checked out, the Discard snapshot restored (undo), then the stash re-applied; a conflicting re-apply keeps the stash, fails the undo/redo (entry dropped) and logs that the changes are safe in the stash; clean tree → plain checkout | same non-forcing checkout of the target |
| Stash save | stash sha, options, snapshot before | restore snapshot, then drop the stash found by sha **(impl. decision, see below)** | re-run the stash with the same options |
| Stash drop | sha + message | `stash store -m <msg> <sha>` | find by sha, drop |
| Stash apply / pop | snapshot before, stash sha + message, was-pop | restore snapshot (+ `stash store -m <msg> <sha>` if popped) | re-apply / re-pop, stash found by sha |

Refinement **(impl. decision)**: stash-save undo restores the pre-stash snapshot and drops the stash by sha instead of `stash pop --index`. Same user-visible outcome, and it also works for the "keep index" / "keep all" after-stash modes, where `pop` would conflict with the changes still present.

Not recorded (action runs normally, user is told it cannot be undone — see Section 5):
- stage/unstage while an unmerged conflict exists (`write-tree` fails);
- stash save that produced more than one stash entry (old-git batched pathspec path);
- branch deletion that also removed a worktree;
- "checkout and fast-forward" (P2).

Limits: remote part of branch/tag deletion is not undone — names carry "(local)" when a remote deletion also happened; a dropped stash returns at the top of the list.

## Section 3 — Working-tree snapshot service (approved)

**Capture** `CaptureAsync(repoPath, paths | all, includeIgnored)`:
1. `git write-tree` → index tree **I**. Failure (unmerged entries) → capture returns null; the caller runs the action unrecorded.
2. Worktree tree **W**: copy the index (`git rev-parse --git-path index`) to a temp file, run `git add -A [-f] -- <paths>` and `git write-tree` with `GIT_INDEX_FILE=<temp>`, delete the temp file. Covers modified, deleted and untracked files without copying files. (`-f` only when ignored files are included.) A missing index (unborn repo) is handled by starting from an empty temp index.
3. Wrap I and W with `git commit-tree` (parent HEAD when it exists) and pin them as `refs/sourcegit/undo/<id>/index` and `refs/sourcegit/undo/<id>/worktree`.

Setting `GIT_INDEX_FILE` needs an environment variable on the git process. `Command` has no hook for that; the snapshot command class builds its start info with `CreateGitStartInfo` and adds the variable itself, so `Command.cs` is untouched **(impl. decision)**.

**Restore** `RestoreAsync(snapshot)`: `git read-tree <I>`, then `git restore --source=<W> --worktree -- <paths>`, then delete files under `<paths>` that exist now but are absent from W (files the action created). Behaviour for untracked, deleted, binary, executable-bit, nested-ignored and LFS-pointer files is proven by tests, not assumed.

**Lifecycle:** refs are deleted when the entry leaves history (eviction past 30, redo list cleared, failed undo/redo, repository close). On repository open, any leftover `refs/sourcegit/undo/*` is deleted.

## Section 4 — UI & hotkeys

**Routing (impl. decision).** `Views/Launcher.axaml.cs` `OnKeyDown` gets one call, placed before the existing `cmdKey` block: `if (UndoHotkeys.TryHandle(e, vm)) return;`. `UndoHotkeys` (new file) holds all undo key logic, so a future customizable-hotkeys feature changes one place:
- Undo = cmdKey+Z, Redo = cmdKey+Shift+Z (cmdKey is Meta on macOS, Control elsewhere).
- Only when the active page is a `Repository` and no command palette is open (the existing palette branch returns earlier anyway).
- **Text inputs keep their own undo:** if the focused element is a `TextBox` (includes `CommitMessageTextBox`) or an AvaloniaEdit `TextArea`, the key is not handled and passes through.
- If a popup is open/running (`!repo.CanCreatePopup()`) or an undo/redo is running → handled, no-op (Tower disables the command while an action runs).
- Nothing to undo/redo → handled, no-op.

**Feedback (Tower parity: the undone action is named).** After a successful undo/redo, `repo.SendNotification("Undo: <name>")` / `"Redo: <name>"` (info, in the existing notification bar). Each run is also logged in the command log as `Undo: <name>` / `Redo: <name>`.

**Discoverability (impl. decision).**
- Repository command palette gets two entries, "Undo <name>" / "Redo <name>", shown only when available.
- The Hotkeys dialog (`Views/Hotkeys.axaml`) lists Undo and Redo in the repository section.
- No native Edit menu in P1: on macOS a menu key equivalent for ⌘Z would fire before focused text boxes and break text undo. Revisit if customizable hotkeys arrive.

**Strings:** new keys in `Resources/Locales/en_US.axaml` only (`Text.Undo.*`); the upstream localization bot reports other locales as missing, as it does for any new key.

## Section 5 — Error handling & testing

**Errors**
- Undo/redo failure (git exit ≠ 0 or exception): the git error surfaces through the existing `Command.RaiseException` notification; `UndoStack` additionally sends "Undo failed: <name> — removed from history", drops the entry and releases its refs.
- Capture failure before an action (snapshot or `write-tree` fails): the action still runs; it is not recorded, and an info notification says "<name> cannot be undone: <reason>".
- After any undo/redo attempt: `repo.RefreshAll()` and the watcher is locked during the run (`repo.LockWatcher()`).
- A `Record()` arriving while an undo/redo runs is discarded (its refs released). This is a narrow race, documented and not surfaced.

**Testing (impl. decision).** New xUnit project `tests/SourceGit.Tests/` (net10.0, `ProjectReference` to `src/SourceGit.csproj`, added to `SourceGit.slnx`).
- A `TempRepo` fixture creates a throw-away git repo per test (`git init`, user config, helpers to write files and commit) and sets `Native.OS.GitExecutable` from `PATH`.
- A `TestUndoContext` implements `IUndoContext` against the temp repo.
- Unit tests: `UndoStack` (capacity, redo clearing, failure drops entry, release called on eviction) with fake actions.
- Integration tests per git wrapper, the snapshot service (each edge case named in Section 3), and each action class: do the operation with existing `Commands`, record, undo, assert state, redo, assert state.
- View wiring (hotkeys, popups, hunk buttons, notifications) is checked by a manual QA checklist in the plan, run by the operator on a built app.
- CI workflows are unchanged in P1; the workhorse runs `dotnet test` and `dotnet format --verify-no-changes`.

## Prerequisites (environment)

- .NET SDK 10 is not installed (only 6.0.428 via asdf) — needed for any build or test run.
- Submodule `depends/AvaloniaEdit` is not initialised (`git submodule update --init`) — needed to build.

Both are workhorse tasks at the start of the plan.

## Future (not in this spec)

P2 history-rewriting undo (merge: abort or `reset --hard` with autostash; rebase; cherry-pick; revert; reset; fast-forward; reword/squash/fixup), P3 refs/files/config, P4 remote-affecting, P5 beyond Tower — each gets its own spec, all on the foundation above.
