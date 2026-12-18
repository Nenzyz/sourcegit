using Avalonia;
using Avalonia.Headless;
using Avalonia.Media;
using Avalonia.Media.Fonts;
using SourceGit.UiTests;

[assembly: AvaloniaTestApplication(typeof(TestAppBuilder))]
// Default isolation (PerTest) resets Dispatcher.UIThread around every test. Anything that outlives its test (git/watcher/timer
// continuations of the real Repository view-model) and touches Dispatcher.UIThread inside that reset window creates a dispatcher
// with no run-loop support, and the next test dies in PushFrame with PlatformNotSupportedException. One shared app + dispatcher
// for the whole assembly has no such window. See StrayWorkRepro for the deterministic reproduction.
[assembly: AvaloniaTestIsolation(AvaloniaTestIsolationLevel.PerAssembly)]
// One headless UI thread serves every test; running classes in parallel only makes them queue on it (and races the session start-up).
[assembly: Xunit.CollectionBehavior(DisableTestParallelization = true)]

namespace SourceGit.UiTests
{
    /// <summary>Boots the real <see cref="SourceGit.App"/> (themes, locales, styles) on the headless platform.</summary>
    public static class TestAppBuilder
    {
        public static AppBuilder BuildAvaloniaApp()
        {
            // SourceGit.App.Main never runs under a test host: do its directory setup here.
            // Never touch the developer's real SourceGit preferences / caches: point the app dirs at a throwaway folder
            // (OS.BasicDirectories has a private setter and the macOS backend ignores $HOME overrides).
            var sandbox = System.IO.Directory.CreateTempSubdirectory("sg-ui-appdata-").FullName;
            typeof(Native.OS).GetProperty(nameof(Native.OS.BasicDirectories))!
                .SetValue(null, new Native.OS.Directories { ConfigDir = sandbox, CacheDir = sandbox });
            if (string.IsNullOrEmpty(Native.OS.GitExecutable))
                Native.OS.GitExecutable = "git";
            System.Environment.SetEnvironmentVariable("GIT_EDITOR", "true");

            return AppBuilder.Configure<SourceGit.App>()
                .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false })
                .UseSkia()
                .WithInterFont()
                .With(new FontManagerOptions { DefaultFamilyName = "fonts:Inter#Inter" })
                .ConfigureFonts(manager => manager.AddFontCollection(new EmbeddedFontCollection(
                    new System.Uri("fonts:SourceGit", System.UriKind.Absolute),
                    new System.Uri("avares://SourceGit/Resources/Fonts", System.UriKind.Absolute))));
        }
    }
}
