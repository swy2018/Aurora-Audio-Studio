using System.Diagnostics;
using System.Collections.ObjectModel;
using System.Reflection;
using AuroraAudioStudio.Models;
using AuroraAudioStudio.Services;
using Windows.ApplicationModel.DataTransfer;
using Windows.Media.Core;
using Windows.Storage;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Input;
using Microsoft.Web.WebView2.Core;
using Microsoft.UI.Xaml.Media;
using Microsoft.Windows.Storage.Pickers;
using System.Numerics;
using Windows.System;
using Windows.UI.ViewManagement;

namespace AuroraAudioStudio;

public sealed partial class MainPage : Page
{
    private static readonly string[] ModelFeatureOrder = ["music", "voice", "singing", "separation", "transcription", "subtitles"];
    private readonly SettingsService settings = new();
    private readonly LocalizationService localization;
    private readonly ModelCatalogService catalog;
    private readonly BackendService backend;
    private readonly UpdateService updater;
    private readonly ModelUpdateService modelUpdater;
    private readonly ProjectService projects;
    private readonly TaskQueueService taskQueue;
    private readonly MaintenanceService maintenance;
    private readonly WorkbenchResultService workbenchResults;
    private FileSystemWatcher? resultWatcher;
    private FileSystemWatcher? activityWatcher;
    private readonly WorkbenchActivityService workbenchActivities;
    private bool utilitySubmissionBusy;
    // UI-thread owned. Each operation includes process exit, log drain and project persistence.
    private readonly HashSet<Task> utilityOperations = [];
    private bool syncingTrackMode;
    private bool refreshingPickerText;
    private bool syncingSafeMode;
    private CancellationTokenSource? utilityBatchCancellation;
    private readonly HashSet<string> batchTaskIds = [];
    private readonly ObservableCollection<string> utilityLogs = [];
    private readonly ObservableCollection<MediaSourceItem> utilitySources = [];
    private readonly UpdateFlowGuard updateFlow = new();
    private CancellationTokenSource? workbenchStartupCancellation;
    private string? workbenchStartingFeature;
    private (string Feature, string Model, int Pid)? connectedWorkbench;
    private bool modelBatchUpdating;
    private readonly SemaphoreSlim dialogGate = new(1, 1);
    private CancellationTokenSource? modelInstallCancellation;
    private CancellationTokenSource? modelCheckCancellation;
    private CancellationTokenSource? silentModelCheckCancellation;
    private Task? silentModelCheck;
    private readonly Queue<string> modelInstallLog = new();
    private readonly Dictionary<string, OperationResult> modelUpdateChecks = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<Window> secondaryWindows = [];
    private string feature = "music";

    public MainPage()
    {
        InitializeComponent();
        localization = new(settings);
        catalog = new(settings);
        backend = new(settings);
        updater = new(settings, localization);
        modelUpdater = new(catalog, settings);
        projects = new(settings, catalog, CurrentDisplayVersion());
        taskQueue = new(settings);
        InitializeUtilityDrafts();
        maintenance = new(settings, catalog, projects, localization);
        workbenchResults = new(settings, projects, taskQueue, catalog);
        workbenchActivities = new(settings, taskQueue, catalog, backend.WorkbenchInstanceId);
        InitializeResultWatchers();
        ModelPicker.SelectionChanged += ModelPicker_SelectionChanged;
        UtilityLogList.ItemsSource = utilityLogs;
        UtilitySourcesList.ItemsSource = utilitySources;
        backend.StatusChanged += (_, value) => DispatcherQueue.TryEnqueue(() =>
        {
            if (value.StartsWith("running:") || value.StartsWith("completed:") || value.StartsWith("failed:")) FooterStatus.Text = localization.Translate(FormatBackendStatus(value));
            else SetStatus(FormatBackendStatus(value));
        });
        taskQueue.Changed += (_, _) => DispatcherQueue.TryEnqueue(RefreshWorkspace);
        taskQueue.ProgressChanged += (_, task) => DispatcherQueue.TryEnqueue(() => RefreshTaskProgress(task));
        ActualThemeChanged += (_, _) => { App.MainWindow?.ApplyTitleBarTheme(ActualTheme == ElementTheme.Dark); SyncWorkbenchSurfaceTheme(); RefreshWorkspace(); };
        Loaded += MainPage_Loaded;
    }

    private async void MainPage_Loaded(object sender, RoutedEventArgs e)
    {
        ApplySettingsToControls();
        ApplyLocalization();
        Shell.SelectedItem = HomeItem;
        RefreshModels();
        RefreshWorkspace();
        SetStatus(localization.Get("ready"));
        await ImportWorkbenchResultsAsync();
        if (settings.StorageWarning is { } warning) SetStatus(warning);
        _ = RunHealthScanAsync();
        var today = DateOnly.FromDateTime(DateTime.Now);
        if (settings.Current.AutoCheckAppUpdates && UpdateFlowGuard.ShouldRunDailyCheck(settings.Current.LastAppUpdateCheckDate, today))
        {
            settings.Current.LastAppUpdateCheckDate = UpdateFlowGuard.DateKey(today);
            settings.TrySave(settings.Current, out _);
            await RunAppUpdateFlowAsync(false);
        }
        if (settings.Current.AutoCheckModelUpdates) silentModelCheck = CheckModelsSilentlyAsync();
    }

    private void Shell_SelectionChanged(NavigationView sender, NavigationViewSelectionChangedEventArgs args)
    {
        if (args.SelectedItemContainer?.Tag is not string tag) return;
        SaveUtilityDraft();
        if (WorkbenchProgress.IsActive)
        {
            workbenchStartupCancellation?.Cancel();
            backend.CancelWorkbenchStartup();
            ResetWorkbenchStartupUi("创作引擎启动已取消。");
        }
        feature = tag;
        ReleaseEngineButton.Visibility = tag is "music" or "voice" or "singing" ? Visibility.Visible : Visibility.Collapsed;
        StickyRunButton.Visibility = tag is "separation" or "transcription" or "subtitles" ? Visibility.Visible : Visibility.Collapsed;
        if (tag == "home") { ShowOnly(HomeView); PageTitle.Text = localization.Get("home"); PageSubtitle.Text = localization.Get("homeSubtitle"); if (!workspaceLoaded) RefreshWorkspace(); return; }
        if (tag == "tasks") { ShowOnly(TasksView); PageTitle.Text = localization.Get("tasks"); PageSubtitle.Text = localization.Get("tasksSubtitle"); if (!workspaceLoaded) RefreshWorkspace(); return; }
        if (tag == "results") { ShowOnly(ResultsView); PageTitle.Text = localization.Get("results"); PageSubtitle.Text = localization.Get("resultsSubtitle"); if (!workspaceLoaded) RefreshWorkspace(); return; }
        if (tag == "settings") { ShowOnly(SettingsView); PageTitle.Text = localization.Get("settings"); PageSubtitle.Text = localization.Get("settingsSubtitle"); return; }
        if (tag == "about") { ShowOnly(AboutView); PageTitle.Text = localization.Get("about"); PageSubtitle.Text = localization.Get("aboutSubtitle"); return; }
        if (tag == "models") { ShowOnly(ModelsView); PageTitle.Text = localization.Get("models"); PageSubtitle.Text = localization.Get("modelsSubtitle"); RefreshModels(force: false); return; }
        if (tag == "maintenance") { ShowOnly(MaintenanceView); PageTitle.Text = localization.Get("maintenance"); PageSubtitle.Text = localization.Get("maintenanceSubtitle"); _ = RunHealthScanAsync(); return; }
        if (tag is "separation" or "transcription" or "subtitles") { ConfigureUtility(tag); ShowOnly(UtilityScrollViewer); return; }
        ConfigureStudio(tag); ShowOnly(StudioView);
    }

    private void ConfigureStudio(string tag)
    {
        PageTitle.Text = localization.Get(tag);
        PageSubtitle.Text = localization.Translate("从灵感到成品，一站完成生成、编辑与导出。");
        var options = catalog.Definitions.Where(x => x.Feature == tag && x.IsRunnable).ToList();
        var pickerChanged = ModelPicker.Items.Count != options.Count
            || options.Where((m, i) => (ModelPicker.Items[i] as ComboBoxItem)?.Tag as string != m.Id).Any();
        refreshingPickerText = true;
        try
        {
            if (pickerChanged)
            {
                ModelPicker.Items.Clear();
                foreach (var model in options) ModelPicker.Items.Add(new ComboBoxItem { Content = catalog.DisplayName(model), Tag = model.Id });
                if (ModelPicker.Items.Count > 0) ModelPicker.SelectedIndex = 0;
            }
            if (connectedWorkbench is { } connectedCheck && connectedCheck.Feature == tag && backend.WorkbenchProcessId(tag) == connectedCheck.Pid)
                SelectTag(ModelPicker, connectedCheck.Model);
        }
        finally { refreshingPickerText = false; }
        if (options.Count == 0)
        {
            CurrentModelName.Text = "—";
            CurrentModelState.Text = localization.Translate("等待安装");
        }
        else UpdateSelectedModelState();
        Workbench.Visibility = Visibility.Collapsed; StudioEmpty.Visibility = Visibility.Visible;
        EmptyTitle.Text = localization.Translate("开启你的下一次创作");
        EmptyBody.Text = localization.Translate("选择创作引擎，即刻在 Aurora 中开始。所有处理均在本机完成。");
        WorkbenchInfo.IsOpen = false;
        if (connectedWorkbench is { } connected && connected.Feature == tag && backend.WorkbenchProcessId(tag) == connected.Pid)
        {
            Workbench.Visibility = Visibility.Visible;
            StudioEmpty.Visibility = Visibility.Collapsed;
            _ = LocalizeWorkbenchAsync();
            SetStatus("已连接 " + CurrentModelName.Text);
        }
        else
        {
            studioInspectorCollapsed = StudioView.ActualWidth is > 0 and < 1050;
            ApplyStudioInspectorState();
        }
    }

    private void ConfigureUtility(string tag)
    {
        restoringUtilityDraft = true;
        try
        {
        PageTitle.Text = localization.Get(tag);
        var copy = tag switch
        {
            "separation" => ("从混音中分离人声、鼓、贝斯等独立音轨。", "新建分轨任务", "选择音频或视频素材，Aurora 会在本机生成六轨分离结果。", "支持 WAV、FLAC、MP3、M4A、MP4 等常见格式", "输出为可继续混音的独立 WAV 音轨。", "\uE9E9"),
            "transcription" => ("将演奏音频转换为可继续编辑的 MIDI 乐谱。", "新建扒谱任务", "选择演奏录音并匹配识别引擎，生成可继续编曲的 MIDI 文件。", "建议使用人声较少、乐器清晰的音频素材", "处理结果会保存为标准 MIDI 文件。", "\uE70F"),
            _ => ("从视频中识别语音，生成带时间轴的字幕文件。", "新建字幕任务", "选择视频素材，Aurora 会在本机完成语音识别与字幕生成。", "支持常见视频格式，清晰人声能获得更好的识别效果", "处理结果会保存到视频字幕成品目录。", "\uE8BA")
        };
        PageSubtitle.Text = localization.Translate(copy.Item1);
        UtilityTitle.Text = localization.Translate(copy.Item2);
        UtilityDescription.Text = localization.Translate(copy.Item3);
        UtilityInputHint.Text = localization.Translate(copy.Item4);
        UtilityOutputHint.Text = localization.Translate(copy.Item5);
        PrepareScoreButton.Visibility = tag == "transcription" ? Visibility.Visible : Visibility.Collapsed;
        UtilityFeatureIcon.Glyph = copy.Item6;
        InputPathBox.Text = string.Empty;
        utilitySources.Clear();
        MediaPreview.Source = null;
        MediaPreview.Visibility = Visibility.Collapsed;
        inputInspection?.Cancel();
        InputMetadataText.Text = "";
        PreviewEmpty.Visibility = Visibility.Visible;
        UtilityInfo.IsOpen = false;
        UtilityStatusText.Text = localization.Translate("等待添加素材");
        UtilityOutputPathText.Text = settings.Current.OutputRoot;
        ClearActivityHistory();
        AppendUtilityLog("工作区已准备，可以添加素材。");
        UtilityModelPicker.Items.Clear();
        foreach (var model in catalog.Definitions.Where(x => x.Feature == tag && x.IsRunnable)) UtilityModelPicker.Items.Add(new ComboBoxItem { Content = catalog.DisplayName(model), Tag = model.Id });
        if (UtilityModelPicker.Items.Count > 0) UtilityModelPicker.SelectedIndex = 0;
        UtilityTrackModePicker.Visibility = tag == "separation" ? Visibility.Visible : Visibility.Collapsed;
        UtilityTrackModePicker.SelectedIndex = 0;
        SourceLanguagePicker.Visibility = tag == "subtitles" ? Visibility.Visible : Visibility.Collapsed;
        SourceLanguagePicker.SelectedIndex = 0;
        UtilityPresetPicker.SelectedIndex = 1;
        ApplyUtilityPreset();
        RestoreUtilityDraft(tag);
        ApplyUtilityLayout(UtilityMainPanel.ActualWidth);
        UpdateUtilityRunState();
        RefreshLastUtilityOutputPanel();
        }
        finally { restoringUtilityDraft = false; }
    }

    private void SelectNavigation(string tag)
    {
        var target = Shell.MenuItems.Concat(Shell.FooterMenuItems)
            .OfType<NavigationViewItem>()
            .FirstOrDefault(x => (x.Tag as string) == tag);
        if (target is not null) Shell.SelectedItem = target;
    }
    private void ClearUtilityLogButton_Click(object sender, RoutedEventArgs e) { ClearActivityHistory(); AppendUtilityLog("活动记录已清空。"); }
    private async Task CancelSilentModelCheckAsync()
    {
        var check = silentModelCheck;
        silentModelCheckCancellation?.Cancel();
        if (check is not null) await check;
    }

    private async Task<bool> TryBeginMaintenanceAsync()
    {
        await CancelSilentModelCheckAsync();
        return updateFlow.TryBegin();
    }

    private async Task CheckModelsSilentlyAsync()
    {
        if (modelBatchUpdating || !updateFlow.TryBegin()) return;
        using var cancellation = new CancellationTokenSource();
        silentModelCheckCancellation = cancellation;
        try
        {
            var results = await modelUpdater.CheckAllAsync(null, cancellation.Token);
            cancellation.Token.ThrowIfCancellationRequested();
            modelUpdateChecks.Clear();
            foreach (var result in results) modelUpdateChecks[result.Key] = result.Value;
            RefreshModels();
        }
        catch { }
        finally { silentModelCheckCancellation = null; updateFlow.End(); }
    }
    private void ShowUtility(bool success, string message) { UtilityInfo.Severity = success ? InfoBarSeverity.Success : InfoBarSeverity.Error; UtilityInfo.Message = localization.Translate(message); UtilityInfo.IsOpen = true; SetStatus(message); }
    private void SetStatus(string value) { var translated = localization.Translate(value); FooterStatus.Text = translated; TaskStatusText.Text = translated; }

    private async Task RunUiActionAsync(Func<Task> action)
    {
        try { await action(); }
        catch (OperationCanceledException) { }
        catch (Exception ex) { if (IsLoaded) SetStatus(localization.Translate(ex.Message)); }
    }
    private static string FormatBackendStatus(string value)
    {
        if (value.Equals("released", StringComparison.OrdinalIgnoreCase)) return "创作引擎已结束，显存已释放。";
        if (value.StartsWith("loading:", StringComparison.OrdinalIgnoreCase)) return value[8..] + "…";
        if (value.StartsWith("running:", StringComparison.OrdinalIgnoreCase)) return "正在处理：" + value[8..];
        if (value.StartsWith("completed:", StringComparison.OrdinalIgnoreCase)) return "任务已完成。";
        if (value.StartsWith("failed:", StringComparison.OrdinalIgnoreCase)) return "任务失败：" + value[7..];
        return value;
    }

    private readonly HashSet<UIElement> localizedViews = [];

    private void LocalizeAfterLayout(UIElement target)
    {
        if (target is not FrameworkElement element) return;
        EventHandler<object> handler = null!;
        handler = (_, _) =>
        {
            element.LayoutUpdated -= handler;
            LocalizeTree(element);
        };
        element.LayoutUpdated += handler;
    }

    private void ClearMediaPreview()
    {
        if (MediaPreview is null) return;
        try { if (MediaPreview.MediaPlayer?.PlaybackSession.CanPause == true) MediaPreview.MediaPlayer.Pause(); } catch { }
        var previous = MediaPreview.Source as MediaSource;
        MediaPreview.Source = null;
        previous?.Dispose();
        MediaPreview.Visibility = Visibility.Collapsed;
        if (PreviewEmpty is not null) PreviewEmpty.Visibility = Visibility.Visible;
    }

    private readonly UISettings uiSettings = new();
    private bool studioInspectorCollapsed;
    private bool studioWasNarrow;

    private void Shortcut_Invoked(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        if (dialogGate.CurrentCount == 0
            || (XamlRoot is not null && VisualTreeHelper.GetOpenPopupsForXamlRoot(XamlRoot).Any(p => p.Child is ContentDialog)))
            return;
        var tag = sender.Key switch
        {
            VirtualKey.Number0 => "home",
            VirtualKey.Number1 => "music",
            VirtualKey.Number2 => "voice",
            VirtualKey.Number3 => "singing",
            VirtualKey.Number4 => "separation",
            VirtualKey.Number5 => "transcription",
            VirtualKey.Number6 => "subtitles",
            VirtualKey.M => "models",
            VirtualKey.R => "results",
            VirtualKey.T => "tasks",
            _ => null
        };
        if (tag is null) return;
        SelectNavigation(tag);
        args.Handled = true;
    }

    private void HomeView_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (HomeHeroTopGrid is null || HomeColumnsGrid is null) return;
        var stackHero = e.NewSize.Width < 860;
        HomeHeroActionsColumn.Width = stackHero ? new GridLength(0) : GridLength.Auto;
        Grid.SetColumnSpan(HomeHeroTextStack, stackHero ? 2 : 1);
        Grid.SetColumn(HomeHeroActionsStack, stackHero ? 0 : 1);
        Grid.SetRow(HomeHeroActionsStack, stackHero ? 1 : 0);
        Grid.SetColumnSpan(HomeHeroActionsStack, stackHero ? 2 : 1);

        var stackCols = e.NewSize.Width < 900;
        HomeLeftColumn.Width = stackCols ? new GridLength(1, GridUnitType.Star) : new GridLength(7, GridUnitType.Star);
        HomeRightColumn.Width = stackCols ? new GridLength(0) : new GridLength(5, GridUnitType.Star);
        Grid.SetColumnSpan(HomeLedgerCard, stackCols ? 2 : 1);
        Grid.SetColumn(HomeRightStack, stackCols ? 0 : 1);
        Grid.SetRow(HomeRightStack, stackCols ? 1 : 0);
        Grid.SetColumnSpan(HomeRightStack, stackCols ? 2 : 1);
    }

    private void ToggleStudioInspectorButton_Click(object sender, RoutedEventArgs e)
    {
        studioInspectorCollapsed = !studioInspectorCollapsed;
        ApplyStudioInspectorState();
    }

    private void ApplyStudioInspectorState()
    {
        if (StudioSideColumn is null || StudioSidePanel is null) return;
        var tooNarrowForSplit = StudioView.ActualWidth is > 0 and < 760;
        var hide = studioInspectorCollapsed || tooNarrowForSplit;
        StudioSideColumn.Width = new GridLength(hide ? 0 : 280);
        StudioSidePanel.Visibility = hide ? Visibility.Collapsed : Visibility.Visible;
        if (ToggleStudioInspectorButton is not null)
            ToggleStudioInspectorButton.Visibility = tooNarrowForSplit ? Visibility.Collapsed : Visibility.Visible;
    }

    private void AnimateViewEntrance(UIElement target)
    {
        if (!uiSettings.AnimationsEnabled) return;
        try
        {
            ElementCompositionPreview.SetIsTranslationEnabled(target, true);
            var visual = ElementCompositionPreview.GetElementVisual(target);
            var compositor = visual.Compositor;
            var easeOut = compositor.CreateCubicBezierEasingFunction(new Vector2(0.23f, 1.0f), new Vector2(0.32f, 1.0f));
            var duration = TimeSpan.FromMilliseconds(140);

            var opacity = compositor.CreateScalarKeyFrameAnimation();
            opacity.InsertKeyFrame(0f, 0f);
            opacity.InsertKeyFrame(1f, 1f, easeOut);
            opacity.Duration = duration;

            var translation = compositor.CreateVector3KeyFrameAnimation();
            translation.InsertKeyFrame(0f, new Vector3(0f, 6f, 0f));
            translation.InsertKeyFrame(1f, Vector3.Zero, easeOut);
            translation.Duration = duration;

            visual.StartAnimation(nameof(visual.Opacity), opacity);
            visual.StartAnimation("Translation", translation);
        }
        catch { }
    }

    private void ShowOnly(UIElement target)
    {
        if (target != UtilityScrollViewer) ClearMediaPreview();
        foreach (var value in new UIElement[] { HomeView, StudioView, UtilityScrollViewer, ModelsView, TasksView, ResultsView, MaintenanceView, SettingsView, AboutView })
            value.Visibility = value == target ? Visibility.Visible : Visibility.Collapsed;
        AnimateViewEntrance(target);
        if (localizedViews.Add(target))
        {
            LocalizeTree(target);
            DispatcherQueue.TryEnqueue(() => LocalizeTree(target));
            LocalizeAfterLayout(target);
        }
    }
    private void TrackSecondaryWindow(Window window)
    {
        secondaryWindows.Add(window);
        window.Closed += (_, _) => secondaryWindows.Remove(window);
    }

    public async Task ShutdownAsync()
    {
        SaveUtilityDraft();
        ClearMediaPreview();
        resultImportDebounceTimer?.Stop();
        activityWatcher?.Dispose();
        resultWatcher?.Dispose();
        inputInspection?.Cancel();
        healthScanCancellation?.Cancel();
        healthScanCancellation?.Dispose();
        silentModelCheckCancellation?.Cancel();
        modelCheckCancellation?.Cancel();
        modelInstallCancellation?.Cancel();
        foreach (var child in secondaryWindows.ToArray())
        {
            try { child.Close(); } catch { }
        }
        secondaryWindows.Clear();
        try { Workbench.Close(); } catch { }
        if (silentModelCheck is { } checkTask)
        {
            try { await checkTask.WaitAsync(TimeSpan.FromSeconds(3)); } catch { }
        }
        await CancelUtilitiesAndStopEnginesAsync();
    }

    private async Task<OperationResult> RunAndRecordUtilityAsync(AuroraTaskRecord job, bool retry = false)
    {
        Task<OperationResult> Execute(IProgress<TaskExecutionProgress> progress, CancellationToken token) =>
            backend.RunUtilityAsync(job.Feature, job.InputPath, job.ModelId, job.SourceLanguage, progress, token, job.TrackMode);
        async Task<OperationResult> Run()
        {
            var result = await (retry ? taskQueue.RetryAsync(job, Execute) : taskQueue.RunAsync(job, Execute));
            var completed = await projects.CompleteTaskAsync(job.ProjectId, job);
            if (!completed && result.Success)
            {
                var recovered = await projects.CreateAsync(job.Feature, job.InputPath, job.ModelId);
                if (!taskQueue.RebindProject(job, recovered.Id))
                    result = result with { Message = result.Message + "\n" + (taskQueue.StorageWarning ?? "任务记录暂时无法保存。") };
                await projects.AddTaskAsync(recovered, job);
                await projects.CompleteTaskAsync(recovered.Id, job);
            }
            if (result.Success) catalog.RecordSuccessfulRun(job.ModelId, job.Device);
            DispatcherQueue.TryEnqueue(RefreshWorkspace);
            return result;
        }
        var operation = Run();
        utilityOperations.Add(operation);
        try { return await operation; }
        finally { utilityOperations.Remove(operation); }
    }

    private async Task CancelUtilitiesAndStopEnginesAsync()
    {
        var batch = utilityBatchCancellation?.CancelAsync() ?? Task.CompletedTask;
        workbenchStartupCancellation?.Cancel();
        var queued = taskQueue.CancelAllAsync();
        // Cancellation callbacks alone do not mean the worker has released its Process.
        try { await Task.WhenAll(utilityOperations.Append(batch).Append(queued).ToArray()); }
        finally { backend.StopAll(); }
    }
}
