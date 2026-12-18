using System.Threading.Tasks;
using Avalonia.Headless.XUnit;
using Xunit;

namespace SourceGit.UiTests
{
    public class Smoke
    {
        [AvaloniaFact]
        public async Task HostsTheRealDiffViewAndSelectsAGutterLine()
        {
            Assert.Contains("sg-ui-appdata-", SourceGit.Native.OS.BasicDirectories.ConfigDir);
            using var repo = Fixtures.WithEdits((2, "TWO"), (30, "THIRTY"));
            using var h = await DiffHarness.OpenAsync(repo, "f.txt", unstaged: true);

            var idx = h.IndexOf("+TWO");
            h.Click(idx);
            Assert.True(h.Selection.IsSelected(idx));
        }
    }
}
