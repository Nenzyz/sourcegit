using System;
using System.Collections.Generic;

namespace SourceGit.ViewModels
{
    /// <summary>
    ///     Gutter line selection of one text diff: Tower's per-hunk changed-line selection (line-staging spec §1.1).
    ///     Pure model, no Avalonia; every index is a position in <see cref="Models.TextDiff.Lines"/>.
    /// </summary>
    public class DiffLineSelection
    {
        /// <summary>Raised after every call that actually changed the set of selected lines.</summary>
        public event Action Changed;

        public bool IsEmpty => _selected.Count == 0;

        public DiffLineSelection(Models.TextDiff diff)
        {
            _lines = diff.Lines;
        }

        /// <summary>Only added and deleted lines can be selected; context, hunk headers and out-of-range indexes cannot.</summary>
        public bool IsSelectable(int idx)
        {
            return idx >= 0 && idx < _lines.Count &&
                _lines[idx].Type is Models.TextDiffLineType.Added or Models.TextDiffLineType.Deleted;
        }

        public bool IsSelected(int idx) => _selected.Contains(idx);

        /// <summary>The indicator line at or before <paramref name="idx"/>, or -1 when there is none.</summary>
        public int HunkOf(int idx)
        {
            for (var i = Math.Min(idx, _lines.Count - 1); i >= 0; i--)
            {
                if (_lines[i].Type == Models.TextDiffLineType.Indicator)
                    return i;
            }

            return -1;
        }

        /// <summary>The selected lines of the hunk starting at indicator <paramref name="hunk"/>, ascending.</summary>
        public List<int> SelectedInHunk(int hunk)
        {
            var result = new List<int>();
            if (hunk < 0)
                return result;

            for (var i = hunk + 1; i < _lines.Count && _lines[i].Type != Models.TextDiffLineType.Indicator; i++)
            {
                if (_selected.Contains(i))
                    result.Add(i);
            }

            return result;
        }

        public void Press(int idx, bool shift)
        {
            if (!IsSelectable(idx))
                return;

            if (shift)
            {
                // Extend from the anchor, which only counts inside the clicked hunk; otherwise from that
                // hunk's last selected line, or its first line when nothing is selected there.
                var hunk = HunkOf(idx);
                var anchor = _anchor >= 0 && HunkOf(_anchor) == hunk ? _anchor : -1;
                if (anchor < 0)
                {
                    var picked = SelectedInHunk(hunk);
                    anchor = picked.Count > 0 ? picked[^1] : hunk + 1;
                }

                _anchor = anchor;
                _mode = Mode.None;
                _dragStart = -1;
                _base = null;
                Apply(Math.Min(anchor, idx), Math.Max(anchor, idx), true, true);
                return;
            }

            // The line under the pointer decides what the whole gesture does.
            var wasSelected = _selected.Contains(idx);
            _mode = wasSelected ? Mode.Deselect : Mode.Select;
            _anchor = wasSelected ? -1 : idx;
            _dragStart = idx;
            _base = [.. _selected];
            _rangeFrom = _rangeTo = idx;
            Apply(idx, idx, !wasSelected, true);
        }

        public void Drag(int idx)
        {
            if (!IsSelectable(idx))
                return;

            if (_mode == Mode.None)
            {
                // A gesture that never got a press (ignored press, or after a shift-click): it starts here.
                _mode = _selected.Contains(idx) ? Mode.Deselect : Mode.Select;
                _dragStart = idx;
                _base = [.. _selected];
                _rangeFrom = _rangeTo = idx;
            }

            if (HunkOf(idx) != HunkOf(_dragStart))
                return;

            var from = Math.Min(_dragStart, idx);
            var to = Math.Max(_dragStart, idx);

            // (impl. decision) lines that leave the dragged range return to their pre-drag state.
            var changed = false;
            for (var i = _rangeFrom; i <= _rangeTo; i++)
            {
                if (i >= from && i <= to || !IsSelectable(i))
                    continue;

                changed |= _base.Contains(i) ? _selected.Add(i) : _selected.Remove(i);
            }

            _rangeFrom = from;
            _rangeTo = to;
            if (Apply(from, to, _mode == Mode.Select) || changed)
                Changed?.Invoke();
        }

        public void Release()
        {
            _mode = Mode.None;
            _dragStart = -1;
            _base = null;
        }

        public void ClearHunk(int hunk)
        {
            var changed = false;
            foreach (var idx in SelectedInHunk(hunk))
                changed |= _selected.Remove(idx);

            if (_anchor >= 0 && HunkOf(_anchor) == hunk)
                _anchor = -1;

            if (changed)
                Changed?.Invoke();
        }

        public void Clear()
        {
            _anchor = -1;
            if (_selected.Count == 0)
                return;

            _selected.Clear();
            Changed?.Invoke();
        }

        // Applies the mode to every selectable line in [from, to]; context lines in between are skipped.
        private bool Apply(int from, int to, bool select, bool notify = false)
        {
            var changed = false;
            for (var i = from; i <= to; i++)
            {
                if (!IsSelectable(i))
                    continue;

                changed |= select ? _selected.Add(i) : _selected.Remove(i);
            }

            if (changed && notify)
                Changed?.Invoke();

            return changed;
        }

        private enum Mode
        {
            None,
            Select,
            Deselect,
        }

        private readonly List<Models.TextDiffLine> _lines;
        private readonly HashSet<int> _selected = [];
        private Mode _mode = Mode.None;
        private int _anchor = -1;
        private int _dragStart = -1;
        private HashSet<int> _base;
        private int _rangeFrom = -1;
        private int _rangeTo = -1;
    }
}
