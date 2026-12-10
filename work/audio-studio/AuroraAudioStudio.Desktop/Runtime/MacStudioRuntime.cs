using AuroraAudioStudio.Core;
using AuroraAudioStudio.Models;
using AuroraAudioStudio.Services;

namespace AuroraAudioStudio.Desktop.Runtime;

internal sealed class MacStudioRuntime : IStudioRuntime
{
    private readonly SettingsService settings;
    private readonly ModelCatalogService catalog;
    private readonly MacRuntime runtime;
    private readonly Dictionary<string, ModelWorkbenchConnection> activeWorkbenches = new(StringComparer.OrdinalIgnoreCase);
    private readonly object gate = new();

    public event EventHandler<string>? StatusChanged;

    public MacStudioRuntime(SettingsService settings, ModelCatalogService catalog, string? scripts = null)
    {
        this.settings = settings;
        this.catalog = catalog;
        runtime = new MacRuntime(settings, scripts);
        runtime.Log += line => StatusChanged?.Invoke(this, line);
    }

    public IReadOnlyList<ModelState> GetModelStates()
    {
        var baseStates = catalog.GetStates();
        var mapped = new List<ModelState>(baseStates.Count);
        foreach (var state in baseStates)
        {
            if (!runtime.Models.ContainsKey(state.Id))
            {
                mapped.Add(state);
                continue;
            }
            var macStatus = runtime.ModelStatus(state.Id);
            var localPath = runtime.Current(state.Id);
            mapped.Add(state with
            {
                Installed = macStatus.Installed,
                Version = macStatus.Version,
                Status = macStatus.Health,
                Health = macStatus.Health,
                LocalPath = localPath,
                CanRollback = Directory.Exists(Path.Combine(runtime.Root, "models", state.Id, "previous"))
            });
        }
        return mapped;
    }

    public bool IsModelRunnable(string modelId) =>
        (catalog.Find(modelId)?.IsRunnable ?? false) && runtime.Models.ContainsKey(modelId);

    public string? ActiveWorkbenchInstance(string feature)
    {
        lock (gate)
            return activeWorkbenches.TryGetValue(feature, out var conn) ? conn.Instance : null;
    }

    public async Task<OperationResult> StartWorkbenchAsync(string feature, string modelId, string language, CancellationToken token)
    {
        try
        {
            StopWorkbench(feature);
            var connection = await runtime.OpenWorkbenchAsync(modelId, language, token);
            lock (gate) activeWorkbenches[feature] = connection;
            return new OperationResult(true, "本地创作引擎已就绪。", Url: connection.Uri.AbsoluteUri);
        }
        catch (Exception ex)
        {
            return new OperationResult(false, ex.Message);
        }
    }

    public void StopWorkbench(string feature)
    {
        ModelWorkbenchConnection? existing;
        lock (gate)
        {
            if (!activeWorkbenches.Remove(feature, out existing)) return;
        }
        existing.Dispose();
    }

    public void StopAll()
    {
        ModelWorkbenchConnection[] all;
        lock (gate)
        {
            all = activeWorkbenches.Values.ToArray();
            activeWorkbenches.Clear();
        }
        foreach (var conn in all) conn.Dispose();
        runtime.Dispose();
    }

    public Task<OperationResult> RunUtilityAsync(string feature, string sourcePath, string modelId, string sourceLanguage,
        IProgress<TaskExecutionProgress> progress, CancellationToken token, string trackMode)
    {
        var adapter = new MacUtilityAdapter(runtime, settings, modelId);
        var draft = new StudioDraft
        {
            Feature = feature,
            Source = sourcePath,
            Sources = [sourcePath],
            ModelId = modelId,
            SourceLanguage = sourceLanguage,
            TrackMode = trackMode
        };
        return adapter.ExecuteAsync(draft, progress, token);
    }

    public async Task<IReadOnlyDictionary<string, OperationResult>> CheckAllModelUpdatesAsync(
        IProgress<ModelCheckProgress>? progress, CancellationToken token)
    {
        var results = new Dictionary<string, OperationResult>(StringComparer.OrdinalIgnoreCase);
        var supported = catalog.Definitions.Where(d => runtime.Models.ContainsKey(d.Id)).ToArray();
        var completed = 0;
        foreach (var model in supported)
        {
            token.ThrowIfCancellationRequested();
            if (!runtime.IsInstalled(model.Id))
            {
                results[model.Id] = new OperationResult(true, "未安装");
            }
            else
            {
                try
                {
                    await runtime.ManageAsync(model.Id, "updates", new InlineProgress<string>(msg => StatusChanged?.Invoke(this, msg)), token);
                    var st = runtime.ModelStatus(model.Id);
                    results[model.Id] = new OperationResult(true, st.HasUpdate ? "发现新版本" : "已是最新", Url: st.HasUpdate ? "mac-update" : null);
                }
                catch (Exception ex)
                {
                    results[model.Id] = new OperationResult(false, ex.Message);
                }
            }
            completed++;
            progress?.Report(new ModelCheckProgress(completed, supported.Length, model.Name));
        }
        return results;
    }

    public async Task<OperationResult> ManageModelAsync(ModelDefinition model, string action,
        IProgress<ModelInstallProgress>? progress, CancellationToken token)
    {
        var macAction = action switch
        {
            "install" => "install",
            "update" => "update",
            "rollback" => "rollback",
            _ => "repair"
        };
        try
        {
            await runtime.ManageAsync(model.Id, macAction,
                new InlineProgress<string>(line => progress?.Report(new ModelInstallProgress(null, line, LogLine: line))),
                token);
            return new OperationResult(true, $"{model.Name}: {macAction} completed.");
        }
        catch (Exception ex)
        {
            return new OperationResult(false, ex.Message);
        }
    }

    public void RecordSuccessfulRun(string modelId, string? device) =>
        runtime.RecordSuccessfulRun(modelId, device ?? "mps");

    public Task<(string GpuSummary, IReadOnlyList<HealthCheckItem> Items)> RunHealthCheckAsync(CancellationToken token)
    {
        var items = new List<HealthCheckItem>
        {
            new("Apple Silicon Runtime", Directory.Exists(runtime.Root) ? "正常" : "待初始化", runtime.Root, "✓"),
            new("Runtime Scripts", Directory.Exists(runtime.Scripts) ? "正常" : "缺失", runtime.Scripts, "✓"),
            new("Installed Mac Models", $"{runtime.Models.Keys.Count(runtime.IsInstalled)} / {runtime.Models.Count}", "macOS Apple Silicon", "✓")
        };
        return Task.FromResult(("Apple Silicon (MPS / MLX)", (IReadOnlyList<HealthCheckItem>)items));
    }

    public OperationResult ExportDiagnostics()
    {
        var logDir = Path.Combine(settings.AppDataRoot, "EngineLogs");
        Directory.CreateDirectory(logDir);
        return new OperationResult(true, "Mac 引擎日志目录已就绪。", Path: logDir);
    }

    public async Task<AppUpdateInfo> CheckAppUpdateAsync(string currentVersion, CancellationToken token)
    {
        using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
        var updater = new MacAppUpdater(client, Path.Combine(settings.AppDataRoot, "Updates"), currentVersion, channel: settings.Current.AppUpdateChannel);
        return await updater.CheckAsync(token);
    }

    public void Dispose() => StopAll();
}
