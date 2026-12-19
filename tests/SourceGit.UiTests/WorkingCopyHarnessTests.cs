using System.Threading.Tasks;
using Avalonia.Headless.XUnit;
using Xunit;

namespace SourceGit.UiTests
{
    public class WorkingCopyHarnessTests
    {
        [AvaloniaFact]
        public async Task HarnessHostsSplitWorkingCopy()
        {
            using var repo = Fixtures.WithFolderMix();
            using var h = await WorkingCopyHarness.OpenAsync(repo);
            Assert.Equal(2, h.Lists.Count);
            Assert.NotEmpty(h.Rows);
        }
    }
}
