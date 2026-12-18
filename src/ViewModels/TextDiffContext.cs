using System;
using System.Collections.Generic;
using Avalonia;
using CommunityToolkit.Mvvm.ComponentModel;

namespace SourceGit.ViewModels
{
    public record TextDiffSelectedChunk(double Y, double Height, int StartIdx, int EndIdx, bool Combined, bool IsOldSide)
    {
        /// <summary>Gutter-selected lines (indexes into TextDiff.Lines) the popup acts on; null = block / text-range mode.</summary>
        public IReadOnlyList<int> LineIndexes { get; init; } = null;

        /// <summary>Index of the hunk's "@@" line when <see cref="LineIndexes"/> is set; -1 otherwise.</summary>
        public int Hunk { get; init; } = -1;

        /// <summary>True when the chunk comes from a text selection (a partial range), false for a whole block.</summary>
        public bool IsTextRange { get; init; } = false;

        public static bool IsChanged(TextDiffSelectedChunk oldValue, TextDiffSelectedChunk newValue)
        {
            if (newValue == null)
                return oldValue != null;

            if (oldValue == null)
                return true;

            return Math.Abs(newValue.Y - oldValue.Y) > 0.001 ||
                Math.Abs(newValue.Height - oldValue.Height) > 0.001 ||
                newValue.StartIdx != oldValue.StartIdx ||
                newValue.EndIdx != oldValue.EndIdx ||
                newValue.Combined != oldValue.Combined ||
                newValue.IsOldSide != oldValue.IsOldSide ||
                !SameLines(oldValue.LineIndexes, newValue.LineIndexes);
        }

        private static bool SameLines(IReadOnlyList<int> a, IReadOnlyList<int> b)
        {
            if (a == null || b == null)
                return a == null && b == null;

            if (a.Count != b.Count)
                return false;

            for (var i = 0; i < a.Count; i++)
            {
                if (a[i] != b[i])
                    return false;
            }

            return true;
        }
    }

    public class TextDiffContext : ObservableObject
    {
        public Models.DiffOption Option => _option;
        public Models.TextDiff Data => _data;

        public Vector ScrollOffset
        {
            get => _scrollOffset;
            set => SetProperty(ref _scrollOffset, value);
        }

        public BlockNavigation BlockNavigation
        {
            get => _blockNavigation;
            set => SetProperty(ref _blockNavigation, value);
        }

        public TextLineRange DisplayRange
        {
            get => _displayRange;
            set => SetProperty(ref _displayRange, value);
        }

        public TextDiffSelectedChunk SelectedChunk
        {
            get => _selectedChunk;
            set => SetProperty(ref _selectedChunk, value);
        }

        /// <summary>The gutter line selection; null unless this is a working-copy diff that allows line staging.</summary>
        public DiffLineSelection LineSelection => _lineSelection;

        /// <summary>Discard Line(s) only exists for an unstaged diff whose file still exists in the working tree.</summary>
        public bool CanDiscardLines => _lineSelection != null && _option.IsUnstaged && !(_data.OldMode != 0 && _data.NewMode == 0);

        /// <summary>Maps a presenter row to its index in <see cref="Data"/>.Lines (-1 for filler rows or out of range).</summary>
        public virtual int CombinedOfRow(int row, bool isOldSide)
        {
            return row >= 0 && row < _data.Lines.Count ? row : -1;
        }

        /// <summary>Number of presenter rows on the given pane.</summary>
        public virtual int RowCount(bool isOldSide) => _data.Lines.Count;

        /// <summary>Maps an index in <see cref="Data"/>.Lines to its presenter row (-1 when out of range).</summary>
        public virtual int RowOfCombined(int idx)
        {
            return idx >= 0 && idx < _data.Lines.Count ? idx : -1;
        }

        public (int, int) FindRangeByIndex(List<Models.TextDiffLine> lines, int lineIdx)
        {
            var startIdx = -1;
            var endIdx = -1;

            var normalLineCount = 0;
            var modifiedLineCount = 0;

            for (int i = lineIdx; i >= 0; i--)
            {
                var line = lines[i];
                if (line.Type == Models.TextDiffLineType.Indicator)
                {
                    startIdx = i;
                    break;
                }

                if (line.Type == Models.TextDiffLineType.Normal)
                {
                    normalLineCount++;
                    if (normalLineCount >= 2)
                    {
                        startIdx = i;
                        break;
                    }
                }
                else
                {
                    normalLineCount = 0;
                    modifiedLineCount++;
                }
            }

            normalLineCount = lines[lineIdx].Type == Models.TextDiffLineType.Normal ? 1 : 0;
            for (int i = lineIdx + 1; i < lines.Count; i++)
            {
                var line = lines[i];
                if (line.Type == Models.TextDiffLineType.Indicator)
                {
                    endIdx = i;
                    break;
                }

                if (line.Type == Models.TextDiffLineType.Normal)
                {
                    normalLineCount++;
                    if (normalLineCount >= 2)
                    {
                        endIdx = i;
                        break;
                    }
                }
                else
                {
                    normalLineCount = 0;
                    modifiedLineCount++;
                }
            }

            if (endIdx == -1)
                endIdx = lines.Count - 1;

            return modifiedLineCount > 0 ? (startIdx, endIdx) : (-1, -1);
        }

        public virtual bool IsSideBySide()
        {
            return false;
        }

        public virtual TextDiffContext SwitchMode()
        {
            return null;
        }

        protected void TryKeepPrevState(TextDiffContext prev, List<Models.TextDiffLine> lines)
        {
            var fastTest = prev != null &&
                prev._option.IsUnstaged == _option.IsUnstaged &&
                prev._option.Path.Equals(_option.Path, StringComparison.Ordinal) &&
                prev._option.OrgPath.Equals(_option.OrgPath, StringComparison.Ordinal) &&
                prev._option.Revisions.Count == _option.Revisions.Count;

            if (!fastTest)
            {
                _blockNavigation = new BlockNavigation(lines, 0);
                return;
            }

            for (int i = 0; i < _option.Revisions.Count; i++)
            {
                if (!prev._option.Revisions[i].Equals(_option.Revisions[i], StringComparison.Ordinal))
                {
                    _blockNavigation = new BlockNavigation(lines, 0);
                    return;
                }
            }

            _blockNavigation = new BlockNavigation(lines, prev._blockNavigation.GetCurrentBlockIndex());
        }

        // Keeps the selection across a combined / side-by-side switch of the same diff; any reload starts empty.
        protected void InitLineSelection(TextDiffContext prev)
        {
            if (prev != null && ReferenceEquals(prev._data, _data) && ReferenceEquals(prev._option, _option))
            {
                _lineSelection = prev._lineSelection;
                return;
            }

            var stagedDeletion = !_option.IsUnstaged && _data.OldMode != 0 && _data.NewMode == 0;
            if (_option.IsLocalChange && !stagedDeletion)
                _lineSelection = new DiffLineSelection(_data);
        }

        protected Models.DiffOption _option = null;
        protected Models.TextDiff _data = null;
        protected Vector _scrollOffset = Vector.Zero;
        protected BlockNavigation _blockNavigation = null;

        private TextLineRange _displayRange = null;
        private TextDiffSelectedChunk _selectedChunk = null;
        private DiffLineSelection _lineSelection = null;
    }

    public class CombinedTextDiff : TextDiffContext
    {
        public CombinedTextDiff(Models.DiffOption option, Models.TextDiff diff, TextDiffContext previous = null)
        {
            _option = option;
            _data = diff;

            TryKeepPrevState(previous, _data.Lines);
            InitLineSelection(previous);
        }

        public override TextDiffContext SwitchMode()
        {
            return new TwoSideTextDiff(_option, _data, this);
        }
    }

    public class TwoSideTextDiff : TextDiffContext
    {
        public List<Models.TextDiffLine> Old { get; } = [];
        public List<Models.TextDiffLine> New { get; } = [];

        public TwoSideTextDiff(Models.DiffOption option, Models.TextDiff diff, TextDiffContext previous = null)
        {
            _option = option;
            _data = diff;

            foreach (var line in diff.Lines)
            {
                switch (line.Type)
                {
                    case Models.TextDiffLineType.Added:
                        New.Add(line);
                        break;
                    case Models.TextDiffLineType.Deleted:
                        Old.Add(line);
                        break;
                    default:
                        FillEmptyLines();
                        Old.Add(line);
                        New.Add(line);
                        break;
                }
            }

            FillEmptyLines();

            for (var i = 0; i < diff.Lines.Count; i++)
                _combinedOf[diff.Lines[i]] = i;

            for (var i = 0; i < Old.Count; i++)
            {
                if (Old[i].Type != Models.TextDiffLineType.None)
                    _rowOf.TryAdd(Old[i], i);
            }

            for (var i = 0; i < New.Count; i++)
            {
                if (New[i].Type != Models.TextDiffLineType.None)
                    _rowOf.TryAdd(New[i], i);
            }

            TryKeepPrevState(previous, Old);
            InitLineSelection(previous);
        }

        public override int CombinedOfRow(int row, bool isOldSide)
        {
            var side = isOldSide ? Old : New;
            if (row < 0 || row >= side.Count)
                return -1;

            return _combinedOf.TryGetValue(side[row], out var idx) ? idx : -1;
        }

        public override int RowCount(bool isOldSide) => (isOldSide ? Old : New).Count;

        public override int RowOfCombined(int idx)
        {
            if (idx < 0 || idx >= _data.Lines.Count)
                return -1;

            return _rowOf.TryGetValue(_data.Lines[idx], out var row) ? row : -1;
        }

        public override bool IsSideBySide()
        {
            return true;
        }

        public override TextDiffContext SwitchMode()
        {
            return new CombinedTextDiff(_option, _data, this);
        }

        public void GetCombinedRangeForSingleSide(ref int startLine, ref int endLine, bool isOldSide)
        {
            endLine = Math.Min(endLine, _data.Lines.Count - 1);

            var oneSide = isOldSide ? Old : New;
            var firstContentLine = -1;
            for (int i = startLine; i <= endLine; i++)
            {
                var line = oneSide[i];
                if (line.Type != Models.TextDiffLineType.None)
                {
                    firstContentLine = i;
                    break;
                }
            }

            if (firstContentLine < 0)
                return;

            var endContentLine = -1;
            for (int i = Math.Min(endLine, oneSide.Count - 1); i >= startLine; i--)
            {
                var line = oneSide[i];
                if (line.Type != Models.TextDiffLineType.None)
                {
                    endContentLine = i;
                    break;
                }
            }

            if (endContentLine < 0)
                return;

            var firstContent = oneSide[firstContentLine];
            var endContent = oneSide[endContentLine];
            startLine = _data.Lines.IndexOf(firstContent);
            endLine = _data.Lines.IndexOf(endContent);
        }

        public void GetCombinedRangeForBothSides(ref int startLine, ref int endLine, bool isOldSide)
        {
            var fromSide = isOldSide ? Old : New;
            endLine = Math.Min(endLine, fromSide.Count - 1);

            // Since this function is only used for auto-detected hunk, we just need to find out the a first changed line
            // and then use `FindRangeByIndex` to get the range of hunk.
            for (int i = startLine; i <= endLine; i++)
            {
                var line = fromSide[i];
                if (line.Type == Models.TextDiffLineType.Added || line.Type == Models.TextDiffLineType.Deleted)
                {
                    (startLine, endLine) = FindRangeByIndex(_data.Lines, _data.Lines.IndexOf(line));
                    return;
                }

                if (line.Type == Models.TextDiffLineType.None)
                {
                    var otherSide = isOldSide ? New : Old;
                    var changedLine = otherSide[i]; // Find the changed line on the other side in the same position
                    (startLine, endLine) = FindRangeByIndex(_data.Lines, _data.Lines.IndexOf(changedLine));
                    return;
                }
            }
        }

        private readonly Dictionary<Models.TextDiffLine, int> _combinedOf = new(ReferenceEqualityComparer.Instance);
        private readonly Dictionary<Models.TextDiffLine, int> _rowOf = new(ReferenceEqualityComparer.Instance);

        private void FillEmptyLines()
        {
            if (Old.Count < New.Count)
            {
                int diff = New.Count - Old.Count;
                for (int i = 0; i < diff; i++)
                    Old.Add(new Models.TextDiffLine());
            }
            else if (Old.Count > New.Count)
            {
                int diff = Old.Count - New.Count;
                for (int i = 0; i < diff; i++)
                    New.Add(new Models.TextDiffLine());
            }
        }
    }
}
