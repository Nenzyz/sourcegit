using System;
using System.Collections.Generic;

using Avalonia.Media;

namespace SourceGit.Models
{
    public static class StatusIconPalette
    {
        public const string Default = "Default", Tower = "Tower", HighContrast = "HighContrast", Custom = "Custom";
        public static readonly string[] Presets = [Default, Tower, HighContrast];
        public static readonly string[] Keys = ["Modified", "TypeChanged", "Added", "Deleted", "Renamed", "Copied", "Untracked", "Conflicted", "Folder", "Branch", "Tag", "Remote"];

        public static IReadOnlyDictionary<string, Color> Resolve(string presetId, IDictionary<string, string> custom)
        {
            var result = new Dictionary<string, Color>(Build(presetId == Custom ? Default : presetId));
            if (presetId == Custom && custom != null)
            {
                foreach (var kv in custom)
                {
                    if (result.ContainsKey(kv.Key) && TryParse(kv.Value, out var color))
                        result[kv.Key] = color;
                }
            }

            return result;
        }

        public static bool TryParse(string hex, out Color color)
        {
            color = default;
            if (string.IsNullOrEmpty(hex) || hex[0] != '#' || (hex.Length != 7 && hex.Length != 9))
                return false;

            if (!uint.TryParse(hex.AsSpan(1), System.Globalization.NumberStyles.HexNumber, null, out var value))
                return false;

            color = Color.FromUInt32(hex.Length == 7 ? 0xFF000000 | value : value);
            return true;
        }

        public static string Format(Color color) => $"#{color.A:X2}{color.R:X2}{color.G:X2}{color.B:X2}";

        private static Dictionary<string, Color> Build(string presetId)
        {
            return presetId switch
            {
                // Picked by eye from Tower's working-copy file list (spec P3).
                Tower => Make(
                    Color.FromRgb(0xE0, 0xA0, 0x30), Color.FromRgb(0xE0, 0xA0, 0x30), Color.FromRgb(0x4C, 0xAF, 0x50),
                    Color.FromRgb(0xE5, 0x57, 0x4B), Color.FromRgb(0x9C, 0x6B, 0xD6), Color.FromRgb(0xE0, 0xA0, 0x30),
                    Color.FromRgb(0x3E, 0x9B, 0xE0), Color.FromRgb(0xD9, 0x3A, 0x2B), Color.FromRgb(0x8F, 0xA3, 0xB5),
                    Color.FromRgb(0x4D, 0x9B, 0xE6), Color.FromRgb(0xD4, 0xA7, 0x4A), Color.FromRgb(0x9E, 0x8C, 0xE0)),
                HighContrast => Make(
                    Color.FromRgb(0xFF, 0xC0, 0x00), Color.FromRgb(0xFF, 0x8C, 0x00), Color.FromRgb(0x00, 0xB0, 0x50),
                    Color.FromRgb(0xE0, 0x00, 0x20), Color.FromRgb(0xC0, 0x00, 0xE0), Color.FromRgb(0x00, 0xC8, 0xC8),
                    Color.FromRgb(0x00, 0x70, 0xFF), Color.FromRgb(0xFF, 0x00, 0x90), Color.FromRgb(0xFF, 0xC0, 0x00),
                    Color.FromRgb(0x00, 0x90, 0xFF), Color.FromRgb(0xFF, 0xD7, 0x00), Color.FromRgb(0xD0, 0x50, 0xFF)),
                _ => Make(
                    Colors.Goldenrod, Colors.Goldenrod, Colors.LimeGreen,
                    Colors.Tomato, Colors.Orchid, Colors.Goldenrod,
                    Colors.SkyBlue, Colors.OrangeRed, Colors.Goldenrod,
                    Color.FromRgb(0x4E, 0xA1, 0xF3), Color.FromRgb(0xE5, 0xB5, 0x67), Color.FromRgb(0x7A, 0xC9, 0xA0)),
            };
        }

        // Argument order follows Keys.
        private static Dictionary<string, Color> Make(params Color[] colors)
        {
            var dict = new Dictionary<string, Color>(Keys.Length);
            for (var i = 0; i < Keys.Length; i++)
                dict[Keys[i]] = colors[i];
            return dict;
        }
    }
}
