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

            if (s.CanStage)
                menu.Items.Add(Stage(owner, vm, changes, nextSource, multi));
            if (s.CanUnstage)
                menu.Items.Add(Unstage(owner, vm, changes, nextSource, multi));
            if (s.CanDiscard)
                menu.Items.Add(Discard(owner, vm, changes, nextSource, multi));
        }
    }
}
