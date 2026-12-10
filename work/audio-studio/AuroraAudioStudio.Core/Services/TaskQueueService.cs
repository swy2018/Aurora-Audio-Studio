using System.Text.Json;
using AuroraAudioStudio.Models;

namespace AuroraAudioStudio.Services;

public sealed class TaskQueueService
{
    private readonly SettingsService settings;
    private readonly SemaphoreSlim gate = new(1, 1);
    private readonly Dictionary<string, (CancellationTokenSource Source, Task? Callbacks)> cancellations = [];
    private readonly object stateGate = new();
    private TaskCompletionSource pauseSignal = CompletedSignal();
    private readonly JsonSerializerOptions json = new() { WriteIndented = true };
    private DateTimeOffset lastProgressSave = DateTimeOffset.MinValue;
    private List<AuroraTaskRecord> items = [];
    public List<AuroraTaskRecord> Items { get { lock (stateGate) return items.ToList(); } }
    public event EventHandler? Changed;
    public event EventHandler<AuroraTaskRecord>? ProgressChanged;
    private DateTimeOffset lastProgressNotification = DateTimeOffset.MinValue;
    private bool unreadState;
    private bool paused;
    public bool IsPaused { get { lock (stateGate) return paused; } }
    public string? StorageWarning { get; private set; }
    public bool HasPendingOperations { get { lock (stateGate) return cancellations.Count != 0; } }
    private string StatePath => Path.Combine(settings.AppDataRoot, "tasks.json");

    public TaskQueueService(SettingsService settings)
    {
        this.settings = settings;
        Load();
    }

    public AuroraTaskRecord Create(string projectId, string title, string feature, string inputPath, string modelId, string preset = "recommended", string sourceLanguage = "auto", string trackMode = "two-stem", string? id = null)
    {
        EnsureWritable();
        var logFolder = Path.Combine(settings.AppDataRoot, "TaskLogs");
        try { Directory.CreateDirectory(logFolder); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            StorageWarning = "任务日志目录不可用，请检查保存位置后重试。";
            Changed?.Invoke(this, EventArgs.Empty);
            throw new IOException(StorageWarning, ex);
        }
        var task = new AuroraTaskRecord
        {
            Id = id ?? Guid.NewGuid().ToString("N"),
            ProjectId = projectId,
            Title = title,
            Feature = feature,
            InputPath = inputPath,
            ModelId = modelId,
            Preset = preset,
            SourceLanguage = sourceLanguage,
            TrackMode = trackMode,
            LogPath = Path.Combine(logFolder, $"task-{DateTime.Now:yyyyMMdd-HHmmss}-{Guid.NewGuid():N}.log")
        };
        lock (stateGate)
        {
            task.QueueOrder = items.Count(x => x.Status == AuroraTaskStates.Waiting);
            items.Insert(0, task);
            if (!TrimAndSave()) { items.Remove(task); throw new IOException(StorageWarning); }
        }
        NotifyChanged();
        return task;
    }

    public Task<OperationResult> RunAsync(AuroraTaskRecord task, Func<IProgress<TaskExecutionProgress>, CancellationToken, Task<OperationResult>> work)
        => RunAttemptAsync(task, work, retry: false);

    public Task<OperationResult> RetryAsync(AuroraTaskRecord task, Func<IProgress<TaskExecutionProgress>, CancellationToken, Task<OperationResult>> work)
        => RunAttemptAsync(task, work, retry: true);

    private async Task<OperationResult> RunAttemptAsync(AuroraTaskRecord task, Func<IProgress<TaskExecutionProgress>, CancellationToken, Task<OperationResult>> work, bool retry)
    {
        using var cancellation = new CancellationTokenSource();
        var acquired = false;
        lock (stateGate)
        {
            if (cancellations.ContainsKey(task.Id)) return new(false, "此任务已经在队列中。");
            if (retry)
            {
                if (!task.CanRetry) return new(false, "此任务已在处理或已完成。");
                task.Status = AuroraTaskStates.Waiting;
                task.StartedAt = null;
                task.CompletedAt = null;
                task.Progress = 0;
                task.Stage = "Queued";
                task.Message = "";
            }
            cancellations[task.Id] = (cancellation, null);
        }
        try
        {
            if (task.Status == AuroraTaskStates.Canceled)
                return new OperationResult(false, "任务已取消。", task.LogPath);
            EnsureWritable();
            if (settings.Current.SafeMode) throw new InvalidOperationException("安全模式已启用，无法执行或重试任务。");
            Change(() => { cancellation.Token.ThrowIfCancellationRequested(); task.Status = AuroraTaskStates.Waiting; task.Stage = paused ? "队列已暂停" : "等待本地引擎"; });
            await WaitUntilResumedAsync(cancellation.Token);
            await gate.WaitAsync(cancellation.Token);
            acquired = true;
            await WaitUntilResumedAsync(cancellation.Token);
            if (settings.Current.SafeMode) throw new InvalidOperationException("安全模式已启用，无法执行或重试任务。");
            EnsureWritable();
            Change(() => { cancellation.Token.ThrowIfCancellationRequested(); task.Status = AuroraTaskStates.Preparing; task.Stage = "正在准备模型与工作区"; task.StartedAt = DateTimeOffset.Now; task.Progress = .02; });
            cancellation.Token.ThrowIfCancellationRequested();
            if (!Change(() => { cancellation.Token.ThrowIfCancellationRequested(); task.Status = AuroraTaskStates.Running; task.Stage = "正在本机处理"; task.Progress = .03; })) throw new IOException(StorageWarning);
            var progress = new Progress<TaskExecutionProgress>(value => Report(task, cancellation, value));
            var result = await work(progress, cancellation.Token);
            cancellation.Token.ThrowIfCancellationRequested();
            lock (stateGate)
            {
                cancellation.Token.ThrowIfCancellationRequested();
                task.Status = result.Success ? AuroraTaskStates.Completed : AuroraTaskStates.Failed;
                task.Progress = result.Success ? 1 : task.Progress;
                task.Stage = result.Success ? "处理完成" : "需要处理";
                task.Message = result.Message;
                task.OutputPath = result.Success ? result.Path ?? "" : "";
                task.OutputFiles = result.Success ? result.Outputs?.ToList() ?? [] : [];
                task.Device = result.Device ?? "";
                task.InputInfo = result.InputInfo;
                task.CompletedAt = DateTimeOffset.Now;
                TrimAndSave();
            }
            NotifyChanged();
            return StorageWarning is null ? result : result with { Message = result.Message + "\n" + StorageWarning };
        }
        catch (OperationCanceledException)
        {
            Change(() => { task.Status = AuroraTaskStates.Canceled; task.Stage = "已安全取消"; task.Message = "任务已取消。"; task.CompletedAt = DateTimeOffset.Now; });
            return new OperationResult(false, "任务已安全取消。", task.LogPath);
        }
        catch (Exception ex)
        {
            Change(() => { task.Status = AuroraTaskStates.Failed; task.Stage = "需要处理"; task.Message = ex.Message; task.CompletedAt = DateTimeOffset.Now; });
            return new OperationResult(false, ex.Message, task.LogPath);
        }
        finally
        {
            Task? draining;
            lock (stateGate)
            {
                draining = cancellations[task.Id].Callbacks;
                if (draining is null) cancellations.Remove(task.Id);
            }
            try
            {
                // Keep the token source alive while its callbacks run, without blocking the UI.
                if (draining is not null) await draining.ConfigureAwait(false);
            }
            finally
            {
                if (draining is not null) lock (stateGate) cancellations.Remove(task.Id);
                if (acquired) gate.Release();
            }
        }
    }

    public void Pause()
    {
        lock (stateGate)
        {
            if (paused) return;
            paused = true;
            pauseSignal = new(TaskCreationOptions.RunContinuationsAsynchronously);
            foreach (var task in items.Where(x => x.Status == AuroraTaskStates.Waiting)) task.Stage = "队列已暂停";
            TrimAndSave();
        }
        NotifyChanged();
    }

    public void Resume()
    {
        lock (stateGate)
        {
            if (!paused) return;
            paused = false;
            pauseSignal.TrySetResult();
            foreach (var task in items.Where(x => x.Status == AuroraTaskStates.Waiting)) task.Stage = "等待本地引擎";
            TrimAndSave();
        }
        NotifyChanged();
    }

    private async Task WaitUntilResumedAsync(CancellationToken token)
    {
        while (true)
        {
            Task signal;
            lock (stateGate) { if (!paused) return; signal = pauseSignal.Task; }
            await signal.WaitAsync(token);
        }
    }

    private void Report(AuroraTaskRecord task, CancellationTokenSource attempt, TaskExecutionProgress value)
    {
        lock (stateGate)
        {
            if (!cancellations.TryGetValue(task.Id, out var current) || !ReferenceEquals(current.Source, attempt) || attempt.IsCancellationRequested) return;
            if (task.Status is not (AuroraTaskStates.Running or AuroraTaskStates.Preparing)) return;
            if (value.Percentage is { } percentage) task.Progress = Math.Clamp(percentage, Math.Min(task.Progress, .99), .99);
            if (!string.IsNullOrWhiteSpace(value.Stage)) task.Stage = value.Stage;
            if (!string.IsNullOrWhiteSpace(value.LogLine))
            {
                task.Message = value.LogLine.Length > 240 ? value.LogLine[..240] : value.LogLine;
                if (!string.IsNullOrWhiteSpace(task.LogPath))
                {
                    try { File.AppendAllText(task.LogPath, $"{DateTime.Now:HH:mm:ss}  {value.LogLine}{Environment.NewLine}"); } catch { }
                }
            }
            var now = DateTimeOffset.UtcNow;
            if (now - lastProgressSave >= TimeSpan.FromSeconds(1)) { lastProgressSave = now; TrimAndSave(); }
            if (now - lastProgressNotification >= TimeSpan.FromMilliseconds(250))
            {
                lastProgressNotification = now;
            }
            else return;
        }
        ProgressChanged?.Invoke(this, task);
    }

    public Task CancelAsync(string id)
    {
        Task callbacks = Task.CompletedTask;
        bool changed = false;
        lock (stateGate)
        {
            if (cancellations.TryGetValue(id, out var attempt))
            {
                callbacks = attempt.Callbacks ?? attempt.Source.CancelAsync();
                cancellations[id] = (attempt.Source, callbacks);
            }
            var task = items.FirstOrDefault(x => x.Id == id);
            if (task is not null && task.CanCancel && (task.WorkbenchInstance.Length > 0 || task.Status is AuroraTaskStates.Waiting or AuroraTaskStates.Interrupted))
            {
                task.Status = AuroraTaskStates.Canceled; task.Stage = "已安全取消"; task.Message = "任务已取消。"; task.CompletedAt = DateTimeOffset.Now; TrimAndSave(); changed = true;
            }
        }
        if (changed) NotifyChanged();
        return callbacks;
    }

    public Task CancelAllAsync()
    {
        string[] ids;
        lock (stateGate) ids = items.Where(x => x.CanCancel).Select(x => x.Id).Union(cancellations.Keys).ToArray();
        return Task.WhenAll(ids.Select(CancelAsync));
    }

    public void RegisterCompleted(AuroraTaskRecord task, IReadOnlyList<string> outputs)
    {
        lock (stateGate)
        {
            if (task.WorkbenchInstance.Length > 0 && task.Status == AuroraTaskStates.Canceled) return;
            task.Status = AuroraTaskStates.Completed; task.Progress = 1; task.Stage = "处理完成";
            task.OutputFiles = outputs.ToList(); task.OutputPath = outputs.FirstOrDefault() ?? "";
            task.StartedAt = task.CreatedAt; task.CompletedAt = DateTimeOffset.Now;
            TrimAndSave();
        }
        NotifyChanged();
    }

    public bool ObserveWorkbench(string id, string feature, string model, int pid, string instance, long sequence, string status, string message)
    {
        lock (stateGate)
        {
            var task = items.FirstOrDefault(x => x.Id == id);
            if (task is null)
            {
                task = new AuroraTaskRecord { Id = id, Feature = feature, ModelId = model, Title = model,
                    WorkbenchPid = pid, WorkbenchInstance = instance, StartedAt = DateTimeOffset.Now,
                    LogPath = Path.Combine(settings.LogsRoot, feature + ".log") };
                items.Insert(0, task);
            }
            if (task.WorkbenchInstance != instance || sequence <= task.WorkbenchSequence
                || task.Status is AuroraTaskStates.Completed or AuroraTaskStates.Canceled or AuroraTaskStates.Interrupted) return false;
            task.WorkbenchSequence = sequence;
            task.Status = status == "failed" ? AuroraTaskStates.Failed : AuroraTaskStates.Running;
            task.Stage = status == "saving" ? "正在收录成品" : status == "failed" ? "需要处理" : "正在本机处理";
            task.Message = message;
            if (status == "failed") task.CompletedAt = DateTimeOffset.Now;
            TrimAndSave();
        }
        NotifyChanged();
        return true;
    }

    public void CancelWorkbench(int pid, string? instance = null)
    {
        lock (stateGate)
        {
            foreach (var task in items.Where(x => x.WorkbenchPid == pid && x.WorkbenchInstance.Length > 0 && x.CanCancel
                && (instance is null || x.WorkbenchInstance == instance)))
            {
                task.Status = AuroraTaskStates.Canceled; task.Stage = "已安全取消"; task.CompletedAt = DateTimeOffset.Now;
            }
            TrimAndSave();
        }
        NotifyChanged();
    }

    private static TaskCompletionSource CompletedSignal()
    {
        var value = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        value.SetResult();
        return value;
    }

    private void Load()
    {
        unreadState = false;
        try
        {
            if (File.Exists(StatePath)) items = JsonSerializer.Deserialize<List<AuroraTaskRecord>>(File.ReadAllText(StatePath), json) ?? [];
            if (items.Any(task => task is null || string.IsNullOrWhiteSpace(task.Id) || task.WorkbenchInstance is null || task.OutputFiles is null))
                throw new JsonException("Invalid task record fields.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            try { if (File.Exists(StatePath)) File.Copy(StatePath, StatePath + ".recovery-" + DateTime.UtcNow.Ticks, false); }
            catch (Exception backupError) when (backupError is IOException or UnauthorizedAccessException)
            {
                StorageWarning = "任务记录无法读取或备份，原文件已保留。请检查保存目录的空间与权限。";
                unreadState = true;
                return;
            }
            items = [];
        }
        foreach (var task in items.Where(x => x.Status is AuroraTaskStates.Waiting or AuroraTaskStates.Preparing or AuroraTaskStates.Running))
        {
            task.Status = AuroraTaskStates.Interrupted;
            task.Stage = "待恢复";
            task.Message = "上次未完成的任务已保留，可继续处理或取消。";
        }
        TrimAndSave();
    }

    public bool TryRestoreStorage()
    {
        lock (stateGate)
        {
            if (unreadState) Load();
            return !unreadState && TrimAndSave();
        }
    }

    private void EnsureWritable()
    {
        if (!TryRestoreStorage()) throw new IOException(StorageWarning);
    }

    private void NotifyChanged() => Changed?.Invoke(this, EventArgs.Empty);

    private bool Change(Action mutate)
    {
        bool saved;
        lock (stateGate) { mutate(); saved = TrimAndSave(); }
        Changed?.Invoke(this, EventArgs.Empty);
        return saved;
    }
    private bool TrimAndSave()
    {
        if (unreadState) return false;
        var retained = items.Where(x => !x.CanCancel).OrderByDescending(x => x.CreatedAt)
            .Take(Math.Clamp(settings.Current.TaskHistoryLimit, 20, 500));
        items = items.Where(x => x.CanCancel).Concat(retained).OrderByDescending(x => x.CreatedAt).ToList();
        try
        {
            Directory.CreateDirectory(settings.AppDataRoot);
            var temp = StatePath + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(items, json));
            File.Move(temp, StatePath, true);
            StorageWarning = null;
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            StorageWarning = "任务记录暂时无法保存，已有成品不会被删除。请检查目录权限和磁盘空间后重试。";
            return false;
        }
    }
}
