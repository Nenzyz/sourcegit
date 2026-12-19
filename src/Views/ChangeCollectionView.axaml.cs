using System;
using System.Collections.Generic;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.VisualTree;

namespace SourceGit.Views
{
    public class ChangeTreeNodeToggleButton : ToggleButton
    {
        protected override Type StyleKeyOverride => typeof(ToggleButton);

        protected override void OnPointerPressed(PointerPressedEventArgs e)
        {
            if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed &&
                DataContext is ViewModels.ChangeTreeNode { IsFolder: true } node)
            {
                var container = this.FindAncestorOfType<ChangeCollectionContainer>();
                if (container != null)
                    container.SelectedItem = node;

                var tree = this.FindAncestorOfType<ChangeCollectionView>();
                tree?.ToggleNodeIsExpanded(node);
            }

            e.Handled = true;
        }
    }

    public class StagingToggleRequestedEventArgs : RoutedEventArgs
    {
        /// <summary>The files to toggle (the whole selection when the clicked row is part of a multi-selection); null for a folder click.</summary>
        public IList<Models.Change> Changes { get; init; }

        /// <summary>The clicked folder row (single-row folder click only).</summary>
        public ViewModels.ChangeTreeNode Folder { get; init; }
    }

    /// <summary>The three-state staging checkbox of a single-list row. It never toggles itself: a click raises <see cref="ChangeCollectionView.StagingToggleRequestedEvent"/> and the state is re-read when the list is rebuilt.</summary>
    public class ChangeStagingCheckBox : CheckBox
    {
        protected override Type StyleKeyOverride => typeof(CheckBox);

        public ChangeStagingCheckBox()
        {
            IsThreeState = true;
            Focusable = false;
        }

        protected override void Toggle()
        {
            // state is owned by the view model
        }

        protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
        {
            base.OnAttachedToVisualTree(e);
            _owner = this.FindAncestorOfType<ChangeCollectionView>();
            if (_owner != null)
                _owner.PropertyChanged += OnOwnerPropertyChanged;
            Refresh();
        }

        protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
        {
            if (_owner != null)
                _owner.PropertyChanged -= OnOwnerPropertyChanged;
            _owner = null;
            Detach();
            base.OnDetachedFromVisualTree(e);
        }

        protected override void OnDataContextChanged(EventArgs e)
        {
            base.OnDataContextChanged(e);
            Refresh();
        }

        protected override void OnPointerPressed(PointerPressedEventArgs e)
        {
            if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed && _owner != null)
                _owner.RequestStagingToggle(DataContext);

            e.Handled = true; // never reaches the row: the selection stays as it is
        }

        protected override void OnPointerReleased(PointerReleasedEventArgs e)
        {
            e.Handled = true;
        }

        private void OnOwnerPropertyChanged(object sender, AvaloniaPropertyChangedEventArgs e)
        {
            if (e.Property == ChangeCollectionView.ShowStagingCheckBoxProperty || e.Property == ChangeCollectionView.StagingStateProviderProperty)
                Refresh();
        }

        private void Detach()
        {
            if (_node != null)
                _node.PropertyChanged -= OnNodePropertyChanged;
            _node = null;
        }

        private void OnNodePropertyChanged(object sender, System.ComponentModel.PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(ViewModels.ChangeTreeNode.StagingState))
                Refresh();
        }

        private void Refresh()
        {
            var node = DataContext as ViewModels.ChangeTreeNode;
            if (!ReferenceEquals(node, _node))
            {
                Detach();
                _node = node;
                if (_node != null)
                    _node.PropertyChanged += OnNodePropertyChanged;
            }

            var state = _owner?.StagingStateOf(DataContext);
            if (state == null || state == Models.StagingState.Unstageable)
            {
                IsVisible = false;
                return;
            }

            IsChecked = state switch
            {
                Models.StagingState.Staged => true,
                Models.StagingState.Partial => null,
                _ => false,
            };
            IsVisible = true;
        }

        private ChangeCollectionView _owner;
        private ViewModels.ChangeTreeNode _node;
    }

    public class ChangeCollectionContainer : ListBoxEx
    {
        protected override Type StyleKeyOverride => typeof(ListBox);

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (SelectedItems is [ViewModels.ChangeTreeNode node] && e.KeyModifiers == KeyModifiers.None)
            {
                if (e.Key == Key.Left)
                {
                    if (node.IsExpanded && node.IsFolder)
                    {
                        this.FindAncestorOfType<ChangeCollectionView>()?.ToggleNodeIsExpanded(node);
                        e.Handled = true;
                    }
                    else if (FindParent(node) is { } parent)
                    {
                        Select(parent);
                        e.Handled = true;
                    }
                }
                else if (e.Key == Key.Right && node.IsFolder)
                {
                    if (!node.IsExpanded)
                    {
                        this.FindAncestorOfType<ChangeCollectionView>()?.ToggleNodeIsExpanded(node);
                        e.Handled = true;
                    }
                    else if (node.Children.Count > 0)
                    {
                        Select(node.Children[0]);
                        e.Handled = true;
                    }
                }
            }

            if (!e.Handled)
                base.OnKeyDown(e);
        }

        private ViewModels.ChangeTreeNode FindParent(ViewModels.ChangeTreeNode item)
        {
            if (item.Depth == 0)
                return null;

            var idx = Items.IndexOf(item);
            if (idx < 1)
                return null;

            for (var i = idx - 1; i >= 0; i--)
            {
                if (Items[i] is ViewModels.ChangeTreeNode node && node.Depth < item.Depth)
                    return node;
            }

            return null;
        }
    }

    public partial class ChangeCollectionView : UserControl
    {
        public static readonly DirectProperty<ChangeCollectionView, bool> IsUnstagedChangeProperty =
            AvaloniaProperty.RegisterDirect<ChangeCollectionView, bool>(
                nameof(IsUnstagedChange),
                static o => o.IsUnstagedChange,
                static (o, v) => o.IsUnstagedChange = v);

        public bool IsUnstagedChange
        {
            get => _isUnstagedChange;
            set => SetAndRaise(IsUnstagedChangeProperty, ref _isUnstagedChange, value);
        }

        public static readonly DirectProperty<ChangeCollectionView, Models.ChangeViewMode> ViewModeProperty =
            AvaloniaProperty.RegisterDirect<ChangeCollectionView, Models.ChangeViewMode>(
                nameof(ViewMode),
                static o => o.ViewMode,
                static (o, v) => o.ViewMode = v);

        public Models.ChangeViewMode ViewMode
        {
            get => _viewMode;
            set => SetAndRaise(ViewModeProperty, ref _viewMode, value);
        }

        public static readonly DirectProperty<ChangeCollectionView, bool> EnableCompactFoldersProperty =
            AvaloniaProperty.RegisterDirect<ChangeCollectionView, bool>(
                nameof(EnableCompactFolders),
                static o => o.EnableCompactFolders,
                static (o, v) => o.EnableCompactFolders = v);

        public bool EnableCompactFolders
        {
            get => _enableCompactFolders;
            set => SetAndRaise(EnableCompactFoldersProperty, ref _enableCompactFolders, value);
        }

        public static readonly DirectProperty<ChangeCollectionView, List<Models.Change>> ChangesProperty =
            AvaloniaProperty.RegisterDirect<ChangeCollectionView, List<Models.Change>>(
                nameof(Changes),
                static o => o.Changes,
                static (o, v) => o.Changes = v);

        public List<Models.Change> Changes
        {
            get => _changes;
            set => SetAndRaise(ChangesProperty, ref _changes, value);
        }

        public static readonly DirectProperty<ChangeCollectionView, ViewModels.ChangeSelection> SelectionProperty =
            AvaloniaProperty.RegisterDirect<ChangeCollectionView, ViewModels.ChangeSelection>(
                nameof(Selection),
                static o => o.Selection,
                static (o, v) => o.Selection = v);

        public ViewModels.ChangeSelection Selection
        {
            get => _selection;
            set => SetAndRaise(SelectionProperty, ref _selection, value);
        }

        public static readonly DirectProperty<ChangeCollectionView, bool> ShowStagingCheckBoxProperty =
            AvaloniaProperty.RegisterDirect<ChangeCollectionView, bool>(
                nameof(ShowStagingCheckBox),
                static o => o.ShowStagingCheckBox,
                static (o, v) => o.ShowStagingCheckBox = v);

        public bool ShowStagingCheckBox
        {
            get => _showStagingCheckBox;
            set => SetAndRaise(ShowStagingCheckBoxProperty, ref _showStagingCheckBox, value);
        }

        public static readonly DirectProperty<ChangeCollectionView, Func<Models.Change, Models.StagingState>> StagingStateProviderProperty =
            AvaloniaProperty.RegisterDirect<ChangeCollectionView, Func<Models.Change, Models.StagingState>>(
                nameof(StagingStateProvider),
                static o => o.StagingStateProvider,
                static (o, v) => o.StagingStateProvider = v);

        public Func<Models.Change, Models.StagingState> StagingStateProvider
        {
            get => _stagingStateProvider;
            set => SetAndRaise(StagingStateProviderProperty, ref _stagingStateProvider, value);
        }

        public static readonly DirectProperty<ChangeCollectionView, ChangeStatusIconMode?> StatusIconModeProperty =
            AvaloniaProperty.RegisterDirect<ChangeCollectionView, ChangeStatusIconMode?>(
                nameof(StatusIconMode),
                static o => o.StatusIconMode,
                static (o, v) => o.StatusIconMode = v);

        public ChangeStatusIconMode? StatusIconMode
        {
            get => _statusIconMode;
            set => SetAndRaise(StatusIconModeProperty, ref _statusIconMode, value);
        }

        public static readonly RoutedEvent<StagingToggleRequestedEventArgs> StagingToggleRequestedEvent =
            RoutedEvent.Register<ChangeCollectionView, StagingToggleRequestedEventArgs>(nameof(StagingToggleRequested), RoutingStrategies.Bubble);

        public event EventHandler<StagingToggleRequestedEventArgs> StagingToggleRequested
        {
            add { AddHandler(StagingToggleRequestedEvent, value); }
            remove { RemoveHandler(StagingToggleRequestedEvent, value); }
        }

        public static readonly RoutedEvent<RoutedEventArgs> ChangeDoubleTappedEvent =
            RoutedEvent.Register<ChangeCollectionView, RoutedEventArgs>(nameof(ChangeDoubleTapped), RoutingStrategies.Tunnel | RoutingStrategies.Bubble);

        public event EventHandler<RoutedEventArgs> ChangeDoubleTapped
        {
            add { AddHandler(ChangeDoubleTappedEvent, value); }
            remove { RemoveHandler(ChangeDoubleTappedEvent, value); }
        }

        public static readonly StyledProperty<bool> IsTowerProperty =
            AvaloniaProperty.Register<ChangeCollectionView, bool>(nameof(IsTower));

        /// <summary>Tower visual mode (hollow chevron, solid folder); follows the Working Copy layout preference everywhere.</summary>
        public bool IsTower
        {
            get => GetValue(IsTowerProperty);
            set => SetValue(IsTowerProperty, value);
        }

        public static readonly StyledProperty<bool> IsStatusPinnedProperty =
            AvaloniaProperty.Register<ChangeCollectionView, bool>(nameof(IsStatusPinned));

        /// <summary>Tree rows keep the staging checkbox and status icon in a fixed, non-indented left column.</summary>
        public bool IsStatusPinned
        {
            get => GetValue(IsStatusPinnedProperty);
            set => SetValue(IsStatusPinnedProperty, value);
        }

        public ChangeCollectionView()
        {
            InitializeComponent();
            IsTower = TowerStyle.IsOn;
            UpdateStatusPinned();
        }

        protected override void OnAttachedToLogicalTree(Avalonia.LogicalTree.LogicalTreeAttachmentEventArgs e)
        {
            base.OnAttachedToLogicalTree(e);
            IsTower = TowerStyle.IsOn;
            UpdateStatusPinned();
            TowerStyle.Subscribe(OnTowerChanged);
            TowerStyle.SubscribePin(UpdateStatusPinned);
        }

        protected override void OnDetachedFromLogicalTree(Avalonia.LogicalTree.LogicalTreeAttachmentEventArgs e)
        {
            base.OnDetachedFromLogicalTree(e);
            TowerStyle.Unsubscribe(OnTowerChanged);
            TowerStyle.UnsubscribePin(UpdateStatusPinned);
        }

        private void OnTowerChanged() => IsTower = TowerStyle.IsOn;

        private void UpdateStatusPinned() => IsStatusPinned = ShowStagingCheckBox && TowerStyle.PinStatusColumn;

        /// <summary>The staging state shown for a row's data (a file change, or a tree node); null when the checkbox column is off.</summary>
        public Models.StagingState? StagingStateOf(object row)
        {
            if (!_showStagingCheckBox)
                return null;

            if (row is ViewModels.ChangeTreeNode node)
                return node.StagingState;
            if (row is Models.Change change && _stagingStateProvider != null)
                return _stagingStateProvider(change);
            return null;
        }

        public void RequestStagingToggle(object row)
        {
            IList<Models.Change> changes = null;
            ViewModels.ChangeTreeNode folder = null;

            var clicked = new List<Models.Change>();
            if (row is ViewModels.ChangeTreeNode node)
            {
                if (node.IsFolder)
                    folder = node;
                else
                    clicked.Add(node.Change);
            }
            else if (row is Models.Change change)
            {
                clicked.Add(change);
            }
            else
            {
                return;
            }

            // a row inside a multi-selection toggles the whole selection
            var selected = _selection?.Changes;
            if (selected is { Count: > 1 })
            {
                var inSelection = folder != null
                    ? selected.Exists(c => c.Path.StartsWith(folder.FullPath + "/", StringComparison.Ordinal))
                    : selected.Contains(clicked[0]);
                if (inSelection)
                {
                    folder = null;
                    clicked = selected;
                }
            }

            if (folder == null)
                changes = clicked;

            RaiseEvent(new StagingToggleRequestedEventArgs
            {
                RoutedEvent = StagingToggleRequestedEvent,
                Source = this,
                Changes = changes,
                Folder = folder,
            });
        }

        public void ToggleNodeIsExpanded(ViewModels.ChangeTreeNode node)
        {
            if (Content is ViewModels.ChangeCollectionAsTree tree && node.IsFolder)
            {
                node.IsExpanded = !node.IsExpanded;

                var depth = node.Depth;
                var idx = tree.Rows.IndexOf(node);
                if (idx == -1)
                    return;

                if (node.IsExpanded)
                {
                    var subrows = new List<ViewModels.ChangeTreeNode>();
                    MakeTreeRows(subrows, node.Children);
                    tree.Rows.InsertRange(idx + 1, subrows);
                }
                else
                {
                    var removeCount = 0;
                    for (int i = idx + 1; i < tree.Rows.Count; i++)
                    {
                        var row = tree.Rows[i];
                        if (row.Depth <= depth)
                            break;

                        removeCount++;
                    }

                    tree.Rows.RemoveRange(idx + 1, removeCount);
                }
            }
        }

        public Models.Change GetNextChangeWithoutSelection()
        {
            var selected = _selection.Changes;
            var changes = Changes;
            if (selected == null || selected.Count == 0)
                return changes.Count > 0 ? changes[0] : null;
            if (selected.Count == changes.Count)
                return null;

            var set = new HashSet<string>();
            foreach (var c in selected)
            {
                if (!c.IsConflicted)
                    set.Add(c.Path);
            }

            if (Content is ViewModels.ChangeCollectionAsTree tree)
            {
                var lastUnselected = -1;
                var selectionAtEnd = false;
                for (int i = tree.Rows.Count - 1; i >= 0; i--)
                {
                    var row = tree.Rows[i];
                    if (!row.IsFolder)
                    {
                        if (set.Contains(row.FullPath))
                        {
                            if (lastUnselected == -1)
                            {
                                selectionAtEnd = true;
                                continue;
                            }

                            break;
                        }

                        lastUnselected = i;

                        // Nothing unselected after the selection: use the previous item.
                        if (selectionAtEnd)
                            break;
                    }
                }

                if (lastUnselected != -1)
                    return tree.Rows[lastUnselected].Change;
            }
            else
            {
                var lastUnselected = -1;
                var selectionAtEnd = false;
                for (int i = changes.Count - 1; i >= 0; i--)
                {
                    if (set.Contains(changes[i].Path))
                    {
                        if (lastUnselected == -1)
                        {
                            selectionAtEnd = true;
                            continue;
                        }

                        break;
                    }

                    lastUnselected = i;

                    // Nothing unselected after the selection: use the previous item.
                    if (selectionAtEnd)
                        break;
                }

                if (lastUnselected != -1)
                    return changes[lastUnselected];
            }

            return null;
        }

        public void TakeFocus()
        {
            var container = this.FindDescendantOfType<ChangeCollectionContainer>();
            if (container is { IsFocused: false })
                container.Focus();
        }

        protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
        {
            base.OnPropertyChanged(change);

            if (change.Property == ViewModeProperty)
                UpdateDataSource(true);
            else if (change.Property == ChangesProperty)
                UpdateDataSource(false);
            else if (change.Property == SelectionProperty)
                UpdateSelection();
            else if (change.Property == ShowStagingCheckBoxProperty || change.Property == StagingStateProviderProperty)
            {
                UpdateStatusPinned();
                UpdateDataSource(true);
            }

            if (change.Property == EnableCompactFoldersProperty && ViewMode == Models.ChangeViewMode.Tree)
                UpdateDataSource(true);
        }

        private void OnRowDataContextChanged(object sender, EventArgs e)
        {
            if (sender is not Control { DataContext: { } ctx } control)
                return;

            if (ctx is ViewModels.ChangeTreeNode node)
            {
                if (node.Change is { } c)
                    UpdateRowTips(control, c);
                else
                    ToolTip.SetTip(control, node.FullPath);
            }
            else if (ctx is Models.Change change)
            {
                UpdateRowTips(control, change);
            }
            else
            {
                ToolTip.SetTip(control, null);
            }
        }

        private void OnRowDoubleTapped(object sender, TappedEventArgs e)
        {
            if (sender is not Control { DataContext: { } ctx })
                return;

            if (ctx is ViewModels.ChangeTreeNode node)
            {
                if (node.IsFolder)
                {
                    var posX = e.GetPosition(this).X;
                    if (posX < node.Depth * 16 + 16)
                        return;

                    ToggleNodeIsExpanded(node);
                }
                else
                {
                    RaiseEvent(new RoutedEventArgs(ChangeDoubleTappedEvent));
                }
            }
            else if (ctx is Models.Change)
            {
                RaiseEvent(new RoutedEventArgs(ChangeDoubleTappedEvent));
            }
        }

        private void OnRowSelectionChanged(object sender, SelectionChangedEventArgs _)
        {
            if (_disableSelectionChangingEvent || sender is not ListBox listBox)
                return;

            _disableSelectionChangingEvent = true;

            var selection = new ViewModels.ChangeSelection(listBox.SelectedItems);
            if (selection.IsChanged(_selection))
                Selection = selection;

            _disableSelectionChangingEvent = false;
        }

        private void MakeTreeRows(List<ViewModels.ChangeTreeNode> rows, List<ViewModels.ChangeTreeNode> nodes)
        {
            foreach (var node in nodes)
            {
                rows.Add(node);

                if (!node.IsExpanded || !node.IsFolder)
                    continue;

                MakeTreeRows(rows, node.Children);
            }
        }

        private void UpdateDataSource(bool onlyViewModeChange)
        {
            _disableSelectionChangingEvent = !onlyViewModeChange;

            var changes = _changes;
            if (changes == null || changes.Count == 0)
            {
                Content = null;
                _disableSelectionChangingEvent = false;
                return;
            }

            var selected = _selection?.Changes ?? [];
            if (ViewMode == Models.ChangeViewMode.Tree)
            {
                var oldFolded = new HashSet<string>();
                if (Content is ViewModels.ChangeCollectionAsTree oldTree)
                {
                    foreach (var row in oldTree.Rows)
                    {
                        if (row.IsFolder && !row.IsExpanded)
                            oldFolded.Add(row.FullPath);
                    }
                }

                var tree = new ViewModels.ChangeCollectionAsTree();
                tree.Tree = ViewModels.ChangeTreeNode.Build(changes, oldFolded, EnableCompactFolders);
                if (_showStagingCheckBox && _stagingStateProvider != null)
                    ViewModels.ChangeTreeNode.ApplyStagingStates(tree.Tree, _stagingStateProvider);

                var rows = new List<ViewModels.ChangeTreeNode>();
                MakeTreeRows(rows, tree.Tree);
                tree.Rows.AddRange(rows);

                if (selected.Count > 0)
                {
                    var sets = new HashSet<Models.Change>(selected);
                    var nodes = new List<ViewModels.ChangeTreeNode>();
                    foreach (var row in tree.Rows)
                    {
                        if (row.Change != null && sets.Contains(row.Change))
                            nodes.Add(row);
                    }

                    tree.SelectedRows.AddRange(nodes);
                }

                Content = tree;
            }
            else if (ViewMode == Models.ChangeViewMode.Grid)
            {
                var grid = new ViewModels.ChangeCollectionAsGrid();
                grid.Changes.AddRange(changes);
                if (selected.Count > 0)
                    grid.SelectedChanges.AddRange(selected);

                Content = grid;
            }
            else
            {
                var list = new ViewModels.ChangeCollectionAsList();
                list.Changes.AddRange(changes);
                if (selected.Count > 0)
                    list.SelectedChanges.AddRange(selected);

                Content = list;
            }

            _disableSelectionChangingEvent = false;
        }

        private void UpdateSelection()
        {
            if (_disableSelectionChangingEvent)
                return;

            _disableSelectionChangingEvent = true;

            var selected = _selection?.Changes ?? [];
            if (Content is ViewModels.ChangeCollectionAsTree tree)
            {
                tree.SelectedRows.Clear();

                if (selected.Count > 0)
                {
                    var sets = new HashSet<Models.Change>(selected);
                    var nodes = new List<ViewModels.ChangeTreeNode>();
                    foreach (var row in tree.Rows)
                    {
                        if (row.Change != null && sets.Contains(row.Change))
                            nodes.Add(row);
                    }

                    tree.SelectedRows.AddRange(nodes);
                }
            }
            else if (Content is ViewModels.ChangeCollectionAsGrid grid)
            {
                grid.SelectedChanges.Clear();
                if (selected.Count > 0)
                    grid.SelectedChanges.AddRange(selected);
            }
            else if (Content is ViewModels.ChangeCollectionAsList list)
            {
                list.SelectedChanges.Clear();
                if (selected.Count > 0)
                    list.SelectedChanges.AddRange(selected);
            }

            _disableSelectionChangingEvent = false;
        }

        private void UpdateRowTips(Control control, Models.Change change)
        {
            var tip = new TextBlock() { TextWrapping = TextWrapping.Wrap };
            tip.Inlines!.Add(new Run(change.Path));
            tip.Inlines!.Add(new Run(" • ") { Foreground = Brushes.Gray });
            tip.Inlines!.Add(new Run(IsUnstagedChange ? change.WorkTreeDesc : change.IndexDesc) { Foreground = Brushes.Gray });
            if (change.IsConflicted)
            {
                tip.Inlines!.Add(new Run(" • ") { Foreground = Brushes.Gray });
                tip.Inlines!.Add(new Run(change.ConflictDesc) { Foreground = Brushes.Gray });
            }

            ToolTip.SetTip(control, tip);
        }

        private bool _isUnstagedChange = false;
        private Models.ChangeViewMode _viewMode = Models.ChangeViewMode.Tree;
        private bool _enableCompactFolders = false;
        private bool _showStagingCheckBox = false;
        private Func<Models.Change, Models.StagingState> _stagingStateProvider = null;
        private ChangeStatusIconMode? _statusIconMode = null;
        private List<Models.Change> _changes = null;
        private ViewModels.ChangeSelection _selection = new(null);
        private bool _disableSelectionChangingEvent = false;
    }
}
