using System.Net;
using System.Runtime.InteropServices;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Platform.Storage;
using AuroraAudioStudio.Core;
using AuroraAudioStudio.Models;
using AuroraAudioStudio.Services;

namespace AuroraAudioStudio.Mac;

public sealed partial class MainWindow
{
    private readonly Dictionary<string, (TextBlock Stage, ProgressBar? Bar)> taskProgressRows = new();
    private string resultsSearchQuery = "";
    private string resultsKindFilter = "all";

    private void UpdateTaskProgress(AuroraTaskRecord task)
    {
        if (!taskProgressRows.TryGetValue(task.Id, out var row) || !task.CanCancel) return;
        row.Stage.Text = L(task.Stage);
        if (row.Bar is not null) row.Bar.Value = task.Progress;
    }

    private Control TasksPage()
    {
        var content = VStack();
        content.Children.Add(Row(ActionButton(text[workspace.Queue.IsPaused ? "resume" : "pause"], () =>
        { if (workspace.Queue.IsPaused) workspace.Queue.Resume(); else workspace.Queue.Pause(); RenderPage(); return Task.CompletedTask; }),
            ActionButton(text["openFolder"], () => OpenPathAsync(workspace.Settings.Current.OutputRoot)),
            ActionButton(text["refresh"], () => { RenderPage(); return Task.CompletedTask; })));
        if (workspace.Queue.Items.Count == 0) content.Children.Add(Panel(VStack(Txt(text["noTasks"], 22, true), Txt(text["noTasksHint"]))));
        foreach (var task in workspace.Queue.Items.ToArray())
        {
            var stateKey = task.Status switch
            {
                "waiting" => "taskWaiting", "preparing" => "taskPreparing", "running" => "taskRunning", "completed" => "taskCompleted",
                "failed" => "taskFailed", "canceled" => "taskCanceled", _ => "taskInterrupted"
            };
            var item = VStack(Txt(task.Title, 16, true), Txt(text[stateKey] + "  ·  " + task.CreatedDisplay));
            var bar = task.Status == "running" ? new ProgressBar { Minimum = 0, Maximum = 1, Value = task.Progress } : null;
            if (bar is not null) item.Children.Add(bar);
            var stage = Txt(task.Status is "running" or "preparing" or "waiting" ? L(task.Stage) : string.Join(" · ", new[] { task.Stage, task.Message }.Where(s => !string.IsNullOrWhiteSpace(s)).Distinct().Select(L)), 12);
            item.Children.Add(stage);
            if (task.CanCancel) taskProgressRows[task.Id] = (stage, bar);
            var taskActions = Row();
            var directory = Directory.Exists(task.OutputPath) ? task.OutputPath : Path.GetDirectoryName(File.Exists(task.OutputPath) ? task.OutputPath : task.InputPath);
            var openFolder = ActionButton(text["openFolder"], () => OpenPathAsync(directory!));
            openFolder.IsEnabled = Directory.Exists(directory);
            taskActions.Children.Add(openFolder);
            taskActions.Children.Add(ActionButton(L("查看日志"), () => File.Exists(task.LogPath)
                ? OpenPathAsync(task.LogPath) : MessageAsync(task.Title, task.Message)));
            if (task.CanRetry && workspace.Engines.IsAvailable(task.ModelId)) taskActions.Children.Add(ActionButton(L("重试"), async () =>
            {
                if (modelOperation is not null) throw new InvalidOperationException(L("请先等待模型维护完成。"));
                RequireIdleStudios();
                var result = await workspace.RetryTaskAsync(task);
                if (!result.Success) status.Text = workspace.Localization.Translate(result.Message);
                RenderPage();
            }));
            if (task.CanCancel) taskActions.Children.Add(ActionButton(workspace.Localization.Translate("取消"), async () =>
            {
                if (!string.IsNullOrEmpty(task.WorkbenchInstance))
                {
                    if (!await ConfirmAsync(L("cancelWorkbenchTask"), L("cancelWorkbenchTaskBody"), L("cancelWorkbenchTask"))) return;
                    if (modelStudios.TryGetValue(task.Feature, out var studio) && studio.Connection?.Instance == task.WorkbenchInstance)
                    {
                        studio.Dispose();
                        studio.Reset();
                    }
                    workspace.Queue.CancelWorkbench(task.WorkbenchPid, task.WorkbenchInstance);
                    RenderPage();
                    return;
                }
                await workspace.Queue.CancelAsync(task.Id);
            }));
            if (taskActions.Children.Count > 0) item.Children.Add(taskActions);
            content.Children.Add(Panel(item));
        }
        return Scroll(content);
    }

    private Control ResultsPage()
    {
        var allArtifacts = workspace.Projects.Artifacts();
        var countLabel = Txt("", 12);
        countLabel.VerticalAlignment = VerticalAlignment.Center;
        var cardsHost = VStack();

        void RenderResultsList()
        {
            var filtered = allArtifacts.Where(item =>
            {
                if (resultsKindFilter != "all" && !string.Equals(item.Kind, resultsKindFilter, StringComparison.OrdinalIgnoreCase)) return false;
                if (string.IsNullOrWhiteSpace(resultsSearchQuery)) return true;
                var q = resultsSearchQuery.Trim();
                return item.Name.Contains(q, StringComparison.OrdinalIgnoreCase)
                    || item.ProjectName.Contains(q, StringComparison.OrdinalIgnoreCase)
                    || item.KindDisplay.Contains(q, StringComparison.OrdinalIgnoreCase)
                    || L(item.KindDisplay).Contains(q, StringComparison.OrdinalIgnoreCase)
                    || text[item.Kind].Contains(q, StringComparison.OrdinalIgnoreCase);
            }).ToList();
            countLabel.Text = allArtifacts.Count == 0 ? "" : workspace.Localization.Format("resultsCountSummary", filtered.Count, allArtifacts.Count);
            cardsHost.Children.Clear();
            if (filtered.Count == 0)
            {
                cardsHost.Children.Add(Panel(VStack(
                    Txt(allArtifacts.Count == 0 ? text["noResults"] : L("noMatchingResults"), 22, true),
                    Txt(allArtifacts.Count == 0 ? text["noResultsHint"] : ""))));
                return;
            }
            foreach (var artifact in filtered)
            {
                var actions = Row(ActionButton(text["previewFile"], () => PreviewAsync(artifact.Path)), ActionButton(text["export"], () => ExportAsync(artifact.Path)),
                    ActionButton(L("复制路径"), () => CopyArtifactPathAsync(artifact.Path)),
                    ActionButton(L("打开位置"), () => OpenPathAsync(Path.GetDirectoryName(artifact.Path)!)));
                if (Path.GetExtension(artifact.Path).Equals(".srt", StringComparison.OrdinalIgnoreCase)) actions.Children.Add(ActionButton(L("编辑字幕"), () => EditSubtitlesAsync(artifact.Path)));
                if (artifact.CanSeparate) actions.Children.Add(ActionButton(L("sendToSeparation"), () => StageWorkflowAsync("separation", [artifact.Path], "separationHandoffHint")));
                if (artifact.CanTranscribe) actions.Children.Add(ActionButton(L("sendToMidi"), () => StageWorkflowAsync("transcription", [artifact.Path], "midiHandoffHint")));
                if (artifact.CanSubtitle) actions.Children.Add(ActionButton(L("sendToSubtitles"), () => StageWorkflowAsync("subtitles", [artifact.Path], "subtitlesHandoffHint")));
                if (Path.GetExtension(artifact.Path).ToLowerInvariant() is ".mid" or ".midi") actions.Children.Add(ActionButton(L("scorePrepare"), () => PrepareScoreAsync([artifact.Path])));
                if (artifact.IsStem) actions.Children.Add(ActionButton(L("多轨混音试听"), () => OpenStemMixerAsync(artifact.Path, artifact.ProjectId)));
                if (artifact.IsStem) actions.Children.Add(ActionButton(L("sendStemsToMidi"), () => StageWorkflowAsync("transcription",
                    workspace.Projects.TranscriptionSources(artifact.ProjectId), "midiHandoffHint")));
                cardsHost.Children.Add(Panel(VStack(Txt(artifact.Name, 16, true), Txt(text[artifact.Kind] + "  ·  " + artifact.ProjectName + "  ·  " + artifact.CreatedDisplay, 12),
                    Txt(ArtifactPresentation.Summary(artifact.Info, workspace.Localization), 12), actions)));
            }
        }

        var searchBox = new TextBox
        {
            Text = resultsSearchQuery,
            PlaceholderText = L("resultsSearchPlaceholder"),
            MinWidth = 220,
            HorizontalAlignment = HorizontalAlignment.Stretch
        };
        searchBox.TextChanged += (_, _) =>
        {
            var next = searchBox.Text ?? "";
            if (next == resultsSearchQuery) return;
            resultsSearchQuery = next;
            RenderResultsList();
        };
        var kindKeys = new[] { "all", "music", "voice", "singing", "separation", "transcription", "subtitles" };
        var kindLabels = new[] { L("allResults"), L("music"), L("voice"), L("singing"), L("separation"), L("transcription"), L("subtitles") };
        var kindPicker = new ComboBox
        {
            ItemsSource = kindLabels,
            SelectedIndex = Math.Max(0, Array.IndexOf(kindKeys, resultsKindFilter)),
            MinWidth = 150
        };
        kindPicker.SelectionChanged += (_, _) =>
        {
            if (kindPicker.SelectedIndex < 0) return;
            var next = kindKeys[kindPicker.SelectedIndex];
            if (next == resultsKindFilter) return;
            resultsKindFilter = next;
            RenderResultsList();
        };
        var filterBar = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto,Auto"), ColumnSpacing = 10 };
        filterBar.Children.Add(searchBox);
        Grid.SetColumn(kindPicker, 1); filterBar.Children.Add(kindPicker);
        Grid.SetColumn(countLabel, 2); filterBar.Children.Add(countLabel);

        RenderResultsList();
        var content = VStack(Row(ActionButton(text["importResult"], async () =>
        {
            var path = await PickAsync([new FilePickerFileType("Audio / MIDI / SRT") { Patterns = ["*.wav", "*.flac", "*.mp3", "*.m4a", "*.ogg", "*.mid", "*.midi", "*.srt"], AppleUniformTypeIdentifiers = ["public.audio", "public.midi-audio", "public.plain-text"] }, FilePickerFileTypes.All]);
            if (path is null) return;
            await workspace.ImportArtifactAsync(path); RenderPage(); status.Text = text["imported"];
        }, "import-result"), ActionButton(text["openFolder"], () => OpenPathAsync(workspace.Settings.Current.OutputRoot))), filterBar, cardsHost);
        return Scroll(content);
    }

    private Task StageMidiAsync(IEnumerable<string> paths) => StageWorkflowAsync("transcription", paths, "midiHandoffHint");

    private Task StageWorkflowAsync(string targetFeature, IEnumerable<string> paths, string hintKey)
    {
        var existing = paths.Where(File.Exists).Distinct(StringComparer.Ordinal).ToArray();
        if (existing.Length == 0)
        {
            status.Text = text["missingSource"];
            return Task.CompletedTask;
        }
        var draft = workspace.Drafts[targetFeature];
        string? firstStaged = null;
        foreach (var path in existing)
        {
            firstStaged ??= path;
            if (!draft.Sources.Contains(path, StringComparer.Ordinal)) draft.Sources.Add(path);
        }
        if (firstStaged is not null) draft.Source = firstStaged;
        else if (draft.Sources.Count > 0) draft.Source = draft.Sources[0];
        workspace.SaveDrafts(); Navigate(targetFeature); status.Text = L(hintKey);
        return Task.CompletedTask;
    }

    private async Task CopyArtifactPathAsync(string path)
    {
        // Avalonia 12 clipboard API: https://docs.avaloniaui.net/docs/how-to/clipboard-how-to
        var clipboard = TopLevel.GetTopLevel(this)?.Clipboard ?? throw new InvalidOperationException("剪贴板暂不可用。");
        await clipboard.SetTextAsync(path);
        status.Text = L("成品路径已复制。");
    }

    private async Task EditSubtitlesAsync(string source)
    {
        ArtifactValidator.Validate(source);
        if (new FileInfo(source).Length > 2 * 1024 * 1024) throw new InvalidDataException(L("字幕超过 2 MB，请使用外部编辑器打开。"));
        var originalText = await File.ReadAllTextAsync(source);
        var editor = new TextBox { Text = originalText, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MinHeight = 320 };
        var dialog = new Window { Title = L("编辑字幕"), Width = 820, Height = 650, Background = Surface, Foreground = Ink, WindowStartupLocation = WindowStartupLocation.CenterOwner };
        var message = Txt(L("subtitleEditHelp"), 12);
        async Task<string?> SaveCopyAsync()
        {
            ArtifactExport.ValidateSubtitleEdit(source, editor.Text ?? "");
            var folders = await dialog.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = L("保存副本"), AllowMultiple = false });
            if (folders.FirstOrDefault()?.TryGetLocalPath() is not { } folder) return null;
            var destination = await ArtifactExport.CopyAsync(source, folder, editor.Text);
            message.Text = workspace.Localization.Format("artifactExported", destination);
            originalText = editor.Text ?? "";
            return destination;
        }
        var save = ActionButton(L("保存副本"), async () =>
        {
            try { await SaveCopyAsync(); }
            catch (Exception ex) { message.Text = L(ex.Message); }
        });
        var layout = new Grid { Margin = new Thickness(20), RowDefinitions = new RowDefinitions("Auto,*,Auto,Auto"), RowSpacing = 12 };
        layout.Children.Add(Txt(Path.GetFileName(source), 20, true)); Grid.SetRow(editor, 1); layout.Children.Add(editor);
        var actions = Row(save);
        if (workspace.Runtime.IsInstalled("subtitle-edit")) actions.Children.Add(ActionButton("Subtitle Edit", async () =>
        {
            var target = source;
            if (!string.Equals(editor.Text ?? "", originalText, StringComparison.Ordinal))
            {
                var decision = await ShowThreeChoiceDialogAsync(
                    dialog,
                    "Subtitle Edit",
                    L("字幕已修改，打开 Subtitle Edit 前是否先保存副本？"),
                    L("保存副本并打开"),
                    L("直接打开原文件"),
                    text["cancel"]);
                if (decision == 0) return;
                if (decision == 1)
                {
                    try
                    {
                        var savedCopy = await SaveCopyAsync();
                        if (savedCopy is null) return;
                        target = savedCopy;
                    }
                    catch (Exception ex) { message.Text = L(ex.Message); return; }
                }
            }
            await OpenSubtitleEditAsync(target);
            dialog.Close();
        }));
        Grid.SetRow(message, 2); layout.Children.Add(message); Grid.SetRow(actions, 3); layout.Children.Add(actions);
        dialog.Content = layout; await dialog.ShowDialog(this);
    }

    private async Task<int> ShowThreeChoiceDialogAsync(Window owner, string title, string body, string primary, string secondary, string cancel)
    {
        var result = 0;
        var prompt = new Window
        {
            Title = title, Width = 460, SizeToContent = SizeToContent.Height, CanResize = false,
            Background = Surface, Foreground = Ink, WindowStartupLocation = WindowStartupLocation.CenterOwner
        };
        var primaryBtn = new Button { Content = primary, Background = Accent, Foreground = Brushes.White };
        primaryBtn.Click += (_, _) => { result = 1; prompt.Close(); };
        var secondaryBtn = new Button { Content = secondary };
        secondaryBtn.Click += (_, _) => { result = 2; prompt.Close(); };
        var cancelBtn = new Button { Content = cancel };
        cancelBtn.Click += (_, _) => { result = 0; prompt.Close(); };
        var stack = new StackPanel { Margin = new Thickness(20), Spacing = 14 };
        stack.Children.Add(Txt(body, 14));
        stack.Children.Add(Row(primaryBtn, secondaryBtn, cancelBtn));
        prompt.Content = stack;
        await prompt.ShowDialog(owner);
        return result;
    }

    private async Task OpenSubtitleEditAsync(string source)
    {
        var app = Path.Combine(workspace.Runtime.Current("subtitle-edit"), "Subtitle Edit.app");
        var info = new System.Diagnostics.ProcessStartInfo("/usr/bin/open") { UseShellExecute = false };
        foreach (var argument in new[] { "-a", app, source }) info.ArgumentList.Add(argument);
        using var process = System.Diagnostics.Process.Start(info) ?? throw new IOException("无法打开 Subtitle Edit。");
        await process.WaitForExitAsync();
        if (process.ExitCode != 0) throw new IOException("Subtitle Edit 启动失败，请在模型中心检查或修复。");
    }

    private async Task ExportAsync(string source)
    {
        ArtifactValidator.Validate(source);
        var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = text["export"], AllowMultiple = false });
        if (folders.FirstOrDefault()?.TryGetLocalPath() is not { } folder) return;
        var destination = await ArtifactExport.CopyAsync(source, folder);
        status.Text = workspace.Localization.Format("artifactExported", destination);
    }

    private async Task OpenStemMixerAsync(string path, string? projectId = null)
    {
        IReadOnlyList<string>? knownStems = null;
        if (!string.IsNullOrWhiteSpace(projectId) && workspace.Projects.Find(projectId) is { } proj)
            knownStems = proj.Artifacts.Select(a => a.Path).ToArray();
        var stems = StemMixerHtml.DiscoverSiblingStems(path, knownStems);
        if (stems.Count == 0) { await PreviewAsync(path); return; }
        using var server = new LocalWorkbenchServer();
        using var exportSession = new StemMixExportSession();
        var tracks = stems.Select(p => new StemTrack(Path.GetFileNameWithoutExtension(p), server.AddFile(p, StemMixerHtml.MimeType(p)))).ToArray();
        var dark = ActualThemeVariant == Avalonia.Styling.ThemeVariant.Dark;
        var title = Path.GetFileName(Path.GetDirectoryName(path) ?? path);
        var pageUri = server.AddPage(StemMixerHtml.Render(title, tracks, dark, workspace.Settings.EffectiveLanguage()));
        var view = new StudioWebView();
        view.NavigationStarted += (_, e) => e.Cancel = !server.Owns(e.Request);
        view.NewWindowRequested += (_, e) => e.Handled = true;
        var dialog = new Window { Title = L("多轨混音试听") + " · " + title, Width = 880, Height = 580, MinWidth = 640, MinHeight = 420,
            Background = Surface, Foreground = Ink, WindowStartupLocation = WindowStartupLocation.CenterOwner, Content = view };
        view.WebMessageReceived += async (_, e) =>
        {
            if (view.Source is not { } src || !server.Owns(src) || string.IsNullOrEmpty(e.Body) || e.Body.Length > StemMixExportSession.MaxChunkChars + 4096) return;
            string? msgId = null;
            try
            {
                using var doc = JsonDocument.Parse(e.Body);
                var root = doc.RootElement;
                var kind = root.TryGetProperty("kind", out var k) ? k.GetString() : null;
                msgId = root.TryGetProperty("id", out var idEl) ? idEl.GetString() : null;
                if (string.IsNullOrWhiteSpace(msgId)) return;
                if (kind == "export-mix-begin")
                {
                    if (!StemMixExportSession.TryParseBegin(e.Body, out var id, out var fileName, out var totalBytes, out var totalChunks))
                    {
                        await view.InvokeScript($"window.__auroraExportResult({JsonSerializer.Serialize(msgId)},'error',{JsonSerializer.Serialize("混音导出请求无效或超出 256 MB 限制。")})");
                        return;
                    }
                    var picked = await dialog.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
                    {
                        Title = text["export"],
                        SuggestedFileName = fileName,
                        DefaultExtension = "wav",
                        FileTypeChoices = [new FilePickerFileType("WAV") { Patterns = ["*.wav"], AppleUniformTypeIdentifiers = ["com.microsoft.waveform-audio"] }]
                    });
                    var dest = picked?.TryGetLocalPath();
                    if (string.IsNullOrWhiteSpace(dest))
                    {
                        await view.InvokeScript($"window.__auroraExportResult({JsonSerializer.Serialize(id)},'canceled','')");
                        return;
                    }
                    exportSession.Begin(id, dest, totalBytes, totalChunks);
                    await view.InvokeScript($"window.__auroraExportAck({JsonSerializer.Serialize(id)},0)");
                }
                else if (kind == "export-mix-chunk")
                {
                    var index = root.GetProperty("index").GetInt32();
                    var data = root.GetProperty("data").GetString() ?? "";
                    var next = exportSession.WriteChunk(msgId, index, data);
                    await view.InvokeScript($"window.__auroraExportAck({JsonSerializer.Serialize(msgId)},{next})");
                }
                else if (kind == "export-mix-commit")
                {
                    var saved = exportSession.Commit(msgId);
                    status.Text = workspace.Localization.Format("artifactExported", saved);
                    await view.InvokeScript($"window.__auroraExportResult({JsonSerializer.Serialize(msgId)},'saved',{JsonSerializer.Serialize(Path.GetFileName(saved))})");
                }
            }
            catch (Exception ex)
            {
                exportSession.Abort();
                if (!string.IsNullOrWhiteSpace(msgId))
                {
                    try { await view.InvokeScript($"window.__auroraExportResult({JsonSerializer.Serialize(msgId)},'error',{JsonSerializer.Serialize(ex.Message)})"); } catch { }
                }
            }
        };
        view.Source = pageUri;
        await dialog.ShowDialog(this);
    }

    private async Task PreviewAsync(string path, string? displayName = null)
    {
        var metadata = ArtifactValidator.Inspect(path);
        if (Path.GetExtension(path).Equals(".srt", StringComparison.OrdinalIgnoreCase))
        { await EditSubtitlesAsync(path); return; }
        if (Path.GetExtension(path).ToLowerInvariant() is ".mid" or ".midi")
        {
            var midiDialog = new Window { Title = text["previewFile"], Width = 560, Height = 280, Background = Surface, Foreground = Ink, WindowStartupLocation = WindowStartupLocation.CenterOwner };
            var close = ActionButton(text["ok"], () => { midiDialog.Close(); return Task.CompletedTask; });
            midiDialog.Content = new StackPanel { Margin = new Thickness(24), Spacing = 18, Children = {
                Txt(Path.GetFileName(path), 20, true),
                Txt(workspace.Localization.Format("midiPreviewHint", ArtifactValidator.MidiNoteCount(path))),
                Txt(ArtifactPresentation.Summary(metadata, workspace.Localization), 12),
                Txt(string.Join("\n", (metadata.Warnings ?? []).Select(L)), 12),
                Row(ActionButton(L("用默认程序打开"), () => OpenPathAsync(path)), close)
            } };
            await midiDialog.ShowDialog(this);
            return;
        }
        using var server = new LocalWorkbenchServer();
        var audio = server.AddFile(path, StemMixerHtml.MimeType(path));
        var html = "<!doctype html><meta charset='utf-8'><style>body{margin:0;font:16px system-ui;padding:26px;background:" + CssColor(Surface) + ";color:" + CssColor(Ink) + "}h3{overflow-wrap:anywhere}audio{width:100%}</style><h3>" + WebUtility.HtmlEncode(displayName ?? Path.GetFileName(path)) + "</h3><audio controls src='" + audio.AbsoluteUri + "'></audio>";
        var view = new StudioWebView { Source = server.AddPage(html) };
        view.NavigationStarted += (_, e) => e.Cancel = !server.Owns(e.Request);
        view.NewWindowRequested += (_, e) => e.Handled = true;
        var dialog = new Window { Title = text["previewFile"], Width = 580, Height = 250, Background = Surface, Foreground = Ink, Content = view, WindowStartupLocation = WindowStartupLocation.CenterOwner };
        await dialog.ShowDialog(this);
    }

    private Control MaintenancePage()
    {
        var content = VStack(Txt(text["health"], 20, true));
        content.Children.Add(Panel(VStack(Txt(RuntimeInformation.OSDescription + " · " + RuntimeInformation.ProcessArchitecture),
            Txt(".NET " + Environment.Version), Txt(text["healthEngines"] + " · " + workspace.Runtime.Models.Keys.Count(workspace.Runtime.IsReady)), Txt(workspace.Settings.AppDataRoot, 12))));
        content.Children.Add(Panel(VStack(Txt(text["workbenchCheck"], 20, true), Txt(text["checkHint"]),
            ActionButton(text["checkOpen"], () => { Navigate("workbench"); return Task.CompletedTask; }, "workbench-check"))));
        content.Children.Add(Row(ActionButton(L("打开引擎日志"), () => OpenPathAsync(Path.Combine(workspace.Settings.AppDataRoot, "EngineLogs"))),
        ActionButton(L("检查全部已安装模型"), async () =>
        {
            await ModelBatchAsync("check");
        }), ActionButton(text["diagnostics"], ExportDiagnosticsAsync)));
        if (workspace.RecoveryWarning is not null) content.Children.Add(Txt(text["error"] + ": " + workspace.RecoveryWarning));
        return Scroll(content);
    }

    private async Task ExportDiagnosticsAsync()
    {
        var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions { Title = text["diagnostics"], SuggestedFileName = "Aurora-Mac-diagnostics.json", ShowOverwritePrompt = true });
        if (file is null) return;
        var payload = new
        {
            app = "Aurora", version = CurrentMacVersion, platform = RuntimeInformation.OSDescription,
            architecture = RuntimeInformation.ProcessArchitecture.ToString(), dotnet = Environment.Version.ToString(),
            language = workspace.Settings.EffectiveLanguage(), modelDownloadsEnabled = true, installedEngines = workspace.Runtime.Models.Keys.Count(workspace.Runtime.IsReady),
            catalogCount = workspace.Catalog.Definitions.Count, tasks = workspace.Queue.Items.Count,
            embeddedWorkbenchLoaded = workbenchReady
        };
        await using var stream = await file.OpenWriteAsync(); stream.SetLength(0);
        await JsonSerializer.SerializeAsync(stream, payload, new JsonSerializerOptions { WriteIndented = true });
        status.Text = workspace.Localization.Format("artifactExported", file.Name);
    }

    private Control AboutPage()
    {
        var summary = ReleaseNotesCatalog.CurrentAndRecent(CurrentMacVersion, workspace.Settings.EffectiveLanguage(), 1).FirstOrDefault()?.Body ?? "";
        var actions = Row(
            ActionButton(L("检查程序更新"), () => CheckAppUpdateAsync(true)),
            ActionButton(L("更新日志"), ShowReleaseNotesAsync),
            ActionButton(L("反馈问题 / 建议"), () =>
            {
                var info = new System.Diagnostics.ProcessStartInfo("/usr/bin/open") { UseShellExecute = false };
                info.ArgumentList.Add("https://github.com/swy2018/Aurora-Audio-Studio/issues/new/choose");
                System.Diagnostics.Process.Start(info)?.Dispose();
                return Task.CompletedTask;
            }),
            ActionButton(text["openFolder"] + " · Licenses", () => OpenPathAsync(Path.Combine(AppContext.BaseDirectory, "Licenses"))));
        return Scroll(Panel(VStack(Txt("Aurora Audio Studio", 30, true), Txt(CurrentMacVersion + " · Apple Silicon", 14),
            Txt(text["aboutBody"]), Rule(), Txt(L("更新日志"), 18, true), Txt(summary, 13), Rule(), Txt(text["aboutScope"]),
            Txt("GPL-3.0-only · Noto Sans JP / SIL OFL 1.1", 12),
            actions,
            ActionButton(L("rollbackApp"), () => CheckAppUpdateAsync(true, rollback: true), "rollback-app"),
            Txt(L("rollbackHint"), 12))));
    }

    private async Task ShowReleaseNotesAsync()
    {
        var notes = ReleaseNotesCatalog.CurrentAndRecent(CurrentMacVersion, workspace.Settings.EffectiveLanguage());
        var list = VStack();
        list.Spacing = 16;
        foreach (var note in notes)
        {
            var head = Row(Txt($"Aurora {note.Version}", 18, true), Txt(note.Date, 12));
            if (note.IsCurrent)
                head.Children.Add(new Border { Padding = new Thickness(8, 3), CornerRadius = new CornerRadius(7), Background = AccentSoft, Child = Txt(L("currentVersion"), 11, true) });
            list.Children.Add(VStack(head, Txt(note.Body, 13)));
        }
        var dialog = new Window { Title = L("releaseNotesTitle"), Width = 620, Height = 560, MinWidth = 420, Background = Surface, Foreground = Ink, WindowStartupLocation = WindowStartupLocation.CenterOwner };
        var close = ActionButton(L("close"), () => { dialog.Close(); return Task.CompletedTask; });
        dialog.Content = new Grid { Margin = new Thickness(24), RowDefinitions = new RowDefinitions("*,Auto"), RowSpacing = 16,
            Children = { new ScrollViewer { Content = list }, new Border { [Grid.RowProperty] = 1, HorizontalAlignment = HorizontalAlignment.Right, Child = close } } };
        await dialog.ShowDialog(this);
    }

    private void ShowWorkbench()
    {
        if (workbenchHost is not null) return;
        webServer = new LocalWorkbenchServer();
        using var font = AssetLoader.Open(new Uri("avares://Aurora/Assets/Fonts/NotoSansJP.ttf"));
        using var fontBytes = new MemoryStream(); font.CopyTo(fontBytes);
        var fontUri = webServer.AddResource(fontBytes.ToArray(), "font/ttf");
        var html = """
            <!doctype html><html lang="zh-CN"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width, initial-scale=1">
            <style>
            @font-face{font-family:Noto;src:url('FONT_URI')}*{box-sizing:border-box}body{margin:0;padding:32px;color:INK_COLOR;background:SURFACE_COLOR;font:15px -apple-system,'PingFang SC',sans-serif}html:lang(ja-JP) body{font-family:Noto,sans-serif}h1{font-size:25px;margin:0 0 12px}p{color:MUTED_COLOR;line-height:1.7}label{display:block;margin:22px 0 9px;font-weight:600}textarea{width:100%;min-height:145px;border:1px solid LINE_COLOR;border-radius:9px;padding:14px;background:CANVAS_COLOR;color:INK_COLOR;font:inherit;resize:vertical}button{padding:12px 20px;background:ACCENT_COLOR;color:ON_ACCENT_COLOR;border:0;border-radius:8px;font:inherit;margin:14px 0}audio{display:block;width:100%;margin:20px 0}input{font:inherit}#reply{padding:16px;background:ACCENT_SOFT_COLOR;border-radius:8px;white-space:pre-wrap;overflow-wrap:anywhere}
            </style></head><body><h1 id="heading"></h1><p id="hint"></p><label id="inputLabel" for="draft"></label><textarea id="draft"></textarea><button id="send"></button><div id="reply" role="status"></div><label id="audioLabel" for="file"></label><button id="file"></button><span id="fileName"></span><audio id="audio" controls></audio>
            <script>
            window.setLanguage=function(t){document.documentElement.lang=t.language;heading.textContent=t.heading;hint.textContent=t.hint;inputLabel.textContent=t.input;send.textContent=t.send;audioLabel.textContent=t.audio;file.textContent=t.choose};
            window.hostReady=function(){invokeCSharpAction(JSON.stringify({kind:'ready'}))};
            send.onclick=()=>invokeCSharpAction(JSON.stringify({kind:'echo',value:draft.value}));
            window.receive=function(value){reply.textContent=value};
            file.onclick=()=>invokeCSharpAction(JSON.stringify({kind:'pick-audio'}));window.loadAudio=function(url,name){audio.pause();audio.src=url;fileName.textContent=name};
            </script></body></html>
            """.Replace("FONT_URI", fontUri.AbsoluteUri, StringComparison.Ordinal)
            .Replace("INK_COLOR", CssColor(Ink), StringComparison.Ordinal)
            .Replace("SURFACE_COLOR", CssColor(Surface), StringComparison.Ordinal)
            .Replace("MUTED_COLOR", CssColor(Muted), StringComparison.Ordinal)
            .Replace("LINE_COLOR", CssColor(Line), StringComparison.Ordinal)
            .Replace("CANVAS_COLOR", CssColor(Canvas), StringComparison.Ordinal)
            .Replace("ACCENT_COLOR", CssColor(Accent), StringComparison.Ordinal)
            .Replace("ON_ACCENT_COLOR", CssColor(OnAccent), StringComparison.Ordinal)
            .Replace("ACCENT_SOFT_COLOR", CssColor(AccentSoft), StringComparison.Ordinal);
        workbench = new NativeWebView();
        var hostStatus = Txt(text["webLoading"], 12);
        Uri? previousAudio = null;
        var failed = false;
        var timeout = new Avalonia.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(15) };
        timeout.Tick += (_, _) => { timeout.Stop(); if (!workbenchReady) { failed = true; hostStatus.Text = text["webFailure"]; } };
        Closed += (_, _) => timeout.Stop();
        workbench.NavigationStarted += (_, e) =>
        {
            if (!webServer.Owns(e.Request)) { e.Cancel = true; return; }
            workbenchLoaded = false; workbenchReady = false; failed = false; timeout.Start(); hostStatus.Text = text["webLoading"];
        };
        workbench.NewWindowRequested += (_, e) => e.Handled = true;
        workbench.NavigationCompleted += async (_, e) =>
        {
            if (!e.IsSuccess) { timeout.Stop(); failed = true; hostStatus.Text = text["webFailure"]; return; }
            workbenchLoaded = true;
            await SafeAsync(async () => { await UpdateWorkbenchLanguageAsync(); await workbench.InvokeScript("window.hostReady()"); });
        };
        workbench.WebMessageReceived += async (_, e) =>
        {
            await SafeAsync(async () =>
            {
                if (workbench.Source is not { } uri || !webServer.Owns(uri) || e.Body is null || e.Body.Length > 65536) return;
                using var message = JsonDocument.Parse(e.Body);
                if (message.RootElement.GetProperty("kind").GetString() == "ready") { timeout.Stop(); failed = false; workbenchReady = true; hostStatus.Text = text["webReady"]; }
                else if (message.RootElement.GetProperty("kind").GetString() == "pick-audio")
                {
                    var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
                    { Title = text["webAudio"], AllowMultiple = false, FileTypeFilter = [new FilePickerFileType("WAV") { Patterns = ["*.wav"], AppleUniformTypeIdentifiers = ["com.microsoft.waveform-audio"] }] });
                    var path = files.FirstOrDefault()?.TryGetLocalPath();
                    if (path is null) return;
                    ArtifactValidator.Validate(path);
                    var audio = webServer.AddFile(path, "audio/wav");
                    await workbench.InvokeScript("window.loadAudio(" + JsonSerializer.Serialize(audio.AbsoluteUri) + "," + JsonSerializer.Serialize(Path.GetFileName(path)) + ")");
                    webServer.Remove(previousAudio); previousAudio = audio;
                }
                else if (message.RootElement.GetProperty("kind").GetString() == "echo")
                {
                    var reply = text["received"] + message.RootElement.GetProperty("value").GetString();
                    await workbench.InvokeScript("window.receive(" + JsonSerializer.Serialize(reply) + ")");
                    hostStatus.Text = text["webReady"];
                }
            });
        };
        var container = new Grid { RowDefinitions = new RowDefinitions("Auto,*") };
        var retry = ActionButton(text["retryWeb"], () => { workbench.Source = webServer.AddPage(html); return Task.CompletedTask; });
        var toolbar = Row(hostStatus, retry); toolbar.Margin = new Thickness(8, 0, 8, 10);
        container.Children.Add(toolbar);
        Grid.SetRow(workbench, 1); container.Children.Add(workbench);
        workbenchHost = new Border { Margin = new Thickness(28, 24), Child = container, Background = Surface };
        body.Children.Add(workbenchHost);
        workbench.Source = webServer.AddPage(html);
        languageUpdates.Add(() => { retry.Content = text["retryWeb"]; hostStatus.Text = text[workbenchReady ? "webReady" : failed ? "webFailure" : "webLoading"]; _ = SafeAsync(UpdateWorkbenchLanguageAsync); });
    }

    private async Task UpdateWorkbenchLanguageAsync()
    {
        if (!workbenchLoaded || workbench?.Source is not { } uri || webServer is null || !webServer.Owns(uri)) return;
        var labels = new { language = workspace.Settings.EffectiveLanguage(), heading = text["workbenchCheck"], hint = text["checkHint"], input = text["webInput"], send = text["sendHost"], audio = text["webAudio"], choose = text["chooseWav"] };
        await workbench.InvokeScript("window.setLanguage(" + JsonSerializer.Serialize(labels) + ")");
    }
}
