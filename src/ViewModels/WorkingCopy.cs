using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;

namespace SourceGit.ViewModels
{
    public class WorkingCopy : ObservableObject
    {
        public Repository Repository
        {
            get => _repo;
        }

        public bool IncludeUntracked
        {
            get => _repo.IncludeUntracked;
            set
            {
                if (_repo.IncludeUntracked != value)
                {
                    _repo.IncludeUntracked = value;
                    OnPropertyChanged();
                }
            }
        }

        public bool HasRemotes
        {
            get => _hasRemotes;
            set => SetProperty(ref _hasRemotes, value);
        }

        public bool HasUnsolvedConflicts
        {
            get => _hasUnsolvedConflicts;
            set => SetProperty(ref _hasUnsolvedConflicts, value);
        }

        public bool CanSwitchBranchDirectly
        {
            get;
            set;
        } = true;

        public InProgressContext InProgressContext
        {
            get => _inProgressContext;
            private set => SetProperty(ref _inProgressContext, value);
        }

        public bool IsStaging
        {
            get => _isStaging;
            private set => SetProperty(ref _isStaging, value);
        }

        public bool IsUnstaging
        {
            get => _isUnstaging;
            private set => SetProperty(ref _isUnstaging, value);
        }

        public bool IsCommitting
        {
            get => _isCommitting;
            private set
            {
                if (SetProperty(ref _isCommitting, value))
                    _repo.NotifyIsSkippingOrAbortingMergeChanged();
            }
        }

        public bool EnableSignOff
        {
            get => _repo.UIStates.EnableSignOffForCommit;
            set => _repo.UIStates.EnableSignOffForCommit = value;
        }

        public bool NoVerifyOnCommit
        {
            get => _repo.UIStates.NoVerifyOnCommit;
            set => _repo.UIStates.NoVerifyOnCommit = value;
        }

        public bool UseAmend
        {
            get => _useAmend;
            set
            {
                if (SetProperty(ref _useAmend, value))
                {
                    if (value)
                    {
                        var currentBranch = _repo.CurrentBranch;
                        if (currentBranch == null)
                        {
                            _repo.SendNotification("No commits to amend!!!", true);
                            _useAmend = false;
                            OnPropertyChanged();
                            return;
                        }

                        CommitMessage = new Commands.QueryCommitFullMessage(_repo.FullPath, currentBranch.Head).GetResult();
                    }
                    else
                    {
                        CommitMessage = string.Empty;
                        ResetAuthor = false;
                    }

                    Staged = GetStagedChanges(_cached);
                    VisibleStaged = GetVisibleChanges(_staged);
                    SelectedStaged = new(null);
                    RebuildAll();
                    SelectedAll = new(null);
                }
            }
        }

        public bool ResetAuthor
        {
            get => _resetAuthor;
            set => SetProperty(ref _resetAuthor, value);
        }

        public string Filter
        {
            get => _filter;
            set
            {
                if (SetProperty(ref _filter, value))
                {
                    if (_isLoadingData)
                        return;

                    VisibleUnstaged = GetVisibleChanges(_unstaged);
                    VisibleStaged = GetVisibleChanges(_staged);
                    SelectedUnstaged = new(null);
                    SelectedStaged = new(null);
                    RebuildAll();
                    SelectedAll = new(null);
                }
            }
        }

        public List<Models.Change> Unstaged
        {
            get => _unstaged;
            private set
            {
                if (SetProperty(ref _unstaged, value))
                    OnPropertyChanged(nameof(UnstagedCountInfo));
            }
        }

        public List<Models.Change> VisibleUnstaged
        {
            get => _visibleUnstaged;
            private set
            {
                if (SetProperty(ref _visibleUnstaged, value))
                    OnPropertyChanged(nameof(UnstagedCountInfo));
            }
        }

        public List<Models.Change> Staged
        {
            get => _staged;
            private set
            {
                if (SetProperty(ref _staged, value))
                    OnPropertyChanged(nameof(StagedCountInfo));
            }
        }

        public List<Models.Change> VisibleStaged
        {
            get => _visibleStaged;
            private set
            {
                if (SetProperty(ref _visibleStaged, value))
                    OnPropertyChanged(nameof(StagedCountInfo));
            }
        }

        public string UnstagedCountInfo
        {
            get => string.IsNullOrEmpty(_filter) ? $"({_unstaged.Count})" : $"({_visibleUnstaged.Count}/{_unstaged.Count})";
        }

        public string StagedCountInfo
        {
            get => string.IsNullOrEmpty(_filter) ? $"({_staged.Count})" : $"({_visibleStaged.Count}/{_staged.Count})";
        }

        public ChangeSelection SelectedUnstaged
        {
            get => _selectedUnstaged;
            set
            {
                if (SetProperty(ref _selectedUnstaged, value))
                {
                    if (value is { Count: > 0 })
                    {
                        _isLoadingData = true;
                        if (_selectedStaged is { Count: > 0 })
                            SelectedStaged = new(null);
                        _isLoadingData = false;
                    }

                    if (!_isLoadingData)
                        UpdateDetail();
                }
            }
        }

        public ChangeSelection SelectedStaged
        {
            get => _selectedStaged;
            set
            {
                if (SetProperty(ref _selectedStaged, value))
                {
                    if (value is { Count: > 0 })
                    {
                        _isLoadingData = true;
                        if (_selectedUnstaged is { Count: > 0 })
                            SelectedUnstaged = new(null);
                        _isLoadingData = false;
                    }

                    if (!_isLoadingData)
                        UpdateDetail();
                }
            }
        }

        public bool IsSingleList
        {
            get => _isSingleList;
            private set
            {
                if (SetProperty(ref _isSingleList, value))
                    OnPropertyChanged(nameof(ShowDiffTabs));
            }
        }

        // The Unstaged | Staged tab strip: single layout, and only above a text/binary diff (not a conflict).
        public bool ShowDiffTabs
        {
            get => _isSingleList && _detailContext is DiffContext;
        }

        public List<Models.Change> VisibleAll
        {
            get => _visibleAll;
            private set
            {
                if (SetProperty(ref _visibleAll, value))
                    OnPropertyChanged(nameof(AllCountInfo));
            }
        }

        public string AllCountInfo
        {
            get
            {
                if (string.IsNullOrEmpty(_filter))
                    return $"({_visibleAll.Count})";
                return $"({_visibleAll.Count}/{WorkingCopyEntries.Build(_cached, _useAmend ? _staged : null, null).Count})";
            }
        }

        public HashSet<string> AmendStagedPaths
        {
            get => _amendStagedPaths;
        }

        public ChangeSelection SelectedAll
        {
            get => _selectedAll;
            set
            {
                var oldPath = SingleFilePath(_selectedAll);
                if (!SetProperty(ref _selectedAll, value))
                    return;

                if (_isLoadingData)
                    return;

                var newPath = SingleFilePath(value);
                if (newPath != null && !string.Equals(oldPath, newPath, StringComparison.Ordinal))
                    ApplyDefaultDiffSide(value.Changes[0]); // T1

                UpdateDetail();
                NotifyTabAvailability();
            }
        }

        public bool DiffSideIsUnstaged
        {
            get => _diffSideIsUnstaged;
            set
            {
                if (SetProperty(ref _diffSideIsUnstaged, value))
                    UpdateDetail();
            }
        }

        public bool CanShowStagedTab
        {
            get => SelectedSingleState() is Models.StagingState.Staged or Models.StagingState.Partial;
        }

        public bool CanShowUnstagedTab
        {
            get => SelectedSingleState() is Models.StagingState.Unstaged or Models.StagingState.Partial or Models.StagingState.Unstageable;
        }

        public object DetailContext
        {
            get => _detailContext;
            private set
            {
                if (SetProperty(ref _detailContext, value))
                    OnPropertyChanged(nameof(ShowDiffTabs));
            }
        }

        public string CommitMessage
        {
            get => _commitMessage;
            set => SetProperty(ref _commitMessage, value);
        }

        public WorkingCopy(Repository repo)
        {
            _repo = repo;
        }

        public void SetData(List<Models.Change> changes)
        {
            if (!IsChanged(_cached, changes))
            {
                if (_useAmend)
                {
                    var testStaged = GetStagedChanges(_cached);
                    if (IsChanged(_staged, testStaged))
                    {
                        var visibleStagedNew = GetVisibleChanges(testStaged);
                        var selectedStagedNew = new List<Models.Change>();

                        if (_selectedStaged is { Count: > 0 })
                        {
                            var set = new HashSet<string>();
                            foreach (var c in _selectedStaged.Changes)
                                set.Add(c.Path);

                            foreach (var c in visibleStagedNew)
                            {
                                if (set.Contains(c.Path))
                                    selectedStagedNew.Add(c);
                            }
                        }

                        _isLoadingData = true;
                        Staged = testStaged;
                        VisibleStaged = visibleStagedNew;
                        SelectedStaged = new(selectedStagedNew);
                        _isLoadingData = false;
                    }
                }

                HasUnsolvedConflicts = _cached.Find(x => x.IsConflicted) != null;
                if (_useAmend)
                    RefreshSingleListData(null);
                UpdateInProgressState();
                UpdateDetail();
                return;
            }

            var lastSelectedUnstaged = new HashSet<string>();
            if (_selectedUnstaged is { Count: > 0 })
            {
                foreach (var c in _selectedUnstaged.Changes)
                    lastSelectedUnstaged.Add(c.Path);
            }

            var unstaged = new List<Models.Change>();
            var visibleUnstaged = new List<Models.Change>();
            var selectedUnstaged = new List<Models.Change>();
            var noFilter = string.IsNullOrEmpty(_filter);
            var conflicts = new List<Models.Change>();
            var canSwitchDirectly = true;
            foreach (var c in changes)
            {
                if (c.WorkTree != Models.ChangeState.None)
                {
                    unstaged.Add(c);

                    if (c.IsConflicted)
                        conflicts.Add(c);

                    if (noFilter || c.Path.Contains(_filter, StringComparison.OrdinalIgnoreCase))
                    {
                        visibleUnstaged.Add(c);
                        if (lastSelectedUnstaged.Contains(c.Path))
                            selectedUnstaged.Add(c);
                    }
                }

                if (!canSwitchDirectly)
                    continue;

                if (c.WorkTree == Models.ChangeState.Untracked || c.Index == Models.ChangeState.Added)
                    continue;

                canSwitchDirectly = false;
            }

            var staged = GetStagedChanges(changes);
            var visibleStaged = GetVisibleChanges(staged);
            var selectedStaged = new List<Models.Change>();
            if (_selectedStaged is { Count: > 0 })
            {
                var set = new HashSet<string>();
                foreach (var c in _selectedStaged.Changes)
                    set.Add(c.Path);

                foreach (var c in visibleStaged)
                {
                    if (set.Contains(c.Path))
                        selectedStaged.Add(c);
                }
            }

            if (selectedUnstaged.Count == 0 && selectedStaged.Count == 0 && conflicts.Count > 0)
            {
                var firstConflict = FindFirstConflict(conflicts);
                selectedUnstaged.Add(firstConflict);
            }

            _isLoadingData = true;
            _cached = changes;
            HasUnsolvedConflicts = conflicts.Count > 0;
            CanSwitchBranchDirectly = canSwitchDirectly;
            VisibleUnstaged = visibleUnstaged;
            VisibleStaged = visibleStaged;
            Unstaged = unstaged;
            Staged = staged;
            SelectedUnstaged = new(selectedUnstaged);
            SelectedStaged = new(selectedStaged);
            _isLoadingData = false;

            RefreshSingleListData(conflicts);

            UpdateInProgressState();
            UpdateDetail();
        }

        public void Attach()
        {
            Preferences.WorkingCopyLayoutChanged -= OnLayoutChanged;
            Preferences.WorkingCopyLayoutChanged += OnLayoutChanged;
            IsSingleList = Preferences.Instance.WorkingCopyLayout == Models.WorkingCopyLayout.Single;
        }

        public void Detach()
        {
            Preferences.WorkingCopyLayoutChanged -= OnLayoutChanged;
        }

        public async Task ToggleStagingAsync(IList<Models.Change> changes)
        {
            if (changes == null || changes.Count == 0)
                return;

            var list = new List<Models.Change>();
            foreach (var c in changes)
            {
                if (!c.IsConflicted)
                    list.Add(c);
            }

            if (list.Count == 0)
                return;

            // C1/C2: unstage only when every row is already staged (like folders); any other row, Partial included, stages.
            var allStaged = true;
            foreach (var c in list)
            {
                if (WorkingCopyEntries.Of(c, _amendStagedPaths) != Models.StagingState.Staged)
                {
                    allStaged = false;
                    break;
                }
            }

            if (allStaged)
                await UnstageAsync(list);
            else
                await StageAsync(list);
        }

        public async Task ToggleFolderAsync(ChangeTreeNode folder)
        {
            if (folder == null)
                return;

            var list = new List<Models.Change>();
            CollectFolderChanges(folder, list);
            if (list.Count == 0)
                return;

            var allStaged = true;
            foreach (var c in list)
            {
                if (WorkingCopyEntries.Of(c, _amendStagedPaths) != Models.StagingState.Staged)
                {
                    allStaged = false;
                    break;
                }
            }

            if (allStaged)
                await UnstageAsync(list);
            else
                await StageAsync(list);
        }

        public Task StageAllAsync()
        {
            return StageAsync(_visibleAll);
        }

        public Task UnstageAllAsync()
        {
            return UnstageAsync(_visibleAll.FindAll(c => !c.IsConflicted));
        }

        private static void CollectFolderChanges(ChangeTreeNode node, List<Models.Change> to)
        {
            if (!node.IsFolder)
            {
                if (!node.Change.IsConflicted)
                    to.Add(node.Change);
                return;
            }

            foreach (var child in node.Children)
                CollectFolderChanges(child, to);
        }

        private async Task StageAsync(List<Models.Change> list)
        {
            var toStage = new List<Models.Change>();
            foreach (var c in list)
            {
                if (c.WorkTree != Models.ChangeState.None)
                    toStage.Add(c);
            }

            if (toStage.Count > 0)
                await StageChangesAsync(toStage, null);
        }

        private async Task UnstageAsync(List<Models.Change> list)
        {
            var toUnstage = new List<Models.Change>();
            foreach (var c in list)
            {
                if (WorkingCopyEntries.Of(c, _amendStagedPaths) == Models.StagingState.Unstaged)
                    continue;

                // While amending, unstaging works on the amend-relative staged entry.
                var staged = _useAmend ? _staged.Find(x => x.Path.Equals(c.Path, StringComparison.Ordinal)) : null;
                toUnstage.Add(staged ?? c);
            }

            if (toUnstage.Count > 0)
                await UnstageChangesAsync(toUnstage, null);
        }

        private void RebuildAll()
        {
            _amendStagedPaths = null;
            if (_useAmend)
            {
                _amendStagedPaths = new HashSet<string>(StringComparer.Ordinal);
                foreach (var c in _staged)
                    _amendStagedPaths.Add(c.Path);
            }

            VisibleAll = WorkingCopyEntries.Build(_cached, _useAmend ? _staged : null, _filter);
        }

        // Rebuilds the single list after a refresh: keeps the selection by path (else the first conflict) and applies T2.
        private void RefreshSingleListData(List<Models.Change> conflicts)
        {
            RebuildAll();

            var lastPaths = new HashSet<string>(StringComparer.Ordinal);
            if (_selectedAll is { Count: > 0 })
            {
                foreach (var c in _selectedAll.Changes)
                    lastPaths.Add(c.Path);
            }

            var selected = new List<Models.Change>();
            foreach (var c in _visibleAll)
            {
                if (lastPaths.Contains(c.Path))
                    selected.Add(c);
            }

            if (selected.Count == 0 && conflicts is { Count: > 0 })
            {
                var first = FindFirstConflict(conflicts);
                var match = _visibleAll.Find(x => x.Path.Equals(first.Path, StringComparison.Ordinal));
                if (match != null)
                    selected.Add(match);
            }

            var wasLoading = _isLoadingData;
            _isLoadingData = true;
            var oldSingle = SingleFilePath(_selectedAll);
            SelectedAll = new(selected);
            _isLoadingData = wasLoading;

            if (selected.Count == 1)
            {
                var file = selected[0];
                if (!string.Equals(oldSingle, file.Path, StringComparison.Ordinal))
                {
                    ApplyDefaultDiffSide(file);
                }
                else
                {
                    var next = WorkingCopyEntries.NextTabAfterRefresh(_diffSideIsUnstaged, WorkingCopyEntries.Of(file, _amendStagedPaths)); // T2
                    if (next.HasValue)
                        SetDiffSideSilently(next.Value);
                }
            }

            NotifyTabAvailability();
        }

        private void ApplyDefaultDiffSide(Models.Change file)
        {
            var isUnstaged = WorkingCopyEntries.DefaultTabIsUnstaged(WorkingCopyEntries.Of(file, _amendStagedPaths));
            SetDiffSideSilently(isUnstaged);
        }

        private void SetDiffSideSilently(bool isUnstaged)
        {
            if (SetProperty(ref _diffSideIsUnstaged, isUnstaged, nameof(DiffSideIsUnstaged)))
                NotifyTabAvailability();
        }

        private void NotifyTabAvailability()
        {
            OnPropertyChanged(nameof(CanShowStagedTab));
            OnPropertyChanged(nameof(CanShowUnstagedTab));
        }

        private static string SingleFilePath(ChangeSelection s)
        {
            return s is { Count: 1, HasFolder: false } ? s.Changes[0].Path : null;
        }

        private Models.StagingState? SelectedSingleState()
        {
            if (_selectedAll is not { Count: 1, HasFolder: false })
                return null;
            return WorkingCopyEntries.Of(_selectedAll.Changes[0], _amendStagedPaths);
        }

        // §4.6: keep what the user had selected when the layout flips.
        private void OnLayoutChanged()
        {
            var single = Preferences.Instance.WorkingCopyLayout == Models.WorkingCopyLayout.Single;
            if (single == _isSingleList)
                return;

            _isLoadingData = true;
            if (single)
            {
                var paths = new HashSet<string>(StringComparer.Ordinal);
                var hadUnstaged = _selectedUnstaged is { Count: > 0 };
                foreach (var c in _selectedUnstaged.Changes)
                    paths.Add(c.Path);
                foreach (var c in _selectedStaged.Changes)
                    paths.Add(c.Path);

                var selected = new List<Models.Change>();
                foreach (var c in _visibleAll)
                {
                    if (paths.Contains(c.Path))
                        selected.Add(c);
                }

                _selectedAll = new(selected); // field on purpose: this runs under _isLoadingData and the detail is rebuilt below
                OnPropertyChanged(nameof(SelectedAll));
                if (selected.Count == 1)
                    SetDiffSideSilently(hadUnstaged || !(_selectedStaged is { Count: > 0 }));
            }
            else
            {
                var unstaged = new List<Models.Change>();
                var staged = new List<Models.Change>();
                if (_selectedAll != null)
                {
                    foreach (var c in _selectedAll.Changes)
                    {
                        if (c.WorkTree != Models.ChangeState.None)
                        {
                            var m = _visibleUnstaged.Find(x => x.Path.Equals(c.Path, StringComparison.Ordinal));
                            if (m != null)
                                unstaged.Add(m);
                        }
                        else
                        {
                            var m = _visibleStaged.Find(x => x.Path.Equals(c.Path, StringComparison.Ordinal));
                            if (m != null)
                                staged.Add(m);
                        }
                    }
                }

                // Pick one side (Unstaged when mixed) so Split's single-list exclusivity holds; the setters enforce it.
                var side = unstaged.Count > 0 ? unstaged : staged;
                if (side == unstaged)
                    SelectedUnstaged = new(unstaged);
                else
                    SelectedStaged = new(staged);
                // SelectedUnstaged / SelectedStaged setters clear _isLoadingData when they run (the exclusivity logic
                // resets it), but this translation is still in progress: set it again so the rest of the method and the
                // UpdateDetail() below run as one load, and no selection-changed side effect fires in between.
                _isLoadingData = true;
            }

            IsSingleList = single;
            _isLoadingData = false;
            UpdateDetail();
            NotifyTabAvailability();
        }

        public async Task StageChangesAsync(List<Models.Change> changes, Models.Change next)
        {
            var canStaged = await GetCanStageChangesAsync(changes);
            var count = canStaged.Count;
            if (count == 0)
                return;

            IsStaging = true;

            try
            {
                using var lockWatcher = _repo.LockWatcher();

                var log = _repo.CreateLog("Stage");
                var pathSpecFile = Path.GetTempFileName();
                await using (var writer = new StreamWriter(pathSpecFile))
                {
                    foreach (var c in canStaged)
                        await writer.WriteLineAsync(c.Path);
                }

                var succ = await Undo.UndoRecorder.TrackIndexChangeAsync(_repo, App.Text("Undo.Name.Stage", canStaged.Count),
                    () => new Commands.Add(_repo.FullPath, pathSpecFile).Use(log).ExecAsync());
                File.Delete(pathSpecFile);
                log.Complete();

                if (succ)
                {
                    _selectedUnstaged = new(next != null ? new List<Models.Change> { next } : null);
                    _repo.MarkWorkingCopyDirtyManually();
                }
            }
            finally
            {
                IsStaging = false;
            }
        }

        public async Task UnstageChangesAsync(List<Models.Change> changes, Models.Change next)
        {
            var count = changes.Count;
            if (count == 0)
                return;

            IsUnstaging = true;

            try
            {
                using var lockWatcher = _repo.LockWatcher();

                var log = _repo.CreateLog("Unstage");
                var succ = await Undo.UndoRecorder.TrackIndexChangeAsync(_repo, App.Text("Undo.Name.Unstage", count), async () =>
                {
                    var ok = false;
                    if (_useAmend)
                    {
                        log.AppendLine("$ git update-index --index-info ");
                        ok = await new Commands.UpdateIndexInfo(_repo.FullPath, changes).ExecAsync();
                    }
                    else
                    {
                        var pathSpecFile = Path.GetTempFileName();
                        await using (var writer = new StreamWriter(pathSpecFile))
                        {
                            foreach (var c in changes)
                            {
                                await writer.WriteLineAsync(c.Path);
                                if (c.Index == Models.ChangeState.Renamed)
                                    await writer.WriteLineAsync(c.OriginalPath);
                            }
                        }

                        ok = await new Commands.Reset(_repo.FullPath, pathSpecFile).Use(log).ExecAsync();
                        File.Delete(pathSpecFile);
                    }

                    return ok;
                });
                log.Complete();

                if (succ)
                {
                    // Unstaging a newly added file turns it untracked; keep it visible instead of
                    // letting `status -uno` hide it.
                    if (!_repo.IncludeUntracked && changes.Exists(c => c.Index == Models.ChangeState.Added))
                        IncludeUntracked = true;

                    _selectedStaged = new(next != null ? new List<Models.Change> { next } : null);
                    _repo.MarkWorkingCopyDirtyManually();
                }
            }
            finally
            {
                IsUnstaging = false;
            }
        }

        public async Task SaveChangesToPatchAsync(List<Models.Change> changes, bool isUnstaged, string saveTo)
        {
            var succ = await Commands.SaveChangesAsPatch.ProcessLocalChangesAsync(_repo.FullPath, changes, isUnstaged, saveTo);
            if (succ)
                _repo.SendNotification(App.Text("SaveAsPatchSuccess"));
        }

        public void DiscardAllChanges()
        {
            if (_repo.CanCreatePopup())
                _repo.ShowPopup(new Discard(_repo));
        }

        public void Discard(List<Models.Change> changes, Models.Change next)
        {
            if (_repo.CanCreatePopup())
                _repo.ShowPopup(new Discard(_repo, changes, next));
        }

        public void ClearFilter()
        {
            Filter = string.Empty;
        }

        public async Task UseTheirsAsync(List<Models.Change> changes)
        {
            using var lockWatcher = _repo.LockWatcher();

            var files = new List<string>();
            var needStage = new List<string>();
            var log = _repo.CreateLog("Use Theirs");

            foreach (var change in changes)
            {
                if (!change.IsConflicted)
                    continue;

                if (change.ConflictReason is Models.ConflictReason.BothDeleted or Models.ConflictReason.DeletedByThem or Models.ConflictReason.AddedByUs)
                {
                    var fullpath = Path.Combine(_repo.FullPath, change.Path);
                    if (File.Exists(fullpath))
                        File.Delete(fullpath);

                    needStage.Add(change.Path);
                }
                else
                {
                    files.Add(change.Path);
                }
            }

            if (files.Count > 0)
            {
                var succ = await new Commands.Checkout(_repo.FullPath).Use(log).UseTheirsAsync(files);
                if (succ)
                    needStage.AddRange(files);
            }

            if (needStage.Count > 0)
            {
                var pathSpecFile = Path.GetTempFileName();
                await File.WriteAllLinesAsync(pathSpecFile, needStage);
                await new Commands.Add(_repo.FullPath, pathSpecFile).Use(log).ExecAsync();
                File.Delete(pathSpecFile);
            }

            log.Complete();
            _repo.MarkWorkingCopyDirtyManually();
        }

        public async Task UseMineAsync(List<Models.Change> changes)
        {
            using var lockWatcher = _repo.LockWatcher();

            var files = new List<string>();
            var needStage = new List<string>();
            var log = _repo.CreateLog("Use Mine");

            foreach (var change in changes)
            {
                if (!change.IsConflicted)
                    continue;

                if (change.ConflictReason is Models.ConflictReason.BothDeleted or Models.ConflictReason.DeletedByUs or Models.ConflictReason.AddedByThem)
                {
                    var fullpath = Path.Combine(_repo.FullPath, change.Path);
                    if (File.Exists(fullpath))
                        File.Delete(fullpath);

                    needStage.Add(change.Path);
                }
                else
                {
                    files.Add(change.Path);
                }
            }

            if (files.Count > 0)
            {
                var succ = await new Commands.Checkout(_repo.FullPath).Use(log).UseMineAsync(files);
                if (succ)
                    needStage.AddRange(files);
            }

            if (needStage.Count > 0)
            {
                var pathSpecFile = Path.GetTempFileName();
                await File.WriteAllLinesAsync(pathSpecFile, needStage);
                await new Commands.Add(_repo.FullPath, pathSpecFile).Use(log).ExecAsync();
                File.Delete(pathSpecFile);
            }

            log.Complete();
            _repo.MarkWorkingCopyDirtyManually();
        }

        public async Task<bool> UseExternalMergeToolAsync(Models.Change change)
        {
            return await new Commands.MergeTool(_repo.FullPath, change?.Path).OpenAsync();
        }

        public void UseExternalDiffTool(Models.Change change, bool isUnstaged)
        {
            new Commands.DiffTool(_repo.FullPath, new Models.DiffOption(change, isUnstaged)).Open();
        }

        public async Task ContinueMergeAsync()
        {
            if (_inProgressContext != null)
            {
                using var lockWatcher = _repo.LockWatcher();
                IsCommitting = true;

                var mergeMsgFile = Path.Combine(_repo.GitDir, "MERGE_MSG");
                if (File.Exists(mergeMsgFile) && !string.IsNullOrWhiteSpace(_commitMessage))
                    await File.WriteAllTextAsync(mergeMsgFile, _commitMessage);

                var log = _repo.CreateLog($"Continue {_inProgressContext.Name}");
                var context = _inProgressContext;
                await RunTrackedStepAsync(Undo.StepKind.Continue, App.Text("Undo.Name.Continue", context.Name), true, async () =>
                {
                    await context.ContinueAsync(log);
                    return true;
                });
                log.Complete();

                CommitMessage = string.Empty;
                IsCommitting = false;
            }
            else
            {
                _repo.MarkWorkingCopyDirtyManually();
            }
        }

        /// <summary>
        ///     Runs Continue / Skip of the operation in progress as an undoable step. Without a tracked operation (not started
        ///     in this session) or when the snapshot fails the step still runs, unrecorded, and the user is told (Tower parity).
        /// </summary>
        private async Task RunTrackedStepAsync(Undo.StepKind kind, string name, bool notify, Func<Task<bool>> run)
        {
            var op = await _repo.UndoStack.Operations.TryGetAsync(_repo.FullPath);
            if (op == null)
            {
                await run();
                if (notify)
                    Undo.UndoRecorder.NotRecorded(_repo, name, "Undo.Reason.NoSession");
                return;
            }

            var snap = await Undo.UndoRecorder.CaptureStepSnapshotAsync(_repo.FullPath);
            if (snap == null)
            {
                await run();
                if (notify)
                    Undo.UndoRecorder.NotRecorded(_repo, name, "Undo.Reason.SnapshotFailed");
                return;
            }

            var step = new Undo.OperationStep { Kind = kind, Before = snap, Message = _commitMessage };
            await Undo.UndoRecorder.TrackStepAsync(_repo, op, step, name, run);
        }

        public async Task SkipMergeAsync()
        {
            if (_inProgressContext != null)
            {
                using var lockWatcher = _repo.LockWatcher();
                IsCommitting = true;

                var log = _repo.CreateLog($"Skip {_inProgressContext.Name}");
                var context = _inProgressContext;
                await RunTrackedStepAsync(Undo.StepKind.Skip, "Skip", false, async () =>
                {
                    await context.SkipAsync(log);
                    return true;
                });
                log.Complete();

                CommitMessage = string.Empty;
                IsCommitting = false;
            }
            else
            {
                _repo.MarkWorkingCopyDirtyManually();
            }
        }

        public async Task AbortMergeAsync()
        {
            if (_inProgressContext != null)
            {
                using var lockWatcher = _repo.LockWatcher();
                IsCommitting = true;

                var log = _repo.CreateLog($"Abort {_inProgressContext.Name}");
                var context = _inProgressContext;
                var abortName = App.Text("Undo.Name.Abort", context.Name);
                var abortOp = await _repo.UndoStack.Operations.TryGetAsync(_repo.FullPath);
                if (abortOp == null)
                {
                    await context.AbortAsync(log);
                    Undo.UndoRecorder.NotRecorded(_repo, abortName, "Undo.Reason.NoSession");
                }
                else
                {
                    await Undo.UndoRecorder.TrackAbortAsync(_repo, abortOp, abortName, async () =>
                    {
                        await context.AbortAsync(log);
                        return true;
                    });
                }
                log.Complete();

                CommitMessage = string.Empty;
                IsCommitting = false;
            }
            else
            {
                _repo.MarkWorkingCopyDirtyManually();
            }
        }

        public void ApplyCommitMessageTemplate(Models.CommitTemplate tmpl)
        {
            CommitMessage = tmpl.Apply(_repo.CurrentBranch, _staged);
        }

        public async Task ClearCommitMessageHistoryAsync()
        {
            var sure = await App.AskConfirmAsync(App.Text("WorkingCopy.ClearCommitHistories.Confirm"));
            if (sure)
                _repo.UIStates.RecentCommitMessages.Clear();
        }

        public async Task CommitAsync(bool autoStage, bool autoPush)
        {
            if (string.IsNullOrWhiteSpace(_commitMessage))
                return;

            if (!_repo.CanCreatePopup())
            {
                _repo.SendNotification("Repository has an unfinished job! Please wait!", true);
                return;
            }

            if (autoStage && HasUnsolvedConflicts)
            {
                _repo.SendNotification("Repository has unsolved conflict(s). Auto-stage and commit is disabled!", true);
                return;
            }

            if (_repo.CurrentBranch is { IsDetachedHead: true })
            {
                var msg = App.Text("WorkingCopy.ConfirmCommitWithDetachedHead");
                var sure = await App.AskConfirmAsync(msg);
                if (!sure)
                    return;
            }

            if (!string.IsNullOrEmpty(_filter) && _staged.Count > _visibleStaged.Count)
            {
                var msg = App.Text("WorkingCopy.ConfirmCommitWithFilter", _staged.Count, _visibleStaged.Count, _staged.Count - _visibleStaged.Count);
                var sure = await App.AskConfirmAsync(msg);
                if (!sure)
                    return;
            }

            if (!_useAmend)
            {
                if ((!autoStage && _staged.Count == 0) || (autoStage && _cached.Count == 0))
                {
                    var rs = await App.AskConfirmEmptyCommitAsync(_cached.Count > 0, _selectedUnstaged is { Count: > 0 });
                    if (rs == Models.ConfirmEmptyCommitResult.Cancel)
                        return;

                    if (rs == Models.ConfirmEmptyCommitResult.StageAllAndCommit)
                        autoStage = true;
                    else if (rs == Models.ConfirmEmptyCommitResult.StageSelectedAndCommit)
                        await StageChangesAsync(_selectedUnstaged.Changes, null);
                }
            }

            using var lockWatcher = _repo.LockWatcher();
            IsCommitting = true;
            _repo.UIStates.AddRecentCommitMessage(_commitMessage);

            if (autoStage && _unstaged.Count > 0)
                await StageChangesAsync(_unstaged, null);

            // Undo: HEAD must be read before the commit runs.
            var undoHeadBefore = await Undo.CommitAction.QueryHeadAsync(_repo.FullPath);
            var undoMessage = _commitMessage;
            var undoIsAmend = _useAmend;

            var log = _repo.CreateLog("Commit");
            var undoOp = _inProgressContext != null ? await _repo.UndoStack.Operations.TryGetAsync(_repo.FullPath) : null;
            var undoStepSnap = undoOp != null ? await Undo.UndoRecorder.CaptureStepSnapshotAsync(_repo.FullPath) : null;
            bool succ;
            if (undoOp != null && undoStepSnap != null)
            {
                // Commit inside a running operation: an undoable step of that operation, not a plain commit entry.
                var step = new Undo.OperationStep
                {
                    Kind = Undo.StepKind.Commit,
                    Before = undoStepSnap,
                    Message = _commitMessage,
                    SignOff = EnableSignOff,
                    NoVerify = NoVerifyOnCommit,
                    Amend = _useAmend,
                };
                var message = _commitMessage;
                var signOff = EnableSignOff;
                var noVerify = NoVerifyOnCommit;
                var amend = _useAmend;
                var resetAuthor = _resetAuthor;
                succ = await Undo.UndoRecorder.TrackStepAsync(_repo, undoOp, step, App.Text("Undo.Name.CommitInOperation", undoOp.Name),
                    () => new Commands.Commit(_repo.FullPath, message, signOff, noVerify, amend, resetAuthor).Use(log).RunAsync());
            }
            else
            {
                if (undoOp != null)
                    Undo.UndoRecorder.NotRecorded(_repo, App.Text("Undo.Name.CommitInOperation", undoOp.Name), "Undo.Reason.SnapshotFailed");
                succ = await new Commands.Commit(_repo.FullPath, _commitMessage, EnableSignOff, NoVerifyOnCommit, _useAmend, _resetAuthor)
                    .Use(log)
                    .RunAsync();
            }

            log.Complete();

            if (succ)
            {
                if (undoOp == null || undoStepSnap == null) // otherwise the commit is already an undoable step of the operation
                {
                    var undoSubject = undoMessage.Split('\n', 2)[0].Trim();
                    var undoName = App.Text(undoIsAmend ? "Undo.Name.Amend" : "Undo.Name.Commit", undoSubject);
                    var undoHeadAfter = await Undo.CommitAction.QueryHeadAsync(_repo.FullPath);
                    // A non-null action owns its pinned refs (UndoStack releases them); null pinned nothing.
                    var undoAction = await Undo.CommitAction.TryCreateAsync(_repo.FullPath, undoName, undoHeadBefore, undoHeadAfter, undoMessage);
                    if (undoAction != null)
                        Undo.UndoRecorder.Record(_repo, undoAction);
                    else
                        Undo.UndoRecorder.NotRecorded(_repo, undoName, "Undo.Reason.Unrecordable");
                }

                UseAmend = false;
                CommitMessage = string.Empty;

                if (autoPush && _repo.Remotes.Count > 0)
                {
                    Models.Branch pushBranch = null;
                    if (_repo.CurrentBranch == null)
                    {
                        var currentBranchName = await new Commands.QueryCurrentBranch(_repo.FullPath).GetResultAsync();
                        pushBranch = new Models.Branch() { Name = currentBranchName };
                    }

                    if (_repo.CanCreatePopup())
                        await _repo.ShowAndStartPopupAsync(new Push(_repo, pushBranch));
                }
            }

            _repo.MarkBranchesDirtyManually();
            _repo.RefreshSubmodules(); // Committing will not change submodule's HEAD (stage already changes it), So we need refresh submodules here manually.
            IsCommitting = false;
        }

        private List<Models.Change> GetVisibleChanges(List<Models.Change> changes)
        {
            if (string.IsNullOrEmpty(_filter))
                return changes;

            var visible = new List<Models.Change>();

            foreach (var c in changes)
            {
                if (c.Path.Contains(_filter, StringComparison.OrdinalIgnoreCase))
                    visible.Add(c);
            }

            return visible;
        }

        private async Task<List<Models.Change>> GetCanStageChangesAsync(List<Models.Change> changes)
        {
            if (!HasUnsolvedConflicts)
                return changes;

            var outs = new List<Models.Change>();
            foreach (var c in changes)
            {
                if (c.IsConflicted)
                {
                    if (c.ConflictReason is Models.ConflictReason.BothAdded or Models.ConflictReason.BothModified)
                    {
                        var state = await new Commands.QueryConflictFileState(_repo.FullPath, c).GetResultAsync();
                        if (state != Models.ConflictFileState.Resolved)
                            continue;
                    }
                    else
                    {
                        continue;
                    }
                }

                outs.Add(c);
            }

            return outs;
        }

        private List<Models.Change> GetStagedChanges(List<Models.Change> cached)
        {
            if (_useAmend)
            {
                var changes = new Commands.QueryStagedChangesWithAmend(_repo.FullPath).GetResult();
                changes.Sort((l, r) => Models.FileSort.CompareChangePaths(l.Path, r.Path));
                return changes;
            }

            var rs = new List<Models.Change>();
            foreach (var c in cached)
            {
                if (c.Index != Models.ChangeState.None)
                    rs.Add(c);
            }
            return rs;
        }

        private void UpdateDetail()
        {
            if (_isSingleList)
            {
                if (_selectedAll is { Count: 1, HasFolder: false })
                {
                    var file = _selectedAll.Changes[0];
                    var state = WorkingCopyEntries.Of(file, _amendStagedPaths);
                    var isUnstaged = state switch
                    {
                        Models.StagingState.Staged => false,
                        Models.StagingState.Partial => _diffSideIsUnstaged,
                        _ => true,
                    };
                    SetDetail(file, isUnstaged);
                }
                else
                {
                    SetDetail(null, false);
                }

                return;
            }

            if (_selectedUnstaged is { Count: 1, HasFolder: false })
                SetDetail(_selectedUnstaged.Changes[0], true);
            else if (_selectedStaged is { Count: 1, HasFolder: false })
                SetDetail(_selectedStaged.Changes[0], false);
            else
                SetDetail(null, false);
        }

        private void UpdateInProgressState()
        {
            var oldType = _inProgressContext != null ? _inProgressContext.GetType() : null;

            if (File.Exists(Path.Combine(_repo.GitDir, "CHERRY_PICK_HEAD")))
                InProgressContext = new CherryPickInProgress(_repo);
            else if (Directory.Exists(Path.Combine(_repo.GitDir, "rebase-merge")))
                InProgressContext = new RebaseInProgress(_repo);
            else if (Directory.Exists(Path.Combine(_repo.GitDir, "rebase-apply")) && File.Exists(Path.Combine(_repo.GitDir, "rebase-apply", "applying")))
                InProgressContext = new AmInProgress(_repo);
            else if (File.Exists(Path.Combine(_repo.GitDir, "REVERT_HEAD")))
                InProgressContext = new RevertInProgress(_repo);
            else if (File.Exists(Path.Combine(_repo.GitDir, "MERGE_HEAD")))
                InProgressContext = new MergeInProgress(_repo);
            else
                InProgressContext = null;

            if (_inProgressContext == null)
            {
                if (Directory.Exists(Path.Combine(_repo.GitDir, "rebase-apply")))
                    Directory.Delete(Path.Combine(_repo.GitDir, "rebase-apply"), true);

                if (oldType != null && IsAutoLoadedCommitMessage())
                    CommitMessage = string.Empty;
                else if (string.IsNullOrEmpty(_commitMessage))
                    LoadCommitMessageFromFile(Path.Combine(_repo.GitDir, "MERGE_MSG"));

                return;
            }

            if (_inProgressContext.GetType() == oldType && !string.IsNullOrEmpty(_commitMessage))
                return;

            if (LoadCommitMessageFromFile(Path.Combine(_repo.GitDir, "MERGE_MSG")))
                return;

            if (_inProgressContext is RebaseInProgress rebasing)
            {
                if (!LoadCommitMessageFromFile(Path.Combine(_repo.GitDir, "rebase-merge", "message")))
                {
                    var message = new Commands.QueryCommitFullMessage(_repo.FullPath, rebasing.StoppedAt?.SHA ?? "HEAD").GetResult();
                    SetAutoLoadedCommitMessage(message);
                }
            }
            else if (_inProgressContext is AmInProgress applying)
            {
                LoadCommitMessageFromFile(Path.Combine(_repo.GitDir, "rebase-apply", "final-commit"));
            }
        }

        private bool LoadCommitMessageFromFile(string file)
        {
            if (!File.Exists(file))
                return false;

            var msg = File.ReadAllText(file).Trim();
            if (string.IsNullOrEmpty(msg))
                return false;

            SetAutoLoadedCommitMessage(msg);
            return true;
        }

        private void SetAutoLoadedCommitMessage(string msg)
        {
            _autoLoadedCommitMessage = msg;
            CommitMessage = msg;
        }

        private bool IsAutoLoadedCommitMessage()
        {
            return !string.IsNullOrEmpty(_autoLoadedCommitMessage) &&
                string.Equals(_autoLoadedCommitMessage, _commitMessage, StringComparison.Ordinal);
        }

        private void SetDetail(Models.Change change, bool isUnstaged)
        {
            if (_isLoadingData)
                return;

            if (change == null)
                DetailContext = null;
            else if (change.IsConflicted)
                DetailContext = new Conflict(_repo, this, change);
            else
                DetailContext = new DiffContext(_repo.FullPath, new Models.DiffOption(change, isUnstaged), _detailContext as DiffContext);
        }

        private bool IsChanged(List<Models.Change> old, List<Models.Change> cur)
        {
            if (old.Count != cur.Count)
                return true;

            for (int idx = 0; idx < old.Count; idx++)
            {
                var o = old[idx];
                var c = cur[idx];
                if (!o.Path.Equals(c.Path, StringComparison.Ordinal) || o.Index != c.Index || o.WorkTree != c.WorkTree)
                    return true;
            }

            return false;
        }

        private Models.Change FindFirstConflict(List<Models.Change> conflicts)
        {
            if (conflicts.Count == 1 || Preferences.Instance.ChangeViewMode != Models.ChangeViewMode.Tree)
                return conflicts[0];

            // Finder-style tree is one combined order, which is exactly the component-wise path order.
            if (Models.FileSort.FinderStyle)
            {
                var earliest = conflicts[0];
                foreach (var c in conflicts)
                {
                    if (Models.FileSort.ComparePaths(c.Path, earliest.Path) < 0)
                        earliest = c;
                }
                return earliest;
            }

            var finder = (ChangeInTree l, ChangeInTree r) =>
            {
                var lDirs = l.PathSegments.Length - 1;
                var rDirs = r.PathSegments.Length - 1;
                if (lDirs == 0)
                {
                    if (rDirs == 0)
                        return Models.NumericSort.Compare(l.PathSegments[0], r.PathSegments[0]) <= 0 ? l : r;
                    else
                        return r;
                }
                else if (rDirs == 0)
                {
                    return l;
                }

                var min = Math.Min(lDirs, rDirs);
                for (var idx = 0; idx < min; idx++)
                {
                    var cmp = Models.NumericSort.Compare(l.PathSegments[idx], r.PathSegments[idx]);
                    if (cmp < 0)
                        return l;
                    else if (cmp > 0)
                        return r;
                }

                if (lDirs == rDirs)
                    return Models.NumericSort.Compare(l.PathSegments[^1], r.PathSegments[^1]) <= 0 ? l : r;

                return lDirs < rDirs ? r : l;
            };

            var collection = new List<ChangeInTree>();
            foreach (var c in conflicts)
                collection.Add(new ChangeInTree(c));

            var first = collection[0];
            for (var idx = 1; idx < collection.Count; idx++)
                first = finder(first, collection[idx]);

            return first.Change;
        }

        private class ChangeInTree
        {
            public Models.Change Change { get; set; }
            public string[] PathSegments { get; set; }

            public ChangeInTree(Models.Change change)
            {
                Change = change;
                PathSegments = change.Path.Split('/', StringSplitOptions.RemoveEmptyEntries);
            }
        }

        private Repository _repo = null;
        private bool _isLoadingData = false;
        private bool _isSingleList = false;
        private bool _diffSideIsUnstaged = true;
        private List<Models.Change> _visibleAll = [];
        private HashSet<string> _amendStagedPaths = null;
        private ChangeSelection _selectedAll = new(null);
        private bool _isStaging = false;
        private bool _isUnstaging = false;
        private bool _isCommitting = false;
        private bool _useAmend = false;
        private bool _resetAuthor = false;
        private bool _hasRemotes = false;
        private List<Models.Change> _cached = [];
        private List<Models.Change> _unstaged = [];
        private List<Models.Change> _visibleUnstaged = [];
        private List<Models.Change> _staged = [];
        private List<Models.Change> _visibleStaged = [];
        private ChangeSelection _selectedUnstaged = new(null);
        private ChangeSelection _selectedStaged = new(null);
        private object _detailContext = null;
        private string _filter = string.Empty;
        private string _commitMessage = string.Empty;

        private bool _hasUnsolvedConflicts = false;
        private InProgressContext _inProgressContext = null;
        private string _autoLoadedCommitMessage = null;
    }
}
