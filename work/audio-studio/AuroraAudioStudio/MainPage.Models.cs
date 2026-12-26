using System.Diagnostics;
using System.Collections.ObjectModel;
using System.Reflection;
using System.Runtime.InteropServices;
using AuroraAudioStudio.Models;
using AuroraAudioStudio.Services;
using Windows.ApplicationModel.DataTransfer;
using Windows.Media.Core;
using Windows.Storage;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Automation;
using Microsoft.Web.WebView2.Core;
using Microsoft.UI.Xaml.Media;
using Microsoft.Windows.Storage.Pickers;

namespace AuroraAudioStudio;

public sealed partial class MainPage
{
    private IReadOnlyList<ModelState>? cachedModelStates;
    private string? cachedModelLanguage;
    private string? cachedModelRoot;
    private string? lastModelsSignature;
    private bool refreshingModels;
    private bool modelsRefreshPending;

    private async void RefreshModels(bool force = true)
    {
        var currentLanguage = settings.EffectiveLanguage();
        var currentRoot = settings.Current.LocalAiRoot;
        if (!force && cachedModelStates is not null && cachedModelLanguage == currentLanguage && cachedModelRoot == currentRoot)
        {
            RenderModelStates(cachedModelStates);
            return;
        }
        if (force)
        {
            cachedModelStates = null;
            cachedModelLanguage = null;
            cachedModelRoot = null;
        }
        modelsRefreshPending = true;
        if (refreshingModels) return;
        refreshingModels = true;
        try
        {
            do
            {
                modelsRefreshPending = false;
                var languageAtStart = settings.EffectiveLanguage();
                var rootAtStart = settings.Current.LocalAiRoot;
                var rawStates = await Task.Run(() => catalog.GetStates());
                if (modelsRefreshPending || languageAtStart != settings.EffectiveLanguage() || rootAtStart != settings.Current.LocalAiRoot)
                {
                    modelsRefreshPending = true;
                    continue;
                }
                cachedModelStates = rawStates;
                cachedModelLanguage = languageAtStart;
                cachedModelRoot = rootAtStart;
                RenderModelStates(rawStates);
                if (feature is "music" or "voice" or "singing") UpdateSelectedModelState();
                else if (feature is "separation" or "transcription" or "subtitles") UpdateUtilityRunState();
            } while (modelsRefreshPending);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        { SetStatus(ex.Message); }
        finally { refreshingModels = false; }
    }

    private static string CompactModelHealth(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return raw;
        var lines = raw.Replace("\r\n", "\n").Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (lines.Length <= 2 && raw.Length <= 220) return raw;
        var key = lines.FirstOrDefault(l => l.Contains("error:", StringComparison.OrdinalIgnoreCase)
            || l.Contains("cause:", StringComparison.OrdinalIgnoreCase)
            || l.Contains("403", StringComparison.OrdinalIgnoreCase)
            || l.Contains("失败", StringComparison.Ordinal)
            || l.Contains("未完成", StringComparison.Ordinal)) ?? lines[0];
        return key.Length > 200 ? key[..197] + "…" : key;
    }

    private void RenderModelStates(IReadOnlyList<ModelState> rawStates)
    {
        var states = rawStates.Select(state =>
        {
            if (!modelUpdateChecks.TryGetValue(state.Id, out var check)) return state;
            var health = CompactModelHealth(localization.Translate(check.Message));
            if (check.Path == "available")
                return state with { Status = localization.Translate("有更新"), Health = health, PrimaryAction = localization.Translate("更新") };
            return state with { Health = health };
        }).ToList();
        var availableUpdates = modelUpdateChecks.Count(x => x.Value.Path == "available");
        UpdateAllModelsButton.Content = localization.Translate("更新全部") + $" ({availableUpdates})";
        UpdateAllModelsButton.Visibility = availableUpdates > 0 ? Visibility.Visible : Visibility.Collapsed;
        var filter = (ModelFilterPicker.SelectedItem as ComboBoxItem)?.Tag as string ?? "all";
        var filteredStates = filter switch
        {
            "installed" => states.Where(x => x.Installed).ToList(),
            "default" => states.Where(x => x.EditionDisplay == catalog.DefaultEditionDisplay).ToList(),
            "optional" => states.Where(x => x.EditionDisplay != catalog.DefaultEditionDisplay).ToList(),
            "runnable" => states.Where(x => catalog.Find(x.Id)?.IsRunnable == true).ToList(),
            "managed" => states.Where(x => catalog.Find(x.Id)?.IsRunnable == false).ToList(),
            "repair" => states.Where(x => !x.Installed && catalog.Find(x.Id) is { } model && Directory.Exists(Path.Combine(settings.Current.LocalAiRoot, model.RelativeRoot))).ToList(),
            _ when ModelFeatureOrder.Contains(filter) => states.Where(x => x.Feature == filter).ToList(),
            _ => states
        };
        ModelSummaryText.Text = catalog.FormatSummary(states);
        OutputPathText.Text = settings.Current.OutputRoot;
        var signature = filter + "|" + settings.EffectiveLanguage() + "|" + settings.Current.LocalAiRoot + "|"
            + string.Join(";", filteredStates.Select(x => $"{x.Id}:{x.Installed}:{x.Version}:{x.LocalPath}:{x.Status}:{x.Health}:{x.PrimaryAction}:{x.CanRollback}"));
        if (signature == lastModelsSignature && ModelsList.ItemsSource is not null) return;
        lastModelsSignature = signature;
        var groups = new List<ModelGroup>();
        foreach (var featureId in ModelFeatureOrder)
        {
            var items = filteredStates.Where(x => x.Feature == featureId).ToList();
            if (items.Count > 0) groups.Add(new(items[0].FeatureDisplay, items));
        }
        ModelGroupsSource.Source = groups;
        ModelsList.ItemsSource = ModelGroupsSource.View;
    }

    private void ModelFilterPicker_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (IsLoaded && !refreshingPickerText && ModelsList is not null) RefreshModels(force: false);
    }

    private bool workspaceLoaded;
    private string? lastRecentSignature;
    private string? lastHomeTasksSignature;
    private string? lastTasksSignature;
    private string? lastResultsSignature;
    private bool refreshingWorkspace;
    private bool workspaceRefreshPending;
    private readonly ObservableCollection<AuroraTaskRecord> visibleTasks = [];
    private readonly ObservableCollection<ArtifactDisplay> visibleResults = [];
    private IReadOnlyList<ArtifactDisplay> allArtifacts = [];

    private static void SyncCollection<T>(ObservableCollection<T> target, IReadOnlyList<T> desired)
    {
        for (var i = 0; i < desired.Count; i++)
        {
            if (i < target.Count)
            {
                if (!ReferenceEquals(target[i], desired[i])) target[i] = desired[i];
            }
            else target.Add(desired[i]);
        }
        while (target.Count > desired.Count) target.RemoveAt(target.Count - 1);
    }

    private void ResultsSearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (!IsLoaded || refreshingPickerText) return;
        ApplyResultsFilter();
    }

    private void ResultsKindPicker_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!IsLoaded || refreshingPickerText) return;
        ApplyResultsFilter();
    }

    private void ApplyResultsFilter()
    {
        if (ResultsList is null || ResultsEmpty is null) return;
        var query = (ResultsSearchBox?.Text ?? "").Trim();
        var kind = (ResultsKindPicker?.SelectedItem as ComboBoxItem)?.Tag as string ?? "all";
        var filtered = allArtifacts.Where(item =>
        {
            if (kind != "all" && !string.Equals(item.Kind, kind, StringComparison.OrdinalIgnoreCase)) return false;
            if (query.Length == 0) return true;
            return item.Name.Contains(query, StringComparison.OrdinalIgnoreCase)
                || item.ProjectName.Contains(query, StringComparison.OrdinalIgnoreCase)
                || item.KindDisplay.Contains(query, StringComparison.OrdinalIgnoreCase)
                || localization.Translate(item.KindDisplay).Contains(query, StringComparison.OrdinalIgnoreCase);
        }).ToList();
        if (!ReferenceEquals(ResultsList.ItemsSource, visibleResults)) ResultsList.ItemsSource = visibleResults;
        SyncCollection(visibleResults, filtered);
        if (ResultsCountText is not null)
            ResultsCountText.Text = allArtifacts.Count == 0 ? "" : localization.Format("resultsCountSummary", filtered.Count, allArtifacts.Count);
        ResultsEmpty.Visibility = filtered.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        if (ResultsEmptyTitle is not null)
            ResultsEmptyTitle.Text = allArtifacts.Count == 0 ? localization.Translate("还没有成品") : localization.Get("noMatchingResults");
        if (ResultsEmptyHint is not null)
            ResultsEmptyHint.Visibility = allArtifacts.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }
    private async void RefreshWorkspace()
    {
        workspaceRefreshPending = true;
        if (refreshingWorkspace) return;
        refreshingWorkspace = true;
        try
        {
        do
        {
        workspaceRefreshPending = false;
        RefreshStorageWarning();
        var snapshot = await Task.Run(() => (Recent: projects.Recent(), Artifacts: projects.Artifacts()));
        var recent = snapshot.Recent;
        var recentTop = recent.Take(4).ToList();
        var lang = settings.EffectiveLanguage();
        var recentSig = lang + "|" + string.Join(";", recentTop.Select(x => $"{x.Id}:{x.UpdatedAt.Ticks}:{x.Name}"));
        if (recentSig != lastRecentSignature || RecentProjectsList.ItemsSource is null)
        {
            lastRecentSignature = recentSig;
            RecentProjectsList.ItemsSource = recentTop;
        }
        ProjectsEmpty.Visibility = recent.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        foreach (var task in taskQueue.Items)
        {
            task.DisplayStatus = localization.Get(task.Status switch
            {
                AuroraTaskStates.Waiting => "taskWaiting",
                AuroraTaskStates.Preparing => "taskPreparing",
                AuroraTaskStates.Running => "taskRunning",
                AuroraTaskStates.Completed => "taskCompleted",
                AuroraTaskStates.Failed => "taskFailed",
                AuroraTaskStates.Canceled => "taskCanceled",
                AuroraTaskStates.Interrupted => "taskInterrupted",
                _ => "taskInterrupted"
            });
            task.DisplayProgress = task.IsIndeterminate ? "" : task.Progress <= 0 ? localization.Translate("等待") : $"{Math.Round(task.Progress * 100):0}%";
            task.DisplayStage = localization.Translate(task.Stage);
            task.DisplayMessage = localization.Translate(task.Message);
            task.NotifyDisplayChanged();
        }
        var active = taskQueue.Items.Where(x => x.Status is AuroraTaskStates.Waiting or AuroraTaskStates.Preparing or AuroraTaskStates.Running).ToList();
        var homeActive = active.Take(4).ToList();
        var homeTasksSig = lang + "|" + string.Join(";", homeActive.Select(x => $"{x.Id}:{x.Status}:{x.DisplayStage}:{x.DisplayProgress}:{x.DisplayMessage}:{x.IsIndeterminate}:{x.ProgressPercent:F1}"));
        if (homeTasksSig != lastHomeTasksSignature || HomeTasksList.ItemsSource is null)
        {
            lastHomeTasksSignature = homeTasksSig;
            HomeTasksList.ItemsSource = homeActive;
        }
        var tasksSig = lang + "|" + string.Join(";", taskQueue.Items.Select(x => $"{x.Id}:{x.Status}:{x.DisplayStage}:{x.DisplayProgress}:{x.DisplayMessage}:{x.DurationDisplay}:{x.IsIndeterminate}:{x.ProgressPercent:F1}:{x.CanRetry}:{x.CanCancel}"));
        if (tasksSig != lastTasksSignature || !ReferenceEquals(TasksList.ItemsSource, visibleTasks))
        {
            lastTasksSignature = tasksSig;
            if (!ReferenceEquals(TasksList.ItemsSource, visibleTasks)) TasksList.ItemsSource = visibleTasks;
            SyncCollection(visibleTasks, taskQueue.Items);
        }
        TasksEmpty.Visibility = taskQueue.Items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        QueueSummaryText.Text = active.Count == 0 ? localization.Translate("当前没有排队任务") : localization.Format("activeTaskCount", active.Count);
        var runningTask = active.FirstOrDefault(x => x.Status == AuroraTaskStates.Running);
        if (HomePipelineProgress is not null && HomePipelineMetric is not null)
        {
            var accentBrush = HomeStageDot1.BorderBrush;
            if (runningTask is not null)
            {
                HomePipelineProgress.Value = runningTask.IsIndeterminate ? 66 : Math.Clamp(runningTask.ProgressPercent, 40, 92);
                HomePipelineMetric.Text = string.IsNullOrWhiteSpace(runningTask.DisplayProgress)
                    ? runningTask.DisplayStage
                    : $"{runningTask.DisplayStage} · {runningTask.DisplayProgress}";
                HomeStageDot3.BorderBrush = accentBrush;
            }
            else if (active.Count > 0)
            {
                HomePipelineProgress.Value = 40;
                HomePipelineMetric.Text = QueueSummaryText.Text;
                HomeStageDot3.BorderBrush = accentBrush;
            }
            else
            {
                HomePipelineProgress.Value = 33;
                HomePipelineMetric.Text = recent.Count > 0 ? $"{recent.Count} · {localization.Get("ready")}" : localization.Get("ready");
                HomeStageDot3.BorderBrush = HomeStageDot4.BorderBrush;
            }
        }
        var artifacts = snapshot.Artifacts;
        foreach (var artifact in artifacts) artifact.Summary = FormatArtifactInfo(artifact.Info);
        var resultsSig = lang + "|" + string.Join(";", artifacts.Select(x => $"{x.Path}:{x.CreatedAt.Ticks}:{x.Summary}"));
        if (resultsSig != lastResultsSignature || !ReferenceEquals(ResultsList.ItemsSource, visibleResults))
        {
            lastResultsSignature = resultsSig;
            allArtifacts = artifacts;
            ApplyResultsFilter();
        }
        PauseQueueButton.Content = localization.Translate(taskQueue.IsPaused ? "继续队列" : "暂停队列");
        var current = active.FirstOrDefault(x => x.Status == AuroraTaskStates.Running && x.Feature == feature && x.WorkbenchInstance.Length == 0);
        UtilityProgress.Visibility = current is null ? Visibility.Collapsed : Visibility.Visible;
        if (current is not null)
        {
            UtilityProgress.Visibility = Visibility.Visible;
            UtilityProgress.Value = current.ProgressPercent;
        }
        workspaceLoaded = true;
        } while (workspaceRefreshPending);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        { SetStatus(localization.Format("workspaceReadFailed", ex.Message)); }
        finally { refreshingWorkspace = false; }
    }

    private void ModelHeader_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (ModelHeaderActions is null || ModelHeaderTitle is null) return;
        var narrow = e.NewSize.Width < 900;
        Grid.SetRow(ModelHeaderActions, narrow ? 1 : 0);
        Grid.SetColumn(ModelHeaderActions, narrow ? 0 : 1);
        Grid.SetColumnSpan(ModelHeaderTitle, narrow ? 2 : 1);
        Grid.SetColumnSpan(ModelHeaderActions, narrow ? 2 : 1);
        var compact = e.NewSize.Width < 700;
        ModelHeaderTitle.Visibility = compact ? Visibility.Collapsed : Visibility.Visible;
        ModelHeaderActions.Spacing = compact ? 6 : 10;
        ModelFilterPicker.Width = compact ? 120 : 150;
        ModelHeaderActions.Margin = new Thickness(0, narrow && !compact ? 12 : 0, 0, 0);
    }

    private void RefreshTaskProgress(AuroraTaskRecord task)
    {
        task.DisplayProgress = task.IsIndeterminate ? "" : $"{Math.Round(task.Progress * 100):0}%";
        task.DisplayStage = localization.Translate(task.Stage);
        task.DisplayMessage = localization.Translate(task.Message);
        task.NotifyDisplayChanged();
        if (task.Feature == feature && task.Status == AuroraTaskStates.Running)
        {
            UtilityProgress.Visibility = Visibility.Visible;
            UtilityProgress.Value = task.ProgressPercent;
        }
    }

    private async Task ImportWorkbenchResultsAsync()
    {
        try
        {
            var changed = await Task.Run(() => workbenchActivities.Import());
            var imported = await workbenchResults.ImportAsync();
            if (changed > 0 || imported > 0) RefreshWorkspace();
            if (imported > 0) RefreshModels();
            if (imported > 0) FooterStatus.Text = localization.Translate("成品已自动加入成品库。");
        }
        catch (Exception ex) { FooterStatus.Text = localization.Format("resultImportFailed", ex.Message); }
    }

    private async void CheckAllModelsButton_Click(object sender, RoutedEventArgs e)
    {
        if (modelBatchUpdating || !await TryBeginMaintenanceAsync()) { SetStatus("已有维护操作正在进行，请等待完成或取消后再试。"); return; }
        CheckAllModelsButton.IsEnabled = false;
        UpdateAllModelsButton.IsEnabled = false;
        using var cancellation = new CancellationTokenSource();
        modelCheckCancellation = cancellation;
        try
        {
            SetStatus("正在检查模型更新…");
            ResetGlobalUpdate();
            ShowGlobalUpdate(0, "正在检查模型更新…", false, true);
            using var checkProgress = new OperationProgress<ModelCheckProgress>(value =>
            {
                var percentage = value.Total == 0 ? 0 : value.Completed * 100d / value.Total;
                ShowGlobalUpdate(percentage, $"正在检查模型更新 {value.Completed}/{value.Total}", false, true);
                UpdateActivityText.Text = value.ModelName;
            }, action => DispatcherQueue.TryEnqueue(() => action()), cancellation.Token);
            var results = await modelUpdater.CheckAllAsync(checkProgress, cancellation.Token);
            modelUpdateChecks.Clear();
            foreach (var result in results) modelUpdateChecks[result.Key] = result.Value;
            var available = results.Count(x => x.Value.Path == "available");
            var currentCount = results.Count(x => x.Value.Path == "current");
            var absent = results.Count(x => x.Value.Path == "not-installed");
            var failed = results.Count - available - currentCount - absent;
            SetStatus(localization.Format("maintenanceCheckSummary", available, currentCount, absent, failed));
            RefreshModels();
        }
        catch (OperationCanceledException) { SetStatus("模型更新检查已取消。"); }
        catch (Exception ex) { SetStatus(localization.Translate("检查未完成：") + ex.Message); }
        finally
        {
            if (ReferenceEquals(modelCheckCancellation, cancellation)) modelCheckCancellation = null;
            HideGlobalUpdate();
            updateFlow.End();
            CheckAllModelsButton.IsEnabled = true;
            UpdateAllModelsButton.IsEnabled = true;
        }
    }

    private async void ModelUpdateButton_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as Button)?.Tag is not string id || catalog.Find(id) is not { } model) return;
        if (modelBatchUpdating || !await TryBeginMaintenanceAsync()) { SetStatus("已有维护操作正在进行，请等待完成或取消后再试。"); return; }
        OperationResult check;
        ModelRepairPlan? repairPlan = null;
        using (var cancellation = new CancellationTokenSource())
        {
            modelCheckCancellation = cancellation;
            try
            {
                ResetGlobalUpdate();
                ShowGlobalUpdate(0, catalog.DisplayName(model), true, true);
                using var repairProgress = new OperationProgress<ModelInstallProgress>(
                    value => ShowGlobalUpdate(value.Percentage ?? 0, localization.Translate(value.Stage), true, true),
                    action => DispatcherQueue.TryEnqueue(() => action()), cancellation.Token);
                check = await modelUpdater.CheckAsync(model, cancellation.Token);
                if (check.Path != "available") repairPlan = await modelUpdater.InspectRepairAsync(model, cancellation.Token, repairProgress);
            }
            catch (OperationCanceledException) { SetStatus("模型更新检查已取消。"); return; }
            catch (Exception ex) { SetStatus(localization.Translate("检查未完成：") + ex.Message); return; }
            finally { modelCheckCancellation = null; HideGlobalUpdate(); updateFlow.End(); }
        }
        modelUpdateChecks[id] = check;
        RefreshModels();
        var isUpdate = check.Path == "available";
        if (modelUpdater.FindRunningProcess(model) is { } runningProcess)
        {
            await ShowModelInUseDialogAsync(runningProcess);
            SetStatus(string.Format(localization.Translate("请先保存并关闭 {0}，然后重新点击更新。Aurora 不会强制关闭它，以免丢失未保存内容。"), runningProcess));
            return;
        }
        var installed = catalog.IsInstalled(model);
        var repair = installed && !isUpdate;
        if (repairPlan?.Kind == ModelRepairKind.Blocked) { SetStatus(repairPlan.Detail); return; }
        var repairText = repairPlan is null ? "" : localization.Translate(repairPlan.Detail) + "\n\n" + localization.Translate(repairPlan.Kind switch
        {
            ModelRepairKind.Healthy => "repairCheckedScope",
            ModelRepairKind.RuntimeOnly => "仅修复运行环境，保留模型权重。依赖包可能重新下载，旧环境保留供回退。",
            ModelRepairKind.MissingFiles => "repairDamagedFiles",
            _ => "无法安全执行局部修复，将使用完整部署流程，并保留可回退版本。"
        });
        if (repairPlan?.Kind == ModelRepairKind.MissingFiles)
            repairText += "\n" + (repairPlan.DownloadBytes > 0 ? localization.Format("repairDownloadSize", repairPlan.DownloadBytes / 1048576d) : localization.Get("downloadSizeUnknown"))
                + "\n" + string.Join("\n", repairPlan.Files.Select(x => x.RelativePath));
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = catalog.DisplayName(model),
            Content = repairPlan is not null ? repairText : repair ? "将重新校验并部署此模型的运行环境，可能重新下载文件。是否继续修复？"
                : installed ? "发现新版本。Aurora 会保留可恢复的版本信息，是否现在更新？"
                : "此模型尚未安装。Aurora 将从官方来源下载并校验文件，是否继续？",
            PrimaryButtonText = repairPlan?.Kind == ModelRepairKind.Healthy ? "" : localization.Translate(repairPlan is not null && Directory.Exists(repairPlan.Root) ? "修复" : installed ? "更新" : "安装"),
            SecondaryButtonText = repairPlan?.Kind == ModelRepairKind.Healthy
                && (model.UpdateKind == "uv-package" || model.Id.StartsWith("qwen3-tts-") || model.Id is "qwen3-asr-06b" or "qwen3-asr-17b" or "indextts-2-5" or "minimax-music3")
                ? localization.Get("repairRuntime") : "",
            CloseButtonText = localization.Translate("稍后")
        };
        var choice = await ShowDialogAsync(dialog);
        if (choice == ContentDialogResult.Secondary && repairPlan is not null)
        {
            var confirm = new ContentDialog { XamlRoot = XamlRoot, Title = localization.Get("repairRuntime"),
                Content = localization.Translate("仅修复运行环境，保留模型权重。依赖包可能重新下载，旧环境保留供回退。"),
                PrimaryButtonText = localization.Translate("修复"), CloseButtonText = localization.Get("close") };
            if (await ShowDialogAsync(confirm) != ContentDialogResult.Primary) return;
            repairPlan = repairPlan with { Kind = ModelRepairKind.RuntimeOnly };
            choice = ContentDialogResult.Primary;
        }
        if (choice == ContentDialogResult.Primary)
        {
            check = await RunModelInstallAsync(model, repairPlan: repairPlan);
            modelUpdateChecks[id] = check.Success ? new OperationResult(true, check.Message, "current")
                : isUpdate ? new OperationResult(false, check.Message, "available") : check;
        }
        SetStatus(model.Name + "：" + check.Message); RefreshModels();
    }

    private async Task ShowModelInUseDialogAsync(string processName)
    {
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = localization.Translate("组件正在使用"),
            Content = string.Format(localization.Translate("请先保存并关闭 {0}，然后重新点击更新。Aurora 不会强制关闭它，以免丢失未保存内容。"), processName),
            CloseButtonText = localization.Translate("知道了")
        };
        await ShowDialogAsync(dialog);
    }

    private async void UpdateAllModelsButton_Click(object sender, RoutedEventArgs e)
    {
        await CancelSilentModelCheckAsync();
        if (modelBatchUpdating || updateFlow.IsRunning) { SetStatus("已有维护操作正在进行，请等待完成或取消后再试。"); return; }
        var pending = modelUpdateChecks.Where(x => x.Value.Path == "available").Select(x => x.Key).ToList();
        if (pending.Count == 0) { RefreshModels(); return; }
        var blockers = new List<string>();
        foreach (var id in pending)
        {
            if (catalog.Find(id) is not { } model) continue;
            if (modelUpdater.FindRunningProcess(model) is { } runningProcess) blockers.Add($"{model.Name} — {runningProcess}");
        }
        if (blockers.Count > 0)
        {
            var blockedDialog = new ContentDialog
            {
                XamlRoot = XamlRoot,
                Title = localization.Translate("组件正在使用"),
                Content = string.Format(localization.Translate("以下组件仍在运行，请先保存并关闭后再更新：\n{0}"), string.Join("\n", blockers)),
                CloseButtonText = localization.Translate("知道了")
            };
            await ShowDialogAsync(blockedDialog);
            return;
        }
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = localization.Translate("更新全部"),
            Content = localization.Translate("将按顺序更新所有已发现的新版本，并保留可回退版本。是否继续？"),
            PrimaryButtonText = localization.Translate("更新"),
            CloseButtonText = localization.Translate("取消")
        };
        if (await ShowDialogAsync(dialog) != ContentDialogResult.Primary) return;

        if (modelBatchUpdating || updateFlow.IsRunning) { SetStatus("已有维护操作正在进行，请等待完成或取消后再试。"); return; }
        CheckAllModelsButton.IsEnabled = false;
        UpdateAllModelsButton.IsEnabled = false;
        modelBatchUpdating = true;
        var succeeded = 0;
        var failed = 0;
        var canceled = false;
        try
        {
            foreach (var id in pending)
            {
                if (catalog.Find(id) is not { } model) continue;
                SetStatus($"正在更新 {model.Name}…");
                var result = await RunModelInstallAsync(model, fromBatch: true);
                if (result.Path == "canceled") { canceled = true; break; }
                if (result.Success)
                {
                    succeeded++;
                    modelUpdateChecks[id] = new OperationResult(true, result.Message, "current");
                }
                else
                {
                    failed++;
                    modelUpdateChecks[id] = new OperationResult(false, result.Message, "available");
                }
                RefreshModels();
            }
            SetStatus(canceled ? localization.Format("maintenanceBatchCanceled", succeeded) : failed == 0 ? $"已更新 {succeeded} 个组件。" : $"已更新 {succeeded} 个组件，{failed} 个未完成。可再次检查后重试。");
        }
        finally
        {
            modelBatchUpdating = false;
            CheckAllModelsButton.IsEnabled = true;
            UpdateAllModelsButton.IsEnabled = true;
            RefreshModels();
        }
    }

    private async void ModelRollbackButton_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as Button)?.Tag is not string id || catalog.Find(id) is not { } model) return;
        if (modelBatchUpdating || !await TryBeginMaintenanceAsync()) { SetStatus("已有维护操作正在进行，请等待完成或取消后再试。"); return; }
        try
        {
            var dialog = new ContentDialog { XamlRoot = XamlRoot, Title = "恢复模型版本", Content = $"将 {model.Name} 恢复到上一个已记录版本。处理记录和成品不会受影响。", PrimaryButtonText = "恢复", CloseButtonText = "取消" };
            if (await ShowDialogAsync(dialog) != ContentDialogResult.Primary) return;
            var result = await modelUpdater.RollbackAsync(model);
            modelUpdateChecks.Remove(id);
            SetStatus(result.Message); RefreshModels();
        }
        finally { updateFlow.End(); }
    }

    private async void ModelUninstallButton_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as Button)?.Tag is not string id || catalog.Find(id) is not { } model) return;
        if (modelBatchUpdating || !await TryBeginMaintenanceAsync()) { SetStatus("已有维护操作正在进行，请等待完成或取消后再试。"); return; }
        try
        {
            var path = Path.Combine(settings.Current.LocalAiRoot, model.RelativeRoot);
            if (!Directory.Exists(path)) { SetStatus("此模型当前未安装。"); return; }
            if (backend.ActiveWorkbenchFeature is { } activeFeat && string.Equals(backend.ActiveWorkbenchModel(activeFeat), model.Id, StringComparison.OrdinalIgnoreCase))
            {
                SetStatus("请先结束正在运行的创作引擎后再卸载此模型。");
                return;
            }
            if (modelUpdater.FindRunningProcess(model) is { } runningProcess)
            {
                await ShowModelInUseDialogAsync(runningProcess);
                SetStatus(string.Format(localization.Translate("请先保存并关闭 {0}，然后重新点击更新。Aurora 不会强制关闭它，以免丢失未保存内容。"), runningProcess));
                return;
            }
            var content = $"将 {model.Name} 移到 Windows 回收站。Aurora、处理记录和成品会保留。";
            if (model.Id.Equals("roformer", StringComparison.OrdinalIgnoreCase)
                && catalog.Find("roformer-vocals") is { } vocals && catalog.IsInstalled(vocals))
                content = "此运行环境仍被 BS-RoFormer 人声二轨模型依赖，卸载后二者均需重新安装。是否仍移到回收站？";
            var dialog = new ContentDialog { XamlRoot = XamlRoot, Title = "卸载模型", Content = content, PrimaryButtonText = "移到回收站", CloseButtonText = "取消", DefaultButton = ContentDialogButton.Close };
            if (await ShowDialogAsync(dialog) != ContentDialogResult.Primary) return;
            try
            {
                var hwnd = App.MainWindow is not null ? WinRT.Interop.WindowNative.GetWindowHandle(App.MainWindow) : IntPtr.Zero;
                await Task.Run(() => MoveDirectoryToRecycleBin(path, hwnd));
                modelUpdateChecks.Remove(id);
                if (model.Id.Equals("roformer", StringComparison.OrdinalIgnoreCase)) modelUpdateChecks.Remove("roformer-vocals");
                SetStatus($"{model.Name} 已移到回收站。");
            }
            catch (OperationCanceledException) { SetStatus("已取消卸载模型。"); }
            catch (Exception ex) { SetStatus($"卸载未完成：{ex.Message}"); }
            RefreshModels();
        }
        finally { updateFlow.End(); }
    }

    private static void MoveDirectoryToRecycleBin(string path, IntPtr hwnd)
    {
        var op = new SHFILEOPSTRUCT
        {
            hwnd = hwnd,
            wFunc = 0x0003, // FO_DELETE
            pFrom = path.TrimEnd('\\') + "\0\0",
            // FOF_ALLOWUNDO | FOF_NOCONFIRMATION | FOF_WANTNUKEWARNING (never silently permanently delete if Recycle Bin cannot hold the folder)
            fFlags = 0x0040 | 0x0010 | 0x4000
        };
        var result = SHFileOperation(ref op);
        if (op.fAnyOperationsAborted || result == 0x4C7 || result == 0x75) throw new OperationCanceledException();
        if (result != 0) throw new IOException($"SHFileOperation failed with code 0x{result:X}.");
        if (Directory.Exists(path)) throw new IOException("目录未能移到回收站，请确认文件未被占用后重试。");
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct SHFILEOPSTRUCT
    {
        public IntPtr hwnd;
        public uint wFunc;
        [MarshalAs(UnmanagedType.LPWStr)] public string pFrom;
        [MarshalAs(UnmanagedType.LPWStr)] public string? pTo;
        public ushort fFlags;
        [MarshalAs(UnmanagedType.Bool)] public bool fAnyOperationsAborted;
        public IntPtr hNameMappings;
        [MarshalAs(UnmanagedType.LPWStr)] public string? lpszProgressTitle;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHFileOperation(ref SHFILEOPSTRUCT FileOp);

    private async void CheckAppUpdateButton_Click(object sender, RoutedEventArgs e) => await RunAppUpdateFlowAsync(true);
    private async void RollbackAppButton_Click(object sender, RoutedEventArgs e) => await RunAppUpdateFlowAsync(true, rollback: true);

}
