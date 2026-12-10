using AuroraAudioStudio.Desktop.Platform;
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
    public WorkbenchActivityService Activity { get; }

    public DesktopWorkspace(string? dataRoot = null)
    {
        Platform = PlatformHostFactory.Create();
        Settings = new SettingsService(dataRoot);
        Localization = new LocalizationService(Settings);
        Catalog = new ModelCatalogService(Settings);
        Queue = new TaskQueueService(Settings);
        Projects = new ProjectService(Settings);
        Activity = new WorkbenchActivityService(Settings, Queue, Catalog);
    }

    public string L(string key) => Localization.Translate(key);
    public string Format(string key, params object[] args) => Localization.Format(key, args);

    public void Dispose() { }
}
