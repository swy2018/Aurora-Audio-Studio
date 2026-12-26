using AuroraAudioStudio.Models;
using AuroraAudioStudio.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Storage;

namespace AuroraAudioStudio;

// Workspace presentation only; execution, validation and persistence remain in services.
public sealed partial class MainPage
{
    private bool applyingPreset;
    private string? watcherWarning;
    private CancellationTokenSource? inputInspection;
    private DispatcherTimer? resultImportDebounceTimer;
    private readonly List<(DateTime At, string Key, object[] Arguments)> activityHistory = [];
    private bool StorageAvailable => taskQueue.StorageWarning is null && settings.StorageWarning is null && watcherWarning is null;

    private void ScheduleResultImport()
    {
        DispatcherQueue.TryEnqueue(() =>
        {
            if (resultImportDebounceTimer is null)
            {
                resultImportDebounceTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(150) };
                resultImportDebounceTimer.Tick += async (_, _) =>
                {
                    resultImportDebounceTimer.Stop();
                    await ImportWorkbenchResultsAsync();
                };
            }
            resultImportDebounceTimer.Stop();
            resultImportDebounceTimer.Start();
        });
    }

    private void InitializeResultWatchers()
    {
        try
        {
            FileSystemWatcher Watch(string folder)
            {
                var root = Path.Combine(settings.AppDataRoot, folder);
                Directory.CreateDirectory(root);
                var watcher = new FileSystemWatcher(root, "*.json") { NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite };
                FileSystemEventHandler changed = (_, _) => ScheduleResultImport();
                watcher.Created += changed;
                watcher.Changed += changed;
                watcher.Renamed += (_, _) => ScheduleResultImport();
                watcher.Error += (_, _) => DispatcherQueue.TryEnqueue(() => { watcherWarning = "resultWatchUnavailable"; RefreshStorageWarning(); });
                watcher.EnableRaisingEvents = true;
                return watcher;
            }
            activityWatcher ??= Watch("WorkbenchTasks");
            resultWatcher ??= Watch("WorkbenchReceipts");
            watcherWarning = null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        { watcherWarning = ex.Message; }
    }

    private void RefreshStorageWarning()
    {
        if (StorageInfo is null || taskQueue is null) return;
        StorageInfo.IsOpen = !StorageAvailable;
        RecoverSettingsButton.Visibility = settings.NeedsRecovery ? Visibility.Visible : Visibility.Collapsed;
        StorageInfo.Title = localization.Get("storageUnavailable");
        StorageInfo.Message = StorageAvailable ? "" : localization.Get("storageUnavailableBody") + "\n" +
            localization.Translate(taskQueue.StorageWarning ?? settings.StorageWarning ?? watcherWarning ?? "");
        if (!StorageAvailable) OpenWorkbenchButton.IsEnabled = false;
        else if (!WorkbenchProgress.IsActive) OpenWorkbenchButton.IsEnabled = true;
        UpdateUtilityRunState();
    }

    private async void RestoreStorageButton_Click(object sender, RoutedEventArgs e)
    {
        try
        {
        settings.Load();
        taskQueue.TryRestoreStorage();
        activityWatcher?.Dispose(); activityWatcher = null;
        resultWatcher?.Dispose(); resultWatcher = null;
        InitializeResultWatchers();
        RefreshStorageWarning();
        if (StorageAvailable) { await ImportWorkbenchResultsAsync(); RefreshModels(); RefreshWorkspace(); }
        }
        catch (Exception ex) { SetStatus(localization.Translate(ex.Message)); RefreshStorageWarning(); }
    }

    private async void RecoverSettingsButton_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var dialog = new ContentDialog { XamlRoot = XamlRoot, Title = localization.Get("recoverSettings"),
                Content = new TextBlock { Text = localization.Get("recoverSettingsBody"), TextWrapping = TextWrapping.Wrap },
                PrimaryButtonText = localization.Get("recoverSettings"), CloseButtonText = localization.Get("cancel"), DefaultButton = ContentDialogButton.Close };
            if (await ShowDialogAsync(dialog) != ContentDialogResult.Primary) return;
            if (!settings.TryRecoverSettings(out var backup, out var error)) throw new IOException(error);
            SetStatus(localization.Format("recoverySaved", backup));
            RefreshStorageWarning();
            RefreshWorkspace();
        }
        catch (Exception ex) { SetStatus(localization.Translate(ex.Message)); }
    }

    private void RefreshPresetHint()
    {
        if (UtilityPresetHint is null || localization is null || UtilityModelPicker.SelectedItem is not ComboBoxItem { Tag: string id } item) return;
        var purpose = id switch
        {
            "transkun" or "piano" => "pianoSuitability",
            "yourmt3" => "multiInstrumentSuitability",
            "basic-pitch" => "basicPitchSuitability",
            "qwen3-asr-06b" or "qwen3-asr-17b" => "qwen3AsrSuitability",
            _ => "presetModelOnly"
        };
        UtilityPresetHint.Text = localization.Format("presetModel", item.Content ?? id) + "\n" + localization.Get(purpose);
    }

    private async Task InspectSelectedInputAsync(string path)
    {
        inputInspection?.Cancel();
        using var inspection = new CancellationTokenSource();
        inputInspection = inspection;
        InputMetadataText.Text = localization.Get("inputInspecting");
        try
        {
            var metadata = await MediaInputPolicy.InspectAsync(path, settings.Current.LocalAiRoot, inspection.Token);
            if (ReferenceEquals(inputInspection, inspection)) InputMetadataText.Text = FormatMediaInfo(metadata);
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            if (ReferenceEquals(inputInspection, inspection)) InputMetadataText.Text = localization.Format("inputCheckFailed", localization.Translate(ex.Message));
        }
        finally { if (ReferenceEquals(inputInspection, inspection)) inputInspection = null; }
    }

    private string FormatMediaInfo(MediaInfo value) => localization.Format("audioSummary", Duration(value.DurationSeconds),
        value.SampleRate, value.Channels) + $" · {value.Codec}";

    private static string Duration(double? seconds) => seconds is null ? "—" : TimeSpan.FromSeconds(seconds.Value).ToString(seconds >= 3600 ? @"h\:mm\:ss" : @"m\:ss");

    private string FormatArtifactInfo(ArtifactInfo? info) => ArtifactPresentation.Summary(info, localization);

    private void ClearActivityHistory() { activityHistory.Clear(); utilityLogs.Clear(); }
    private void AppendUtilityLog(string key, params object[] arguments)
    {
        activityHistory.Add((DateTime.Now, key, arguments));
        if (activityHistory.Count > 200) activityHistory.RemoveAt(0);
        RenderActivityHistory();
    }
    private void RenderActivityHistory()
    {
        utilityLogs.Clear();
        foreach (var entry in activityHistory)
            utilityLogs.Add($"{entry.At:HH:mm:ss}  " + (entry.Arguments.Length == 0 ? localization.Translate(entry.Key) : localization.Format(entry.Key, entry.Arguments)));
    }

    private async void SendArtifactToMidi_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as Button)?.Tag is ArtifactDisplay { CanTranscribe: true } artifact)
            await StageUtilityHandoffAsync("transcription", new[] { artifact.Path }, "midiHandoffHint");
    }
    private async void SendStemsToMidi_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as Button)?.Tag is not ArtifactDisplay { IsStem: true } artifact) return;
        await StageUtilityHandoffAsync("transcription", projects.TranscriptionSources(artifact.ProjectId), "midiHandoffHint");
    }
    private async void SendArtifactToSeparation_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as Button)?.Tag is ArtifactDisplay { CanSeparate: true } artifact)
            await StageUtilityHandoffAsync("separation", new[] { artifact.Path }, "separationHandoffHint");
    }
    private async void SendArtifactToSubtitles_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as Button)?.Tag is ArtifactDisplay { CanSubtitle: true } artifact)
            await StageUtilityHandoffAsync("subtitles", new[] { artifact.Path }, "subtitlesHandoffHint");
    }
    private Task SendToMidiAsync(IEnumerable<string> paths)
        => StageUtilityHandoffAsync("transcription", paths, "midiHandoffHint");

    private async Task StageUtilityHandoffAsync(string targetFeature, IEnumerable<string> paths, string hintKey)
    {
        try
        {
            var files = new List<StorageFile>();
            foreach (var path in paths.Where(File.Exists).Distinct(StringComparer.OrdinalIgnoreCase)) files.Add(await StorageFile.GetFileFromPathAsync(path));
            if (files.Count == 0) { SetStatus("成品文件已移动或删除，请检查原保存位置。"); return; }
            Shell.SelectedItem = targetFeature switch
            {
                "separation" => SeparationItem,
                "subtitles" => SubtitlesItem,
                _ => TranscriptionItem
            };
            await AddSourcesAsync(files);
            // Stage only: never submit a batch or change the user's selected engine implicitly.
            UtilityInfo.IsOpen = true;
            UtilityInfo.Severity = InfoBarSeverity.Informational;
            UtilityInfo.Message = localization.Get(hintKey);
        }
        catch (Exception ex) { SetStatus(ex.Message); }
    }
}
