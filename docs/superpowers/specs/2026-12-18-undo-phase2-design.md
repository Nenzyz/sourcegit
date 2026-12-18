# Undo Phase 2 — History-Rewriting Undo (Design)

- **Date:** 2026-12-18
- **Master plan entry:** P2 in `docs/superpowers/MASTER_PLAN.md`
- **Branch:** `feature/undo-p2` (from `feature/undo-p1`; fork `Nenzyz/sourcegit`, fork-only)
- **Builds on:** P1 spec `docs/superpowers/specs/2026-12-17-undo-phase1-design.md` and its code (`UndoStack`, `src/ViewModels/Undo/*`, `Commands/WorkingTreeSnapshot`, `Commands/UndoSession`, `Views/UndoHotkeys`).
- **Reference behaviour:** Tower 18.0 (IDA reverse-read; evidence in Appendix A). Standing operator rule, re-confirmed for P2 on 2026-12-18 ("make same as Tower"): where Tower's behaviour answers a design question we adopt it, marked **(Tower parity)**; implementation-only choices — where Tower has no equivalent or the mechanism is ours — are marked **(impl. decision)**.
- **Status:** approved by the operator 2026-12-18, with every veto point resolved to Tower behaviour (see "Operator decisions").

## Goal

⌘Z / ⇧⌘Z undo and redo, per repository, for the history-rewriting actions SourceGit exposes:

| SourceGit entry point | Popup / method | Undo entry name |
|---|---|---|
| Merge (branch, remote branch, tag, commit; incl. "merge upstream") | `ViewModels/Merge.Sure` | Merge '<source>' |
| Merge multiple heads (octopus) | `ViewModels/MergeMultiple.Sure` | Merge <n> heads |
| Rebase current branch onto … | `ViewModels/Rebase.Sure` | Rebase onto '<target>' |
| Interactive rebase (manual) and its prefilled shortcuts Reword / Edit / Squash / Fixup / Drop | `ViewModels/InteractiveRebase.Start` | Interactive rebase / Reword / Edit / Squash / Fixup / Drop '<sha>' |
| Cherry-pick (one or more commits, merge commit with mainline) | `ViewModels/CherryPick.Sure` | Cherry-pick <n> commit(s) |
| Revert | `ViewModels/Revert.Sure` | Revert '<sha>' |
| Reset current branch (soft / mixed / merge / keep / hard) | `ViewModels/Reset.Sure` | Reset to '<sha>' (<mode>) |
| Continue / Abort of an in-progress merge, rebase, cherry-pick or revert; Commit that concludes one | `WorkingCopy.ContinueMergeAsync / AbortMergeAsync / CommitAsync` | Continue <op> / Abort <op> / Commit <op> |

Plus the three items from the Tower comparison (`docs/superpowers/research/2026-12-17-tower-undo-comparison.md` §4):

- **(a)** stage / unstage / discard stay undoable during a conflict — snapshots record and recreate unmerged (conflict) index entries;
- **(b)** submodule state (the checked-out commit of each submodule) in snapshots;
- **(c)** nested-repository contents are protected on every restore and every undo/redo path.

**Out of scope:** anything that changes a remote (P4); refs/files/config actions (P3); submodule/worktree/LFS actions themselves (P5); `git am` / patch application in progress; Pull, fast-forward of another branch (Fetch Into), Checkout-and-fast-forward and Reset-without-checkout — Tower registers no undo for them (Section 2.5); clone/init (all phases).

## Behaviour rules

P1 rules 1–6 still apply (30 steps per repository, in memory; redo; no stale-state check; unavailable while a popup or another undo/redo runs; failed undo/redo drops the entry; text inputs keep their own ⌘Z). P2 refines one of them:

- **R5' — record once the action took effect (Tower parity; operator decision 2026-12-18).** Tower registers merge / rebase / cherry-pick / revert / interactive-rebase undo *before* running the action and keeps it when the action stops on conflicts; undo then aborts (Appendix A: `mergeWithGitRevision:options:`, `undoMergeWithRevision:options:`). We therefore record an entry when, after the git command returns, **HEAD moved, or an operation is now in progress, or the index/worktree changed** (no-commit variants) — even though git exited non-zero because of conflicts. Nothing changed (e.g. "Already up to date", refused because of local changes) → nothing recorded. A failed *undo/redo* still drops its entry.

## Section 1 — Architecture

New units (all new files unless noted; small record calls in existing view models, as in P1):

| Unit | Location | Purpose |
|---|---|---|
| `OperationState` | `src/ViewModels/Undo/OperationState.cs` | Detects the in-progress operation from the git dir exactly as `WorkingCopy.UpdateInProgressState` does (CHERRY_PICK_HEAD, rebase-merge, rebase-apply+applying, REVERT_HEAD, MERGE_HEAD) → `None / Merge / Rebase / CherryPick / Revert / Am`. Builds the abort / continue / skip commands with the same arguments `InProgressContexts.cs` uses. |
| `HistoryOperation` | `src/ViewModels/Undo/HistoryOperation.cs` | Tower's "merge process info": kind, display name, a **re-run delegate** (re-runs the original git command with the original parameters), pre-operation HEAD (pinned), the pre-operation snapshot S0 for no-commit variants, and the ordered list of **steps** (Continue / Skip / Commit) each with the snapshot taken just before it plus its message/options. Reference-counted: the pins are released when the last undo entry that uses it is released. |
| `OperationTracker` | `src/ViewModels/Undo/OperationTracker.cs` | One per repository (owned by `UndoStack`, cleared with it). Holds the *active* `HistoryOperation` while git reports that operation in progress; returns it only if the on-disk in-progress kind still matches (so an operation finished or aborted on the command line is not mistaken for ours). |
| `Replay` | `src/ViewModels/Undo/OperationReplay.cs` | Tower's `GTGitReplayMergeSequenceAction`: brings the repository back to "operation in progress, just before step k" (Section 2.3). |
| `AutoStash` | `src/ViewModels/Undo/AutoStash.cs` | Extracted from P1 `CheckoutHelper`: stash incl. untracked (not ignored) if dirty, run a body, pop the stash by sha; a conflicting pop keeps the stash and fails with "your changes are safe in the stash list". `CheckoutHelper` is refactored onto it (behaviour unchanged, P1 tests stay green). Used where Tower sets `usesAutoStash` (merge/rebase/cherry-pick/revert undo). **(impl. decision for the mechanism)** |
| Action classes | `src/ViewModels/Undo/` | `HistoryRewriteAction` (merge, merge-multiple, rebase, interactive rebase, cherry-pick, revert), `OperationStepAction` (Continue / Commit-that-concludes), `AbortOperationAction`, `ResetAction`. |
| Snapshot service (extended) | `src/Commands/WorkingTreeSnapshot.cs`, `src/Models/WorkingTreeSnapshot.cs` (modified) | Unmerged entries, submodules, nested-repository backups (Section 3). |
| Backup store | `src/Commands/UndoBackup.cs` | Tower's `GTBackupManager`: copies items into app-managed storage `<SourceGit data dir>/undo-backups/<session>/<id>/`, restores them replacing the target, deletes a backup on release; leftover folders of dead sessions are swept with the P1 stale-ref sweep (Section 3.3). |
| Index state | `src/ViewModels/Undo/IndexChangeAction.cs` (modified) | Stage/unstage captures "index tree + unmerged entries" instead of a bare `write-tree`, so it works during conflicts (Section 3.1). |
| Git wrappers | `src/Commands/` | `QueryUnmergedEntries` (`ls-files -u -z`), `UpdateIndexEntries` (`update-index --index-info` from stdin, raw lines — the existing `UpdateIndexInfo` stays untouched), `QueryTreeEntries` (`ls-tree -r -z`), `SubmoduleCheckout` (`git -C <sub> checkout -q --detach <sha>`, never forced). Only what does not already exist. |
| Context | `src/Models/IUndoContext.cs` (modified) | One new member: `Task UpdateSubmodulesAsync()` → `repo.AutoUpdateSubmodulesAsync(log)` (the same call the original popups make after moving HEAD). `TestUndoContext` counts calls. **(impl. decision)** |
| Recorder glue | `src/ViewModels/Undo/UndoRecorder.cs` (modified) | `TrackHistoryOperationAsync(...)` and friends: capture before → run → classify → record / release, following the P1 caller contracts. |

**Caller contracts (unchanged from P1, apply to every new `TryCreate`/`Capture`):** capture *before* the action; a null capture means "run git anyway, record nothing, notify '<name> cannot be undone: <reason>'"; on action failure that left nothing changed, release what was captured; a non-null action owns its pins (the `UndoStack` releases them); never release twice. Pins live under `refs/sourcegit/undo/<session>/<id>/…` (P1 session layout; stale-session sweep unchanged).

## Section 2 — Per-action behaviour

### 2.1 Merge, merge-multiple, rebase, interactive rebase, cherry-pick, revert (`HistoryRewriteAction`)

**Capture before the command:** pre-HEAD sha (pinned `pre`; Tower: `targetCommitHash`), the re-run delegate (same `Commands.*` class and arguments; message editing off), and — only for the *no-commit* variants (merge `--squash`, cherry-pick with "commit" unticked, revert with "commit" unticked) — a whole-repository snapshot **S0**. For interactive rebase the re-run delegate also carries the JSON job list SourceGit wrote to `<gitdir>/sourcegit.interactive_rebase` and rewrites it before re-running **(impl. decision)**.

**Classify after the command** (R5'):

| Outcome | Condition | Recorded data |
|---|---|---|
| InProgress | `OperationState` ≠ None | `HistoryOperation` becomes the tracker's active operation |
| Completed | HEAD ≠ pre-HEAD, nothing in progress | — |
| Uncommitted | no-commit variant, HEAD unchanged, snapshot after (**S1**) differs from S0 | S1 is only used to detect the change and is released |
| Nothing | none of the above | not recorded; S0 released |

**Undo** — decided on the repository state *at undo time*, like Tower (`isMerging` check in every `undo…` handler) **(Tower parity)**:
1. An operation is in progress → capture a whole-repository snapshot **Sx** (keeps the user's partial conflict resolution, incl. unmerged entries; Tower: `updateSnapshotsInMergeProcessInfo:` at the start of every `undo…` handler), then abort it (`merge/rebase/cherry-pick/revert --abort`; Tower: `GTGitAbortMergeAction`).
2. Else, outcome was Uncommitted → restore S0. **(impl. decision: Tower has no no-commit merge/cherry-pick/revert path we could find; its reset-with-autostash would carry the operation's own uncommitted result over and undo nothing.)**
3. Else, merge / merge-multiple / rebase / cherry-pick / revert → `git reset --hard <pre-HEAD>` wrapped in `AutoStash` (local changes made since are stashed and re-applied). **(Tower parity:** `GTGitResetAction`, reset mode 1 = hard, `usesAutoStash = 1`.**)**
4. Else, interactive-rebase family (manual, Reword, Edit, Squash, Fixup, Drop) → `git reset --soft <pre-HEAD>`, no auto-stash. **(Tower parity:** squash / fixup / edit-message / edit / delete / move undo use `GTGitResetAction` reset mode 2 = soft without `usesAutoStash`.**)** Consequence, accepted by the operator: after undoing a Drop or an Edit that changed content, the difference between the old HEAD and the rewritten tree is left staged (as reversals) in the index; for Reword / Squash / Fixup the tree is unchanged and nothing is left staged.
5. Then `ctx.UpdateSubmodulesAsync()`.

**Redo — re-runs the operation, like Tower** (`redoMergeWithRevision:options:mergeProcessInfo:` → `GTRedoMergeAction`; `redoSquashRevisions:…` → `GTGitReplayMergeSequenceAction`) **(Tower parity; operator decision 2026-12-18)**:
- after undo case 1 → `Replay` to the end of the recorded steps, then restore Sx;
- after cases 2–4 → `Replay` to the end of the recorded steps (for an operation that completed in one go this is just the re-run of the original command). The re-run creates **new commits with new shas** (Tower parity). A re-run that ends differently from the recorded outcome (e.g. stops on a conflict that did not happen originally, or git refuses because of local changes) fails the redo and drops the entry (rule 5).

### 2.2 Continue, Commit-that-concludes, Skip (`OperationStepAction`)

Only when the tracker has an active operation of the matching kind (i.e. SourceGit started it in this session). Otherwise the action runs and the user is told it cannot be undone (reason: "operation was started outside SourceGit or before the app was opened").

- **Before** Continue / Skip / a Commit while a merge, cherry-pick or revert is in progress / a Commit or amend while a rebase is stopped: capture a whole-repository snapshot (with unmerged entries) and the message/options; append it as step *k* to the active operation (dropping any steps beyond the current position, which only exist if steps were undone).
- **After:** if nothing changed (git refused — e.g. unresolved conflicts) → step removed, snapshot released, nothing recorded. If the operation is no longer in progress → the tracker clears its active operation (the `HistoryOperation` lives on in the entries).
- **Continue and Commit** become undo entries **(Tower parity)**. **Undo** = `Replay` to "in progress, just before step k" and restore step k's snapshot (Tower: `undoContinueMerge` → `GTGitReplayMergeSequenceAction` with `appliesAndCommitsLastSnapshot`; `GTUndoCommitMergeAction` for a commit that concludes a merge/cherry-pick/revert). **Redo** = run the step's git command again with the recorded message/options (Tower: `redoContinueMerge`).
- **Skip** is recorded as a step (so later replays reproduce it) but is not an undo entry of its own — Tower has no skip command to mirror. **(impl. decision)** Undoing an earlier entry rolls the skip back with it.
- A Commit while an operation is in progress but *no* matching active operation exists falls back to the P1 `CommitAction` (today's behaviour).

### 2.3 Abort (`AbortOperationAction`) and the replay engine

- **Abort (Tower parity):** before aborting, capture a whole-repository snapshot (Tower: `updateSnapshotsInMergeProcessInfo` in `abortMerge:`). Recorded only with a matching active operation. **Undo** = `Replay` to the end of the recorded steps, then restore the pre-abort snapshot (Tower: `GTGitUndoAbortMergeAction` — re-runs the original operation, replays the steps, restores the last snapshot). **Redo** = abort again (Tower: `abortMerge:` from the redo block).
- **`Replay(op, stepCount)`:** (1) abort if any operation is in progress; (2) if HEAD ≠ pre-HEAD, `reset --hard <pre-HEAD>`; (3) re-run the original command — it must leave the operation in progress (when `stepCount > 0` or a snapshot is to be restored); (4) for each step `i < stepCount`: restore its snapshot, run its command; the operation must still be in progress whenever another step follows. Any deviation (git does not stop where it stopped before, a command fails) → the undo/redo fails and the entry is dropped (rule 5); the log says where replay diverged.
- Replay does **not** auto-stash: the final whole-repository snapshot restore defines the end state, as Tower's `restoreSnapshot` does. Tracked-file edits made after that snapshot are overwritten (rule 3, Tower parity). When no snapshot is restored at the end (redo of a completed operation), local changes stay as git leaves them; git refuses the re-run if they would be overwritten.

### 2.4 Reset current branch (`ResetAction`) — Tower parity

- **Capture:** pre-HEAD (pinned; Tower: `headRevision`), target, mode, and — for **hard** reset only — a whole-repository snapshot (Tower: `performResetActionWithRevision:mode:` snapshots only for GT mode 1 = hard). SourceGit's merge / keep modes have no Tower counterpart; they never discard local changes, so they take no snapshot either **(impl. decision consistent with Tower's rule)**.
- **Undo:** `git reset --<same mode> <pre-HEAD>`, then unstage everything (`git reset -q` — index back to HEAD), then restore the snapshot if there is one (which also restores the staged state it recorded); then `UpdateSubmodulesAsync`. **(Tower parity:** `GTGitUndoResetAction` — reset with the recorded mode → `unstageAllEntries` → `restoreSnapshot`.**)** Consequence, accepted by the operator: staging that existed before a soft/mixed/merge/keep reset is not restored (changes stay in the worktree, unstaged).
- **Redo:** perform the reset again, taking a fresh snapshot for hard (replacing and releasing the old one) (Tower: the redo block calls `performResetActionWithRevision:mode:` again).

### 2.5 Not recorded in P2 (Tower parity)

Tower registers no undo for these; they keep running unrecorded, without a "cannot be undone" notice (as for every other uncovered action):
- **Pull** (fetch + merge/rebase) — `gitPerformPullFromRemote:refSpec:options:`.
- **Fetch Into** (fast-forward another branch) — Tower's fast-forward is a fetch `<remote>/<b>:<b>` with no undo registration (`fastForwardBranch:remote:`); the master plan's P5 already lists "fetch (ref restore)" as beyond-Tower.
- **Checkout and fast-forward** and **Reset without checkout** — no Tower counterpart with an undo.

Also not recorded: **git am / rebase-apply in progress**, git-flow finish. Continue / Abort of operations started outside SourceGit are reported as "cannot be undone" (Section 2.2).

## Section 3 — Snapshot service extensions

### 3.1 Unmerged entries (Tower comparison item a)

- `Models.WorkingTreeSnapshot` gains `UnmergedCommit` (nullable).
- **Capture:** `ls-files -u -z` lists stage 1–3 entries. If any: the index tree **I** is written from a temp copy of the index with the unmerged paths removed (stage-0 entries only); the stage entries are stored as a separate tree whose paths are `<stage>/<path>` with the original mode and blob, wrapped in a commit and pinned as `…/<id>/unmerged`. The worktree tree **W** is built as in P1 from the temp index copy, after dropping its unmerged entries so `add -A` records the conflicted files' worktree content (with markers). No unmerged entries → exactly P1's capture.
- **Restore:** `read-tree I`, then `update-index --index-info` re-creates every recorded stage entry, then the P1 worktree restore. In-progress markers (MERGE_HEAD etc.) are not part of a snapshot: snapshots taken during a conflict are restored either inside the same operation (stage/discard) or after `Replay` re-created it.
- **Index-change actions** (stage/unstage, P1 `IndexChangeAction`) capture "I + unmerged tree" instead of a bare `write-tree`, so staging a conflicted file (which resolves it) can be undone back to the conflicted state. The P1 "Undo.Reason.Conflict" not-recorded path disappears for stage/unstage/discard.

### 3.2 Submodules (item b)

- **Capture:** unchanged mechanics — `add -A` in the temp index records each initialised submodule's checked-out commit as a gitlink in W; I already holds the index gitlinks.
- **Restore:** after the worktree restore, for every gitlink in W within the snapshot's paths whose submodule is initialised (`<path>/.git` exists) and whose HEAD differs: `git -C <path> checkout -q --detach <sha>` — never forced; a refusal (local changes in the submodule) fails the restore and is logged. Tower does the same through `submodule update` on those paths (`restoreSubmodulesFromSnapshot:`). Uninitialised submodules are skipped.
- Like Tower, uncommitted changes *inside* a submodule are not captured (Tower stores only gitlink patches).

### 3.3 Nested repositories (item c) — Tower parity: backup copies

Tower copies the untracked (and unmerged) items of a snapshot into an app-managed backup volume (`GTBackupManager backupItemsAtURLs:`) and on restore copies them back, removing the target first (`restoreItemsWithBackupInfo:removeTargetFiles:1`). Untracked files are already in our W tree; what a git tree cannot hold is the content of an untracked nested repository (a directory with its own `.git` that is not a registered submodule). For those we adopt Tower's backup:

- **Capture:** for each untracked nested repository inside the snapshot's paths, copy the whole directory (working files and its `.git`) into `<SourceGit data dir>/undo-backups/<session>/<snapshot id>/<n>/` and record `<n> → <relative path>` in `Models.WorkingTreeSnapshot.Backups`. The embedded-repository gitlink that `add -A` would put into W is removed from the temp index before `write-tree`, so git never tries to restore it **(impl. decision)**. Copying uses `File.Copy` per file (APFS clones on macOS where .NET supports it) and preserves symlinks and the executable bit **(impl. decision)**. A failed copy fails the capture (caller contract: run unrecorded + notify).
- **Restore:** after the worktree restore, for each backup: delete the current directory at that path (if any) and copy the backup back (Tower parity: `removeTargetFiles:1`). Changes made inside the nested repository after the snapshot are therefore replaced (rule 3). The P1 "never delete untracked nested repositories" rule stays for every path that has no backup.
- **Lifecycle:** a snapshot's backup folder is deleted when the snapshot is released (eviction, redo cleared, repository close); on repository open the P1 stale-session sweep also deletes backup folders whose session process is gone **(impl. decision, same rule as the pinned refs)**.
- **Other destructive paths** (`reset --hard`, `AutoStash` = `stash push -u` which skips nested repositories, checkout, replay, the P1 discard-all redo `git clean -fd` which does not remove nested repositories without `-ff`) are covered by tests asserting the nested repository is byte-identical afterwards.

## Section 4 — UI, strings, errors

- No new UI. Names appear in the existing notification ("Undo: Merge 'feature'"), command log and command-palette entries. New `Text.Undo.Name.*` and `Text.Undo.Reason.*` keys in `en_US.axaml` only (P1 practice).
- Errors follow P1 Section 5: git errors surface through `Command.RaiseException`; failed undo/redo → "Undo failed: <name> — removed from history"; refs of a failed entry are kept until the repository closes. Replay divergence logs the step at which git behaved differently.
- The watcher is locked during undo/redo and `RefreshAll` runs afterwards (P1). Undo/redo does not navigate the history view (the popups' "navigate to new HEAD" is not repeated). **(impl. decision)**

## Section 5 — Testing

- xUnit against temp repositories (P1 `TempRepo`, `TestUndoContext`); new helpers: make a conflicting merge / rebase / cherry-pick / revert, add a submodule (`-c protocol.file.allow=always submodule add`), create an untracked nested repository.
- Each action class: perform with the real `Commands.*` class (interactive rebase via an injected re-run delegate using `GIT_SEQUENCE_EDITOR`, since the app's rebase editor is the SourceGit binary), record, undo, assert HEAD / index (incl. stage entries) / worktree / in-progress state, redo, assert again (redo asserts tree and message equality, not sha equality). Cases: fast-forward merge, true merge, conflicting merge, squash merge, octopus, rebase with and without conflicts (incl. two conflict stops), cherry-pick single / multiple / no-commit / mainline, revert commit / no-commit, interactive rebase reword / squash / fixup / drop (asserts the staged reversal after a soft undo) / edit-stop, every reset mode (asserts unstaged-after-undo for soft/mixed), Continue / Commit / Skip / Abort undo and redo, replay divergence → failure.
- Snapshot service: unmerged capture/restore round-trip (stage 1/2/3, add/add, modify/delete), submodule restore (moved / unchanged / uninitialised / dirty-refusal), nested-repository backup round-trip (contents and `.git` restored, target replaced, backup deleted on release, dead-session sweep) and byte-identity per destructive path.
- View wiring (popups, continue/abort buttons, notifications) is covered by the operator's manual QA checklist (last plan task). The workhorse runs the Release build, the full test suite and `dotnet format --verify-no-changes`.

## Operator decisions (2026-12-18)

The draft listed eight veto points; the operator ruled "make same as Tower" for all of them:

1. Conflicted merges / rebases / cherry-picks / reverts are recorded; undo aborts them — **kept** (Tower parity, R5').
2. Redo of a completed operation **re-runs it** (new shas) — changed from pinned-sha restore to Tower parity.
3. Interactive-rebase family undo = **`reset --soft`** (dropped/edited changes left staged as reversals) — changed to Tower parity.
4. Reset undo = **same-mode reset + unstage all + snapshot restore** — changed to Tower parity.
5. **Fetch Into, Checkout-and-fast-forward and Reset-without-checkout dropped** from P2; Pull stays unrecorded — Tower parity.
6. Continue / Commit / Abort undo via replay **stays in P2** (no split) — Tower parity.
7. Skip is not an undo entry — **kept**.
8. Nested repositories are protected by **Tower-style backup copies** in app-managed storage; submodule-internal changes are not captured — Tower parity.

## Appendix A — Tower 18.0 evidence relied on

Addresses in `Tower_arm64.i64`; GT reset modes map to git as verified in the comparison doc (GT1 → `--hard`, GT2 → `--soft`).

| Fact | Function | Address |
|---|---|---|
| Merge registers undo ("Merge") *before* running, after pushing a merge-process-info (method type 1, target HEAD ref + commit, source ref, options) | `-[GTGitRepositoryController mergeWithGitRevision:options:]` | 0x1004aecbc |
| Every `undo…` handler for these operations first calls `updateSnapshotsInMergeProcessInfo:` (snapshot of the current state into the current step) | e.g. `undoMergeWithRevision:options:` | 0x1004af19c |
| Merge undo: if `isMerging` → `GTGitAbortMergeAction`; else `GTGitResetAction` to `targetCommitHash`, `usesAutoStash = 1`, reset mode 1 (hard); redo block → `redoMergeWithRevision:options:mergeProcessInfo:` | `undoMergeWithRevision:options:`, `sub_1004AF448` | 0x1004af19c / 0x1004af448 |
| Redo merge re-runs via `GTRedoMergeAction` with the process info and re-registers "Merge" | `redoMergeWithRevision:options:mergeProcessInfo:` | 0x1004af510 |
| `isMerging` = merge status has any merge mode (merge, rebase, cherry-pick, revert) | `-[GTGitWorkingTree isMerging]` | 0x1004bbb68 |
| Rebase onto: process info type 2, registers "Rebase Onto"; undo identical pattern (abort / hard reset + autostash) | `performRebaseRevision:currentBaseRevision:targetBaseRevision:options:`, `undoRebaseWithRevision:options:`, `undoRebaseOntoWithRevision:…` | 0x1000a76a4 / 0x10044a130 / 0x1000a8200 |
| Cherry-pick and revert undo: same pattern | `undoCherryPickRevisions:mainline:options:`, `undoRevertWithRevisions:mainline:options:` | 0x10020f230 / 0x1003d8b9c |
| Squash: process info type 5 / interactive type 6, "Squash Revisions"; undo = abort if merging else `GTGitResetAction` mode 2 (soft) to the old HEAD; redo = replay the sequence | `performSquashRevisions:targetRevision:`, `undoSquashRevisions:targetRevision:currentHEADRevision:`, `redoSquashRevisions:targetRevision:mergeProcessInfo:` | 0x1000f833c / 0x1000f8964 / 0x1000f8c94 |
| Edit commit message ("Edit Commit Message"), edit revision, delete revisions: same abort-or-soft-reset undo | `performEditCommitMessageOfRevision:commitMessage:`, `undoEditCommitMessageOfRevision:commitMessage:`, `undoEditRevision:`, `undoDeleteRevisions` | 0x100440200 / 0x100440668 / 0x1004ab17c / 0x1000e6514 |
| Pull registers no undo | `gitPerformPullFromRemote:refSpec:options:` | 0x1004155ac |
| Reset: snapshot captured only for GT mode 1 (hard); registers "Reset Revision"; redo = `performResetActionWithRevision:mode:` again | `performResetActionWithRevision:mode:`, `performResetActionWithRevision:headRevision:mode:snapshot:`, `sub_1003C6DA8` | 0x1003c672c / 0x1003c68f0 / 0x1003c6da8 |
| Reset undo: reset to the old HEAD with the recorded mode → unstage all → restore snapshot (if any) | `undoResetActionWithRevision:headRevision:mode:snapshot:`, `GTGitUndoResetAction main / actionDidResetHEAD / actionDidUnstageAllEntries` | 0x1003c6bcc / 0x1002092a4 / 0x10020961c / 0x10020986c |
| Abort: pops the process info, snapshots the current state into its last step, registers "Abort Merge"; undo = `GTGitUndoAbortMergeAction`: re-run the original operation by method type (merge 1, rebase 2, cherry-pick 3, revert 4, interactive 5), replay recorded steps, restore the last snapshot; redo = `abortMerge:` | `abortMerge:`, `undoAbortMergeWithMergeProcessInfo:`, `GTGitUndoAbortMergeAction main / actionDidPerformPrimaryAction / actionDidPerformMerge`, `sub_100074A58` | 0x1000745f8 / 0x1000748a8 / 0x10004b3a8 / 0x10004cb90 / 0x10004cf14 / 0x100074a58 |
| Continue: snapshots into the current step, registers "Continue Merge"; undo = `GTGitReplayMergeSequenceAction` to the previous step with `appliesAndCommitsLastSnapshot`; redo = `redoContinueMerge` | `continueMergeWithMessage:options:`, `undoContinueMerge`, `redoContinueMerge` | 0x1003afed0 / 0x1003b03ac / 0x1003b07cc |
| Replay: abort if merging; hard reset to the target commit when HEAD moved; re-run the original operation; per step restore its snapshot and continue/commit with the recorded message | `GTGitReplayMergeSequenceAction main / actionDidPerformAbort / actionDidEnsureBaseCommitHash`, `GTGitReplayMergeSequenceOperation execute` | 0x10009b890 / 0x10009bb2c / 0x10009bf10 / 0x1001c1c00 |
| Undo of a commit that concluded a merge / cherry-pick / revert: hard reset to the target commit, re-run the original operation | `GTUndoCommitMergeAction main / actionDidResetHEAD` | 0x100084708 / 0x100084a54 |
| Step snapshots = all changed working-tree entries | `updateSnapshotsInMergeProcessInfo:` | 0x100098610 |
| Snapshot restore recreates unmerged entries | `recreateUnmergedEntriesFromSnapshot:error:` | 0x1000ef578 |
| Snapshot restore of submodules: applies gitlink patches to the index, `updateSubmoduleAtPaths:` for the changed paths, unstages them | `restoreSubmodulesFromSnapshot:error:` | 0x1000ef72c |
| Snapshot capture: untracked and unmerged (not both-deleted) entries are backed up with `GTBackupManager backupItemsAtURLs:error:` into the snapshot's `backupVolume` | `GTGitCreateWorkingTreeSnapshotOperation execute` | 0x10030ee7c |
| Snapshot restore copies the backup back with `removeTargetFiles:1` (target replaced) | `restoreStoredFileContentsFromSnapshot:error:`, `GTBackupManager restoreItemsWithBackupInfo:removeTargetFiles:error:` | 0x1000efbac / 0x1003c441c |
| Backups are created by `GTCreateBackupOperation` in a backup location and deleted with `removeBackupWithURL:` (file manager remove) | `GTBackupManager backupItemsAtURLs:backupLocation:error:`, `removeBackupWithURL:` | 0x1003c4184 / 0x1003c4650 |
| Fast-forward of a branch = fetch `<remote>/<b>:<b>`, no undo registration | `fastForwardBranch:remote:`, `GTGitFastForwardBranchAction main`, `controllerDidPerformFastForwardBranchAction:` | 0x1001bcf64 / 0x1001a3358 / 0x1001bd150 |
