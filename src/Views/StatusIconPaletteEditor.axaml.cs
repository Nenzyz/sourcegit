using System.Collections.Generic;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;

namespace SourceGit.Views
{
    public partial class StatusIconPaletteEditor : UserControl
    {
        // The Folder color is preset-only in v1, so it has no picker row.
        private static readonly Models.ChangeState[] STATES =
        [
            Models.ChangeState.Modified,
            Models.ChangeState.TypeChanged,
            Models.ChangeState.Added,
            Models.ChangeState.Deleted,
            Models.ChangeState.Renamed,
            Models.ChangeState.Copied,
            Models.ChangeState.Untracked,
            Models.ChangeState.Conflicted,
        ];

        public StatusIconPaletteEditor()
        {
            InitializeComponent();
            BuildRows();
        }

        protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
        {
            base.OnAttachedToVisualTree(e);
            App.StatusIconColorsChanged += Refresh;
            Refresh();
        }

        protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
        {
            App.StatusIconColorsChanged -= Refresh;
            base.OnDetachedFromVisualTree(e);
        }

        private void BuildRows()
        {
            foreach (var state in STATES)
            {
                var change = new Models.Change { Path = "-" };
                change.Set(Models.ChangeState.None, state);

                var icon = new ChangeStatusIcon { Change = change, IsUnstagedChange = true, Width = 14, Height = 14 };
                var label = new TextBlock { Text = Models.Change.GetStateDesc(state), Width = 110, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center };
                var picker = new ColorPicker { Tag = state.ToString(), HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Left };
                picker.PropertyChanged += OnPickerChanged;

                var row = new StackPanel { Orientation = Avalonia.Layout.Orientation.Horizontal, Spacing = 8 };
                row.Children.Add(icon);
                row.Children.Add(label);
                row.Children.Add(picker);
                Rows.Children.Add(row);
            }
        }

        private void Refresh()
        {
            if (DataContext is not ViewModels.Preferences pref)
                return;

            _syncing = true;
            try
            {
                foreach (var item in PresetSelector.Items)
                {
                    if (item is ComboBoxItem { Tag: string id } cbi && id == pref.StatusIconPalette)
                        PresetSelector.SelectedItem = cbi;
                }

                var colors = Models.StatusIconPalette.Resolve(pref.StatusIconPalette, pref.StatusIconColors);
                foreach (var row in Rows.Children)
                {
                    var picker = (ColorPicker)((StackPanel)row).Children[2];
                    picker.Value = colors[(string)picker.Tag].ToUInt32();
                }
            }
            finally
            {
                _syncing = false;
            }
        }

        protected override void OnDataContextChanged(System.EventArgs e)
        {
            base.OnDataContextChanged(e);
            Refresh();
        }

        private void OnPresetChanged(object _, SelectionChangedEventArgs e)
        {
            if (_syncing || DataContext is not ViewModels.Preferences pref)
                return;

            if (PresetSelector.SelectedItem is ComboBoxItem { Tag: string id })
                pref.StatusIconPalette = id;
        }

        private void OnPickerChanged(object sender, AvaloniaPropertyChangedEventArgs e)
        {
            if (_syncing || e.Property != ColorPicker.ValueProperty || sender is not ColorPicker { Tag: string key } picker)
                return;
            if (DataContext is not ViewModels.Preferences pref)
                return;

            // Replace the dictionary instance so the setter fires; the palette switches to Custom with it.
            // Seed every key from what is shown now, so editing one color of a preset keeps the others.
            var custom = new Dictionary<string, string>();
            foreach (var kv in Models.StatusIconPalette.Resolve(pref.StatusIconPalette, pref.StatusIconColors))
                custom[kv.Key] = Models.StatusIconPalette.Format(kv.Value);
            custom[key] = Models.StatusIconPalette.Format(Color.FromUInt32(picker.Value));
            pref.StatusIconColors = custom;
            pref.StatusIconPalette = Models.StatusIconPalette.Custom;
        }

        private void OnResetClicked(object _, RoutedEventArgs e)
        {
            if (DataContext is not ViewModels.Preferences pref)
                return;

            pref.StatusIconColors = new Dictionary<string, string>();
            pref.StatusIconPalette = Models.StatusIconPalette.Default;
        }

        private bool _syncing = false;
    }
}
