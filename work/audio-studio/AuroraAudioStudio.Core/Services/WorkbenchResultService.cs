using System.Text.Json;
using System.Text.Json.Serialization;
using AuroraAudioStudio.Models;

namespace AuroraAudioStudio.Services;

public sealed class WorkbenchResultService(SettingsService settings, ProjectService projects, TaskQueueService queue, ModelCatalogService catalog,
    Func<string, string>? modelVersion = null, Action<string, string, string?>? recordRun = null)
{
    private static readonly StringComparison PathComparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
    private readonly HashSet<string> imported = new(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
    private readonly SemaphoreSlim importGate = new(1, 1);
    private int pending;

    private static string ResolveRealPath(string path, int depth = 0)
    {
        var full = Path.GetFullPath(path);
        if (depth >= 16) return full;
        var root = Path.GetPathRoot(full);
        if (string.IsNullOrEmpty(root)) return full;
        var relative = full[root.Length..];
        var parts = relative.Split([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar], StringSplitOptions.RemoveEmptyEntries);
        var current = root;
        for (var i = 0; i < parts.Length; i++)
        {
            current = Path.Combine(current, parts[i]);
            try
            {
                string? target = null;
                if (Directory.Exists(current)) target = new DirectoryInfo(current).ResolveLinkTarget(true)?.FullName;
                else if (File.Exists(current)) target = new FileInfo(current).ResolveLinkTarget(true)?.FullName;
                if (!string.IsNullOrWhiteSpace(target))
                {
                    var resolvedTarget = Path.GetFullPath(target);
                    if (!string.Equals(resolvedTarget, Path.GetFullPath(current), PathComparison))
                    {
                        var remainder = i + 1 < parts.Length
                            ? Path.Combine([resolvedTarget, .. parts[(i + 1)..]])
                            : resolvedTarget;
                        return ResolveRealPath(remainder, depth + 1);
                    }
                }
            }
            catch { }
        }
        return Path.GetFullPath(current);
    }

    public async Task<int> ImportAsync()
    {
        Interlocked.Exchange(ref pending, 1);
        var count = 0;
        while (true)
        {
            if (!await importGate.WaitAsync(0)) return count;
            try
            {
                var root = Path.Combine(settings.AppDataRoot, "WorkbenchReceipts");
                do
                {
                    Interlocked.Exchange(ref pending, 0);
                    string[] receiptFiles;
                    try { receiptFiles = Directory.Exists(root) ? Directory.GetFiles(root, "*.json") : []; }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or DirectoryNotFoundException) { continue; }
                    var outputRoot = Path.TrimEndingDirectorySeparator(ResolveRealPath(settings.Current.OutputRoot)) + Path.DirectorySeparatorChar;
                    foreach (var receiptPath in receiptFiles)
                    {
                        if (imported.Contains(receiptPath)) continue;
                        try
                        {
                            var receipt = JsonSerializer.Deserialize<Receipt>(await File.ReadAllTextAsync(receiptPath));
                            if (receipt is null || !Guid.TryParseExact(receipt.Id, "N", out _) || receipt.Feature is not ("music" or "voice" or "singing")) continue;
                            if (catalog.Find(receipt.ModelId) is not { } model || model.Feature != receipt.Feature) continue;
                            if (string.IsNullOrWhiteSpace(receipt.Path) || !File.Exists(receipt.Path)) continue;
                            var resolvedReceiptPath = ResolveRealPath(receipt.Path);
                            if (!resolvedReceiptPath.StartsWith(outputRoot, PathComparison)) continue;
                            var taskId = Guid.TryParseExact(receipt.TaskId, "N", out _) ? receipt.TaskId : null;
                            var projectId = taskId ?? receipt.Id;
                            var projectPath = Path.Combine(settings.Current.ProjectsRoot, projectId + ".arr");
                            var existing = File.Exists(projectPath) ? projects.Find(projectId) : null;
                            var task = queue.Items.FirstOrDefault(x => taskId is not null ? x.Id == taskId : x.ProjectId == projectId);
                            if (task is not null && (task.Feature != receipt.Feature || task.ModelId != receipt.ModelId)) continue;
                            if (existing is not null && (existing.Feature != receipt.Feature || existing.ModelId != receipt.ModelId)) continue;
                            // Canceled workbench tasks must never materialize artifacts or mark the model verified, even after history trim/restart.
                            if ((taskId is not null && queue.IsWorkbenchTaskCanceled(taskId))
                                || (task is not null && task.WorkbenchInstance.Length > 0 && task.Status == AuroraTaskStates.Canceled))
                            {
                                imported.Add(receiptPath);
                                continue;
                            }
                            var artifactExists = existing is not null && existing.Artifacts.Any(x => string.Equals(x.Path, receipt.Path, PathComparison));
                            var receiptPreviouslyCommitted = existing is not null
                                && existing.TaskIds.Count > 0
                                && (taskId is null || artifactExists)
                                && (task is null || (task.Status == AuroraTaskStates.Completed && existing.TaskIds.Contains(task.Id)));
                            if (receiptPreviouslyCommitted)
                            {
                                imported.Add(receiptPath);
                                continue;
                            }
                            var artifactInfo = ArtifactValidator.Inspect(receipt.Path);
                            var project = existing ?? new AuroraProject { Id = projectId!, Name = catalog.DisplayName(model) + " · " + File.GetLastWriteTime(receipt.Path).ToString("yyyy-MM-dd HH:mm:ss"), Feature = receipt.Feature, ModelId = receipt.ModelId, FilePath = projectPath };
                            project.ModelVersion = receipt.ModelVersion ?? modelVersion?.Invoke(receipt.ModelId) ?? catalog.GetVersion(receipt.ModelId);
                            if (!project.Artifacts.Any(x => string.Equals(x.Path, receipt.Path, PathComparison)))
                                project.Artifacts.Add(new AuroraArtifact { Path = receipt.Path, Kind = receipt.Feature, Info = artifactInfo });
                            project.Parameters["device"] = receipt.Device;
                            var outputs = project.Artifacts.Select(x => x.Path).ToArray();
                            // Atomically lookup/create and commit completion in TaskQueueService BEFORE saving the project,
                            // eliminating duplicate-ID creation, cancel/save races, and silent storage failures.
                            var commitOutcome = queue.TryBeginWorkbenchCompletion(taskId, project.Id, project.Name, receipt.Feature, receipt.ModelId, outputs, receipt.Device, out var committedTask, out var snapshot);
                            if (commitOutcome == WorkbenchCommitOutcome.Canceled)
                            {
                                imported.Add(receiptPath);
                                continue;
                            }
                            if (commitOutcome == WorkbenchCommitOutcome.StorageFailed || committedTask is null || snapshot is null)
                                throw new IOException(queue.StorageWarning ?? "任务记录暂时无法保存。");
                            if (!project.TaskIds.Contains(committedTask.Id))
                                project.TaskIds.Add(committedTask.Id);
                            try
                            {
                                // Single atomic project write commits both artifact and TaskIds together.
                                await projects.SaveAsync(project);
                                queue.FinalizeWorkbenchCompletion();
                            }
                            catch
                            {
                                var rolledBack = queue.RollbackWorkbenchCompletion(committedTask, snapshot);
                                if (!rolledBack)
                                    throw new IOException(queue.StorageWarning ?? "回滚任务状态失败。");
                                throw;
                            }
                            if (recordRun is not null) recordRun(receipt.ModelId, receipt.Device, receipt.RuntimeSignature);
                            else catalog.RecordSuccessfulRun(receipt.ModelId, receipt.Device);
                            imported.Add(receiptPath); count++;
                        }
                        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or ArgumentException)
                        {
                            try
                            {
                                Directory.CreateDirectory(settings.LogsRoot);
                                await File.AppendAllTextAsync(Path.Combine(settings.LogsRoot, "workbench-import.log"), $"{DateTimeOffset.Now:O} {receiptPath}: {ex.Message}{Environment.NewLine}");
                            }
                            catch (Exception logError) when (logError is IOException or UnauthorizedAccessException) { }
                        }
                    }
                } while (Volatile.Read(ref pending) != 0);
            }
            finally { importGate.Release(); }
            if (Volatile.Read(ref pending) == 0) return count;
        }
    }

    private sealed record Receipt(
        [property: JsonPropertyName("id")] string Id,
        [property: JsonPropertyName("feature")] string Feature,
        [property: JsonPropertyName("modelId")] string ModelId,
        [property: JsonPropertyName("path")] string Path,
        [property: JsonPropertyName("device")] string Device,
        [property: JsonPropertyName("modelVersion")] string? ModelVersion = null,
        [property: JsonPropertyName("runtimeSignature")] string? RuntimeSignature = null,
        [property: JsonPropertyName("taskId")] string? TaskId = null);
}
