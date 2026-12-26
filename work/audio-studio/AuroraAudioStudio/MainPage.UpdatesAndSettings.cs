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
using Microsoft.Web.WebView2.Core;
using Microsoft.UI.Xaml.Media;
using Microsoft.Windows.Storage.Pickers;

namespace AuroraAudioStudio;

public sealed partial class MainPage
{
    private void FeedbackButton_Click(object sender, RoutedEventArgs e)
    {
        try { Process.Start(new ProcessStartInfo("https://github.com/swy2018/Aurora-Audio-Studio/issues/new/choose") { UseShellExecute = true }); }
        catch (Exception ex) { SetStatus(localization.Translate(ex.Message)); }
    }

    private async void ReleaseNotesButton_Click(object sender, RoutedEventArgs e) => await RunUiActionAsync(async () =>
    {
        var current = CurrentDisplayVersion();
        var notes = ReleaseNotesCatalog.CurrentAndRecent(current, settings.EffectiveLanguage());
        var content = new StackPanel { Spacing = 18, MaxWidth = 460 };
        var dark = ActualTheme == ElementTheme.Dark;
        var mutedBrush = PageSubtitle?.Foreground ?? new SolidColorBrush(dark ? Windows.UI.Color.FromArgb(255, 147, 169, 160) : Windows.UI.Color.FromArgb(255, 80, 99, 90));
        var badgeBg = LocalModeBadge?.Background ?? new SolidColorBrush(dark ? Windows.UI.Color.FromArgb(255, 27, 55, 46) : Windows.UI.Color.FromArgb(255, 226, 241, 234));
        var badgeFg = ModeLabel?.Foreground ?? new SolidColorBrush(dark ? Windows.UI.Color.FromArgb(255, 76, 201, 161) : Windows.UI.Color.FromArgb(255, 20, 91, 71));
        foreach (var note in notes)
        {
            var heading = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
            heading.Children.Add(new TextBlock { Text = $"Aurora {note.Version}", FontSize = 18, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold });
            heading.Children.Add(new TextBlock { Text = note.Date, VerticalAlignment = VerticalAlignment.Center, Foreground = mutedBrush });
            if (note.IsCurrent)
            {
                heading.Children.Add(new Border
                {
                    Padding = new Thickness(8, 3, 8, 3),
                    CornerRadius = new CornerRadius(7),
                    Background = badgeBg,
                    Child = new TextBlock { Text = localization.Get("currentVersion"), FontSize = 11, Foreground = badgeFg }
                });
            }
            content.Children.Add(new StackPanel
            {
                Spacing = 9,
                Children = { heading, new TextBlock { Text = note.Body, TextWrapping = TextWrapping.Wrap, LineHeight = 24 } }
            });
        }

        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = localization.Get("releaseNotesTitle"),
            CloseButtonText = localization.Get("close"),
            Content = new ScrollViewer { MaxHeight = 560, Content = content, VerticalScrollBarVisibility = ScrollBarVisibility.Auto }
        };
        await ShowDialogAsync(dialog);
    });

    private async Task RunAppUpdateFlowAsync(bool showCurrent, bool rollback = false)
    {
        if (modelBatchUpdating || !await TryBeginMaintenanceAsync())
        {
            if (showCurrent) ShowUpdateInfo(InfoBarSeverity.Informational, localization.Get("updateAlreadyRunning"));
            return;
        }

        var handingOff = false;
        AppUpdateButton.IsEnabled = false;
        AppRollbackButton.IsEnabled = false;
        try
        {
            SetStatus(localization.Get("updateChecking"));
            ResetGlobalUpdate();
            ShowGlobalUpdate(0, localization.Get("updateChecking"), true);
            var update = await updater.CheckAsync(rollback: rollback);
            if (!update.UpdateAvailable)
            {
                HideGlobalUpdate();
                SetStatus(localization.Get("ready"));
                if (showCurrent) ShowUpdateInfo(update.CheckSucceeded ? InfoBarSeverity.Success : InfoBarSeverity.Error, update.Message);
                return;
            }

            UpdateInfo.Severity = update.InstallerUrl is null || update.ChecksumUrl is null ? InfoBarSeverity.Warning : InfoBarSeverity.Informational;
            UpdateInfo.Message = localization.Format("updateFound", update.LatestVersion, update.Message);
            UpdateInfo.IsOpen = true;
            HideGlobalUpdate();
            if (update.InstallerUrl is null || update.ChecksumUrl is null) return;

            var dialog = new ContentDialog
            {
                XamlRoot = XamlRoot,
                Title = localization.Get(rollback ? "rollbackApp" : "updateDialogTitle"),
                Content = localization.Format(rollback ? "rollbackDialogBody" : "updateDialogBody", update.CurrentVersion, update.LatestVersion)
                    + (UpdateFlowGuard.SupportsSafeRestart(update.LatestVersion) ? "" : "\n\n" + localization.Get("legacyRestartHint")),
                PrimaryButtonText = localization.Get(rollback ? "rollbackInstall" : "updateInstall"),
                CloseButtonText = localization.Get("later")
            };
            if (await ShowDialogAsync(dialog) != ContentDialogResult.Primary) return;

            if (backend.HasActiveOperations || taskQueue.Items.Any(t => t.CanCancel))
            {
                ShowUpdateInfo(InfoBarSeverity.Warning, localization.Get("appInstallBusy"));
                return;
            }
            using var progress = new OperationProgress<AppUpdateProgress>(value => ShowGlobalUpdate(value.Percentage, value.Message, value.IsIndeterminate), action => DispatcherQueue.TryEnqueue(() => action()));
            var result = await updater.DownloadAndInstallAsync(update, progress,
                canInstall: () => !backend.HasActiveOperations && !taskQueue.Items.Any(t => t.CanCancel));
            progress.Dispose();
            ShowUpdateInfo(result.Success ? InfoBarSeverity.Success : InfoBarSeverity.Error, result.Message);
            if (!result.Success)
            {
                HideGlobalUpdate();
                return;
            }

            handingOff = true;
            ShowGlobalUpdate(100, localization.Get("updateInstallerHandoff"));
            await Task.Delay(500);
            App.MainWindow?.SaveWindowState();
            try { await ShutdownAsync(); } catch { }
            (Application.Current as App)?.ReleaseSingleInstance();
            Application.Current.Exit();
        }
        catch (Exception ex)
        {
            HideGlobalUpdate();
            ShowUpdateInfo(InfoBarSeverity.Error, localization.Format("updateInstallFailed", ex.Message));
        }
        finally
        {
            updateFlow.End();
            if (!handingOff)
            {
                HideGlobalUpdate();
                AppUpdateButton.IsEnabled = true;
                AppRollbackButton.IsEnabled = true;
                SetStatus(localization.Get("ready"));
            }
        }
    }

    private async Task<ContentDialogResult> ShowDialogAsync(ContentDialog dialog)
    {
        await dialogGate.WaitAsync();
        try
        {
            dialog.RequestedTheme = ActualTheme;
            if (dialog.Title is string title) dialog.Title = localization.Translate(title);
            dialog.PrimaryButtonText = localization.Translate(dialog.PrimaryButtonText);
            dialog.SecondaryButtonText = localization.Translate(dialog.SecondaryButtonText);
            dialog.CloseButtonText = localization.Translate(dialog.CloseButtonText);
            if (dialog.Content is string text) dialog.Content = localization.Translate(text);
            else if (dialog.Content is UIElement element) LocalizeDialogContent(element);
            return await dialog.ShowAsync();
        }
        finally { dialogGate.Release(); }
    }

    private void LocalizeDialogContent(UIElement element)
    {
        // Walk only the dialog content we constructed, never a control's visual template.
        if (element is TextBlock text) text.Text = localization.Translate(text.Text);
        else if (element is InfoBar info) { info.Title = localization.Translate(info.Title); info.Message = localization.Translate(info.Message); }
        else if (element is Panel panel) foreach (var child in panel.Children) LocalizeDialogContent(child);
        else if (element is Border border && border.Child is { } child) LocalizeDialogContent(child);
        else if (element is ScrollViewer scroll && scroll.Content is UIElement content) LocalizeDialogContent(content);
    }

    private async Task<OperationResult> RunModelInstallAsync(ModelDefinition model, bool fromBatch = false, ModelRepairPlan? repairPlan = null, bool maintenanceAcquired = false)
    {
        if (!maintenanceAcquired && ((modelBatchUpdating && !fromBatch) || !await TryBeginMaintenanceAsync()))
            return new OperationResult(false, "已有维护操作正在进行，请等待完成或取消后再试。");
        using var cancellation = new CancellationTokenSource();
        modelInstallCancellation = cancellation;
        try
        {
            ResetGlobalUpdate();
            using var progress = new OperationProgress<ModelInstallProgress>(value =>
            {
                if (!string.IsNullOrWhiteSpace(value.LogLine))
                {
                    modelInstallLog.Enqueue(value.LogLine);
                    while (modelInstallLog.Count > 20) modelInstallLog.Dequeue();
                    UpdateLogText.Text = string.Join(Environment.NewLine, modelInstallLog);
                    UpdateLogExpander.Visibility = Visibility.Visible;
                    UpdateActivityText.Text = value.LogLine;
                    return;
                }
                var displayProgress = value with { Stage = localization.Translate(value.Stage) };
                ShowGlobalUpdate(value.Percentage ?? 0, $"{catalog.DisplayName(model)} · {displayProgress.Detail}", value.Percentage is null, true);
            }, action => DispatcherQueue.TryEnqueue(() => action()), cancellation.Token);
            ShowGlobalUpdate(0, $"正在准备 {model.Name}", true, true);
            var result = repairPlan is null
                ? await modelUpdater.UpdateAsync(model, progress, cancellation.Token)
                : await modelUpdater.RepairAsync(model, repairPlan, progress, cancellation.Token);
            return result;
        }
        catch (OperationCanceledException)
        {
            return new OperationResult(false, "模型安装已暂停。已下载的临时文件会保留，下次可继续。", "canceled");
        }
        catch (Exception ex)
        {
            return new OperationResult(false, "模型安装未完成：" + ex.Message);
        }
        finally
        {
            if (ReferenceEquals(modelInstallCancellation, cancellation)) modelInstallCancellation = null;
            HideGlobalUpdate();
            updateFlow.End();
        }
    }

    private void OpenModelLogsButton_Click(object sender, RoutedEventArgs e) => backend.OpenFolder(settings.LogsRoot);

    private void ResetGlobalUpdate()
    {
        modelInstallLog.Clear();
        UpdateLogText.Text = "";
        UpdateActivityText.Text = "";
        UpdateLogExpander.IsExpanded = false;
        UpdateLogExpander.Visibility = Visibility.Collapsed;
    }

    private void ShowGlobalUpdate(double percentage, string message, bool isIndeterminate = false, bool canCancel = false)
    {
        GlobalUpdatePanel.Visibility = Visibility.Visible;
        UpdateStageText.Text = localization.Translate(message);
        UpdateActivityText.Text = isIndeterminate ? localization.Translate("正在执行，请稍候…") : localization.Format("percentCompleted", Math.Round(percentage));
        UpdateProgress.IsIndeterminate = isIndeterminate;
        UpdateProgress.Value = Math.Clamp(percentage, 0, 100);
        UpdatePercentText.Text = isIndeterminate ? "…" : $"{Math.Round(UpdateProgress.Value):0}%";
        CancelGlobalOperationButton.Visibility = canCancel ? Visibility.Visible : Visibility.Collapsed;
        if (canCancel) CancelGlobalOperationButton.IsEnabled = true;
    }

    private void HideGlobalUpdate()
    {
        UpdateProgress.IsIndeterminate = false;
        CancelGlobalOperationButton.Visibility = Visibility.Collapsed;
        CancelGlobalOperationButton.IsEnabled = true;
        GlobalUpdatePanel.Visibility = Visibility.Collapsed;
        ResetGlobalUpdate();
    }

    private void CancelGlobalOperationButton_Click(object sender, RoutedEventArgs e)
    {
        CancelGlobalOperationButton.IsEnabled = false;
        UpdateStageText.Text = localization.Translate("正在安全停止当前操作…");
        if (modelInstallCancellation is not null) modelInstallCancellation.Cancel();
        else modelCheckCancellation?.Cancel();
    }

    private void ShowUpdateInfo(InfoBarSeverity severity, string message)
    {
        UpdateInfo.Severity = severity;
        UpdateInfo.Message = localization.Translate(message);
        UpdateInfo.IsOpen = true;
    }

    private void SaveSettingsButton_Click(object sender, RoutedEventArgs e)
    {
        SettingsSaveError.IsOpen = false;
        if ((utilitySubmissionBusy || backend.HasActiveOperations || workbenchStartupCancellation is not null
             || updateFlow.IsRunning || modelBatchUpdating || taskQueue.HasPendingOperations || taskQueue.Items.Any(x => x.CanCancel)) &&
            (ModelRootBox.Text.Trim() != settings.Current.LocalAiRoot || OutputRootBox.Text.Trim() != settings.Current.OutputRoot || ProjectsRootBox.Text.Trim() != settings.Current.ProjectsRoot))
        {
            SetStatus("请先结束运行中的任务与引擎，再更改保存目录。"); SettingsSaveError.Message = FooterStatus.Text; SettingsSaveError.IsOpen = true; return;
        }
        var candidate = new AppSettings
        {
            Language = (LanguagePicker.SelectedItem as ComboBoxItem)?.Tag as string ?? "auto",
            Theme = (ThemePicker.SelectedItem as ComboBoxItem)?.Tag as string ?? "light",
            LocalAiRoot = ModelRootBox.Text.Trim(), OutputRoot = OutputRootBox.Text.Trim(), ProjectsRoot = ProjectsRootBox.Text.Trim(),
            AutoCheckAppUpdates = AppAutoUpdateToggle.IsOn, LastAppUpdateCheckDate = settings.Current.LastAppUpdateCheckDate,
            AppUpdateChannel = (AppUpdateChannelPicker.SelectedItem as ComboBoxItem)?.Tag as string ?? "stable",
            AutoCheckModelUpdates = ModelAutoUpdateToggle.IsOn, ConfirmLargeModelDownloads = ConfirmLargeToggle.IsOn,
            AutoReleaseVram = settings.Current.AutoReleaseVram, SafeMode = settings.Current.SafeMode, TaskHistoryLimit = settings.Current.TaskHistoryLimit
        };
        if (candidate.AppUpdateChannel != settings.Current.AppUpdateChannel) candidate.LastAppUpdateCheckDate = null;
        var rootChanged = !string.Equals(candidate.LocalAiRoot, settings.Current.LocalAiRoot, StringComparison.OrdinalIgnoreCase);
        if (!settings.TrySave(candidate, out var error)) { SetStatus(error); SettingsSaveError.Message = FooterStatus.Text; SettingsSaveError.IsOpen = true; return; }
        if (rootChanged)
        {
            modelUpdateChecks.Clear();
            cachedModelStates = null;
        }
        UtilityOutputPathText.Text = settings.Current.OutputRoot;
        ApplyTheme(); ApplyLocalization(); RefreshModels(); RefreshWorkspace(); SetStatus(localization.Translate("设置已保存。"));
    }

    private void LanguagePicker_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!IsLoaded || refreshingPickerText || LanguagePicker.SelectedItem is not ComboBoxItem { Tag: string language } || language == settings.Current.Language) return;
        LanguagePicker.IsDropDownOpen = false;
        if (!settings.TrySetLanguage(language, out var error))
        {
            SelectTag(LanguagePicker, settings.Current.Language);
            SetStatus(error);
            return;
        }
        ApplyLocalization();
        RefreshModels();
        RefreshWorkspace();
        SetStatus(localization.Get("languageChanged"));
    }

    private async void BrowseSettingsFolderButton_Click(object sender, RoutedEventArgs e) => await RunUiActionAsync(async () =>
    {
        var picker = new FolderPicker(App.MainWindow.AppWindow.Id) { SuggestedStartLocation = PickerLocationId.ComputerFolder };
        var folder = await picker.PickSingleFolderAsync();
        if (folder is null || (sender as Button)?.Tag is not string target) return;
        if (target == "models") ModelRootBox.Text = folder.Path;
        else if (target == "output") OutputRootBox.Text = folder.Path;
        else ProjectsRootBox.Text = folder.Path;
    });

    private void ApplySettingsToControls()
    {
        SelectTag(LanguagePicker, settings.Current.Language); SelectTag(ThemePicker, settings.Current.Theme);
        ModelRootBox.Text = settings.Current.LocalAiRoot; OutputRootBox.Text = settings.Current.OutputRoot; ProjectsRootBox.Text = settings.Current.ProjectsRoot;
        AppAutoUpdateToggle.IsOn = settings.Current.AutoCheckAppUpdates; ModelAutoUpdateToggle.IsOn = settings.Current.AutoCheckModelUpdates; ConfirmLargeToggle.IsOn = settings.Current.ConfirmLargeModelDownloads;
        AppUpdateChannelPicker.SelectedIndex = settings.Current.AppUpdateChannel == "beta" ? 1 : 0;
        AutoReleaseSettingsToggle.IsOn = false; AutoReleaseToggle.IsOn = false; SafeModeToggle.IsOn = settings.Current.SafeMode; ApplyTheme();
    }

    private void RefreshCurrentPageHeading()
    {
        PageTitle.Text = localization.Get(feature);
        PageSubtitle.Text = feature switch
        {
            "home" => localization.Get("homeSubtitle"),
            "tasks" => localization.Get("tasksSubtitle"),
            "results" => localization.Get("resultsSubtitle"),
            "models" => localization.Get("modelsSubtitle"),
            "maintenance" => localization.Get("maintenanceSubtitle"),
            "settings" => localization.Get("settingsSubtitle"),
            "about" => localization.Get("aboutSubtitle"),
            "separation" => localization.Translate("从混音中分离人声、鼓、贝斯等独立音轨。"),
            "transcription" => localization.Translate("将演奏音频转换为可继续编辑的 MIDI 乐谱。"),
            "subtitles" => localization.Translate("从视频中识别语音，生成带时间轴的字幕文件。"),
            _ => localization.Translate("从灵感到成品，一站完成生成、编辑与导出。")
        };
    }

    private void ApplyLocalization()
    {
        Language = settings.EffectiveLanguage();
        Microsoft.Windows.Globalization.ApplicationLanguages.PrimaryLanguageOverride = Language;
        FontFamily = new FontFamily(Language switch { "ja-JP" => "ms-appx:///Assets/Fonts/NotoSansJP.ttf#Noto Sans JP", "zh-CN" => "Microsoft YaHei UI", "zh-TW" => "Microsoft JhengHei UI", _ => "Segoe UI" });
        FontSize = 14;
        PageTitle.FontSize = Language == "ja-JP" ? 21 : 24;
        PageSubtitle.LineHeight = 20;
        PageSubtitle.MaxWidth = Language == "ja-JP" ? 660 : double.PositiveInfinity;
        PageSubtitle.HorizontalAlignment = HorizontalAlignment.Left;
        Shell.OpenPaneLength = Language == "ja-JP" ? 232 : 248;
        HomeItem.Content = localization.Get("home"); TasksItem.Content = localization.Get("tasks"); ResultsItem.Content = localization.Get("results");
        MusicItem.Content = localization.Get("music"); VoiceItem.Content = localization.Get("voice"); SingingItem.Content = localization.Get("singing");
        SeparationItem.Content = localization.Get("separation"); TranscriptionItem.Content = localization.Get("transcription"); SubtitlesItem.Content = localization.Get("subtitles");
        ModelsItem.Content = localization.Get("models"); MaintenanceItem.Content = localization.Get("maintenance"); SettingsItem.Content = localization.Get("settings"); AboutItem.Content = localization.Get("about");
        ModeLabel.Text = localization.Get("ready");
        RefreshCurrentPageHeading();
        var current = CurrentDisplayVersion();
        AboutVersionText.Text = $"{current} · {localization.Get("workbenchLabel")}";
        AboutReleaseSummary.Text = ReleaseNotesCatalog.CurrentAndRecent(current, settings.EffectiveLanguage(), 1).FirstOrDefault()?.Body ?? string.Empty;
        AutomationProperties.SetName(Shell, localization.Get("navigationName"));
        AutomationProperties.SetName(MusicTemplateButton, localization.Translate("创作音乐"));
        AutomationProperties.SetName(VoiceTemplateButton, localization.Translate("制作配音"));
        AutomationProperties.SetName(SingingTemplateButton, localization.Translate("克隆歌声"));
        AutomationProperties.SetName(SeparationTemplateButton, localization.Translate("拆分混音"));
        AutomationProperties.SetName(TranscriptionTemplateButton, localization.Translate("音频转 MIDI"));
        AutomationProperties.SetName(SubtitlesTemplateButton, localization.Translate("生成字幕"));
        AutomationProperties.SetName(WorkbenchProgress, localization.Get("workbenchLoadingAutomation"));
        AutomationProperties.SetName(Workbench, localization.Get("workbenchAutomation"));
        AutomationProperties.SetName(UpdateProgress, localization.Get("updateProgressAutomation"));
        AutomationProperties.SetName(ModelPicker, localization.Translate("创作引擎选择"));
        AutomationProperties.SetName(UtilityModelPicker, localization.Translate("处理引擎选择"));
        AutomationProperties.SetName(ModelFilterPicker, localization.Translate("模型筛选"));
        AutomationProperties.SetName(CancelWorkbenchButton, localization.Translate("取消启动"));
        foreach (var picker in new[] { ModelPicker, UtilityModelPicker })
            foreach (var item in picker.Items.OfType<ComboBoxItem>())
                if (item.Tag is string id && catalog.Find(id) is { } model) item.Content = catalog.DisplayName(model);
        if (ModelPicker.SelectedItem is ComboBoxItem selected) CurrentModelName.Text = selected.Content?.ToString() ?? "";
        if (!utilitySubmissionBusy)
        {
            var runLabel = utilitySources.Count > 1 ? localization.Format("processSources", utilitySources.Count) : localization.Translate("开始处理");
            RunUtilityButton.Content = runLabel;
            StickyRunButton.Content = runLabel;
        }
        localizedViews.Clear();
        LocalizeTree(this);
        if (ResultsSearchBox is not null) ResultsSearchBox.PlaceholderText = localization.Get("resultsSearchPlaceholder");
        refreshingPickerText = true;
        try { ApplyPickerTypography(); }
        finally { refreshingPickerText = false; }
        RenderActivityHistory();
        RefreshPresetHint();
        RefreshStorageWarning();
        ApplyResultsFilter();
        _ = LocalizeWorkbenchAsync();
    }

    private void ApplyPickerTypography()
    {
        // Native picker font setters override the page's inherited Japanese font.
        // https://learn.microsoft.com/windows/apps/develop/ui/controls/item-containers-templates
        Style? itemStyle = null;
        if (Language == "ja-JP")
        {
            itemStyle = new Style(typeof(ComboBoxItem)) { BasedOn = (Style)Application.Current.Resources["DefaultComboBoxItemStyle"] };
            itemStyle.Setters.Add(new Setter(Control.FontFamilyProperty, FontFamily));
            itemStyle.Setters.Add(new Setter(Control.FontSizeProperty, 14d));
            itemStyle.Setters.Add(new Setter(Control.FontWeightProperty, Microsoft.UI.Text.FontWeights.Normal));
            itemStyle.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(12, 8, 12, 8)));
            itemStyle.Setters.Add(new Setter(FrameworkElement.MinHeightProperty, 44d));
            itemStyle.Setters.Add(new Setter(Control.VerticalContentAlignmentProperty, VerticalAlignment.Center));
        }
        foreach (var picker in new[] { ModelPicker, UtilityModelPicker, UtilityTrackModePicker, UtilityPresetPicker,
            SourceLanguagePicker, ModelFilterPicker, ResultsKindPicker, LanguagePicker, ThemePicker, AppUpdateChannelPicker })
        {
            if (itemStyle is not null)
            {
                picker.FontFamily = FontFamily;
                picker.FontSize = 14;
                picker.FontWeight = Microsoft.UI.Text.FontWeights.Normal;
                picker.Padding = new Thickness(12, 8, 0, 8);
                picker.MinHeight = 44;
                picker.VerticalContentAlignment = VerticalAlignment.Center;
                picker.ItemContainerStyle = itemStyle;
            }
            else
            {
                foreach (var property in new[] { Control.FontFamilyProperty, Control.FontSizeProperty, Control.FontWeightProperty,
                    Control.PaddingProperty, FrameworkElement.MinHeightProperty, Control.VerticalContentAlignmentProperty, ItemsControl.ItemContainerStyleProperty })
                    picker.ClearValue(property);
            }
            // Refresh WinUI's cached closed selection text without applying a preset
            // or changing the selected engine, source language, or update channel.
            var selectedIndex = picker.SelectedIndex;
            // Language autonyms do not change; never re-enter its active selection event.
            if (picker != LanguagePicker && selectedIndex >= 0)
            {
                picker.SelectedIndex = -1;
                picker.SelectedIndex = selectedIndex;
            }
        }
    }

    private static string CurrentDisplayVersion()
    {
        return Assembly.GetExecutingAssembly().GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion.Split('+')[0];
    }

    private void LocalizeTree(DependencyObject root)
    {
        LocalizedText.SetLanguage(settings.EffectiveLanguage());
        LocalizedText.Refresh(localization);
    }

    private void ApplyTheme()
    {
        var theme = settings.Current.Theme switch { "dark" => ElementTheme.Dark, "system" => ElementTheme.Default, _ => ElementTheme.Light };
        RequestedTheme = theme;
        if (App.MainWindow?.Content is FrameworkElement rootElement) rootElement.RequestedTheme = theme;
        App.MainWindow?.ApplyTitleBarTheme(ActualTheme == ElementTheme.Dark);
        SyncWorkbenchSurfaceTheme();
    }
    private static void SelectTag(ComboBox box, string tag) { foreach (var value in box.Items.OfType<ComboBoxItem>()) if ((value.Tag as string) == tag) { box.SelectedItem = value; break; } }
    private void ModelPicker_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!refreshingPickerText) UpdateSelectedModelState();
    }

    private void UpdateSelectedModelState()
    {
        if (ModelPicker.SelectedItem is not ComboBoxItem item || item.Tag is not string id || catalog.Find(id) is not { } model) return;
        var state = cachedModelLanguage == settings.EffectiveLanguage() && cachedModelRoot == settings.Current.LocalAiRoot
            ? cachedModelStates?.FirstOrDefault(x => x.Id == model.Id) ?? catalog.GetState(model)
            : catalog.GetState(model);
        var installed = state.Installed;
        CurrentModelName.Text = state.Name;
        CurrentModelState.Text = state.Status;
        OpenWorkbenchButton.Content = localization.Get("openWorkbench");
        OpenWorkbenchButton.Visibility = installed ? Visibility.Visible : Visibility.Collapsed;
        InstallWorkbenchModelButton.Content = localization.Get("installModel");
        InstallWorkbenchModelButton.Visibility = installed ? Visibility.Collapsed : Visibility.Visible;
        OpenWorkbenchButton.IsEnabled = StorageAvailable;
        InstallWorkbenchModelButton.IsEnabled = true;
    }
    private void OpenOutputButton_Click(object sender, RoutedEventArgs e) => backend.OpenFolder(settings.Current.OutputRoot);
    private void OpenModelsButton_Click(object sender, RoutedEventArgs e) => backend.OpenFolder(settings.Current.LocalAiRoot);
    private void ReleaseButton_Click(object sender, RoutedEventArgs e)
    {
        var activeFeature = backend.ActiveWorkbenchFeature
            ?? (feature is "music" or "voice" or "singing" ? feature : null);
        if (activeFeature is null)
        {
            SetStatus("当前无运行中的创作引擎。");
            return;
        }
        var activeModelId = backend.ActiveWorkbenchModel(activeFeature);
        var activeModelName = activeModelId is not null && catalog.Find(activeModelId) is { } def ? catalog.DisplayName(def) : null;
        workbenchStartupCancellation?.Cancel();
        if (backend.WorkbenchProcessId(activeFeature) is int pid) taskQueue.CancelWorkbench(pid, backend.WorkbenchInstanceId(activeFeature));
        backend.StopWorkbench(activeFeature);
        ResetWebViewSurface();
        ResetWorkbenchStartupUi(activeModelName is not null
            ? $"已安全结束 {activeModelName}，显存已释放。"
            : "当前创作引擎已安全结束。");
    }
    private async void DiagnosticsButton_Click(object sender, RoutedEventArgs e) => await RunUiActionAsync(async () =>
    {
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = localization.Get("diagnosticsPreviewTitle"),
            Content = localization.Format("diagnosticsPreviewBody", backend.DiagnosticsLogCount()),
            PrimaryButtonText = localization.Get("diagnosticsExportRedacted"),
            CloseButtonText = localization.Get("later"),
            DefaultButton = ContentDialogButton.Primary
        };
        if (await ShowDialogAsync(dialog) != ContentDialogResult.Primary) return;
        var result = await Task.Run(backend.CreateDiagnostics);
        SetStatus(localization.Get(result.Message) + (result.Path is null ? "" : " " + result.Path));
    });
    private void OpenLogsButton_Click(object sender, RoutedEventArgs e) => backend.OpenFolder(settings.LogsRoot);
    private async void RunHealthScanButton_Click(object sender, RoutedEventArgs e) => await RunUiActionAsync(RunHealthScanAsync);
    private int healthScanVersion;
    private CancellationTokenSource? healthScanCancellation;

    private async Task RunHealthScanAsync()
    {
        var version = ++healthScanVersion;
        healthScanCancellation?.Cancel();
        healthScanCancellation?.Dispose();
        var cancellation = new CancellationTokenSource();
        healthScanCancellation = cancellation;
        var scanTask = Task.Run(maintenance.Scan);
        GpuSummaryText.Text = localization.Translate("正在读取 GPU 信息…");
        var gpuTask = maintenance.GpuSummaryAsync(cancellation.Token);
        var checks = await scanTask;
        if (version != healthScanVersion) return;
        HealthList.ItemsSource = checks;
        string gpuSummary;
        try { gpuSummary = await gpuTask; }
        catch (OperationCanceledException) { return; }
        if (version != healthScanVersion) return;
        GpuSummaryText.Text = gpuSummary;
        SafeModeToggle.IsOn = settings.Current.SafeMode;
        AutoReleaseToggle.IsOn = false;
    }
    private async void SafeModeToggle_Toggled(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded || syncingSafeMode || settings.Current.SafeMode == SafeModeToggle.IsOn) return;
        if (!settings.TrySetSafeMode(SafeModeToggle.IsOn, out var error))
        {
            syncingSafeMode = true;
            try { SafeModeToggle.IsOn = settings.Current.SafeMode; }
            finally { syncingSafeMode = false; }
            SetStatus(error);
            return;
        }
        if (settings.Current.SafeMode)
        {
            SafeModeToggle.IsEnabled = false;
            try { await RunUiActionAsync(CancelUtilitiesAndStopEnginesAsync); }
            finally { SafeModeToggle.IsEnabled = true; }
        }
        UpdateUtilityRunState();
        SetStatus(settings.Current.SafeMode ? "安全模式已启用。" : "安全模式已关闭，创作引擎可以启动。");
    }

}
