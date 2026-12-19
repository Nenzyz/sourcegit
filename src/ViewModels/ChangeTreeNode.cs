using System;
using System.Collections.Generic;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;

namespace SourceGit.ViewModels
{
    public class ChangeTreeNode : ObservableObject
    {
        public string FullPath { get; set; }
        public string DisplayName { get; set; }
        public int Depth { get; private set; } = 0;
        public Models.Change Change { get; set; } = null;
        public List<ChangeTreeNode> Children { get; set; } = new List<ChangeTreeNode>();

        public bool IsFolder
        {
            get => Change == null;
        }

        public bool ShowConflictMarker
        {
            get => Change is { IsConflicted: true };
        }

        public string ConflictMarker
        {
            get => Change?.ConflictMarker ?? string.Empty;
        }

        public bool IsExpanded
        {
            get => _isExpanded;
            set => SetProperty(ref _isExpanded, value);
        }

        public Models.StagingState StagingState
        {
            get => _stagingState;
            set
            {
                if (SetProperty(ref _stagingState, value))
                {
                    OnPropertyChanged(nameof(IsStagedTriState));
                    OnPropertyChanged(nameof(CanToggleStaging));
                }
            }
        }

        public bool? IsStagedTriState
        {
            get => _stagingState switch
            {
                Models.StagingState.Staged => true,
                Models.StagingState.Partial => null,
                _ => false,
            };
        }

        public bool CanToggleStaging
        {
            get => _stagingState != Models.StagingState.Unstageable;
        }

        public ChangeTreeNode(Models.Change c)
        {
            FullPath = c.Path;
            DisplayName = Path.GetFileName(c.Path);
            Change = c;
            IsExpanded = false;
        }

        public ChangeTreeNode(string path, bool isExpanded)
        {
            FullPath = path;
            DisplayName = Path.GetFileName(path);
            IsExpanded = isExpanded;
        }

        public static List<ChangeTreeNode> Build(IList<Models.Change> changes, HashSet<string> folded, bool compactFolders)
        {
            var nodes = new List<ChangeTreeNode>();
            var folders = new Dictionary<string, ChangeTreeNode>();

            foreach (var c in changes)
            {
                var sepIdx = c.Path.IndexOf('/');
                if (sepIdx == -1)
                {
                    nodes.Add(new ChangeTreeNode(c));
                }
                else
                {
                    ChangeTreeNode lastFolder = null;

                    while (sepIdx != -1)
                    {
                        var folder = c.Path.Substring(0, sepIdx);
                        if (folders.TryGetValue(folder, out var value))
                        {
                            lastFolder = value;
                        }
                        else if (lastFolder == null)
                        {
                            lastFolder = new ChangeTreeNode(folder, !folded.Contains(folder));
                            folders.Add(folder, lastFolder);
                            InsertFolder(nodes, lastFolder);
                        }
                        else
                        {
                            var cur = new ChangeTreeNode(folder, !folded.Contains(folder));
                            folders.Add(folder, cur);
                            InsertFolder(lastFolder.Children, cur);
                            lastFolder = cur;
                        }

                        sepIdx = c.Path.IndexOf('/', sepIdx + 1);
                    }

                    lastFolder?.Children.Add(new ChangeTreeNode(c));
                }
            }

            if (compactFolders)
            {
                foreach (var node in nodes)
                    Compact(node);
            }

            SortAndSetDepth(nodes, 0);

            folders.Clear();
            return nodes;
        }

        public static void ApplyStagingStates(List<ChangeTreeNode> nodes, Func<Models.Change, Models.StagingState> stateOf)
        {
            foreach (var node in nodes)
                Aggregate(node, stateOf);
        }

        private static Models.StagingState Aggregate(ChangeTreeNode node, Func<Models.Change, Models.StagingState> stateOf)
        {
            if (!node.IsFolder)
            {
                node.StagingState = stateOf(node.Change);
                return node.StagingState;
            }

            var anyStaged = false;
            var anyUnstaged = false;
            var anyPartial = false;
            foreach (var child in node.Children)
            {
                switch (Aggregate(child, stateOf))
                {
                    case Models.StagingState.Staged:
                        anyStaged = true;
                        break;
                    case Models.StagingState.Unstaged:
                        anyUnstaged = true;
                        break;
                    case Models.StagingState.Partial:
                        anyPartial = true;
                        break;
                }
            }

            if (anyPartial || (anyStaged && anyUnstaged))
                node.StagingState = Models.StagingState.Partial;
            else if (anyStaged)
                node.StagingState = Models.StagingState.Staged;
            else if (anyUnstaged)
                node.StagingState = Models.StagingState.Unstaged;
            else
                node.StagingState = Models.StagingState.Unstageable;

            return node.StagingState;
        }

        private static void InsertFolder(List<ChangeTreeNode> collection, ChangeTreeNode subFolder)
        {
            for (int i = 0; i < collection.Count; i++)
            {
                if (!collection[i].IsFolder)
                {
                    collection.Insert(i, subFolder);
                    return;
                }
            }

            collection.Add(subFolder);
        }

        private static void Compact(ChangeTreeNode node)
        {
            var childrenCount = node.Children.Count;
            if (childrenCount == 0)
                return;

            if (childrenCount > 1)
            {
                foreach (var c in node.Children)
                    Compact(c);
                return;
            }

            var child = node.Children[0];
            if (child.Change != null)
                return;

            node.FullPath = $"{node.FullPath}/{child.DisplayName}";
            node.DisplayName = $"{node.DisplayName} / {child.DisplayName}";
            node.IsExpanded = child.IsExpanded;
            node.Children = child.Children;
            Compact(node);
        }

        private static void SortAndSetDepth(List<ChangeTreeNode> nodes, int depth)
        {
            foreach (var node in nodes)
            {
                node.Depth = depth;
                if (node.IsFolder)
                    SortAndSetDepth(node.Children, depth + 1);
            }

            nodes.Sort((l, r) => Models.FileSort.CompareTreeEntries(l.FullPath, l.DisplayName, l.IsFolder, r.FullPath, r.DisplayName, r.IsFolder));
        }

        private bool _isExpanded = true;
        private Models.StagingState _stagingState = Models.StagingState.Unstaged;
    }
}
