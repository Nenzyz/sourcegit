using Avalonia.Input;
using SourceGit.Views;
using Xunit;

namespace SourceGit.Tests.Undo
{
    public class UndoHotkeysTests
    {
        [Theory]
        [InlineData(Key.Z, KeyModifiers.Meta, true, UndoHotkeys.Kind.Undo)]
        [InlineData(Key.Z, KeyModifiers.Meta | KeyModifiers.Shift, true, UndoHotkeys.Kind.Redo)]
        [InlineData(Key.Z, KeyModifiers.Control, true, UndoHotkeys.Kind.None)]
        [InlineData(Key.Z, KeyModifiers.Control, false, UndoHotkeys.Kind.Undo)]
        [InlineData(Key.Z, KeyModifiers.Control | KeyModifiers.Shift, false, UndoHotkeys.Kind.Redo)]
        [InlineData(Key.Z, KeyModifiers.Meta, false, UndoHotkeys.Kind.None)]
        [InlineData(Key.Z, KeyModifiers.None, false, UndoHotkeys.Kind.None)]
        [InlineData(Key.Z, KeyModifiers.Control | KeyModifiers.Alt, false, UndoHotkeys.Kind.None)]
        [InlineData(Key.Y, KeyModifiers.Control, false, UndoHotkeys.Kind.None)]
        public void ClassifiesKeys(Key key, KeyModifiers mods, bool mac, UndoHotkeys.Kind expected)
        {
            Assert.Equal(expected, UndoHotkeys.Classify(key, mods, mac));
        }

        [Fact]
        public void NonTextFocusIsNotATextInput()
        {
            Assert.False(UndoHotkeys.IsTextInput(null));
            Assert.False(UndoHotkeys.IsTextInput(new object()));
        }

        [Fact]
        public void EditableTextBoxPassesThrough()
        {
            Assert.True(UndoHotkeys.IsTextInput(new Avalonia.Controls.TextBox { IsReadOnly = false }));
        }

        [Fact]
        public void ReadOnlyTextBoxIsNotATextInput()
        {
            Assert.False(UndoHotkeys.IsTextInput(new Avalonia.Controls.TextBox { IsReadOnly = true }));
        }

        [Theory]
        [InlineData(true, false, true)]
        [InlineData(true, true, false)]
        [InlineData(false, false, false)]
        [InlineData(false, true, false)]
        public void DecisionIsEditableTextInputOnly(bool isTextInput, bool readOnly, bool expected)
        {
            Assert.Equal(expected, UndoHotkeys.IsEditableTextInput(isTextInput, readOnly));
        }
    }
}
