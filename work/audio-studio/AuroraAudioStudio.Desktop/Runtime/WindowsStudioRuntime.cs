using AuroraAudioStudio.Models;
using AuroraAudioStudio.Services;

namespace AuroraAudioStudio.Desktop.Runtime;

internal sealed class WindowsStudioRuntime : IStudioRuntime
{
    private readonly ModelCatalogService catalog;
    private readonly BackendService backend;
    private readonly ModelUpdateService modelUpdater;
    private readonly MaintenanceService maintenance;
    private readonly UpdateService appUpdater;

    public event EventHandler<string>? StatusChanged
    {
        add => backend.StatusChanged += value;
        remove => backend.StatusChanged -= value;
    }

    public WindowsStudioRuntime(SettingsService settings, LocalizationService localization,
        ModelCatalogService catalog, ProjectService projects)
    {
        this.catalog = catalog;
        backend = new BackendService(settings);
        modelUpdater = new ModelUpdateService(catalog, settings);
        maintenance = new MaintenanceService(settings, catalog, projects, localization);
        appUpdater = new UpdateService(settings, localization);
    }

    public IReadOnlyList<ModelState> GetModelStates() => catalog.GetStates();

    public bool IsModelRunnable(string modelId) => catalog.Find(modelId)?.IsRunnable ?? false;

    public string? ActiveWorkbenchInstance(string feature) => backend.WorkbenchInstanceId(feature);

    public Task<OperationResult> StartWorkbenchAsync(string feature, string modelId, string language, CancellationToken token) =>
        backend.StartWorkbenchAsync(feature, modelId, language, token);

    public void StopWorkbench(string feature) => backend.StopWorkbench(feature);

    public void StopAll() => backend.StopAll();

    public Task<OperationResult> RunUtilityAsync(string feature, string sourcePath, string modelId, string sourceLanguage,
        IProgress<TaskExecutionProgress> progress, CancellationToken token, string trackMode) =>
        backend.RunUtilityAsync(feature, sourcePath, modelId, sourceLanguage, progress, token, trackMode);

    public Task<IReadOnlyDictionary<string, OperationResult>> CheckAllModelUpdatesAsync(
        IProgress<ModelCheckProgress>? progress, CancellationToken token) =>
        modelUpdater.CheckAllAsync(progress, token);

    public Task<OperationResult> ManageModelAsync(ModelDefinition model, string action,
        IProgress<ModelInstallProgress>? progress, CancellationToken token) =>
        action == "rollback"
            ? modelUpdater.RollbackAsync(model)
            : modelUpdater.UpdateAsync(model, progress, token);

    public void RecordSuccessfulRun(string modelId, string? device) =>
        catalog.RecordSuccessfulRun(modelId, device ?? "");

    public async Task<(string GpuSummary, IReadOnlyList<HealthCheckItem> Items)> RunHealthCheckAsync(CancellationToken token)
    {
        var items = await Task.Run(() => maintenance.Scan(), token);
        var gpu = await maintenance.GpuSummaryAsync(token);
        return (gpu, items);
    }

    public OperationResult ExportDiagnostics() => backend.CreateDiagnostics();

    public Task<AppUpdateInfo> CheckAppUpdateAsync(string currentVersion, CancellationToken token) =>
        appUpdater.CheckAsync(token);

    public void Dispose()
    {
        try { backend.StopAll(); } catch { }
    }
}
