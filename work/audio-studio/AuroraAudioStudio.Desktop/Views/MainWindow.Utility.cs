using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using AuroraAudioStudio.Services;

namespace AuroraAudioStudio.Desktop.Views;

public sealed partial class MainWindow
{
    private CancellationTokenSource? utilityInspectCts;
    private readonly HashSet<string> runningUtilities = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, List<string>> utilityLogs = new(StringComparer.OrdinalIgnoreCase);

    private Control UtilityPage(string feature)
    {
        var draft = workspace.GetDraft(feature);
        if (!utilityLogs.TryGetValue(feature, out var logs))
        {
            logs = [];
            utilityLogs[feature] = logs;
        }

        var models = workspace.Catalog.GetStates()
            .Where(m => m.Feature == feature && (workspace.Catalog.Find(m.Id)?.IsRunnable ?? true))
            .ToArray();
        if (string.IsNullOrWhiteSpace(draft.ModelId) || !models.Any(m => m.Id == draft.ModelId))
        {
            draft = draft with { ModelId = models.FirstOrDefault(m => m.Installed)?.Id ?? models.FirstOrDefault()?.Id ?? "" };
            workspace.SaveDraft(feature, draft, out _);
        }

        var sourceList = new ListBox
        {
            MinHeight = 110,
            MaxHeight = 180,
            ItemsSource = draft.Sources.Select(p => $"{Path.GetFileName(p)}  ·  {(File.Exists(p) ? Path.GetExtension(p).TrimStart('.').ToUpperInvariant() : workspace.L("文件不存在"))}").ToArray()
        };
        var mediaInfoLabel = Txt("", 12);
        sourceList.SelectionChanged += async (_, _) =>
        {
            if (sourceList.SelectedIndex < 0 || sourceList.SelectedIndex >= draft.Sources.Count) return;
            var path = draft.Sources[sourceList.SelectedIndex];
            draft = draft with { SelectedPath = path };
            workspace.SaveDraft(feature, draft, out _);
            utilityInspectCts?.Cancel();
            utilityInspectCts?.Dispose();
            var cts = new CancellationTokenSource();
            utilityInspectCts = cts;
            mediaInfoLabel.Text = workspace.L("inputInspecting");
            try
            {
                var info = await MediaInputPolicy.InspectAsync(path, workspace.Settings.Current.LocalAiRoot, cts.Token);
                if (!cts.IsCancellationRequested)
                    mediaInfoLabel.Text = workspace.Format("audioSummary", ArtifactPresentation.Duration(info.DurationSeconds), info.SampleRate, info.Channels);
            }
            catch (OperationCanceledException) { }
            catch (Exception ex)
            {
                if (!cts.IsCancellationRequested)
                    mediaInfoLabel.Text = workspace.Format("inputCheckFailed", workspace.L(ex.Message));
            }
        };

        var addBtn = ActionButton(workspace.L("添加素材"), async () =>
        {
            var patterns = MediaInputPolicy.Extensions(feature).Select(ext => "*" + ext).ToArray();
            var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = workspace.L("添加素材"),
                AllowMultiple = true,
                FileTypeFilter = [new FilePickerFileType("Media") { Patterns = patterns }]
            });
            var sources = new List<string>(draft.Sources);
            var added = 0;
            foreach (var f in files)
            {
                var p = f.TryGetLocalPath();
                if (p is not null && MediaInputPolicy.IsSupported(feature, p) && !sources.Contains(p, StringComparer.OrdinalIgnoreCase))
                {
                    sources.Add(p);
                    added++;
                }
            }
            if (added > 0)
            {
                workspace.SaveDraft(feature, draft with { Sources = sources, SelectedPath = sources[0] }, out _);
                Render();
            }
        });
        var clearBtn = ActionButton(workspace.L("清空"), () =>
        {
            workspace.SaveDraft(feature, draft with { Sources = [], SelectedPath = "" }, out _);
            Render();
            return Task.CompletedTask;
        });

        var modelBox = new ComboBox
        {
            ItemsSource = models.Select(m => $"{m.Name} ({(m.Installed ? workspace.L("已安装") : workspace.L("未安装"))})").ToArray(),
            SelectedIndex = Math.Max(0, Array.FindIndex(models, m => m.Id == draft.ModelId)),
            HorizontalAlignment = HorizontalAlignment.Stretch
        };
        modelBox.SelectionChanged += (_, _) =>
        {
            if (modelBox.SelectedIndex >= 0 && modelBox.SelectedIndex < models.Length)
            {
                var nextModel = models[modelBox.SelectedIndex].Id;
                var nextTrack = feature == "separation"
                    ? (nextModel == "roformer-vocals" ? "two-stem" : "multi-stem")
                    : draft.TrackMode;
                workspace.SaveDraft(feature, draft with { ModelId = nextModel, TrackMode = nextTrack }, out _);
                Render();
            }
        };

        var optionsPanel = VStack(
            Txt(workspace.L("处理引擎"), 14, true),
            modelBox
        );

        if (feature == "separation")
        {
            var trackBox = new ComboBox
            {
                ItemsSource = new[] { workspace.L("二轨：人声 + 伴奏"), workspace.L("多轨：完整分轨") },
                SelectedIndex = draft.TrackMode == "multi-stem" ? 1 : 0,
                HorizontalAlignment = HorizontalAlignment.Stretch
            };
            trackBox.SelectionChanged += (_, _) =>
            {
                var nextTrack = trackBox.SelectedIndex == 1 ? "multi-stem" : "two-stem";
                draft = draft with { TrackMode = nextTrack };
                workspace.SaveDraft(feature, draft, out _);
            };
            optionsPanel.Children.Add(Txt(workspace.L("分轨模式"), 14, true));
            optionsPanel.Children.Add(trackBox);
        }

        if (feature == "subtitles")
        {
            var langKeys = new[] { "auto", "zh", "en", "ja", "ko", "fr", "de", "es" };
            var langBox = new ComboBox
            {
                ItemsSource = new[] { workspace.L("自动识别"), workspace.L("中文"), "English", "日本語", "한국어", "Français", "Deutsch", "Español" },
                SelectedIndex = Math.Max(0, Array.IndexOf(langKeys, draft.SourceLanguage)),
                HorizontalAlignment = HorizontalAlignment.Stretch
            };
            langBox.SelectionChanged += (_, _) =>
            {
                if (langBox.SelectedIndex >= 0)
                {
                    draft = draft with { SourceLanguage = langKeys[langBox.SelectedIndex] };
                    workspace.SaveDraft(feature, draft, out _);
                }
            };
            optionsPanel.Children.Add(Txt(workspace.L("素材语言"), 14, true));
            optionsPanel.Children.Add(langBox);
        }

        var selectedModel = models.FirstOrDefault(m => m.Id == draft.ModelId);
        var runBtn = ActionButton(workspace.L("开始处理"), () => RunUtilityBatchAsync(feature), primary: true);
        runBtn.IsEnabled = draft.Sources.Count > 0
            && !runningUtilities.Contains(feature)
            && !workspace.Settings.Current.SafeMode
            && selectedModel?.Installed == true;

        var actionRow = Row(runBtn, ActionButton(workspace.L("打开成品目录"), () => workspace.Platform.OpenPathAsync(workspace.Settings.Current.OutputRoot)));
        if (selectedModel is { Installed: false })
            actionRow.Children.Add(ActionButton(workspace.L("下载并安装模型"), async () => { await RunModelActionAsync(selectedModel.Id, "install"); Render(); }));
        if (feature == "transcription")
            actionRow.Children.Add(ActionButton(workspace.L("乐谱预览"), () => PickAndPreviewScoreAsync()));

        var left = Card(VStack(
            Row(Txt(workspace.L("源文件与批处理"), 15, true), addBtn, clearBtn),
            sourceList,
            mediaInfoLabel,
            optionsPanel,
            actionRow
        ));

        var logText = logs.Count == 0 ? workspace.L("等待开始处理…") : string.Join(Environment.NewLine, logs.TakeLast(120));
        var right = Card(VStack(
            Txt(workspace.L("任务动态"), 16, true),
            Txt(runningUtilities.Contains(feature) ? workspace.L("正在处理 · 可在任务中心查看进度或取消") : workspace.L("输出位置") + ": " + workspace.Settings.Current.OutputRoot, 12),
            new ScrollViewer { MaxHeight = 320, Content = Txt(logText, 12) },
            ActionButton(workspace.L("清空记录"), () => { logs.Clear(); Render(); return Task.CompletedTask; })
        ), tinted: true);

        var layout = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("3*,2*"),
            ColumnSpacing = 14
        };
        layout.Children.Add(left);
        Grid.SetColumn(right, 1);
        layout.Children.Add(right);
        return Scroll(layout);
    }

    private async Task RunUtilityBatchAsync(string feature)
    {
        var draft = workspace.GetDraft(feature);
        if (draft.Sources.Count == 0 || runningUtilities.Contains(feature)) return;
        runningUtilities.Add(feature);
        if (!utilityLogs.TryGetValue(feature, out var logs)) { logs = []; utilityLogs[feature] = logs; }
        Render();
        try
        {
            foreach (var source in draft.Sources.ToArray())
            {
                var project = await workspace.Projects.CreateAsync(feature, source, draft.ModelId);
                var job = workspace.Queue.Create(project.Id, Path.GetFileName(source), feature, source, draft.ModelId, draft.Preset, draft.SourceLanguage, draft.TrackMode);
                logs.Add($"[{DateTime.Now:HH:mm:ss}] {Path.GetFileName(source)} -> {draft.ModelId}");
                var result = await workspace.Queue.RunAsync(job, (progress, token) =>
                    workspace.Backend.RunUtilityAsync(feature, source, draft.ModelId, draft.SourceLanguage, progress, token, draft.TrackMode));
                await workspace.Projects.CompleteTaskAsync(project.Id, job);
                if (result.Success) workspace.Catalog.RecordSuccessfulRun(job.ModelId, job.Device);
                logs.Add($"[{DateTime.Now:HH:mm:ss}] {(result.Success ? "OK" : "FAIL")}: {workspace.L(result.Message)}");
                footerStatus.Text = workspace.L(result.Message);
            }
        }
        finally
        {
            runningUtilities.Remove(feature);
            Dispatcher.UIThread.Post(Render);
        }
    }
}
