using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;

namespace SourceGit.ViewModels
{
    public class StashChanges : Popup
    {
        public string Message
        {
            get;
            set;
        }

        public bool HasSelectedFiles
        {
            get => _changes != null;
        }

        public bool IncludeUntracked
        {
            get => _repo.UIStates.IncludeUntrackedWhenStash;
            set => _repo.UIStates.IncludeUntrackedWhenStash = value;
        }

        public bool OnlyStaged
        {
            get => _repo.UIStates.OnlyStagedWhenStash;
            set
            {
                if (_repo.UIStates.OnlyStagedWhenStash != value)
                {
                    _repo.UIStates.OnlyStagedWhenStash = value;
                    OnPropertyChanged();
                }
            }
        }

        public int ChangesAfterStashing
        {
            get => _repo.UIStates.ChangesAfterStashing;
            set => _repo.UIStates.ChangesAfterStashing = value;
        }

        public StashChanges(Repository repo, List<Models.Change> selectedChanges)
        {
            _repo = repo;
            _changes = selectedChanges;
        }

        public override async Task<bool> Sure()
        {
            using var lockWatcher = _repo.LockWatcher();
            ProgressDescription = "Stash changes ...";

            var log = _repo.CreateLog("Stash Local Changes");
            Use(log);

            // Undo: capture BEFORE the git action (working tree + stash list).
            var undoName = App.Text("Undo.Name.StashSave");
            var undoStashesBefore = await Undo.StashHelper.ListAsync(_repo.FullPath);
            var undoBefore = await Commands.WorkingTreeSnapshot.CaptureAsync(_repo.FullPath, null, false);

            var mode = (DealWithChangesAfterStashing)ChangesAfterStashing;
            var keepIndex = mode == DealWithChangesAfterStashing.KeepIndex;
            bool succ;

            if (_changes == null)
            {
                if (OnlyStaged)
                {
                    if (Native.OS.GitVersion >= Models.GitVersions.STASH_PUSH_ONLY_STAGED)
                    {
                        succ = await new Commands.Stash(_repo.FullPath)
                            .Use(log)
                            .PushOnlyStagedAsync(Message, keepIndex);
                    }
                    else
                    {
                        var all = await new Commands.QueryLocalChanges(_repo.FullPath, false)
                            .Use(log)
                            .GetResultAsync();

                        var staged = new List<Models.Change>();
                        foreach (var c in all)
                        {
                            if (c.Index != Models.ChangeState.None && c.Index != Models.ChangeState.Untracked)
                                staged.Add(c);
                        }

                        succ = await StashWithChangesAsync(staged, keepIndex, log);
                    }
                }
                else
                {
                    succ = await new Commands.Stash(_repo.FullPath)
                        .Use(log)
                        .PushAsync(Message, IncludeUntracked, keepIndex);
                }
            }
            else
            {
                succ = await StashWithChangesAsync(_changes, keepIndex, log);
            }

            if (mode == DealWithChangesAfterStashing.KeepAll && succ)
                succ = await new Commands.Stash(_repo.FullPath)
                    .Use(log)
                    .ApplyAsync("stash@{0}", true);

            await RecordUndoAsync(succ, undoName, undoStashesBefore, undoBefore);

            log.Complete();
            _repo.MarkWorkingCopyDirtyManually();
            _repo.MarkStashesDirtyManually();
            return succ;
        }

        private async Task RecordUndoAsync(bool succ, string name, List<Models.Stash> stashesBefore, Models.WorkingTreeSnapshot before)
        {
            if (before == null)
            {
                if (succ)
                    Undo.UndoRecorder.NotRecorded(_repo, name, "Undo.Reason.SnapshotFailed");
                return;
            }

            if (!succ)
            {
                await Undo.StashHelper.ReleaseSnapshotsAsync(_repo.FullPath, before, null);
                return;
            }

            var created = await Undo.StashHelper.FindNewStashAsync(_repo.FullPath, stashesBefore);
            if (created == null)
            {
                // Nothing was stashed (empty selection) -> nothing to record; several entries -> cannot be undone.
                var count = (await Undo.StashHelper.ListAsync(_repo.FullPath)).Count;
                await Undo.StashHelper.ReleaseSnapshotsAsync(_repo.FullPath, before, null);
                if (count != stashesBefore.Count)
                    Undo.UndoRecorder.NotRecorded(_repo, name, "Undo.Reason.MultipleStashes");
                return;
            }

            var after = await Commands.WorkingTreeSnapshot.CaptureAsync(_repo.FullPath, null, false);
            var action = await Undo.StashSaveAction.TryCreateAsync(_repo.FullPath, name, before, after, created.SHA, created.Message);
            if (action != null)
                Undo.UndoRecorder.Record(_repo, action);
            else
                Undo.UndoRecorder.NotRecorded(_repo, name, "Undo.Reason.SnapshotFailed");
        }

        private async Task<bool> StashWithChangesAsync(List<Models.Change> changes, bool keepIndex, CommandLog log)
        {
            if (changes.Count == 0)
                return true;

            var succ = false;
            if (Native.OS.GitVersion >= Models.GitVersions.STASH_PUSH_WITH_PATHSPECFILE)
            {
                var paths = new List<string>();
                foreach (var c in changes)
                    paths.Add(c.Path);

                var pathSpecFile = Path.GetTempFileName();
                await File.WriteAllLinesAsync(pathSpecFile, paths);
                succ = await new Commands.Stash(_repo.FullPath)
                    .Use(log)
                    .PushAsync(Message, pathSpecFile, keepIndex)
                    .ConfigureAwait(false);
                File.Delete(pathSpecFile);
            }
            else
            {
                for (int i = 0; i < changes.Count; i += 32)
                {
                    var count = Math.Min(32, changes.Count - i);
                    var step = changes.GetRange(i, count);
                    succ = await new Commands.Stash(_repo.FullPath)
                        .Use(log)
                        .PushAsync(Message, step, keepIndex)
                        .ConfigureAwait(false);
                    if (!succ)
                        break;
                }
            }

            return succ;
        }

        private enum DealWithChangesAfterStashing
        {
            Discard = 0,
            KeepIndex,
            KeepAll,
        }

        private readonly Repository _repo = null;
        private readonly List<Models.Change> _changes = null;
    }
}
