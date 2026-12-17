using System;
using Avalonia.Controls;
using Avalonia.Input;

namespace SourceGit.Views
{
    /// <summary>
    ///     Single place for Undo/Redo key routing (Cmd/Ctrl+Z, Cmd/Ctrl+Shift+Z).
    ///     No native macOS Edit-menu item exists on purpose: it would swallow Cmd+Z for text boxes.
    /// </summary>
    public static class UndoHotkeys
    {
        public enum Kind
        {
            None,
            Undo,
            Redo,
        }

        public static Kind Classify(Key key, KeyModifiers modifiers, bool isMacOS)
        {
            if (key != Key.Z)
                return Kind.None;

            var cmdKey = isMacOS ? KeyModifiers.Meta : KeyModifiers.Control;
            if (modifiers == cmdKey)
                return Kind.Undo;
            if (modifiers == (cmdKey | KeyModifiers.Shift))
                return Kind.Redo;
            return Kind.None;
        }

        /// <summary>
        ///     Only EDITABLE text inputs keep their own undo/redo. Read-only ones (e.g. the diff presenter, which is
        ///     focused after clicking a hunk) must let the Git undo fire.
        /// </summary>
        public static bool IsTextInput(object focused)
        {
            return focused switch
            {
                TextBox tb => IsEditableTextInput(true, tb.IsReadOnly),
                AvaloniaEdit.Editing.TextArea area => IsEditableTextInput(true, area.IsReadOnly),
                _ => IsEditableTextInput(false, false),
            };
        }

        public static bool IsEditableTextInput(bool isTextInput, bool isReadOnly) => isTextInput && !isReadOnly;

        /// <summary>No popup in progress (also covers auto-fetch), no commit running, undo stack not busy.</summary>
        public static bool CanRun(ViewModels.Repository repo)
        {
            return repo.CanCreatePopup() &&
                !(repo.WorkingCopy?.IsCommitting ?? false) &&
                !repo.UndoStack.IsBusy;
        }

        public static bool TryHandle(KeyEventArgs e, ViewModels.Launcher vm, TopLevel top)
        {
            var kind = Classify(e.Key, e.KeyModifiers, OperatingSystem.IsMacOS());
            if (kind == Kind.None)
                return false;

            if (vm.ActivePage?.Data is not ViewModels.Repository repo)
                return false;

            // Let the focused text input handle its own undo.
            if (IsTextInput(top.FocusManager?.GetFocusedElement()))
                return false;

            // The key is ours even when the action is disabled right now (nothing happens, no beep to the text box).
            e.Handled = true;
            if (!CanRun(repo))
                return true;

            _ = kind == Kind.Undo ? repo.UndoStack.UndoAsync() : repo.UndoStack.RedoAsync();
            return true;
        }
    }
}
