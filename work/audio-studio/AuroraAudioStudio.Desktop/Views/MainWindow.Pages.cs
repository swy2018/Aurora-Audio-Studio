using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Platform.Storage;
using AuroraAudioStudio.Core;
using AuroraAudioStudio.Desktop.ViewModels;
using AuroraAudioStudio.Services;

namespace AuroraAudioStudio.Desktop.Views;

public sealed partial class MainWindow
{
    private Control HomePage()
    {
        var heroTitle = Txt(workspace.L("欢迎使用 Aurora Audio Studio"), 26, true);
        heroTitle.Foreground = OnAccent;
        var heroSub = Txt(workspace.L("本地 AI 音乐、配音、歌声克隆、分轨、扒谱与字幕统一工作台。"), 14);
        heroSub.Foreground = OnAccent;
        var hero = new Border
        {
            Background = Accent,
            CornerRadius = new CornerRadius(14),
            Padding = new Thickness(24),
            Child = VStack(heroTitle, heroSub)
        };

        var grid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,*,*"),
            RowDefinitions = new RowDefinitions("Auto,Auto"),
            ColumnSpacing = 12,
            RowSpacing = 12
        };
        (string Key, string Title, string Hint)[] cards =
        [
            ("music", workspace.L("创作音乐"), workspace.L("文字到完整歌曲")),
            ("voice", workspace.L("制作配音"), workspace.L("设计与克隆音色")),
            ("singing", workspace.L("克隆歌声"), workspace.L("转换与克隆演唱音色")),
            ("separation", workspace.L("拆分混音"), workspace.L("人声与乐器分轨")),
            ("transcription", workspace.L("音频转 MIDI"), workspace.L("识别演奏与旋律")),
            ("subtitles", workspace.L("生成字幕"), workspace.L("视频语音到时间轴"))
        ];
        for (var i = 0; i < cards.Length; i++)
        {
            var item = cards[i];
            var btn = new Button
            {
                Content = VStack(Txt(item.Title, 15, true), Txt(item.Hint, 12)),
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Left,
                Padding = new Thickness(18, 16),
                Background = Surface,
                BorderBrush = Line,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(12)
            };
            btn.Click += (_, _) => Navigate(item.Key);
            Grid.SetColumn(btn, i % 3);
            Grid.SetRow(btn, i / 3);
            grid.Children.Add(btn);
        }

        var installedCount = workspace.Catalog.GetStates().Count(s => s.Installed);
        var quickStats = Card(Row(
            Txt($"{workspace.L("已安装模型")}: {installedCount} / {workspace.Catalog.Definitions.Count}", 13, true),
            Txt($"·  {workspace.L("成品数量")}: {workspace.Projects.Artifacts().Count}", 13),
            Txt($"·  {workspace.L("任务记录")}: {workspace.Queue.Items.Count}", 13)
        ), tinted: true);

        return Scroll(VStack(hero, grid, quickStats));
    }

    private Control StudioPage(string feature)
    {
        var models = workspace.Catalog.GetStates().Where(m => m.Feature == feature).ToArray();
        var list = VStack(Txt(SectionTitle(feature), 20, true),
            Txt(workspace.L("选择一个本地模型以检查就绪状态并准备启动工作台。"), 13));
        foreach (var state in models)
        {
            var badge = state.Installed ? workspace.L("已安装") : workspace.L("未安装");
            list.Children.Add(Card(VStack(
                Txt($"{state.Name}  ·  {badge}", 15, true),
                Txt($"{workspace.L(state.Status)}  ·  {state.LocalPath}", 12),
                Row(ActionButton(workspace.L("模型管理"), () => { Navigate("models"); return Task.CompletedTask; }))
            )));
        }
        return Scroll(list);
    }

    private Control UtilityPage(string feature)
    {
        var models = workspace.Catalog.GetStates().Where(m => m.Feature == feature).ToArray();
        var stack = VStack(
            Txt(SectionTitle(feature), 20, true),
            Card(VStack(
                Txt(workspace.L("可用处理引擎"), 15, true),
                Txt(string.Join("  ·  ", models.Select(m => $"{m.Name} ({(m.Installed ? workspace.L("已安装") : workspace.L("未安装"))})")), 13),
                Row(
                    ActionButton(workspace.L("打开成品目录"), () => workspace.Platform.OpenPathAsync(workspace.Settings.Current.OutputRoot)),
                    ActionButton(workspace.L("乐谱预览"), () => PickAndPreviewScoreAsync(), primary: feature == "transcription")
                )
            ))
        );
        return Scroll(stack);
    }

    private Control ModelsPage()
    {
        var search = new TextBox { Text = modelSearch, PlaceholderText = workspace.L("搜索模型名称或功能…"), MaxWidth = 360 };
        search.TextChanged += (_, _) => { modelSearch = search.Text ?? ""; Render(); };
        var content = VStack(Row(search));
        var states = workspace.Catalog.GetStates()
            .Where(s => string.IsNullOrWhiteSpace(modelSearch)
                || s.Name.Contains(modelSearch, StringComparison.OrdinalIgnoreCase)
                || s.Feature.Contains(modelSearch, StringComparison.OrdinalIgnoreCase))
            .ToArray();
        foreach (var m in states)
        {
            content.Children.Add(Card(VStack(
                Txt($"{m.Name}  ·  {m.Feature.ToUpperInvariant()}", 15, true),
                Txt($"{workspace.L(m.Status)}  ·  {m.License}", 12),
                Txt(m.LocalPath, 11)
            )));
        }
        return Scroll(content);
    }

    private Control TasksPage()
    {
        var pauseLabel = workspace.Queue.IsPaused ? workspace.L("继续队列") : workspace.L("暂停队列");
        var controls = Row(ActionButton(pauseLabel, () =>
        {
            if (workspace.Queue.IsPaused) workspace.Queue.Resume(); else workspace.Queue.Pause();
            Render();
            return Task.CompletedTask;
        }));
        var content = VStack(controls);
        if (workspace.Queue.Items.Count == 0)
        {
            content.Children.Add(Card(Txt(workspace.L("当前没有任务记录。"), 14)));
            return Scroll(content);
        }
        foreach (var task in workspace.Queue.Items.Take(50))
        {
            var actions = Row();
            if (task.CanCancel)
                actions.Children.Add(ActionButton(workspace.L("取消"), async () => { await workspace.Queue.CancelAsync(task.Id); Render(); }));
            content.Children.Add(Card(VStack(
                Txt($"{task.Title}  ·  {task.Status}", 15, true),
                Txt($"{task.ModelId}  ·  {task.Message}", 12),
                actions
            )));
        }
        return Scroll(content);
    }

    private Control ResultsPage()
    {
        var content = VStack(Row(
            ActionButton(workspace.L("打开成品目录"), () => workspace.Platform.OpenPathAsync(workspace.Settings.Current.OutputRoot)),
            ActionButton(workspace.L("乐谱预览"), () => PickAndPreviewScoreAsync(), primary: true)
        ));
        var artifacts = workspace.Projects.Artifacts();
        if (artifacts.Count == 0)
        {
            content.Children.Add(Card(Txt(workspace.L("暂无成品记录。完成任务后将自动归档到此目录。"), 14)));
            return Scroll(content);
        }
        foreach (var artifact in artifacts.Take(80))
        {
            var ext = Path.GetExtension(artifact.Path).ToLowerInvariant();
            var actions = Row(
                ActionButton(workspace.L("打开位置"), () => workspace.Platform.OpenPathAsync(Path.GetDirectoryName(artifact.Path)!)),
                ActionButton(workspace.L("导出"), () => ExportArtifactAsync(artifact.Path))
            );
            if (ext == ".wav" && StemMixerHtml.DiscoverSiblingStems(artifact.Path).Count >= 2)
                actions.Children.Add(ActionButton(workspace.L("多轨混音试听"), () => OpenStemMixerAsync(artifact.Path), primary: true));
            if (ext is ".mid" or ".midi")
                actions.Children.Add(ActionButton(workspace.L("乐谱预览"), () => OpenScorePreviewAsync([artifact.Path]), primary: true));

            content.Children.Add(Card(VStack(
                Txt(artifact.Name, 15, true),
                Txt($"{artifact.ProjectName}  ·  {artifact.CreatedDisplay}  ·  {ArtifactPresentation.Summary(artifact.Info, workspace.Localization)}", 12),
                actions
            )));
        }
        return Scroll(content);
    }

    private Control MaintenancePage() => Scroll(VStack(
        Card(VStack(
            Txt(workspace.L("存储与安全模式状态"), 16, true),
            Txt($"LocalAiRoot: {workspace.Settings.Current.LocalAiRoot}", 13),
            Txt($"OutputRoot: {workspace.Settings.Current.OutputRoot}", 13),
            Txt($"SafeMode: {workspace.Settings.Current.SafeMode}", 13)
        ))
    ));

    private Control SettingsPage()
    {
        var langs = new[] { "zh-CN", "zh-TW", "en-US", "ja-JP" };
        var langBox = new ComboBox { ItemsSource = langs, SelectedIndex = Math.Max(0, Array.IndexOf(langs, workspace.Settings.Current.Language)), Width = 220 };
        var themes = new[] { "System", "Light", "Dark" };
        var themeBox = new ComboBox { ItemsSource = themes, SelectedIndex = Math.Max(0, Array.IndexOf(themes, workspace.Settings.Current.Theme)), Width = 220 };
        var localAiBox = new TextBox { Text = workspace.Settings.Current.LocalAiRoot, Width = 460 };
        var outputBox = new TextBox { Text = workspace.Settings.Current.OutputRoot, Width = 460 };
        var safeModeBox = new CheckBox { Content = workspace.L("安全模式"), IsChecked = workspace.Settings.Current.SafeMode };

        var save = ActionButton(workspace.L("保存设置"), () =>
        {
            workspace.Settings.Current.Language = langs[Math.Max(0, langBox.SelectedIndex)];
            workspace.Settings.Current.Theme = themes[Math.Max(0, themeBox.SelectedIndex)];
            workspace.Settings.Current.LocalAiRoot = localAiBox.Text ?? workspace.Settings.Current.LocalAiRoot;
            workspace.Settings.Current.OutputRoot = outputBox.Text ?? workspace.Settings.Current.OutputRoot;
            workspace.Settings.Current.SafeMode = safeModeBox.IsChecked == true;
            workspace.Settings.Save(workspace.Settings.Current);
            ApplyTheme();
            Render();
            footerStatus.Text = workspace.L("设置已保存。");
            return Task.CompletedTask;
        }, primary: true);

        return Scroll(Card(VStack(
            Txt(workspace.L("语言"), 14, true), langBox,
            Txt(workspace.L("外观主题"), 14, true), themeBox,
            Txt("LocalAI Root", 14, true), localAiBox,
            Txt("Output Root", 14, true), outputBox,
            safeModeBox,
            save
        )));
    }

    private Control AboutPage() => Scroll(Card(VStack(
        Txt("Aurora Audio Studio · Unified Desktop", 20, true),
        Txt($"Version {AppVersion}  ·  {workspace.Platform.PlatformLabel}", 13),
        Txt(workspace.L("基于 .NET 10 + Avalonia 12 统一跨平台架构，与 AuroraAudioStudio.Core 100% 共享业务与音频能力。"), 13)
    )));
}
