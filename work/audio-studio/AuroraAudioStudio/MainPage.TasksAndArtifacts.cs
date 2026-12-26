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
    private void TemplateButton_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is not string tag) return;
        SelectNavigation(tag);
    }

    private void OpenProjectButton_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as Button)?.Tag is not string id || projects.Find(id) is not { } project) return;
        SelectNavigation(project.Feature);
        if (project.Feature is "separation" or "transcription" or "subtitles")
        {
            restoringUtilityDraft = true;
            try
            {
                utilitySources.Clear();
                var sourceExists = File.Exists(project.SourcePath);
                if (sourceExists) utilitySources.Add(new MediaSourceItem { Path = project.SourcePath });
                InputPathBox.Text = sourceExists ? project.SourcePath : string.Empty;
                if (project.Parameters.TryGetValue("preset", out var preset)) SelectTag(UtilityPresetPicker, preset);
                if (project.Parameters.TryGetValue("trackMode", out var trackMode)) SelectTag(UtilityTrackModePicker, trackMode);
                if (project.Parameters.TryGetValue("sourceLanguage", out var sourceLanguage)) SelectTag(SourceLanguagePicker, sourceLanguage);
                SelectTag(UtilityModelPicker, project.ModelId);
                UpdateUtilityRunState();
                RefreshPresetHint();
                UtilityStatusText.Text = localization.Translate(sourceExists
                    ? "处理记录已载入，可以重新处理或查看原素材。"
                    : "原素材文件已不存在，请重新选择后再处理。");
            }
            finally { restoringUtilityDraft = false; }
            ScheduleUtilityDraft();
        }
    }

    private void OpenTaskButton_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as Button)?.Tag is not string id || taskQueue.Items.FirstOrDefault(x => x.Id == id) is not { } task) return;
        var path = !string.IsNullOrWhiteSpace(task.OutputPath) ? task.OutputPath : task.InputPath;
        if (File.Exists(path)) path = Path.GetDirectoryName(path)!;
        if (!string.IsNullOrWhiteSpace(path)) backend.OpenFolder(path);
    }

    private async void RetryTaskButton_Click(object sender, RoutedEventArgs e)
    {
        if (settings.Current.SafeMode) { SetStatus("安全模式已启用，无法执行或重试任务。"); return; }
        if ((sender as Button)?.Tag is not string id || taskQueue.Items.FirstOrDefault(x => x.Id == id) is not { } old || !old.CanRetry) return;
        if (sender is Button button) button.IsEnabled = false;
        try
        {
            // Resume the retained record: a double click cannot create duplicate jobs.
            var result = await RunAndRecordUtilityAsync(old, retry: true);
            FooterStatus.Text = localization.Translate(result.Message);
        }
        catch (Exception ex) { FooterStatus.Text = ex.Message; }
        finally { RefreshWorkspace(); RefreshModels(); }
    }

    private async void CancelTaskButton_Click(object sender, RoutedEventArgs e) => await RunUiActionAsync(async () =>
    {
        if ((sender as Button)?.Tag is not string id) return;
        if (taskQueue.Items.FirstOrDefault(x => x.Id == id) is { WorkbenchInstance.Length: > 0 } workbenchTask)
        {
            var dialog = new ContentDialog { XamlRoot = XamlRoot, Title = localization.Get("cancelWorkbenchTask"),
                Content = localization.Get("cancelWorkbenchTaskBody"), PrimaryButtonText = localization.Get("cancelWorkbenchTask"),
                CloseButtonText = localization.Get("close") };
            if (await ShowDialogAsync(dialog) != ContentDialogResult.Primary) return;
            if (backend.WorkbenchInstanceId(workbenchTask.Feature) == workbenchTask.WorkbenchInstance)
                backend.StopWorkbench(workbenchTask.Feature, workbenchTask.WorkbenchPid);
            taskQueue.CancelWorkbench(workbenchTask.WorkbenchPid, workbenchTask.WorkbenchInstance);
            return;
        }
        await taskQueue.CancelAsync(id);
        SetStatus("已请求安全取消任务。");
    });

    private async void TaskLogButton_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as Button)?.Tag is not string id || taskQueue.Items.FirstOrDefault(x => x.Id == id) is not { } task) return;
        try
        {
            var text = File.Exists(task.LogPath) ? await Task.Run(() => string.Join(Environment.NewLine, File.ReadLines(task.LogPath).TakeLast(200))) : task.Message;
            var dialog = new ContentDialog { XamlRoot = XamlRoot, Title = localization.Translate("任务日志"), CloseButtonText = localization.Get("close"),
                Content = new ScrollViewer { MaxHeight = 380, Content = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true, MaxWidth = 480 } } };
            await ShowDialogAsync(dialog);
        }
        catch (Exception ex) { FooterStatus.Text = ex.Message; }
    }

    private void PauseQueueButton_Click(object sender, RoutedEventArgs e)
    {
        if (taskQueue.IsPaused) taskQueue.Resume(); else taskQueue.Pause();
        PauseQueueButton.Content = localization.Translate(taskQueue.IsPaused ? "继续队列" : "暂停队列");
        SetStatus(taskQueue.IsPaused ? "队列已暂停；当前正在运行的任务不会被中断。" : "队列已继续。");
    }

    private void OpenArtifactButton_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as Button)?.Tag is not string path || string.IsNullOrWhiteSpace(path)) return;
        if (!File.Exists(path) && !Directory.Exists(path)) { SetStatus("成品文件已移动或删除，请检查原保存位置。"); return; }
        var folder = File.Exists(path) ? Path.GetDirectoryName(path)! : path;
        backend.OpenFolder(folder);
    }

    private void CopyArtifactPathButton_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as Button)?.Tag is not string path) return;
        var data = new DataPackage(); data.SetText(path); Clipboard.SetContent(data);
        FooterStatus.Text = localization.Translate("成品路径已复制。");
    }

    private async void ExportArtifactButton_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as Button)?.Tag is not string path) return;
        try { await ExportArtifactAsync(path); }
        catch (Exception ex) { FooterStatus.Text = ex.Message; }
    }

    private async Task<string?> ExportArtifactCopyAsync(string path, string? subtitleText = null)
    {
        ArtifactValidator.Validate(path);
        if (subtitleText is not null) AuroraAudioStudio.Core.ArtifactExport.ValidateSubtitleEdit(path, subtitleText);
        var picker = new FolderPicker(App.MainWindow.AppWindow.Id) { SuggestedStartLocation = PickerLocationId.DocumentsLibrary };
        var folder = await picker.PickSingleFolderAsync();
        if (folder is null) return null;
        var destination = await AuroraAudioStudio.Core.ArtifactExport.CopyAsync(path, folder.Path, subtitleText);
        FooterStatus.Text = localization.Format("artifactExported", destination);
        return destination;
    }

    private async Task<bool> ExportArtifactAsync(string path, string? subtitleText = null) =>
        await ExportArtifactCopyAsync(path, subtitleText) is not null;

    private async void PreviewArtifactButton_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as Button)?.Tag is not string path) return;
        await PreviewArtifactPathAsync(path);
    }

    private async Task PreviewArtifactPathAsync(string path)
    {
        Microsoft.UI.Xaml.Controls.MediaPlayerElement? player = null;
        try
        {
            var metadata = ArtifactValidator.Inspect(path);
            var dialog = new ContentDialog { XamlRoot = XamlRoot, Title = Path.GetFileName(path), CloseButtonText = localization.Get("close") };
            TextBox? editor = null;
            string? originalSubtitleText = null;
            var extension = Path.GetExtension(path).ToLowerInvariant();
            var siblingStems = extension == ".wav" ? StemMixerHtml.DiscoverSiblingStems(path) : Array.Empty<string>();
            if (extension == ".wav")
            {
                player = new MediaPlayerElement { AreTransportControlsEnabled = true, AutoPlay = false, MinWidth = 280, Height = 120 };
                player.Source = MediaSource.CreateFromStorageFile(await StorageFile.GetFileFromPathAsync(path));
                dialog.Content = player;
                if (siblingStems.Count >= 2)
                    dialog.SecondaryButtonText = localization.Translate("多轨混音试听");
            }
            else if (extension == ".srt")
            {
                if (new FileInfo(path).Length > 2 * 1024 * 1024) throw new InvalidDataException(localization.Translate("字幕超过 2 MB，请使用外部编辑器打开。"));
                originalSubtitleText = await File.ReadAllTextAsync(path);
                editor = new TextBox { Text = originalSubtitleText, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, Width = 420, Height = 360 };
                AutomationProperties.SetName(editor, localization.Translate("编辑字幕"));
                dialog.Content = editor;
                dialog.PrimaryButtonText = localization.Translate("保存副本");
                if (File.Exists(Path.Combine(settings.Current.LocalAiRoot, "SubtitleEdit", "SubtitleEdit.exe"))) dialog.SecondaryButtonText = "Subtitle Edit";
            }
            else
            {
                dialog.Content = new TextBlock { Text = localization.Format("midiPreviewHint", ArtifactValidator.MidiNoteCount(path)), TextWrapping = TextWrapping.Wrap, MaxWidth = 420 };
                dialog.PrimaryButtonText = localization.Translate("用默认程序打开");
                dialog.SecondaryButtonText = localization.Get("scorePrepare");
            }
            var previewBody = new StackPanel { Spacing = 12 };
            previewBody.Children.Add(new TextBlock { Text = FormatArtifactInfo(metadata), TextWrapping = TextWrapping.Wrap });
            foreach (var warning in metadata.Warnings ?? []) previewBody.Children.Add(new TextBlock { Text = localization.Translate(warning), TextWrapping = TextWrapping.Wrap });
            if (dialog.Content is UIElement previewContent) previewBody.Children.Add(previewContent);
            if (editor is not null)
            {
                var error = new InfoBar { IsOpen = false, IsClosable = false, Severity = InfoBarSeverity.Error };
                previewBody.Children.Add(error);
                dialog.PrimaryButtonClick += async (_, args) =>
                {
                    var deferral = args.GetDeferral();
                    args.Cancel = true;
                    error.IsOpen = false;
                    try { args.Cancel = !await ExportArtifactAsync(path, editor.Text); }
                    catch (Exception ex) { error.Message = localization.Translate(ex.Message); error.IsOpen = true; }
                    finally { deferral.Complete(); }
                };
                dialog.Content = previewBody;
                while (true)
                {
                    var choice = await ShowDialogAsync(dialog);
                    if (choice != ContentDialogResult.Secondary || extension != ".srt") break;
                    var targetPath = path;
                    if (originalSubtitleText is not null && !string.Equals(editor.Text, originalSubtitleText, StringComparison.Ordinal))
                    {
                        var savePrompt = new ContentDialog
                        {
                            XamlRoot = XamlRoot,
                            Title = "Subtitle Edit",
                            Content = localization.Translate("字幕已修改，打开 Subtitle Edit 前是否先保存副本？"),
                            PrimaryButtonText = localization.Translate("保存副本并打开"),
                            SecondaryButtonText = localization.Translate("直接打开原文件"),
                            CloseButtonText = localization.Get("cancel"),
                            DefaultButton = ContentDialogButton.Primary
                        };
                        var promptChoice = await ShowDialogAsync(savePrompt);
                        if (promptChoice == ContentDialogResult.None) continue;
                        if (promptChoice == ContentDialogResult.Primary)
                        {
                            try
                            {
                                var savedCopy = await ExportArtifactCopyAsync(path, editor.Text);
                                if (savedCopy is null) continue;
                                originalSubtitleText = editor.Text;
                                targetPath = savedCopy;
                                error.IsOpen = false;
                            }
                            catch (Exception ex)
                            {
                                error.Message = localization.Translate(ex.Message);
                                error.IsOpen = true;
                                continue;
                            }
                        }
                    }
                    var info = new ProcessStartInfo(Path.Combine(settings.Current.LocalAiRoot, "SubtitleEdit", "SubtitleEdit.exe")) { UseShellExecute = true };
                    info.ArgumentList.Add(targetPath);
                    Process.Start(info);
                    break;
                }
            }
            else
            {
                dialog.Content = previewBody;
                var choice = await ShowDialogAsync(dialog);
                if (choice == ContentDialogResult.Secondary && extension == ".wav" && siblingStems.Count >= 2)
                    await ShowStemMixerWindowAsync(Path.GetFileName(Path.GetDirectoryName(path) ?? path), siblingStems);
                if (choice == ContentDialogResult.Secondary && extension is ".mid" or ".midi")
                    await PrepareScoreAsync(new[] { path });
                if (choice == ContentDialogResult.Primary)
                {
                    if (!await Windows.System.Launcher.LaunchFileAsync(await StorageFile.GetFileFromPathAsync(path)))
                        FooterStatus.Text = localization.Translate("请先安装可打开 MIDI 的音乐软件。");
                }
            }
        }
        catch (Exception ex) { FooterStatus.Text = ex.Message; }
        finally
        {
            if (player is not null)
            {
                var source = player.Source as MediaSource;
                if (player.MediaPlayer?.PlaybackSession.CanPause == true) player.MediaPlayer.Pause();
                player.Source = null;
                // The element owns this player. Detaching closes it safely; disposing
                // an attached player leaves transport-control callbacks on a closed COM object.
                player.SetMediaPlayer(null);
                source?.Dispose();
            }
        }
    }

    private async Task ShowStemMixerWindowAsync(string title, IReadOnlyList<string> stemPaths)
    {
        var server = new AuroraAudioStudio.Core.LocalWorkbenchServer();
        var tracks = stemPaths.Select(p => new StemTrack(Path.GetFileNameWithoutExtension(p), server.AddFile(p, StemMixerHtml.MimeType(p)))).ToArray();
        var dark = ActualTheme == ElementTheme.Dark;
        var pageUri = server.AddPage(StemMixerHtml.Render(title, tracks, dark, settings.EffectiveLanguage()));
        var webView = new WebView2
        {
            DefaultBackgroundColor = dark
                ? Windows.UI.Color.FromArgb(255, 15, 22, 20)
                : Windows.UI.Color.FromArgb(255, 247, 250, 248)
        };
        var window = new Window { Title = localization.Translate("多轨混音试听") + " · " + title, Content = webView };
        TrackSecondaryWindow(window);
        window.AppWindow.Resize(new Windows.Graphics.SizeInt32(920, 620));
        window.Closed += (_, _) => { try { webView.Close(); } catch { } server.Dispose(); };
        window.Activate();
        var profile = Path.Combine(settings.AppDataRoot, "WebView2");
        Directory.CreateDirectory(profile);
        var env = await Microsoft.Web.WebView2.Core.CoreWebView2Environment.CreateWithOptionsAsync(null, profile, new Microsoft.Web.WebView2.Core.CoreWebView2EnvironmentOptions());
        await webView.EnsureCoreWebView2Async(env);
        webView.CoreWebView2!.Settings.AreDefaultContextMenusEnabled = false;
        webView.CoreWebView2.NavigationStarting += (_, args) => { if (!Uri.TryCreate(args.Uri, UriKind.Absolute, out var uri) || !server.Owns(uri)) args.Cancel = true; };
        webView.CoreWebView2.NewWindowRequested += (_, args) => args.Handled = true;
        webView.CoreWebView2.Navigate(pageUri.AbsoluteUri);
    }
}
