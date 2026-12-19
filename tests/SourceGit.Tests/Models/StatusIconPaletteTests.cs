using System.Collections.Generic;
using System.Linq;

using Avalonia.Media;

using SourceGit.Models;
using Xunit;

namespace SourceGit.Tests.Palette
{
    public class StatusIconPaletteTests
    {
        public static IEnumerable<object[]> PresetIds() => StatusIconPalette.Presets.Select(p => new object[] { p });

        [Theory]
        [MemberData(nameof(PresetIds))]
        public void EveryPresetDefinesAllKeys(string preset)
        {
            var colors = StatusIconPalette.Resolve(preset, null);
            Assert.Equal(12, StatusIconPalette.Keys.Length);
            foreach (var key in StatusIconPalette.Keys)
                Assert.True(colors.ContainsKey(key), $"{preset} lacks {key}");
        }

        [Theory]
        [MemberData(nameof(PresetIds))]
        public void RefColorsAreDistinctAndNotTransparent(string preset)
        {
            var c = StatusIconPalette.Resolve(preset, null);
            Assert.All(new[] { "Branch", "Tag", "Remote" }, k => Assert.Equal(0xFF, c[k].A));
            Assert.NotEqual(c["Branch"], c["Tag"]);
            Assert.NotEqual(c["Branch"], c["Remote"]);
            Assert.NotEqual(c["Tag"], c["Remote"]);
        }

        [Fact]
        public void RefColorsCustomOverrideAndReset()
        {
            var custom = new Dictionary<string, string> { ["Branch"] = "#FF112233", ["Tag"] = "#FF445566", ["Remote"] = "#FF778899" };
            var c = StatusIconPalette.Resolve(StatusIconPalette.Custom, custom);
            Assert.Equal(Color.FromRgb(0x11, 0x22, 0x33), c["Branch"]);
            Assert.Equal(Color.FromRgb(0x44, 0x55, 0x66), c["Tag"]);
            Assert.Equal(Color.FromRgb(0x77, 0x88, 0x99), c["Remote"]);
            Assert.Equal(StatusIconPalette.Format(c["Branch"]), custom["Branch"]);

            var reset = StatusIconPalette.Resolve(StatusIconPalette.Default, null);
            Assert.Equal(Color.FromRgb(0x4E, 0xA1, 0xF3), reset["Branch"]);
        }

        [Fact]
        public void DefaultMatchesLegacyColors()
        {
            var c = StatusIconPalette.Resolve(StatusIconPalette.Default, null);
            Assert.Equal(Colors.Goldenrod, c["Modified"]);
            Assert.Equal(Colors.Goldenrod, c["TypeChanged"]);
            Assert.Equal(Colors.Goldenrod, c["Copied"]);
            Assert.Equal(Colors.LimeGreen, c["Added"]);
            Assert.Equal(Colors.Tomato, c["Deleted"]);
            Assert.Equal(Colors.Orchid, c["Renamed"]);
            Assert.Equal(Colors.SkyBlue, c["Untracked"]);
            Assert.Equal(Colors.OrangeRed, c["Conflicted"]);
            Assert.Equal(Colors.Goldenrod, c["Folder"]);
        }

        [Theory]
        [InlineData("NoSuchPreset")]
        [InlineData(null)]
        public void UnknownPresetFallsBackToDefault(string preset)
        {
            var expected = StatusIconPalette.Resolve(StatusIconPalette.Default, null);
            var actual = StatusIconPalette.Resolve(preset, null);
            foreach (var key in StatusIconPalette.Keys)
                Assert.Equal(expected[key], actual[key]);
        }

        [Fact]
        public void CustomOverlaysOnlyValidKnownKeys()
        {
            var custom = new Dictionary<string, string>
            {
                ["Added"] = "#FF00AA00",
                ["Bogus"] = "#FF000000",
                ["Deleted"] = "nothex",
            };
            var c = StatusIconPalette.Resolve(StatusIconPalette.Custom, custom);
            Assert.Equal(Color.FromArgb(0xFF, 0x00, 0xAA, 0x00), c["Added"]);
            Assert.Equal(Colors.Tomato, c["Deleted"]);
            Assert.False(c.ContainsKey("Bogus"));
        }

        [Fact]
        public void NonCustomPresetIgnoresCustomDictionary()
        {
            var custom = new Dictionary<string, string> { ["Added"] = "#FF00AA00" };
            var c = StatusIconPalette.Resolve(StatusIconPalette.Default, custom);
            Assert.Equal(Colors.LimeGreen, c["Added"]);
        }

        [Fact]
        public void ParseFormatRoundTrip()
        {
            Assert.True(StatusIconPalette.TryParse("#80112233", out var a));
            Assert.Equal(Color.FromArgb(0x80, 0x11, 0x22, 0x33), a);
            Assert.Equal("#80112233", StatusIconPalette.Format(a));

            Assert.True(StatusIconPalette.TryParse("#112233", out var b));
            Assert.Equal(Color.FromArgb(0xFF, 0x11, 0x22, 0x33), b);
            Assert.Equal("#FF112233", StatusIconPalette.Format(b));

            Assert.False(StatusIconPalette.TryParse("nothex", out _));
            Assert.False(StatusIconPalette.TryParse(null, out _));
        }

        [Theory]
        [MemberData(nameof(PresetIds))]
        public void PresetsHaveDistinctAddedDeletedModified(string preset)
        {
            var c = StatusIconPalette.Resolve(preset, null);
            Assert.NotEqual(c["Added"], c["Deleted"]);
            Assert.NotEqual(c["Added"], c["Modified"]);
            Assert.NotEqual(c["Deleted"], c["Modified"]);
        }
    }
}
