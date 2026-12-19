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

        // Sidebar ref icons: (palette key, label resource key).
        private static readonly (string Key, string Text)[] REFS =
        [
            ("Branch", "Text.Preferences.Appearance.StatusIconColors.Branch"),
            ("Tag", "Text.Preferences.Appearance.StatusIconColors.Tag"),
            ("Remote", "Text.Preferences.Appearance.StatusIconColors.Remote"),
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
                AddRow(state.ToString(), Models.Change.GetStateDesc(state));

            foreach (var (key, textKey) in REFS)
                AddRow(key, App.Text(textKey.Substring("Text.".Length)));
        }

        private void AddRow(string key, string text)
        {
            var swatch = new Border
            {
                Width = 14,
                Height = 14,
                CornerRadius = new CornerRadius(3),
                BorderThickness = new Thickness(1),
                BorderBrush = Brushes.Gray,
                VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
            };
            var label = new TextBlock
            {
                Text = text,
                VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis,
            };
            var content = new StackPanel { Orientation = Avalonia.Layout.Orientation.Horizontal, Spacing = 6 };
            content.Children.Add(swatch);
            content.Children.Add(label);

            var picker = new ColorPicker { Tag = key, HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Left };
            picker.PropertyChanged += OnPickerChanged;

            var button = new Button
            {
                Classes = { "flat" },
                Tag = key,
                Content = content,
                Margin = new Thickness(0, 0, 4, 4),
                Padding = new Thickness(6, 2),
                HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Stretch,
                HorizontalContentAlignment = Avalonia.Layout.HorizontalAlignment.Left,
                Flyout = new Flyout { Content = picker, Placement = PlacementMode.BottomEdgeAlignedLeft },
            };
            ToolTip.SetTip(button, text);
            Rows.Children.Add(button);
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
                    var button = (Button)row;
                    var picker = (ColorPicker)((Flyout)button.Flyout).Content;
                    var color = colors[(string)button.Tag];
                    picker.Value = color.ToUInt32();
                    ((Border)((StackPanel)button.Content).Children[0]).Background = new SolidColorBrush(color);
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
            {
                pref.StatusIconPalette = id;
                Refresh();
            }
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
            Refresh();
        }

        private void OnResetClicked(object _, RoutedEventArgs e)
        {
            if (DataContext is not ViewModels.Preferences pref)
                return;

            pref.StatusIconColors = new Dictionary<string, string>();
            pref.StatusIconPalette = Models.StatusIconPalette.Default;
            Refresh();
        }

        private bool _syncing = false;
    }
}
