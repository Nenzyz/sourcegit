using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

using SourceGit.ViewModels;
using Xunit;

namespace SourceGit.Tests.Palette
{
    public class PreferencesWctJsonTests
    {
        // JsonCodeGen is internal to the app; reach the source-generated type info by reflection.
        private static JsonTypeInfo<Preferences> TypeInfo()
        {
            var ctx = typeof(Preferences).Assembly.GetType("SourceGit.JsonCodeGen")!;
            var def = ctx.GetProperty("Default")!.GetValue(null)!;
            return (JsonTypeInfo<Preferences>)ctx.GetProperty("Preferences")!.GetValue(def)!;
        }

        [Fact]
        public void PaletteRoundTrip()
        {
            var prefs = new Preferences
            {
                StatusIconPalette = "Custom",
                StatusIconColors = new Dictionary<string, string> { ["Added"] = "#FF00AA00" },
            };

            var json = JsonSerializer.Serialize(prefs, TypeInfo());
            var back = JsonSerializer.Deserialize(json, TypeInfo());

            Assert.Equal("Custom", back.StatusIconPalette);
            Assert.Equal(new Dictionary<string, string> { ["Added"] = "#FF00AA00" }, back.StatusIconColors);
        }

        [Fact]
        public void LayoutRoundTrip()
        {
            var prefs = new Preferences { WorkingCopyLayout = Models.WorkingCopyLayout.Single };
            var json = JsonSerializer.Serialize(prefs, TypeInfo());
            var back = JsonSerializer.Deserialize(json, TypeInfo());
            Assert.Equal(Models.WorkingCopyLayout.Single, back.WorkingCopyLayout);
        }

        [Fact]
        public void MissingFieldsDefault()
        {
            var back = JsonSerializer.Deserialize("{}", TypeInfo());
            Assert.Equal("Default", back.StatusIconPalette);
            Assert.Empty(back.StatusIconColors);
            Assert.Equal(Models.WorkingCopyLayout.Split, back.WorkingCopyLayout);
        }
    }
}
