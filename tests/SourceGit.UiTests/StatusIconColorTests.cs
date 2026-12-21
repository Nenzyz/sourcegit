using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using SourceGit.Models;
using Xunit;

namespace SourceGit.UiTests
{
    /// <summary>The change status badges take their color from theme resources, so palette changes repaint them.</summary>
    public class StatusIconColorTests
    {
        private static readonly (ChangeState State, Color Legacy)[] LEGACY =
        [
            (ChangeState.Modified, Colors.Goldenrod),
            (ChangeState.TypeChanged, Colors.Goldenrod),
            (ChangeState.Added, Colors.LimeGreen),
            (ChangeState.Deleted, Colors.Tomato),
            (ChangeState.Renamed, Colors.Orchid),
            (ChangeState.Copied, Colors.Goldenrod),
            (ChangeState.Untracked, Colors.SkyBlue),
            (ChangeState.Conflicted, Colors.OrangeRed),
        ];

        private static Views.ChangeStatusIcon NewIcon(ChangeState state)
        {
            var change = new Change { Path = "f.txt" };
            change.Index = ChangeState.None;
            change.WorkTree = state;
            return new Views.ChangeStatusIcon { Change = change, IsUnstagedChange = true, Width = 14, Height = 14 };
        }

        // Center-top pixel: clear of the glyph and of the rounded corners.
        internal static Color Probe(ThemeVariant variant, Views.ChangeStatusIcon icon)
        {
            var window = new Window
            {
                Width = 14,
                Height = 14,
                SizeToContent = SizeToContent.Manual,
                RequestedThemeVariant = variant,
                Content = icon,
            };

            try
            {
                window.Show();
                return PixelAt(window, 7, 1);
            }
            finally
            {
                window.Close();
            }
        }

        private static Color PixelAt(Window window, int x, int y)
        {
            for (var i = 0; i < 3; i++)
            {
                Dispatcher.UIThread.RunJobs();
                AvaloniaHeadlessPlatform.ForceRenderTimerTick();
                window.UpdateLayout();
            }

            using var frame = window.CaptureRenderedFrame() ?? throw new InvalidOperationException("no frame was rendered");
            using var fb = frame.Lock();
            var offset = y * fb.RowBytes + x * 4;
            var px = new byte[4];
            System.Runtime.InteropServices.Marshal.Copy(fb.Address + offset, px, 0, 4);
            return fb.Format == Avalonia.Platform.PixelFormat.Bgra8888
                ? Color.FromArgb(px[3], px[2], px[1], px[0])
                : Color.FromArgb(px[3], px[0], px[1], px[2]);
        }

        internal static void AssertClose(Color expected, Color actual, int tolerance = 12)
        {
            Assert.InRange(Math.Abs(expected.R - actual.R), 0, tolerance);
            Assert.InRange(Math.Abs(expected.G - actual.G), 0, tolerance);
            Assert.InRange(Math.Abs(expected.B - actual.B), 0, tolerance);
        }

        private static void ResetPalette() => App.SetStatusIconColors(StatusIconPalette.Default, null);

        private static void DefaultPaletteMatchesLegacy(ThemeVariant variant)
        {
            ResetPalette();
            foreach (var (state, legacy) in LEGACY)
                AssertClose(legacy, Probe(variant, NewIcon(state)));
        }

        [AvaloniaFact]
        public void DefaultPaletteMatchesLegacyColorsLight() => DefaultPaletteMatchesLegacy(ThemeVariant.Light);

        [AvaloniaFact]
        public void DefaultPaletteMatchesLegacyColorsDark() => DefaultPaletteMatchesLegacy(ThemeVariant.Dark);

        [AvaloniaFact]
        public void CustomColorRepaints()
        {
            ResetPalette();
            var icon = NewIcon(ChangeState.Added);
            var window = new Window { Width = 14, Height = 14, SizeToContent = SizeToContent.Manual, Content = icon };
            try
            {
                window.Show();
                AssertClose(Colors.LimeGreen, PixelAt(window, 7, 1));

                App.SetStatusIconColors(StatusIconPalette.Custom, new Dictionary<string, string> { ["Added"] = "#FF0000FF" });
                AssertClose(Color.FromRgb(0, 0, 255), PixelAt(window, 7, 1)); // same control instance, no re-creation
            }
            finally
            {
                window.Close();
                ResetPalette();
            }
        }

        [AvaloniaFact]
        public void ThemeOverridesStillWin()
        {
            var file = Path.Combine(Path.GetTempPath(), $"sg-theme-{Guid.NewGuid():N}.json");
            File.WriteAllText(file, "{\"BasicColors\":{\"ChangeStatus.Added\":\"#FF00FF00\"}}");
            try
            {
                App.SetStatusIconColors(StatusIconPalette.Custom, new Dictionary<string, string> { ["Added"] = "#FF0000FF" });
                App.SetTheme("Light", file);
                AssertClose(Color.FromRgb(0, 255, 0), Probe(ThemeVariant.Light, NewIcon(ChangeState.Added)));

                // a palette change after the overrides were loaded must still stay behind them
                App.SetStatusIconColors(StatusIconPalette.Custom, new Dictionary<string, string> { ["Added"] = "#FFFF0000" });
                AssertClose(Color.FromRgb(0, 255, 0), Probe(ThemeVariant.Light, NewIcon(ChangeState.Added)));
            }
            finally
            {
                App.SetTheme("Default", null);
                ResetPalette();
                File.Delete(file);
            }
        }

        [AvaloniaFact]
        public void EditorRendersCompactSwatchButtonsAndPopoverPickerEdits()
        {
            var pref = new ViewModels.Preferences { StatusIconPalette = StatusIconPalette.Tower };
            var editor = new Views.StatusIconPaletteEditor { DataContext = pref };
            var window = new Window { Content = editor, SizeToContent = SizeToContent.WidthAndHeight };
            try
            {
                window.Show();
                var rows = editor.FindControl<Avalonia.Controls.Primitives.UniformGrid>("Rows");
                Assert.Equal(11, rows.Children.Count);
                Assert.All(rows.Children, c => Assert.IsType<Button>(c));
                Assert.Contains(rows.Children, c => (string)((Button)c).Tag == "Untracked");
                Assert.All(new[] { "Branch", "Tag", "Remote" }, k => Assert.Contains(rows.Children, c => (string)((Button)c).Tag == k));
                Assert.Empty(editor.GetVisualDescendants().OfType<Views.ColorPicker>()); // popovers closed: no inline pickers
                Assert.InRange(editor.DesiredSize.Height, 1, 160);

                var button = (Button)rows.Children.Cast<Control>().First(c => (string)((Button)c).Tag == "Added");
                var flyout = (Flyout)button.Flyout;
                flyout.ShowAt(button);
                Dispatcher.UIThread.RunJobs();
                var picker = (Views.ColorPicker)flyout.Content;
                var towerDeleted = StatusIconPalette.Resolve(StatusIconPalette.Tower, null)["Deleted"];
                var swatch = (Avalonia.Controls.Border)((StackPanel)button.Content).Children[0];
                AssertClose(StatusIconPalette.Resolve(StatusIconPalette.Tower, null)["Added"], ((SolidColorBrush)swatch.Background).Color);

                picker.Value = 0xFF0000FF;

                Assert.Equal(StatusIconPalette.Custom, pref.StatusIconPalette);
                Assert.Equal("#FF0000FF", pref.StatusIconColors["Added"]);
                Assert.Equal(StatusIconPalette.Format(towerDeleted), pref.StatusIconColors["Deleted"]);
                AssertClose(Color.FromRgb(0, 0, 255), ((SolidColorBrush)swatch.Background).Color);
                flyout.Hide();
            }
            finally
            {
                window.Close();
                ResetPalette();
            }
        }
    }
}
