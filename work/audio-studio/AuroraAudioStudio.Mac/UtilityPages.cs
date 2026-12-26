using System.Net;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using AuroraAudioStudio.Core;
using AuroraAudioStudio.Services;

namespace AuroraAudioStudio.Mac;

public sealed partial class MainWindow
{
    private LocalWorkbenchServer? utilityPreviewServer;
    private CancellationTokenSource? utilityInspectCancellation;
    private readonly Dictionary<string, string> utilitySelection = [];
    private readonly Dictionary<string, List<(DateTime At, string Key, object[] Args)>> utilityLogs = [];

    private Control UtilityPage(string feature)
    {
        var draft = workspace.Drafts[feature];
        if (!utilityLogs.ContainsKey(feature)) utilityLogs[feature] = [];
        var logs = utilityLogs[feature];
        var titleKey = feature switch { "separation" => "新建分轨任务", "transcription" => "新建扒谱任务", _ => "新建字幕任务" };
        var outputHint = feature switch { "separation" => "输出为可继续混音的独立 WAV 音轨。", "transcription" => "处理结果会保存为标准 MIDI 文件。", _ => "处理结果会保存到视频字幕成品目录。" };
        var form = VStack(Txt(L(titleKey), 22, true), Txt(text[feature + "Desc"]));
        var inputMetadata = Txt("", 12);
        var sourceList = new ListBox { MinHeight = 112, MaxHeight = 180, HorizontalAlignment = HorizontalAlignment.Stretch };
        AutomationProperties.SetAutomationId(sourceList, "utility-sources");
        sourceList.ItemsSource = draft.Sources.Select(p => Path.GetFileName(p) + (File.Exists(p) ? "  ·  " + Path.GetExtension(p).TrimStart('.').ToUpperInvariant() : "  ·  " + text["missingSource"])).ToArray();
        var preview = new Grid { MinHeight = 140, MaxHeight = 230, ClipToBounds = true };
        var emptyPreview = VStack(Txt("♫", 26, true), Txt(L("选择素材后可在此预览"), 12));
        foreach (var label in emptyPreview.Children.OfType<TextBlock>()) label.TextAlignment = TextAlignment.Center;
        emptyPreview.VerticalAlignment = VerticalAlignment.Center; emptyPreview.HorizontalAlignment = HorizontalAlignment.Center;
        preview.Children.Add(emptyPreview);
        void Preview(string? path)
        {
            utilityPreviewServer?.Dispose(); utilityPreviewServer = null;
            preview.Children.Clear();
            if (path is null || !File.Exists(path)) { preview.Children.Add(emptyPreview); return; }
            var ext = Path.GetExtension(path).ToLowerInvariant();
            var mime = ext switch
            {
                ".wav" or ".mp3" or ".m4a" or ".flac" or ".aac" or ".ogg" => StemMixerHtml.MimeType(path),
                ".mp4" => "video/mp4",
                ".mov" => "video/quicktime",
                ".webm" => "video/webm",
                _ => ""
            };
            if (mime.Length == 0) { preview.Children.Add(Txt(text["previewUnsupported"], 12)); return; }
            utilityPreviewServer = new LocalWorkbenchServer();
            var server = utilityPreviewServer;
            var media = server.AddFile(path, mime);
            var tag = mime.StartsWith("video") ? "video" : "audio";
            var html = "<!doctype html><meta charset='utf-8'><style>body{margin:0;padding:12px;background:#eff7f3;color:#17241f;font:13px system-ui}audio,video{width:100%;max-height:180px}p{overflow-wrap:anywhere}</style><p>" + WebUtility.HtmlEncode(Path.GetFileName(path)) + "</p><" + tag + " controls preload='metadata' src='" + media.AbsoluteUri + "'></" + tag + ">";
            html = html.Replace("#eff7f3", CssColor(Pane)).Replace("#17241f", CssColor(Ink));
            var view = new StudioWebView { MinHeight = tag == "video" ? 210 : 140 };
            view.NavigationStarted += (_, e) => e.Cancel = !server.Owns(e.Request);
            view.NewWindowRequested += (_, e) => e.Handled = true;
            preview.Children.Add(view); view.Source = server.AddPage(html);
        }
        sourceList.SelectionChanged += async (_, _) =>
        {
            if (sourceList.SelectedIndex < 0 || sourceList.SelectedIndex >= draft.Sources.Count) return;
            draft.Source = draft.Sources[sourceList.SelectedIndex]; utilitySelection[feature] = draft.Source; Preview(draft.Source);
            var path = draft.Source;
            utilityInspectCancellation?.Cancel();
            utilityInspectCancellation?.Dispose();
            var inspectCts = new CancellationTokenSource();
            utilityInspectCancellation = inspectCts;
            inputMetadata.Text = L("inputInspecting");
            try
            {
                var info = await MediaInputPolicy.InspectAsync(path, workspace.Settings.Current.LocalAiRoot, inspectCts.Token);
                if (!inspectCts.IsCancellationRequested && current == feature && draft.Source == path) inputMetadata.Text = workspace.Localization.Format("audioSummary", ArtifactPresentation.Duration(info.DurationSeconds), info.SampleRate, info.Channels);
            }
            catch (OperationCanceledException) { }
            catch (Exception ex) { if (!inspectCts.IsCancellationRequested && current == feature && draft.Source == path) inputMetadata.Text = workspace.Localization.Format("inputCheckFailed", L(ex.Message)); }
        };
        var add = ActionButton(L("添加素材"), async () =>
        {
            var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions { Title = L("添加素材"), AllowMultiple = true,
                FileTypeFilter = [new FilePickerFileType("Audio / Video") { Patterns = MediaInputPolicy.Extensions(feature).Select(ext => "*" + ext).ToArray(), AppleUniformTypeIdentifiers = ["public.audio", "public.movie"] }] });
            var added = 0;
            foreach (var file in files)
            {
                var path = file.TryGetLocalPath();
                if (path is null || !MediaInputPolicy.IsSupported(feature, path) || draft.Sources.Contains(path, StringComparer.Ordinal)) continue;
                draft.Sources.Add(path); added++;
            }
            if (added == 0) return;
            draft.Source = draft.Sources[0]; logs.Add((DateTime.Now, "sourcesAddedActivity", [added]));
            workspace.SaveDrafts(); RenderPage();
        }, "utility-add-sources");
        var removeSelected = ActionButton(L("移除选中"), () =>
        {
            if (sourceList.SelectedIndex < 0 || sourceList.SelectedIndex >= draft.Sources.Count) return Task.CompletedTask;
            draft.Sources.RemoveAt(sourceList.SelectedIndex);
            draft.Source = draft.Sources.FirstOrDefault() ?? "";
            if (draft.Sources.Count == 0) utilitySelection.Remove(feature);
            else utilitySelection[feature] = draft.Source;
            workspace.SaveDrafts(); RenderPage(); return Task.CompletedTask;
        }, "utility-remove-source");
        removeSelected.IsEnabled = false;
        sourceList.SelectionChanged += (_, _) => removeSelected.IsEnabled = sourceList.SelectedIndex >= 0 && sourceList.SelectedIndex < draft.Sources.Count;
        var clear = ActionButton(L("清空"), () => { draft.Sources.Clear(); draft.Source = ""; utilitySelection.Remove(feature); workspace.SaveDrafts(); RenderPage(); return Task.CompletedTask; }, "utility-clear-sources");
        var sourceHeading = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto,Auto,Auto"), ColumnSpacing = 8, MinHeight = 40 };
        var sourceTitle = Txt(L("源文件与批处理"), 15, true); sourceTitle.VerticalAlignment = VerticalAlignment.Center;
        sourceHeading.Children.Add(sourceTitle);
        add.VerticalAlignment = VerticalAlignment.Center; removeSelected.VerticalAlignment = VerticalAlignment.Center; clear.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(add, 1); Grid.SetColumn(removeSelected, 2); Grid.SetColumn(clear, 3);
        sourceHeading.Children.Add(add); sourceHeading.Children.Add(removeSelected); sourceHeading.Children.Add(clear);
        var sources = VStack(sourceHeading, sourceList, Txt(text["batchSourcesHint"], 12));
        var sourceGrid = new Grid { ColumnDefinitions = new ColumnDefinitions("3*,2*"), RowDefinitions = new RowDefinitions("Auto,Auto"), ColumnSpacing = 18, RowSpacing = 12 };
        sourceGrid.Children.Add(sources);
        var previewPanel = Panel(preview, "#EFF7F3"); previewPanel.Padding = new Thickness(10); previewPanel.ClipToBounds = true; Grid.SetColumn(previewPanel, 1); sourceGrid.Children.Add(previewPanel);
        form.Children.Add(sourceGrid);
        form.Children.Add(inputMetadata);
        form.Children.Add(Rule()); form.Children.Add(Txt(L("处理引擎"), 15, true));
        var models = workspace.Catalog.Definitions.Where(m => m.Feature == feature && m.IsRunnable && workspace.Runtime.Models.ContainsKey(m.Id)).ToArray();
        var model = new ComboBox { ItemsSource = models.Select(workspace.Catalog.DisplayName).ToArray(), SelectedIndex = Math.Max(0, Array.FindIndex(models, m => m.Id == draft.ModelId)), HorizontalAlignment = HorizontalAlignment.Stretch };
        AutomationProperties.SetAutomationId(model, "utility-model");
        var presetKeys = new[] { "fast", "recommended", "quality", "custom" };
        var preset = new ComboBox { ItemsSource = new[] { L("快速草稿"), L("推荐质量"), L("高质量"), L("customPreset") }, SelectedIndex = Math.Max(0, Array.IndexOf(presetKeys, draft.Option)), HorizontalAlignment = HorizontalAlignment.Stretch };
        var applyingPreset = false;
        var suitability = Txt("", 12);
        void DescribeModel() => suitability.Text = L(draft.ModelId switch { "transkun" or "piano" => "pianoSuitability", "yourmt3" => "multiInstrumentSuitability", "basic-pitch" => "basicPitchSuitability", "qwen3-asr-06b" or "qwen3-asr-17b" => "qwen3AsrSuitability", _ => "presetModelOnly" }) + "\n" + L("macUtilityDevicePolicy");
        AutomationProperties.SetAutomationId(preset, "utility-preset");
        var track = new ComboBox { ItemsSource = new[] { L("二轨：人声 + 伴奏"), L("多轨：完整分轨") }, SelectedIndex = draft.TrackMode == "multi-stem" ? 1 : 0, HorizontalAlignment = HorizontalAlignment.Stretch };
        model.SelectionChanged += (_, _) =>
        {
            if (model.SelectedIndex < 0) return;
            draft.ModelId = models[model.SelectedIndex].Id;
            if (!applyingPreset)
            {
                // ComboBox events fire synchronously: update the whole selection before allowing
                // preset reconciliation, otherwise the old track mode can undo a manual model choice.
                applyingPreset = true;
                try
                {
                    draft.Option = "custom";
                    preset.SelectedIndex = 3;
                    if (feature == "separation")
                    {
                        draft.TrackMode = draft.ModelId == "roformer-vocals" ? "two-stem" : "multi-stem";
                        track.SelectedIndex = draft.TrackMode == "two-stem" ? 0 : 1;
                    }
                }
                finally { applyingPreset = false; }
            }
            DescribeModel();
        };
        AutomationProperties.SetAutomationId(track, "utility-track-mode");
        void ApplyPreset()
        {
            if (applyingPreset || preset.SelectedIndex < 0 || track.SelectedIndex < 0) return;
            draft.Option = presetKeys[preset.SelectedIndex]; draft.TrackMode = track.SelectedIndex == 1 ? "multi-stem" : "two-stem";
            if (draft.Option == "custom")
            {
                if (feature == "separation" && draft.TrackMode != (draft.ModelId == "roformer-vocals" ? "two-stem" : "multi-stem"))
                {
                    applyingPreset = true;
                    try { model.SelectedIndex = Array.FindIndex(models, m => m.Id == UtilityPresets.Model(feature, draft.TrackMode, "recommended")); }
                    finally { applyingPreset = false; }
                }
                return;
            }
            draft.ModelId = UtilityPresets.Model(feature, draft.TrackMode, draft.Option);
            applyingPreset = true;
            try { model.SelectedIndex = Array.FindIndex(models, m => m.Id == draft.ModelId); }
            finally { applyingPreset = false; }
            DescribeModel();
        }
        preset.SelectionChanged += (_, _) => ApplyPreset(); track.SelectionChanged += (_, _) => ApplyPreset();
        var modelRow = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 12 };
        model.VerticalAlignment = VerticalAlignment.Center; modelRow.Children.Add(model);
        var manageModel = ActionButton(L("模型管理"), () => { Navigate("models"); return Task.CompletedTask; });
        manageModel.VerticalAlignment = VerticalAlignment.Center; Grid.SetColumn(manageModel, 1); modelRow.Children.Add(manageModel);
        form.Children.Add(modelRow);
        var options = new Grid { ColumnDefinitions = new ColumnDefinitions(feature == "separation" ? "*,*" : "*"), ColumnSpacing = 12 };
        if (feature == "separation") options.Children.Add(Field(L("分轨模式"), track));
        var presetField = Field(L("处理预设"), preset); if (feature == "separation") Grid.SetColumn(presetField, 1); options.Children.Add(presetField); form.Children.Add(options);
        if (feature == "subtitles")
        {
            var keys = new[] { "auto", "zh", "en", "ja", "ko", "fr", "de", "es" };
            var language = new ComboBox { ItemsSource = new[] { L("自动识别"), L("中文"), "English", "日本語", "한국어", "Français", "Deutsch", "Español" }, SelectedIndex = Math.Max(0, Array.IndexOf(keys, draft.SourceLanguage)), HorizontalAlignment = HorizontalAlignment.Stretch };
            AutomationProperties.SetAutomationId(language, "utility-source-language");
            language.SelectionChanged += (_, _) => { if (language.SelectedIndex >= 0) draft.SourceLanguage = keys[language.SelectedIndex]; };
            form.Children.Add(Field(L("素材语言"), language));
        }
        form.Children.Add(Txt(L(outputHint), 12));
        if (feature == "transcription") form.Children.Add(ActionButton(L("scorePrepare"), () => PrepareScoreAsync(), "score-prepare"));
        DescribeModel(); form.Children.Add(suitability);
        var run = ActionButton(L("开始处理"), () => RunUtilityAsync(feature)); run.Classes.Add("primary");
        var installModel = ActionButton(L("installModel"), async () => { await InstallFromFeatureAsync(draft.ModelId); if (current == feature) RenderPage(); }, "install-utility-model");
        void UpdateRun()
        {
            run.IsEnabled = draft.Sources.Count > 0 && !utilityRunning.Contains(feature) && modelOperation is null && !workspace.Settings.Current.SafeMode && workspace.StorageWarning is null;
            installModel.IsVisible = !workspace.Engines.IsAvailable(draft.ModelId);
            installModel.IsEnabled = modelOperation is null && !workspace.Settings.Current.SafeMode;
        }
        model.SelectionChanged += (_, _) => UpdateRun(); UpdateRun();
        AutomationProperties.SetAutomationId(run, "utility-run");
        var cancelBatch = ActionButton(L("取消本批任务"), async () =>
        {
            if (utilityBatchTaskIds.TryGetValue(feature, out var ids))
                await Task.WhenAll(ids.ToArray().Select(workspace.Queue.CancelAsync));
        }, "utility-cancel-batch");
        cancelBatch.IsVisible = utilityRunning.Contains(feature);
        var buttons = new WrapPanel();
        foreach (var item in new Control[] { run, cancelBatch, ActionButton(L("打开成品目录"), () => OpenPathAsync(workspace.Settings.Current.OutputRoot)), ActionButton(text["saveProject"], async () => { await workspace.SaveProjectAsync(draft); status.Text = text["saved"]; }, "save-utility-project") })
        { item.Margin = new Thickness(0, 0, 10, 6); buttons.Children.Add(item); }
        form.Children.Add(buttons);
        form.Children.Add(installModel);
        var logPanel = VStack(Txt(L("任务动态"), 18, true), Txt(L("当前会话的状态与处理记录"), 12),
            Panel(VStack(Txt(L("当前状态"), 12), Txt(utilityRunning.Contains(feature) ? L("正在处理 · 可在任务中心查看进度或取消") : draft.Sources.Count == 0 ? L("等待添加素材") : text["waitingForModel"], 15, true))));
        if (lastUtilityOutputs.TryGetValue(feature, out var lastOut) && (File.Exists(lastOut.Path) || Directory.Exists(lastOut.Path)))
        {
            var handoffActions = Row(
                ActionButton(L("预览"), () => feature == "separation" && StemMixerHtml.DiscoverSiblingStems(lastOut.Path).Count >= 2 ? OpenStemMixerAsync(lastOut.Path) : File.Exists(lastOut.Path) ? PreviewAsync(lastOut.Path) : OpenPathAsync(lastOut.Path)),
                ActionButton(L("打开位置"), () => OpenPathAsync(File.Exists(lastOut.Path) ? Path.GetDirectoryName(lastOut.Path)! : lastOut.Path)));
            if (feature == "separation" && !string.IsNullOrWhiteSpace(lastOut.ProjectId))
                handoffActions.Children.Add(ActionButton(L("sendStemsToMidi"), () => StageMidiAsync(workspace.Projects.TranscriptionSources(lastOut.ProjectId))));
            logPanel.Children.Add(Panel(VStack(Txt(Path.GetFileName(lastOut.Path), 13, true), handoffActions)));
        }
        logPanel.Children.Add(Txt(L("输出位置"), 14, true));
        logPanel.Children.Add(Txt(workspace.Settings.Current.OutputRoot, 12));
        logPanel.Children.Add(Rule());
        logPanel.Children.Add(Txt(logs.Count == 0 ? text["utilityReady"] : string.Join(Environment.NewLine, logs.TakeLast(200).Select(entry => $"{entry.At:HH:mm:ss}  " + workspace.Localization.Format(entry.Key, entry.Args))), 12));
        logPanel.Children.Add(ActionButton(L("清空记录"), () => { logs.Clear(); RenderPage(); return Task.CompletedTask; }));
        var layout = new Grid { ColumnDefinitions = new ColumnDefinitions("3*,2*"), RowDefinitions = new RowDefinitions("Auto,Auto"), ColumnSpacing = 14, RowSpacing = 14 };
        DragDrop.SetAllowDrop(layout, true);
        layout.AddHandler(DragDrop.DragOverEvent, (_, e) =>
        {
            e.DragEffects = e.DataTransfer.TryGetFiles() is { Length: > 0 } ? DragDropEffects.Copy : DragDropEffects.None;
            e.Handled = true;
        });
        layout.AddHandler(DragDrop.DropEvent, async (_, e) =>
        {
            var dropped = e.DataTransfer.TryGetFiles();
            if (dropped is null || dropped.Length == 0) return;
            var localPaths = dropped.Select(item => item.TryGetLocalPath()).Where(p => !string.IsNullOrWhiteSpace(p)).Cast<string>().ToArray();
            if (localPaths.Length == 0) return;
            e.Handled = true;
            var dropFeature = feature;
            var existingSet = new HashSet<string>(draft.Sources, StringComparer.Ordinal);
            var (collected, folderPaths) = await Task.Run(() =>
            {
                const int MaxFolderFiles = 200;
                var files = new List<string>();
                var fromFolderSet = new HashSet<string>(StringComparer.Ordinal);
                var seen = new HashSet<string>(existingSet, StringComparer.Ordinal);
                var folderRemaining = MaxFolderFiles;
                foreach (var p in localPaths)
                {
                    if (Directory.Exists(p))
                    {
                        if (folderRemaining <= 0) continue;
                        var q = new Queue<(string Dir, int Depth)>();
                        q.Enqueue((p, 0));
                        while (q.Count > 0 && folderRemaining > 0)
                        {
                            var (dir, depth) = q.Dequeue();
                            string[] dirFiles;
                            try { dirFiles = Directory.GetFiles(dir); }
                            catch { continue; }
                            Array.Sort(dirFiles, StringComparer.OrdinalIgnoreCase);
                            foreach (var f in dirFiles)
                            {
                                if (folderRemaining <= 0) break;
                                if (!MediaInputPolicy.IsSupported(dropFeature, f)) continue;
                                try { if ((File.GetAttributes(f) & FileAttributes.ReparsePoint) != 0) continue; }
                                catch { continue; }
                                if (!seen.Add(f)) continue;
                                files.Add(f);
                                fromFolderSet.Add(f);
                                folderRemaining--;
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
                                    try { if ((File.GetAttributes(sub) & FileAttributes.ReparsePoint) != 0) continue; }
                                    catch { continue; }
                                    q.Enqueue((sub, depth + 1));
                                }
                            }
                            catch { }
                        }
                    }
                    else if (MediaInputPolicy.IsSupported(dropFeature, p) && seen.Add(p))
                    {
                        files.Add(p);
                    }
                }
                return (files, fromFolderSet);
            });
            if (current != dropFeature || collected.Count == 0) return;
            var addedCount = 0;
            var folderAddedCount = 0;
            foreach (var f in collected)
            {
                if (draft.Sources.Contains(f, StringComparer.Ordinal)) continue;
                draft.Sources.Add(f);
                addedCount++;
                if (folderPaths.Contains(f)) folderAddedCount++;
            }
            if (addedCount > 0)
            {
                draft.Source = draft.Sources[0];
                logs.Add((DateTime.Now, "sourcesAddedActivity", [addedCount]));
                if (folderAddedCount > 0) status.Text = workspace.Localization.Format("folderDropLimitHint", folderAddedCount);
                workspace.SaveDrafts();
                RenderPage();
            }
        });
        var main = Panel(form); var side = Panel(logPanel, "#EFF7F3");
        layout.Children.Add(main); Grid.SetColumn(side, 1); layout.Children.Add(side);
        layout.SizeChanged += (_, e) =>
        {
            var stacked = e.NewSize.Width < 1180;
            layout.ColumnDefinitions[0].Width = new GridLength(stacked ? 1 : 3, GridUnitType.Star);
            layout.ColumnDefinitions[1].Width = stacked ? new GridLength(0) : new GridLength(2, GridUnitType.Star);
            Grid.SetColumn(side, stacked ? 0 : 1); Grid.SetRow(side, stacked ? 1 : 0);
        };
        sourceGrid.SizeChanged += (_, e) =>
        {
            var stacked = e.NewSize.Width < 700;
            sourceGrid.ColumnDefinitions[0].Width = new GridLength(stacked ? 1 : 3, GridUnitType.Star);
            sourceGrid.ColumnDefinitions[1].Width = stacked ? new GridLength(0) : new GridLength(2, GridUnitType.Star);
            Grid.SetColumn(previewPanel, stacked ? 0 : 1); Grid.SetRow(previewPanel, stacked ? 1 : 0);
        };
        if (draft.Sources.Count > 0)
            sourceList.SelectedIndex = Math.Max(0, draft.Sources.IndexOf(utilitySelection.GetValueOrDefault(feature, draft.Source)));
        return Scroll(layout);
    }
}
