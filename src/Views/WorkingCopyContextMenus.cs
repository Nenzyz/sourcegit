using System.Collections.Generic;
using Avalonia.Controls;

namespace SourceGit.Views
{
    /// <summary>
    ///     What the single-list Working Copy menu offers for a selection: Stage when any row has an unstaged side,
    ///     Unstage when any row has a staged side, Discard when any row has a work-tree side.
    /// </summary>
    public readonly record struct SingleListMenuState(bool CanStage, bool CanUnstage, bool CanDiscard);

    /// <summary>
    ///     The Stage / Unstage / Discard items shared by the Split menus and the single-list menu, so that every layout
    ///     builds them the same way. Header, icon and shortcut hint are the ones the Split menus always had.
    /// </summary>
    public static class WorkingCopyContextMenus
    {
        public static MenuItem Stage(Control owner, ViewModels.WorkingCopy vm, List<Models.Change> changes, ChangeCollectionView nextSource, bool multi)
        {
            var item = new MenuItem();
            item.Header = multi ? App.Text("FileCM.StageMulti", changes.Count) : App.Text("FileCM.Stage");
            item.Icon = owner.CreateMenuIcon("Icons.File.Add");
            item.Tag = "Enter/Space";
            item.Click += async (_, e) =>
            {
                var next = nextSource.GetNextChangeWithoutSelection();
                await vm.StageChangesAsync(changes, next);
                e.Handled = true;
            };
            return item;
        }

        public static MenuItem Unstage(Control owner, ViewModels.WorkingCopy vm, List<Models.Change> changes, ChangeCollectionView nextSource, bool multi)
        {
            var item = new MenuItem();
            item.Header = multi ? App.Text("FileCM.UnstageMulti", changes.Count) : App.Text("FileCM.Unstage");
            item.Icon = owner.CreateMenuIcon("Icons.File.Remove");
            item.Tag = "Enter/Space";
            item.Click += async (_, e) =>
            {
                var next = nextSource.GetNextChangeWithoutSelection();
                await vm.UnstageChangesAsync(changes, next);
                e.Handled = true;
            };
            return item;
        }

        public static MenuItem Discard(Control owner, ViewModels.WorkingCopy vm, List<Models.Change> changes, ChangeCollectionView nextSource, bool multi)
        {
            var item = new MenuItem();
            item.Header = multi ? App.Text("FileCM.DiscardMulti", changes.Count) : App.Text("FileCM.Discard");
            item.Icon = owner.CreateMenuIcon("Icons.Undo");
            item.Tag = "Back/Delete";
            item.Click += (_, e) =>
            {
                var next = nextSource.GetNextChangeWithoutSelection();
                vm.Discard(changes, next);
                e.Handled = true;
            };
            return item;
        }

        /// <summary>The rows of a single-list selection that Discard applies to: those with a work-tree side.</summary>
        public static List<Models.Change> Discardable(List<Models.Change> changes) =>
            changes.FindAll(c => c.WorkTree != Models.ChangeState.None);

        /// <summary>
        ///     Adds the staging items of the Unstaged menu (Stage, Discard) or, when <paramref name="single"/> is given,
        ///     the single-list union (Stage, Unstage, Discard, each only when it applies).
        /// </summary>
        public static void AddStagingItems(ContextMenu menu, Control owner, ViewModels.WorkingCopy vm, List<Models.Change> changes,
            ChangeCollectionView nextSource, bool multi, SingleListMenuState? single)
        {
            if (single is not { } s)
            {
                menu.Items.Add(Stage(owner, vm, changes, nextSource, multi));
                menu.Items.Add(Discard(owner, vm, changes, nextSource, multi));
                return;
            }

            // each item acts only on the rows it applies to, like ToggleStagingAsync and the Delete key
            var stageable = Stageable(changes);
            var unstageable = Unstageable(changes, vm.AmendStagedPaths);
            var discardable = Discardable(changes);
            if (s.CanStage && stageable.Count > 0)
                menu.Items.Add(Stage(owner, vm, stageable, nextSource, stageable.Count > 1));
            if (s.CanUnstage && unstageable.Count > 0)
                menu.Items.Add(Unstage(owner, vm, unstageable, nextSource, unstageable.Count > 1));
            if (s.CanDiscard && discardable.Count > 0)
                menu.Items.Add(Discard(owner, vm, discardable, nextSource, discardable.Count > 1));
        }

        /// <summary>The rows Stage applies to: not conflicted, not already fully staged, with a work-tree side.</summary>
        public static List<Models.Change> Stageable(List<Models.Change> changes, HashSet<string> amendStagedPaths = null) =>
            changes.FindAll(c => !c.IsConflicted && c.WorkTree != Models.ChangeState.None &&
                                 ViewModels.WorkingCopyEntries.Of(c, amendStagedPaths) != Models.StagingState.Staged);

        /// <summary>The rows Unstage applies to: not conflicted and with a staged side.</summary>
        public static List<Models.Change> Unstageable(List<Models.Change> changes, HashSet<string> amendStagedPaths = null) =>
            changes.FindAll(c => !c.IsConflicted &&
                                 ViewModels.WorkingCopyEntries.Of(c, amendStagedPaths) != Models.StagingState.Unstaged);
    }
}
