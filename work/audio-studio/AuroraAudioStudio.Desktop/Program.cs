using Avalonia;
using AuroraAudioStudio.Core;
using AuroraAudioStudio.Desktop.Runtime;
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
            using var instance = new StudioInstance(DesktopWorkspace.PreviewDataRoot);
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
            var root = DesktopWorkspace.PreviewDataRoot;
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
            if (workspace.Runtime.GetModelStates().Count == 0)
                throw new InvalidOperationException("Windows runtime model states empty.");
            using (var macRuntime = new MacStudioRuntime(workspace.Settings, workspace.Catalog))
            {
                var macStates = macRuntime.GetModelStates();
                if (macStates.Count != workspace.Catalog.Definitions.Count)
                    throw new InvalidOperationException("Mac runtime model state count mismatch.");
                if (!macRuntime.IsModelRunnable("ace-step") || !macRuntime.IsModelRunnable("roformer"))
                    throw new InvalidOperationException("Mac runtime failed to load bundled Runtime/catalog.json.");
                var (macGpu, macHealth) = macRuntime.RunHealthCheckAsync(CancellationToken.None).GetAwaiter().GetResult();
                if (string.IsNullOrWhiteSpace(macGpu) || macHealth.Count == 0)
                    throw new InvalidOperationException("Mac runtime health check failed.");
            }
            var sepDraft = workspace.GetDraft("separation") with { TrackMode = "multi-stem" };
            if (!workspace.SaveDraft("separation", sepDraft, out var draftError))
                throw new InvalidOperationException("UtilityDraftStore save failed: " + draftError);
            if (workspace.GetDraft("separation").TrackMode != "multi-stem")
                throw new InvalidOperationException("UtilityDraftStore round-trip failed.");
            if (string.IsNullOrWhiteSpace(workspace.Platform.PlatformLabel)) throw new InvalidOperationException("Platform label missing.");
            workspace.Settings.Current.Language = "en-US";
            if (workspace.L("首页") != "Home") throw new InvalidOperationException("Localization failed for en-US.");
            workspace.Settings.Current.Language = "zh-CN";
            if (workspace.L("Home") != "首页") throw new InvalidOperationException("Reverse localization failed for zh-CN.");
            var mixer = StemMixerHtml.Render("Smoke", [new StemTrack("vocals", new Uri("http://127.0.0.1:9/a/b"))], true, "zh-CN");
            if (!mixer.Contains("decodeAudioData", StringComparison.Ordinal)) throw new InvalidOperationException("StemMixerHtml check failed.");
            var score = ScorePreviewHtml.Render(new ScoreArrangement([], [new ScoreTempo(0, 500000)], new ScoreOptions()), null, false, "en-US");
            if (!score.Contains("Interactive Score", StringComparison.Ordinal)) throw new InvalidOperationException("ScorePreviewHtml check failed.");
            Console.WriteLine($"PASS AuroraAudioStudio.Desktop smoke test ({workspace.Platform.PlatformLabel} + MacStudioRuntime verified, {workspace.Catalog.Definitions.Count} models).");
            return 0;
        }
        finally
        {
            try { if (Directory.Exists(tempRoot)) Directory.Delete(tempRoot, true); } catch { }
        }
    }
}
