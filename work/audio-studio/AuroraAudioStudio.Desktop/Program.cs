using Avalonia;
using AuroraAudioStudio.Core;
using AuroraAudioStudio.Desktop.ViewModels;
using AuroraAudioStudio.Services;

namespace AuroraAudioStudio.Desktop;

internal static class Program
{
    internal static StudioInstance? Instance { get; private set; }

    [STAThread]
    public static int Main(string[] args)
    {
        if (args.Contains("--smoke-test", StringComparer.OrdinalIgnoreCase))
            return RunSmokeTest();

        try
        {
            using var instance = new StudioInstance(SettingsService.DefaultDataRoot);
            Instance = instance;
            if (!instance.IsPrimary)
            {
                instance.NotifyPrimaryAsync().GetAwaiter().GetResult();
                return 0;
            }
            BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
            return 0;
        }
        catch (Exception ex)
        {
            var root = SettingsService.DefaultDataRoot;
            Directory.CreateDirectory(root);
            File.AppendAllText(Path.Combine(root, "desktop-startup-error.log"), ex + Environment.NewLine);
            throw;
        }
    }

    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>().UsePlatformDetect().LogToTrace();

    private static int RunSmokeTest()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), "Aurora-DesktopSmoke-" + Guid.NewGuid().ToString("N"));
        try
        {
            using var workspace = new DesktopWorkspace(tempRoot);
            if (workspace.Catalog.Definitions.Count == 0) throw new InvalidOperationException("Model catalog is empty.");
            if (string.IsNullOrWhiteSpace(workspace.Platform.PlatformLabel)) throw new InvalidOperationException("Platform label missing.");
            workspace.Settings.Current.Language = "en-US";
            if (workspace.L("首页") != "Home") throw new InvalidOperationException("Localization failed for en-US.");
            workspace.Settings.Current.Language = "zh-CN";
            if (workspace.L("Home") != "首页") throw new InvalidOperationException("Reverse localization failed for zh-CN.");
            var mixer = StemMixerHtml.Render("Smoke", [new StemTrack("vocals", new Uri("http://127.0.0.1:9/a/b"))], true, "zh-CN");
            if (!mixer.Contains("decodeAudioData", StringComparison.Ordinal)) throw new InvalidOperationException("StemMixerHtml check failed.");
            var score = ScorePreviewHtml.Render(new ScoreArrangement([], [new ScoreTempo(0, 500000)], new ScoreOptions()), null, false, "en-US");
            if (!score.Contains("Interactive Score", StringComparison.Ordinal)) throw new InvalidOperationException("ScorePreviewHtml check failed.");
            Console.WriteLine($"PASS AuroraAudioStudio.Desktop smoke test ({workspace.Platform.PlatformLabel}, {workspace.Catalog.Definitions.Count} models).");
            return 0;
        }
        finally
        {
            try { if (Directory.Exists(tempRoot)) Directory.Delete(tempRoot, true); } catch { }
        }
    }
}
