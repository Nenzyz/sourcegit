# Master Plan — Tower-style Undo (Cmd+Z / ⇧Cmd+Z) for SourceGit

Fork: `Nenzyz/sourcegit` (origin); upstream `sourcegit-org/sourcegit` tracked as `upstream`.
Own implementation, fork-only (not upstreamed). Tower 18.0 behaviour is the reference.

## Portfolio-wide constraints

- Per-repository undo/redo history, **5 steps**, in memory only (cleared on restart / repo close).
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
- **Status:** preparation — design being brainstormed (sections 1–2 of 5 approved).
- **Spec:** `docs/superpowers/specs/2026-12-17-undo-phase1-design.md` (pending)
- **Plan:** `docs/superpowers/plans/` (pending)
- **Limitations:** remote side of branch/tag deletion not undone (P4); dropped stash returns at top of list; stage/unstage not recordable during an in-progress merge conflict.

### P2 — History-rewriting undo
- **Outcome:** undo/redo for merge, rebase / interactive rebase, cherry-pick, revert, reset, fast-forward, reword/squash/fixup.
- **Status:** preparation — not started; depends on P1.

### P3 — Refs, files & config undo
- **Outcome:** undo/redo for rename branch, create tag, remove/move file, set upstream, edit branch description, add/delete/edit remote, clear stashes, assume-unchanged / ignore.
- **Status:** preparation — not started; depends on P1.

### P4 — Remote-affecting undo
- **Outcome:** undo/redo for publish branch, push tag, delete remote tag/branch; requires confirmation since it changes the remote.
- **Status:** preparation — not started; depends on P1.

### P5 — Beyond Tower
- **Outcome:** undo/redo for submodules, worktrees, LFS track/lock, git-flow, plus non-Tower extras: fetch (ref restore), push of existing commits (force-with-lease), export outputs.
- **Status:** preparation — not started; depends on P1.
