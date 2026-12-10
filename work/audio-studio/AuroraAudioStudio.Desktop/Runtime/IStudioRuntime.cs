using AuroraAudioStudio.Models;
using AuroraAudioStudio.Services;

namespace AuroraAudioStudio.Desktop.Runtime;

public interface IStudioRuntime : IDisposable
{
    event EventHandler<string>? StatusChanged;

    IReadOnlyList<ModelState> GetModelStates();
    bool IsModelRunnable(string modelId);
    string? ActiveWorkbenchInstance(string feature);

    Task<OperationResult> StartWorkbenchAsync(string feature, string modelId, string language, CancellationToken token);
    void StopWorkbench(string feature);
    void StopAll();

    Task<OperationResult> RunUtilityAsync(string feature, string sourcePath, string modelId, string sourceLanguage,
        IProgress<TaskExecutionProgress> progress, CancellationToken token, string trackMode);

    Task<IReadOnlyDictionary<string, OperationResult>> CheckAllModelUpdatesAsync(
        IProgress<ModelCheckProgress>? progress, CancellationToken token);

    Task<OperationResult> ManageModelAsync(ModelDefinition model, string action,
        IProgress<ModelInstallProgress>? progress, CancellationToken token);

    void RecordSuccessfulRun(string modelId, string? device);
    Task<(string GpuSummary, IReadOnlyList<HealthCheckItem> Items)> RunHealthCheckAsync(CancellationToken token);
    OperationResult ExportDiagnostics();
    Task<AppUpdateInfo> CheckAppUpdateAsync(string currentVersion, CancellationToken token);
}
