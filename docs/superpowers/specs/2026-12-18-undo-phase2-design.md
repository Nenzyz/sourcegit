# Undo Phase 2 — History-Rewriting Undo (Design)

- **Date:** 2026-12-18
- **Master plan entry:** P2 in `docs/superpowers/MASTER_PLAN.md`
- **Branch:** `feature/undo-p2` (from `feature/undo-p1`; fork `Nenzyz/sourcegit`, fork-only)
- **Builds on:** P1 spec `docs/superpowers/specs/2026-12-17-undo-phase1-design.md` and its code (`UndoStack`, `src/ViewModels/Undo/*`, `Commands/WorkingTreeSnapshot`, `Commands/UndoSession`, `Views/UndoHotkeys`).
- **Reference behaviour:** Tower 18.0 (IDA reverse-read; evidence in Appendix A). Standing operator rule: where Tower's behaviour answers a design question we adopt it; implementation-only choices are marked **(impl. decision)**; places where we knowingly differ from Tower are marked **(differs from Tower)** and listed in "Points for operator veto".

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
| Reset other branch without checkout | `ViewModels/ResetWithoutCheckout.Sure` | Reset '<branch>' to '<rev>' |
| Fast-forward other branch (fetch into) | `ViewModels/FetchInto.Sure` | Fast-forward '<branch>' (local) |
| Checkout and fast-forward | `ViewModels/CheckoutAndFastForward.Sure` | Checkout and fast-forward '<branch>' |
| Continue / Abort of an in-progress merge, rebase, cherry-pick or revert; Commit that concludes one | `WorkingCopy.ContinueMergeAsync / AbortMergeAsync / CommitAsync` | Continue <op> / Abort <op> / Commit <op> |

Plus the three items from the Tower comparison (`docs/superpowers/research/2026-12-17-tower-undo-comparison.md` §4):

- **(a)** stage / unstage / discard stay undoable during a conflict — snapshots record and recreate unmerged (conflict) index entries;
- **(b)** submodule state (the checked-out commit of each submodule) in snapshots;
- **(c)** nested-repository contents are protected on every restore and every undo/redo path.

**Out of scope:** anything that changes a remote (P4); refs/files/config actions (P3); submodule/worktree/LFS actions themselves (P5); `git am` / patch application in progress; Pull (see Section 2.6); clone/init (all phases).

## Behaviour rules

P1 rules 1–6 still apply (30 steps per repository, in memory; redo; no stale-state check; unavailable while a popup or another undo/redo runs; failed undo/redo drops the entry; text inputs keep their own ⌘Z). P2 refines one of them:

- **R5' — record once the action took effect (Tower parity).** Tower registers merge / rebase / cherry-pick / revert / interactive-rebase undo *before* running the action and keeps it when the action stops on conflicts; undo then aborts (Appendix A: `mergeWithGitRevision:options:`, `undoMergeWithRevision:options:`). We therefore record an entry when, after the git command returns, **HEAD moved, or an operation is now in progress, or the index/worktree changed** (no-commit variants) — even though git exited non-zero because of conflicts. Nothing changed (e.g. "Already up to date", refused because of local changes) → nothing recorded. A failed *undo/redo* still drops its entry.

## Section 1 — Architecture

New units (all new files unless noted; small record calls in existing view models, as in P1):

| Unit | Location | Purpose |
|---|---|---|
| `OperationState` | `src/ViewModels/Undo/OperationState.cs` | Detects the in-progress operation from the git dir exactly as `WorkingCopy.UpdateInProgressState` does (CHERRY_PICK_HEAD, rebase-merge, rebase-apply+applying, REVERT_HEAD, MERGE_HEAD) → `None / Merge / Rebase / CherryPick / Revert / Am`. Builds the abort / continue / skip commands with the same arguments `InProgressContexts.cs` uses. |
| `HistoryOperation` | `src/ViewModels/Undo/HistoryOperation.cs` | Tower's "merge process info": kind, display name, a **re-run delegate** (re-runs the original git command with the original parameters), pre-operation HEAD (pinned), optional pre/post snapshots, and the ordered list of **steps** (Continue / Skip / Commit) each with the snapshot taken just before it plus its message/options. Reference-counted: the pins are released when the last undo entry that uses it is released. |
| `OperationTracker` | `src/ViewModels/Undo/OperationTracker.cs` | One per repository (owned by `UndoStack`, cleared with it). Holds the *active* `HistoryOperation` while git reports that operation in progress; returns it only if the on-disk in-progress kind still matches (so an operation finished or aborted on the command line is not mistaken for ours). |
| `Replay` | `src/ViewModels/Undo/OperationReplay.cs` | Tower's `GTGitReplayMergeSequenceAction`: brings the repository back to "operation in progress, just before step k" (Section 2.3). |
| `AutoStash` | `src/ViewModels/Undo/AutoStash.cs` | Extracted from P1 `CheckoutHelper`: stash incl. untracked (not ignored) if dirty, run a body, pop the stash by sha; a conflicting pop keeps the stash and fails with "your changes are safe in the stash list". `CheckoutHelper` is refactored onto it (behaviour unchanged, P1 tests stay green). **(impl. decision)** |
| Action classes | `src/ViewModels/Undo/` | `HistoryRewriteAction` (merge, merge-multiple, rebase, interactive rebase, cherry-pick, revert), `OperationStepAction` (Continue / Commit-that-concludes), `AbortOperationAction`, `ResetAction`, `BranchMoveAction` (reset-without-checkout, fetch-into), `CheckoutAndFastForwardAction`. |
| Snapshot service (extended) | `src/Commands/WorkingTreeSnapshot.cs`, `src/Models/WorkingTreeSnapshot.cs` (modified) | Unmerged entries, submodules, nested-repository exclusion (Section 3). |
| Index state | `src/ViewModels/Undo/IndexChangeAction.cs` (modified) | Stage/unstage captures "index tree + unmerged entries" instead of a bare `write-tree`, so it works during conflicts (Section 3.1). |
| Git wrappers | `src/Commands/` | `QueryUnmergedEntries` (`ls-files -u -z`), `UpdateIndexEntries` (`update-index --index-info` from stdin, raw lines — the existing `UpdateIndexInfo` stays untouched), `QueryTreeEntries` (`ls-tree -r -z`), `SubmoduleCheckout` (`git -C <sub> checkout -q --detach <sha>`, never forced). Only what does not already exist. |
| Context | `src/Models/IUndoContext.cs` (modified) | One new member: `Task UpdateSubmodulesAsync()` → `repo.AutoUpdateSubmodulesAsync(log)` (the same call the original popups make after moving HEAD). `TestUndoContext` counts calls. **(impl. decision)** |
| Recorder glue | `src/ViewModels/Undo/UndoRecorder.cs` (modified) | `TrackHistoryOperationAsync(...)` and friends: capture before → run → classify → record / release, following the P1 caller contracts. |

**Caller contracts (unchanged from P1, apply to every new `TryCreate`/`Capture`):** capture *before* the action; a null capture means "run git anyway, record nothing, notify '<name> cannot be undone: <reason>'"; on action failure that left nothing changed, release what was captured; a non-null action owns its pins (the `UndoStack` releases them); never release twice. Pins live under `refs/sourcegit/undo/<session>/<id>/…` (P1 session layout; stale-session sweep unchanged).

## Section 2 — Per-action behaviour

### 2.1 Merge, merge-multiple, rebase, interactive rebase, cherry-pick, revert (`HistoryRewriteAction`)

**Capture before the command:** pre-HEAD sha (pinned `pre`), the re-run delegate (same `Commands.*` class and arguments; message editing off), and — only for the *no-commit* variants (merge `--squash`, cherry-pick with "commit" unticked, revert with "commit" unticked) — a whole-repository snapshot **S0**. For interactive rebase the re-run delegate also carries the JSON job list SourceGit wrote to `<gitdir>/sourcegit.interactive_rebase` and rewrites it before re-running **(impl. decision)**.

**Classify after the command** (R5'):

| Outcome | Condition | Recorded data |
|---|---|---|
| InProgress | `OperationState` ≠ None | `HistoryOperation` becomes the tracker's active operation |
| Completed | HEAD ≠ pre-HEAD, nothing in progress | post-HEAD (pinned `post`) |
| Uncommitted | no-commit variant, HEAD unchanged, snapshot after (**S1**) differs from S0 | S1 |
| Nothing | none of the above | not recorded; S0 released |

**Undo** — decided on the repository state *at undo time*, like Tower (`isMerging` check in every `undo…` handler):
1. An operation is in progress → capture a whole-repository snapshot **Sx** (keeps the user's partial conflict resolution, incl. unmerged entries), then abort it (`merge/rebase/cherry-pick/revert --abort`). Tower: `GTGitAbortMergeAction`.
2. Else, outcome was Uncommitted → restore S0. **(impl. decision; Tower's reset-with-autostash would carry the operation's own uncommitted result over and undo nothing.)**
3. Else → `git reset --hard <pre-HEAD>` wrapped in `AutoStash` (local changes made since are stashed and re-applied). Tower: `GTGitResetAction`, mode hard, `usesAutoStash = 1`.
4. Then `ctx.UpdateSubmodulesAsync()`.

**Redo:**
- after undo case 1 → `Replay` to the end of the recorded steps, then restore Sx (Tower: redo replays the merge sequence; `GTGitUndoAbortMergeAction`/`GTRedoMergeAction`);
- after case 2 → restore S1;
- after case 3 → `git reset --hard <post-HEAD>` with `AutoStash` — the pinned original commits come back with their original shas **(differs from Tower: Tower re-runs the merge/rebase and gets new shas; same choice as P1 commit redo, which the comparison recommends keeping)**.

**Interactive rebase family** (manual, Reword, Edit, Squash, Fixup, Drop) uses the same rules. **(differs from Tower:** Tower undoes squash / fixup / edit-message / edit / delete / move with `reset --soft <old HEAD>` (Appendix A); for Drop and Edit the final tree differs, so a soft reset leaves the dropped/edited changes as staged reversals. We use the same `reset --hard` + `AutoStash` as for rebase, which gives Tower's result where the tree is unchanged and the original state where it is not.**)**

### 2.2 Continue, Commit-that-concludes, Skip (`OperationStepAction`)

Only when the tracker has an active operation of the matching kind (i.e. SourceGit started it in this session). Otherwise the action runs and the user is told it cannot be undone (reason: "operation was started outside SourceGit or before the app was opened").

- **Before** Continue / Skip / a Commit while a merge, cherry-pick or revert is in progress / a Commit or amend while a rebase is stopped: capture a whole-repository snapshot (with unmerged entries) and the message/options; append it as step *k* to the active operation (dropping any steps beyond the current position, which only exist if steps were undone).
- **After:** if nothing changed (git refused — e.g. unresolved conflicts) → step removed, snapshot released, nothing recorded. If the operation is no longer in progress → the tracker clears its active operation (the `HistoryOperation` lives on in the entries).
- **Continue and Commit** become undo entries. **Undo** = `Replay` to "in progress, just before step k" and restore step k's snapshot (Tower: `undoContinueMerge` → `GTGitReplayMergeSequenceAction` with `appliesAndCommitsLastSnapshot`; `GTUndoCommitMergeAction` for a commit that concludes a merge/cherry-pick/revert). **Redo** = run the step's git command again with the recorded message/options (Tower: `redoContinueMerge`).
- **Skip** is recorded as a step (so later replays reproduce it) but is not an undo entry of its own — Tower has no skip command to mirror. **(impl. decision)** Undoing an earlier entry rolls the skip back with it.
- A Commit while an operation is in progress but *no* matching active operation exists falls back to the P1 `CommitAction` (today's behaviour).

### 2.3 Abort (`AbortOperationAction`) and the replay engine

- **Abort:** before aborting, capture a whole-repository snapshot (Tower: `updateSnapshotsInMergeProcessInfo` in `abortMerge:`). Recorded only with a matching active operation. **Undo** = `Replay` to the end of the recorded steps, then restore the pre-abort snapshot (Tower: `GTGitUndoAbortMergeAction` — re-runs the original operation, replays the steps, restores the last snapshot). **Redo** = abort again (Tower: `abortMerge:` from the redo block).
- **`Replay(op, stepCount)`:** (1) abort if any operation is in progress; (2) if HEAD ≠ pre-HEAD, `reset --hard <pre-HEAD>`; (3) re-run the original command — it must leave the operation in progress (when `stepCount > 0` or a snapshot is to be restored); (4) for each step `i < stepCount`: restore its snapshot, run its command; the operation must still be in progress whenever another step follows. Any deviation (git does not stop where it stopped before, a command fails) → the undo/redo fails and the entry is dropped (rule 5); the log says where replay diverged.
- Replay does **not** auto-stash: the final whole-repository snapshot restore defines the end state, as Tower's `restoreSnapshot` does. Tracked-file edits made after that snapshot are overwritten (rule 3, Tower parity).

### 2.4 Reset current branch (`ResetAction`)

- **Capture:** pre-HEAD and target (both pinned), mode, the index state (tree + unmerged entries) for every mode, and a whole-repository snapshot for the modes that touch the worktree (hard, merge, keep). Tower captures a snapshot for hard reset only (`performResetActionWithRevision:mode:`); covering merge/keep too is an **(impl. decision)** — Tower has no merge/keep reset.
- **Undo:** `reset --soft <pre-HEAD>`, then restore the snapshot (hard/merge/keep) or read back the index state (soft/mixed); then `UpdateSubmodulesAsync`. **(differs from Tower:** Tower resets back with the same mode and then *unstages everything* before restoring its snapshot (`GTGitUndoResetAction`), so staging done before a soft/mixed reset is lost; we restore the exact pre-reset index.**)**
- **Redo:** re-capture the index state / snapshot (replacing and releasing the old ones), then `reset --<mode> <target>` (Tower: the redo block calls `performResetActionWithRevision:mode:` again, which takes a fresh snapshot). This keeps undo-after-redo from losing edits made in between.

### 2.5 Branch moves without checkout (`BranchMoveAction`), checkout-and-fast-forward

- **Reset other branch without checkout** (`branch -f <name> <rev>`) and **Fast-forward other branch** (`fetch <remote> <upstream>:<local>`): record the local branch sha before/after (both pinned); undo/redo = `update-ref refs/heads/<name> <sha>`; recorded only if the sha changed. Fetched objects stay. **(differs from Tower:** Tower's fast-forward of a non-HEAD branch is a fetch without an undo registration (`fastForwardBranch:remote:`), and it has no reset-without-checkout. Included because the master plan lists fast-forward in P2 and both are purely local ref moves; the master plan already lists "fetch (ref restore)" as a beyond-Tower item.**)**
- **Checkout and fast-forward:** = P1 checkout undo (`CheckoutAction` semantics: previous HEAD, local-changes mode, Discard-mode snapshot; never forced, `AutoStash`) + the local branch ref before/after. Undo = non-forced checkout of the previous HEAD (+ Discard snapshot restore), then `update-ref` the branch back; redo = `update-ref` to the post sha, then non-forced checkout of the branch. P1 listed this as "not recorded (P2)".

### 2.6 Not recorded in P2

- **Pull** (fetch + merge/rebase) — Tower registers no undo for pull (`gitPerformPullFromRemote:refSpec:options:`). Tower parity; can be added later with the merge machinery if wanted.
- **git am / rebase-apply in progress**, git-flow finish, operations started outside SourceGit (their Continue/Abort are reported as "cannot be undone").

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

### 3.3 Nested repositories (item c)

- **Capture excludes them:** gitlinks that `add -A` creates in the temp index for untracked nested repositories (directories with their own `.git`, not registered submodules) are removed before `write-tree`, so W never contains an embedded-repository gitlink.
- **Never touched:** restore already skips untracked nested repositories when deleting files created after a snapshot (P1). P2 adds explicit tests that an untracked nested repository's files and its `.git` are byte-identical after every undo/redo path that runs a destructive command: snapshot restore, `reset --hard` (merge/rebase/cherry-pick/revert/reset undo), `AutoStash` (`stash push -u`, which skips them — P1 finding), checkout, replay, and the P1 discard-all redo (`git clean -fd`, which does not remove nested repositories without `-ff`).
- **(differs from Tower:** Tower backs up untracked file contents into its own backup volume; we protect nested repositories by never deleting or overwriting them, which no P2 path needs.**)**

## Section 4 — UI, strings, errors

- No new UI. Names appear in the existing notification ("Undo: Merge 'feature'"), command log and command-palette entries. New `Text.Undo.Name.*` and `Text.Undo.Reason.*` keys in `en_US.axaml` only (P1 practice).
- Errors follow P1 Section 5: git errors surface through `Command.RaiseException`; failed undo/redo → "Undo failed: <name> — removed from history"; refs of a failed entry are kept until the repository closes. Replay divergence logs the step at which git behaved differently.
- The watcher is locked during undo/redo and `RefreshAll` runs afterwards (P1). Undo/redo does not navigate the history view (the popups' "navigate to new HEAD" is not repeated). **(impl. decision)**

## Section 5 — Testing

- xUnit against temp repositories (P1 `TempRepo`, `TestUndoContext`); new helpers: make a conflicting merge / rebase / cherry-pick / revert, add a submodule (`-c protocol.file.allow=always submodule add`), create an untracked nested repository.
- Each action class: perform with the real `Commands.*` class (interactive rebase via an injected re-run delegate using `GIT_SEQUENCE_EDITOR`, since the app's rebase editor is the SourceGit binary), record, undo, assert HEAD / index (incl. stage entries) / worktree / in-progress state, redo, assert again. Cases: fast-forward merge, true merge, conflicting merge, squash merge, octopus, rebase with and without conflicts (incl. two conflict stops), cherry-pick single / multiple / no-commit / mainline, revert commit / no-commit, interactive rebase reword / squash / fixup / drop / edit-stop, every reset mode, branch moves, checkout-and-fast-forward, Continue / Commit / Skip / Abort undo and redo, replay divergence → failure.
- Snapshot service: unmerged capture/restore round-trip (stage 1/2/3, add/add, modify/delete), submodule restore (moved / unchanged / uninitialised / dirty-refusal), nested-repository byte-identity per destructive path.
- View wiring (popups, continue/abort buttons, notifications) is covered by the operator's manual QA checklist (last plan task). The workhorse runs the Release build, the full test suite and `dotnet format --verify-no-changes`.

## Points for operator veto

1. **R5'**: conflicted merges/rebases/cherry-picks/reverts are recorded (undo = abort) — Tower parity, refines "record only after success".
2. **Redo of completed operations restores the original commits by sha** (Tower re-runs and creates new commits) — same choice as P1 commit redo.
3. **Interactive-rebase family undo uses `reset --hard` + auto-stash**, not Tower's `reset --soft` (which leaves dropped/edited changes staged as reversals).
4. **Reset undo restores the exact pre-reset index** (Tower unstages everything).
5. **Fast-forward / reset-without-checkout included** although Tower does not undo them (master plan lists fast-forward); **Pull not undoable** (Tower parity).
6. **Continue / Commit / Abort undo via replay** (Tower parity) is the largest part of P2; replay fails cleanly if git does not reproduce the same stops. It can be split into a P2b if you want P2 smaller.
7. **Skip is not an undo entry** (no Tower equivalent); it is replayed as part of later undos.
8. **Nested repositories are protected by exclusion**, not by Tower-style backup copies; **submodule-internal uncommitted changes are not captured** (Tower parity).

## Appendix A — Tower 18.0 evidence relied on

Addresses in `Tower_arm64.i64`; GT reset modes map to git as verified in the comparison doc (GT1 → `--hard`, GT2 → `--soft`).

| Fact | Function | Address |
|---|---|---|
| Merge registers undo ("Merge") *before* running, after pushing a merge-process-info (method type 1, target HEAD ref + commit, source ref, options) | `-[GTGitRepositoryController mergeWithGitRevision:options:]` | 0x1004aecbc |
| Merge undo: if `isMerging` → `GTGitAbortMergeAction`; else `GTGitResetAction` to `targetCommitHash`, `usesAutoStash = 1`, reset mode 1 (hard); redo block → `redoMergeWithRevision:options:mergeProcessInfo:` | `undoMergeWithRevision:options:`, `sub_1004AF448` | 0x1004af19c / 0x1004af448 |
| Redo merge re-runs via `GTRedoMergeAction` with the process info and re-registers "Merge" | `redoMergeWithRevision:options:mergeProcessInfo:` | 0x1004af510 |
| `isMerging` = merge status has any merge mode (merge, rebase, cherry-pick, revert) | `-[GTGitWorkingTree isMerging]` | 0x1004bbb68 |
| Rebase onto: process info type 2, registers "Rebase Onto"; undo identical pattern (abort / hard reset + autostash) | `performRebaseRevision:currentBaseRevision:targetBaseRevision:options:`, `undoRebaseWithRevision:options:`, `undoRebaseOntoWithRevision:…` | 0x1000a76a4 / 0x10044a130 / 0x1000a8200 |
| Cherry-pick and revert undo: same pattern | `undoCherryPickRevisions:mainline:options:`, `undoRevertWithRevisions:mainline:options:` | 0x10020f230 / 0x1003d8b9c |
| Squash: process info type 5 / interactive type 6, "Squash Revisions"; undo = abort if merging else `GTGitResetAction` mode 2 (soft) to the old HEAD; redo = replay the sequence | `performSquashRevisions:targetRevision:`, `undoSquashRevisions:targetRevision:currentHEADRevision:`, `redoSquashRevisions:targetRevision:mergeProcessInfo:` | 0x1000f833c / 0x1000f8964 / 0x1000f8c94 |
| Edit commit message ("Edit Commit Message"), edit revision, delete revisions: same abort-or-soft-reset undo | `performEditCommitMessageOfRevision:commitMessage:`, `undoEditCommitMessageOfRevision:commitMessage:`, `undoEditRevision:`, `undoDeleteRevisions` | 0x100440200 / 0x100440668 / 0x1004ab17c / 0x1000e6514 |
| Reset: snapshot captured only for GT mode 1 (hard); registers "Reset Revision"; redo = `performResetActionWithRevision:mode:` again | `performResetActionWithRevision:mode:`, `performResetActionWithRevision:headRevision:mode:snapshot:`, `sub_1003C6DA8` | 0x1003c672c / 0x1003c68f0 / 0x1003c6da8 |
| Reset undo: reset to the old HEAD with the recorded mode → unstage all → restore snapshot (if any) | `undoResetActionWithRevision:headRevision:mode:snapshot:`, `GTGitUndoResetAction main / actionDidResetHEAD / actionDidUnstageAllEntries` | 0x1003c6bcc / 0x1002092a4 / 0x10020961c / 0x10020986c |
| Abort: pops the process info, snapshots the current state into its last step, registers "Abort Merge"; undo = `GTGitUndoAbortMergeAction`: re-run the original operation by method type (merge 1, rebase 2, cherry-pick 3, revert 4, interactive 5), replay recorded steps, restore the last snapshot; redo = `abortMerge:` | `abortMerge:`, `undoAbortMergeWithMergeProcessInfo:`, `GTGitUndoAbortMergeAction main / actionDidPerformPrimaryAction / actionDidPerformMerge`, `sub_100074A58` | 0x1000745f8 / 0x1000748a8 / 0x10004b3a8 / 0x10004cb90 / 0x10004cf14 / 0x100074a58 |
| Continue: snapshots into the current step, registers "Continue Merge"; undo = `GTGitReplayMergeSequenceAction` to the previous step with `appliesAndCommitsLastSnapshot`; redo = `redoContinueMerge` | `continueMergeWithMessage:options:`, `undoContinueMerge`, `redoContinueMerge` | 0x1003afed0 / 0x1003b03ac / 0x1003b07cc |
| Replay: abort if merging; hard reset to the target commit when HEAD moved; re-run the original operation; per step restore its snapshot and continue/commit with the recorded message | `GTGitReplayMergeSequenceAction main / actionDidPerformAbort / actionDidEnsureBaseCommitHash`, `GTGitReplayMergeSequenceOperation execute` | 0x10009b890 / 0x10009bb2c / 0x10009bf10 / 0x1001c1c00 |
| Undo of a commit that concluded a merge / cherry-pick / revert: hard reset to the target commit, re-run the original operation | `GTUndoCommitMergeAction main / actionDidResetHEAD` | 0x100084708 / 0x100084a54 |
| Step snapshots = all changed working-tree entries | `updateSnapshotsInMergeProcessInfo:` | 0x100098610 |
| Snapshot restore recreates unmerged entries | `recreateUnmergedEntriesFromSnapshot:error:` | 0x1000ef578 |
| Snapshot restore of submodules: applies gitlink patches to the index, `updateSubmoduleAtPaths:` for the changed paths, unstages them | `restoreSubmodulesFromSnapshot:error:` | 0x1000ef72c |
| Pull registers no undo | `gitPerformPullFromRemote:refSpec:options:` | 0x1004155ac |
| Fast-forward of a branch = fetch `<remote>/<b>:<b>`, no undo registration | `fastForwardBranch:remote:`, `GTGitFastForwardBranchAction main`, `controllerDidPerformFastForwardBranchAction:` | 0x1001bcf64 / 0x1001a3358 / 0x1001bd150 |
