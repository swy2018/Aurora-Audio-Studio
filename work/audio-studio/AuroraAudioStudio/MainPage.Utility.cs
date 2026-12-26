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
    private async void BrowseButton_Click(object sender, RoutedEventArgs e) => await RunUiActionAsync(async () =>
    {
        var picker = new FileOpenPicker(App.MainWindow.AppWindow.Id);
        foreach (var extension in MediaInputPolicy.Extensions(feature)) picker.FileTypeFilter.Add(extension);
        var files = await picker.PickMultipleFilesAsync();
        if (files.Count == 0) return;
        var storageFiles = new List<StorageFile>();
        foreach (var file in files)
        {
            try { storageFiles.Add(await StorageFile.GetFileFromPathAsync(file.Path)); }
            catch { }
        }
        await AddSourcesAsync(storageFiles);
    });

    private async Task AddSourcesAsync(IEnumerable<StorageFile> files)
    {
        var added = 0;
        var alreadyAdded = false;
        StorageFile? first = null;
        foreach (var file in files)
        {
            if (!MediaInputPolicy.IsSupported(feature, file.Path)) continue;
            if (utilitySources.Any(x => x.Path.Equals(file.Path, StringComparison.OrdinalIgnoreCase))) { alreadyAdded = true; continue; }
            utilitySources.Add(new MediaSourceItem { Path = file.Path });
            first ??= file;
            added++;
        }
        if (first is not null)
        {
            UtilitySourcesList.SelectedIndex = utilitySources.IndexOf(utilitySources.First(x => x.Path.Equals(first.Path, StringComparison.OrdinalIgnoreCase)));
            InputPathBox.Text = first.Path;
        }
        else if (utilitySources.Count > 0 && string.IsNullOrWhiteSpace(InputPathBox.Text))
            InputPathBox.Text = utilitySources[0].Path;
        UtilityStatusText.Text = utilitySources.Count == 0 ? localization.Translate("等待添加素材") : localization.Format("sourcesAdded", utilitySources.Count);
        UpdateUtilityRunState();
        if (added > 0) AppendUtilityLog("sourcesAddedActivity", added);
        else if (alreadyAdded) SetStatus("所选素材已在列表中，无需重复添加。");
        else ShowUtility(false, "没有可用于当前功能的受支持音频或视频文件。");
    }

    private async Task ShowPreviewAsync(StorageFile file)
    {
        ClearMediaPreview();
        try
        {
            MediaPreview.Source = MediaSource.CreateFromStorageFile(file);
            MediaPreview.Visibility = Visibility.Visible;
            PreviewEmpty.Visibility = Visibility.Collapsed;
            InputPathBox.Text = file.Path;
        }
        catch
        {
            ClearMediaPreview();
        }
        await InspectSelectedInputAsync(file.Path);
    }

    private async void UtilitySourcesList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (UtilitySourcesList.SelectedItem is not MediaSourceItem item || !File.Exists(item.Path)) return;
        var selectedFeature = feature;
        try
        {
            var file = await StorageFile.GetFileFromPathAsync(item.Path);
            if (feature == selectedFeature && ReferenceEquals(UtilitySourcesList.SelectedItem, item)) await ShowPreviewAsync(file);
        }
        catch { }
    }

    private void UtilitySourcesList_KeyDown(object sender, Microsoft.UI.Xaml.Input.KeyRoutedEventArgs e)
    {
        if (e.Key is not (Windows.System.VirtualKey.Delete or Windows.System.VirtualKey.Back)) return;
        if (UtilitySourcesList.SelectedItem is not MediaSourceItem item) return;
        e.Handled = true;
        var index = utilitySources.IndexOf(item);
        if (index < 0) return;
        utilitySources.RemoveAt(index);
        if (utilitySources.Count == 0)
        {
            ClearMediaPreview();
            inputInspection?.Cancel();
            InputMetadataText.Text = "";
            InputPathBox.Text = string.Empty;
            UtilityStatusText.Text = localization.Translate("等待添加素材");
        }
        else
        {
            var next = Math.Min(index, utilitySources.Count - 1);
            UtilitySourcesList.SelectedIndex = next;
            InputPathBox.Text = utilitySources[next].Path;
            UtilityStatusText.Text = localization.Format("sourcesAdded", utilitySources.Count);
        }
        UpdateUtilityRunState();
    }

    private void ClearSourcesButton_Click(object sender, RoutedEventArgs e)
    {
        ClearMediaPreview();
        inputInspection?.Cancel();
        InputMetadataText.Text = "";
        utilitySources.Clear();
        InputPathBox.Text = string.Empty;
        PreviewEmpty.Visibility = Visibility.Visible;
        UtilityStatusText.Text = localization.Translate("等待添加素材");
        UpdateUtilityRunState();
        AppendUtilityLog("素材列表已清空。");
    }

    private void UtilityView_DragOver(object sender, DragEventArgs e)
    {
        if (!e.DataView.Contains(StandardDataFormats.StorageItems)) return;
        e.AcceptedOperation = DataPackageOperation.Copy;
        e.DragUIOverride.Caption = localization.Translate("添加到 Aurora 批处理");
    }

    private async void UtilityView_Drop(object sender, DragEventArgs e) => await RunUiActionAsync(async () =>
    {
        if (!e.DataView.Contains(StandardDataFormats.StorageItems)) return;
        var dropFeature = feature;
        var deferral = e.GetDeferral();
        IReadOnlyList<IStorageItem> items;
        try
        {
            items = await e.DataView.GetStorageItemsAsync();
        }
        finally
        {
            deferral.Complete();
        }
        var collected = new List<StorageFile>();
        var folderFilePaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var seenPaths = new HashSet<string>(utilitySources.Select(x => x.Path), StringComparer.OrdinalIgnoreCase);
        var folderBudget = 200;
        foreach (var item in items)
        {
            if (item is StorageFile file)
            {
                if (!string.IsNullOrWhiteSpace(file.Path)) seenPaths.Add(file.Path);
                collected.Add(file);
            }
            else if (item is StorageFolder folder && folderBudget > 0 && !string.IsNullOrWhiteSpace(folder.Path) && Directory.Exists(folder.Path))
            {
                var snapshotSeen = new HashSet<string>(seenPaths, StringComparer.OrdinalIgnoreCase);
                var found = await Task.Run(() => CollectFolderMediaFiles(folder.Path, dropFeature, folderBudget, snapshotSeen));
                folderBudget = Math.Max(0, folderBudget - found.Count);
                foreach (var path in found)
                {
                    if (feature != dropFeature) return;
                    seenPaths.Add(path);
                    try
                    {
                        collected.Add(await StorageFile.GetFileFromPathAsync(path));
                        folderFilePaths.Add(path);
                    }
                    catch { }
                }
            }
        }
        if (feature != dropFeature) return;
        var existingBefore = new HashSet<string>(utilitySources.Select(x => x.Path), StringComparer.OrdinalIgnoreCase);
        await AddSourcesAsync(collected);
        var folderNewlyAdded = utilitySources.Count(x => folderFilePaths.Contains(x.Path) && !existingBefore.Contains(x.Path));
        if (folderNewlyAdded > 0) SetStatus(localization.Format("folderDropLimitHint", folderNewlyAdded));
    });

    private static List<string> CollectFolderMediaFiles(string rootDir, string activeFeature, int limit, HashSet<string> seen)
    {
        var results = new List<string>();
        if (limit <= 0 || !Directory.Exists(rootDir)) return results;
        var queue = new Queue<(string Dir, int Depth)>();
        queue.Enqueue((rootDir, 0));
        while (queue.Count > 0 && results.Count < limit)
        {
            var (dir, depth) = queue.Dequeue();
            string[] files;
            try { files = Directory.GetFiles(dir); }
            catch { continue; }
            Array.Sort(files, StringComparer.OrdinalIgnoreCase);
            foreach (var file in files)
            {
                if (results.Count >= limit) break;
                if (!MediaInputPolicy.IsSupported(activeFeature, file)) continue;
                try { if ((File.GetAttributes(file) & System.IO.FileAttributes.ReparsePoint) != 0) continue; }
                catch { continue; }
                if (seen.Add(file)) results.Add(file);
            }
            if (depth >= 3) continue;
            try
            {
                var subdirs = Directory.GetDirectories(dir);
                Array.Sort(subdirs, StringComparer.OrdinalIgnoreCase);
                foreach (var sub in subdirs)
                {
                    var name = Path.GetFileName(sub);
                    if (string.IsNullOrEmpty(name) || name.StartsWith('.')) continue;
                    try { if ((File.GetAttributes(sub) & System.IO.FileAttributes.ReparsePoint) != 0) continue; }
                    catch { continue; }
                    queue.Enqueue((sub, depth + 1));
                }
            }
            catch { }
        }
        return results;
    }

    private void UtilityModelPicker_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (refreshingPickerText) return;
        if (IsLoaded && !applyingPreset && !restoringUtilityDraft && UtilityPresetPicker is not null) SelectTag(UtilityPresetPicker, "custom");
        if (feature == "separation" && UtilityModelPicker.SelectedItem is ComboBoxItem { Tag: string id } && UtilityTrackModePicker is not null)
        {
            syncingTrackMode = true;
            try { SelectTag(UtilityTrackModePicker, id == "roformer-vocals" ? "two-stem" : "multi-stem"); }
            finally { syncingTrackMode = false; }
        }
        UpdateUtilityRunState();
        RefreshPresetHint();
    }

    private void UpdateUtilityRunState()
    {
        if (RunUtilityButton is null || UtilityModelPicker is null || UtilityProgress is null) return;
        var hasSource = utilitySources.Any(x => File.Exists(x.Path)) || File.Exists(InputPathBox?.Text);
        var modelId = (UtilityModelPicker.SelectedItem as ComboBoxItem)?.Tag as string;
        var model = modelId is not null ? catalog.Find(modelId) : null;
        var cachedInstalled = model is not null
            && cachedModelLanguage == settings.EffectiveLanguage()
            && cachedModelRoot == settings.Current.LocalAiRoot
            ? cachedModelStates?.FirstOrDefault(x => x.Id == model.Id)?.Installed
            : null;
        var ready = model is not null && (cachedInstalled ?? catalog.IsInstalled(model));
        var canSubmit = hasSource && model is { IsRunnable: true } && !settings.Current.SafeMode && !utilitySubmissionBusy && StorageAvailable;
        RunUtilityButton.IsEnabled = canSubmit;
        StickyRunButton.IsEnabled = canSubmit;
        var runLabel = !ready && model is { IsRunnable: true }
            ? localization.Translate("安装并开始处理")
            : utilitySources.Count > 1
                ? localization.Format("processSources", utilitySources.Count)
                : localization.Translate("开始处理");
        RunUtilityButton.Content = runLabel;
        StickyRunButton.Content = runLabel;
        var help = !hasSource ? "请先添加受支持的素材。" : !ready ? "将先自动安装所选引擎，再开始本地处理。" : settings.Current.SafeMode ? "请先关闭安全模式。" : "开始本地处理。";
        AutomationProperties.SetHelpText(RunUtilityButton, localization.Translate(help));
    }

    private readonly Dictionary<string, (string Path, string ProjectId)> lastUtilityOutputs = new(StringComparer.OrdinalIgnoreCase);

    private void RefreshLastUtilityOutputPanel()
    {
        if (UtilityLastOutputPanel is null || UtilityLastOutputName is null || UtilitySendLastToMidiButton is null) return;
        var hasValid = lastUtilityOutputs.TryGetValue(feature, out var entry)
            && !string.IsNullOrWhiteSpace(entry.Path)
            && (File.Exists(entry.Path) || Directory.Exists(entry.Path));
        UtilityLastOutputPanel.Visibility = hasValid ? Visibility.Visible : Visibility.Collapsed;
        if (!hasValid) return;
        UtilityLastOutputName.Text = Path.GetFileName(entry.Path);
        UtilitySendLastToMidiButton.Visibility = feature == "separation" && !string.IsNullOrWhiteSpace(entry.ProjectId)
            ? Visibility.Visible : Visibility.Collapsed;
    }

    private async void UtilityPreviewLastButton_Click(object sender, RoutedEventArgs e) => await RunUiActionAsync(async () =>
    {
        if (!lastUtilityOutputs.TryGetValue(feature, out var entry) || string.IsNullOrWhiteSpace(entry.Path) || (!File.Exists(entry.Path) && !Directory.Exists(entry.Path)))
        {
            SetStatus("成品文件已移动或删除，请检查原保存位置。");
            return;
        }
        if (feature == "separation")
        {
            var stems = StemMixerHtml.DiscoverSiblingStems(entry.Path);
            if (stems.Count >= 2)
            {
                var folder = File.Exists(entry.Path) ? Path.GetDirectoryName(entry.Path) ?? entry.Path : entry.Path;
                await ShowStemMixerWindowAsync(Path.GetFileName(folder), stems);
                return;
            }
        }
        if (File.Exists(entry.Path)) await PreviewArtifactPathAsync(entry.Path);
        else backend.OpenFolder(entry.Path);
    });

    private async void UtilitySendLastToMidiButton_Click(object sender, RoutedEventArgs e) => await RunUiActionAsync(async () =>
    {
        if (!lastUtilityOutputs.TryGetValue(feature, out var entry) || string.IsNullOrWhiteSpace(entry.ProjectId)) return;
        await SendToMidiAsync(projects.TranscriptionSources(entry.ProjectId));
    });

    private void UtilityOpenLastFolderButton_Click(object sender, RoutedEventArgs e)
    {
        if (!lastUtilityOutputs.TryGetValue(feature, out var entry) || string.IsNullOrWhiteSpace(entry.Path) || (!File.Exists(entry.Path) && !Directory.Exists(entry.Path)))
        {
            SetStatus("成品文件已移动或删除，请检查原保存位置。");
            return;
        }
        var folder = File.Exists(entry.Path) ? Path.GetDirectoryName(entry.Path)! : entry.Path;
        backend.OpenFolder(folder);
    }

    private void StudioView_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        var narrow = e.NewSize.Width < 1050;
        if (narrow && !studioWasNarrow) studioInspectorCollapsed = true;
        studioWasNarrow = narrow;
        ApplyStudioInspectorState();
        StudioActions.Orientation = e.NewSize.Width < 760 ? Orientation.Vertical : Orientation.Horizontal;
        ModelPicker.Width = e.NewSize.Width < 760 ? double.NaN : 280;
    }

    private void StudioEmpty_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        // Use the remaining viewport after the picker/buttons, not the whole studio height.
        // Japanese picker metrics and stacked controls can consume substantially more space.
        StudioIllustrationBadge.Visibility = e.NewSize.Height < 240 ? Visibility.Collapsed : Visibility.Visible;
        StudioIllustration.Visibility = e.NewSize.Height < 240 ? Visibility.Collapsed : Visibility.Visible;
        EmptyTitle.Visibility = e.NewSize.Height < 80 ? Visibility.Collapsed : Visibility.Visible;
        EmptyBody.Visibility = e.NewSize.Height < 170 ? Visibility.Collapsed : Visibility.Visible;
        StudioEmptyContent.VerticalAlignment = e.NewSize.Height < 240 ? VerticalAlignment.Top : VerticalAlignment.Center;
    }

    private void TasksView_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (TasksEmptyIcon is null || TasksEmptyHint is null) return;
        TasksEmptyIcon.Visibility = e.NewSize.Height < 280 ? Visibility.Collapsed : Visibility.Visible;
        TasksEmptyHint.Visibility = e.NewSize.Height < 350 ? Visibility.Collapsed : Visibility.Visible;
    }

    private void Shell_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        var compact = e.NewSize.Width < 1050;
        var mode = compact ? NavigationViewPaneDisplayMode.LeftCompact : NavigationViewPaneDisplayMode.Left;
        if (Shell.PaneDisplayMode == mode) return;
        Shell.PaneDisplayMode = mode;
        Shell.IsPaneOpen = !compact;
    }

    private void PageHeader_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        LocalModeBadge.Visibility = e.NewSize.Width < 700 ? Visibility.Collapsed : Visibility.Visible;
    }

    private void UtilityView_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        var stacked = e.NewSize.Width < 1180;
        UtilityMainColumn.Width = new GridLength(stacked ? 1 : 3, GridUnitType.Star);
        UtilitySideColumn.Width = stacked ? new GridLength(0) : new GridLength(2, GridUnitType.Star);
        Grid.SetColumn(UtilitySidePanel, stacked ? 0 : 1);
        Grid.SetRow(UtilitySidePanel, stacked ? 1 : 0);
        UtilityMainPanel.Margin = stacked ? new Thickness(0) : new Thickness(0, 0, 14, 0);
        UtilitySidePanel.Margin = stacked ? new Thickness(0, 14, 0, 0) : new Thickness(0);

    }

    private void UtilityMainPanel_SizeChanged(object sender, SizeChangedEventArgs e) => ApplyUtilityLayout(e.NewSize.Width);
    private void ApplyUtilityLayout(double width)
    {
        if (UtilitySourceColumn is null) return;
        var stackPreview = width < 620;
        var stackPickers = width < 580;
        UtilitySourceColumn.Width = new GridLength(stackPreview ? 1 : 3, GridUnitType.Star);
        UtilityPreviewColumn.Width = stackPreview ? new GridLength(0) : new GridLength(2, GridUnitType.Star);
        Grid.SetColumn(UtilityPreviewPanel, stackPreview ? 0 : 1);
        Grid.SetRow(UtilityPreviewPanel, stackPreview ? 1 : 0);
        UtilityPreviewPanel.Margin = stackPreview ? new Thickness(0, 12, 0, 0) : new Thickness(0);
        UtilityModelColumn.Width = new GridLength(1, GridUnitType.Star);
        UtilityTrackColumn.Width = stackPickers || feature != "separation" ? new GridLength(0) : new GridLength(175);
        UtilityPresetColumn.Width = stackPickers ? new GridLength(0) : new GridLength(145);
        Grid.SetColumn(UtilityTrackModePicker, stackPickers ? 0 : 1);
        Grid.SetRow(UtilityTrackModePicker, stackPickers ? 1 : 0);
        Grid.SetColumn(UtilityPresetPicker, stackPickers ? 0 : 2);
        Grid.SetRow(UtilityPresetPicker, stackPickers ? 2 : 0);
    }

    private void MaintenanceView_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        var stacked = e.NewSize.Width < 1000;
        MaintenanceMainColumn.Width = new GridLength(stacked ? 1 : 3, GridUnitType.Star);
        MaintenanceSideColumn.Width = stacked ? new GridLength(0) : new GridLength(2, GridUnitType.Star);
        Grid.SetColumn(MaintenanceSidePanel, stacked ? 0 : 1);
        Grid.SetRow(MaintenanceSidePanel, stacked ? 1 : 0);
        MaintenanceMainPanel.Margin = stacked ? new Thickness(0) : new Thickness(0, 0, 16, 0);
        MaintenanceSidePanel.Margin = stacked ? new Thickness(0, 14, 0, 0) : new Thickness(0);
    }

    private void UtilityPresetPicker_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (IsLoaded) ApplyUtilityPreset();
    }

    private void UtilityTrackModePicker_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (IsLoaded && !syncingTrackMode) ApplyUtilityPreset();
    }

    private void ApplyUtilityPreset()
    {
        if (refreshingPickerText) return;
        if (UtilityPresetPicker?.SelectedItem is not ComboBoxItem presetItem || presetItem.Tag is not string preset) return;
        if (preset == "custom") { RefreshPresetHint(); return; }
        var trackMode = (UtilityTrackModePicker?.SelectedItem as ComboBoxItem)?.Tag as string ?? "two-stem";
        var modelId = (feature, trackMode, preset) switch
        {
            ("separation", "two-stem", _) => "roformer-vocals",
            ("separation", "multi-stem", "fast") => "demucs",
            ("separation", "multi-stem", _) => "roformer",
            ("transcription", _, "fast") => "basic-pitch",
            ("transcription", _, _) => "transkun",
            ("subtitles", _, "fast") => "whisper-small",
            ("subtitles", _, "quality") => "whisper-large-v3",
            ("subtitles", _, _) => "whisper-large-v3-turbo",
            _ => ""
        };
        applyingPreset = true;
        try { if (!string.IsNullOrWhiteSpace(modelId)) SelectTag(UtilityModelPicker, modelId); }
        finally { applyingPreset = false; }
        UpdateUtilityRunState();
        RefreshPresetHint();
    }

    private async void RunUtilityButton_Click(object sender, RoutedEventArgs e)
    {
        if (utilitySubmissionBusy) return;
        if (!StorageAvailable) { RefreshStorageWarning(); return; }
        if (settings.Current.SafeMode) { ShowUtility(false, "安全模式已启用。关闭安全模式后才能运行任务。"); return; }
        var missingCount = utilitySources.Count(x => !File.Exists(x.Path));
        var sources = utilitySources.Where(x => File.Exists(x.Path)).ToList();
        if (sources.Count == 0 && File.Exists(InputPathBox.Text)) sources.Add(new MediaSourceItem { Path = InputPathBox.Text });
        if (sources.Count == 0) { ShowUtility(false, "没有找到可处理的素材，请重新选择文件。"); return; }
        if (missingCount > 0) SetStatus("部分已选素材已移动或删除，已跳过不存在的文件。");
        var submittedFeature = feature;
        var submittedTitle = UtilityTitle.Text;
        var model = (UtilityModelPicker.SelectedItem as ComboBoxItem)?.Tag as string ?? "";
        var preset = (UtilityPresetPicker.SelectedItem as ComboBoxItem)?.Tag as string ?? "recommended";
        var trackMode = (UtilityTrackModePicker.SelectedItem as ComboBoxItem)?.Tag as string ?? "two-stem";
        if (submittedFeature == "separation")
        {
            var expectedTrackMode = model == "roformer-vocals" ? "two-stem" : "multi-stem";
            if (!string.Equals(trackMode, expectedTrackMode, StringComparison.OrdinalIgnoreCase))
            {
                trackMode = expectedTrackMode;
                syncingTrackMode = true;
                try { SelectTag(UtilityTrackModePicker, expectedTrackMode); }
                finally { syncingTrackMode = false; }
            }
        }
        var sourceLanguage = (SourceLanguagePicker.SelectedItem as ComboBoxItem)?.Tag as string ?? "auto";
        var batch = new List<(AuroraProject Project, AuroraTaskRecord Task)>();
        utilitySubmissionBusy = true;
        using var cancellation = new CancellationTokenSource();
        utilityBatchCancellation = cancellation;
        UpdateUtilityRunState();
        CancelBatchButton.Visibility = Visibility.Visible;
        UtilityProgress.Visibility = Visibility.Visible;
        try
        {
            if (catalog.Find(model) is not { IsRunnable: true } definition) throw new InvalidOperationException("请选择已接入的处理引擎。");
            if (!catalog.IsInstalled(definition) && !await InstallSelectedModelAsync(definition)) return;
            foreach (var source in sources)
            {
                cancellation.Token.ThrowIfCancellationRequested();
                var project = await projects.CreateAsync(submittedFeature, source.Path, model, cancellation.Token);
                project.Parameters["preset"] = preset;
                project.Parameters["trackMode"] = trackMode;
                project.Parameters["sourceLanguage"] = sourceLanguage;
                await Task.Run(() => projects.LinkSource(project, source.Path), cancellation.Token);
                await projects.SaveAsync(project);
                cancellation.Token.ThrowIfCancellationRequested();
                var task = taskQueue.Create(project.Id, $"{submittedTitle} · {source.Name}", submittedFeature, source.Path, model, preset, sourceLanguage, trackMode);
                batchTaskIds.Add(task.Id);
                batch.Add((project, task));
                await projects.AddTaskAsync(project, task);
            }
            AppendUtilityLog("batchSubmitted", batch.Count);
            for (var index = 0; index < batch.Count; index++)
            {
                cancellation.Token.ThrowIfCancellationRequested();
                var entry = batch[index];
                if (feature == submittedFeature) UtilityStatusText.Text = localization.Format("batchProcessing", index + 1, batch.Count, Path.GetFileName(entry.Task.InputPath));
                var result = await RunAndRecordUtilityAsync(entry.Task);
                AppendUtilityLog(result.Success ? "batchItemCompleted" : "batchItemFailed", Path.GetFileName(entry.Task.InputPath));
            }
            var completed = batch.Count(x => x.Task.Status == AuroraTaskStates.Completed);
            var latestCompleted = batch.LastOrDefault(x => x.Task.Status == AuroraTaskStates.Completed);
            if (latestCompleted.Task is not null)
            {
                var candidateOutput = latestCompleted.Task.OutputFiles.FirstOrDefault(File.Exists)
                    ?? (File.Exists(latestCompleted.Task.OutputPath) || Directory.Exists(latestCompleted.Task.OutputPath) ? latestCompleted.Task.OutputPath : null);
                if (!string.IsNullOrWhiteSpace(candidateOutput))
                    lastUtilityOutputs[submittedFeature] = (candidateOutput, latestCompleted.Project.Id);
            }
            if (feature == submittedFeature)
            {
                UtilityStatusText.Text = localization.Format("batchSummary", completed, batch.Count);
                ShowUtility(completed == batch.Count, completed == batch.Count ? "批处理已完成，成品已加入成品库。" : "部分任务未完成，请在任务中心查看日志并重试。");
                RefreshLastUtilityOutputPanel();
            }
        }
        catch (OperationCanceledException)
        {
            await Task.WhenAll(batchTaskIds.ToArray().Select(taskQueue.CancelAsync));
            FooterStatus.Text = localization.Translate("任务已安全取消。");
        }
        catch (Exception ex)
        {
            await Task.WhenAll(batchTaskIds.ToArray().Select(taskQueue.CancelAsync));
            FooterStatus.Text = ex.Message;
        }
        finally
        {
            batchTaskIds.Clear();
            utilityBatchCancellation = null;
            utilitySubmissionBusy = false;
            CancelBatchButton.Visibility = Visibility.Collapsed;
            UtilityProgress.Visibility = Visibility.Collapsed;
            UpdateUtilityRunState();
            RefreshWorkspace();
            RefreshModels();
        }
    }

    private async void CancelBatchButton_Click(object sender, RoutedEventArgs e) => await RunUiActionAsync(async () =>
    {
        var batch = utilityBatchCancellation?.CancelAsync() ?? Task.CompletedTask;
        await Task.WhenAll(batchTaskIds.ToArray().Select(taskQueue.CancelAsync).Append(batch));
    });

}
