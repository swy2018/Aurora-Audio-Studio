using AuroraAudioStudio.Desktop.Platform;
using AuroraAudioStudio.Desktop.Runtime;
using AuroraAudioStudio.Models;
using AuroraAudioStudio.Services;

namespace AuroraAudioStudio.Desktop.ViewModels;

public sealed class DesktopWorkspace : IDisposable
{
    public static readonly string[] Features = ["music", "voice", "singing", "separation", "transcription", "subtitles"];
    public static readonly string[] StudioFeatures = ["music", "voice", "singing"];
    public static readonly string[] UtilityFeatures = ["separation", "transcription", "subtitles"];

    public IPlatformHost Platform { get; }
    public SettingsService Settings { get; }
    public LocalizationService Localization { get; }
    public ModelCatalogService Catalog { get; }
    public TaskQueueService Queue { get; }
    public ProjectService Projects { get; }
    public IStudioRuntime Runtime { get; }
    public WorkbenchResultService Results { get; }
    public WorkbenchActivityService Activity { get; }
    public UtilityDraftStore DraftStore { get; }

    public static string PreviewDataRoot => Path.Combine(SettingsService.DefaultDataRoot, "DesktopPreview");

    public DesktopWorkspace(string? dataRoot = null, IStudioRuntime? runtimeOverride = null)
    {
        Platform = PlatformHostFactory.Create();
        Settings = new SettingsService(dataRoot ?? PreviewDataRoot);
        Localization = new LocalizationService(Settings);
        Catalog = new ModelCatalogService(Settings);
        Queue = new TaskQueueService(Settings);
        Projects = new ProjectService(Settings);
        Runtime = runtimeOverride ?? (OperatingSystem.IsMacOS()
            ? new MacStudioRuntime(Settings, Catalog)
            : new WindowsStudioRuntime(Settings, Localization, Catalog, Projects));
        Results = new WorkbenchResultService(Settings, Projects, Queue, Catalog);
        Activity = new WorkbenchActivityService(Settings, Queue, Catalog, Runtime.ActiveWorkbenchInstance);
        DraftStore = new UtilityDraftStore(Settings);
    }

    public UtilityDraft GetDraft(string feature) =>
        DraftStore.Get(feature) ?? new UtilityDraft([], "", "", "recommended", "two-stem", "auto");

    public bool SaveDraft(string feature, UtilityDraft draft, out string error) =>
        DraftStore.TrySave(feature, draft, out error);

    public string L(string key) => Localization.Translate(key);
    public string Format(string key, params object[] args) => Localization.Format(key, args);

    public async Task ShutdownAsync()
    {
        await Queue.CancelAllAsync();
        Runtime.StopAll();
    }

    public void Dispose()
    {
        try { Runtime.Dispose(); } catch { }
    }
}
