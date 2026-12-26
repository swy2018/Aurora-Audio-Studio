using System.Diagnostics;
using System.Text.Json;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Avalonia.Styling;
using AuroraAudioStudio.Core;
using AuroraAudioStudio.Models;

namespace AuroraAudioStudio.Mac;

public sealed partial class MainWindow : Window
{
    private readonly MacWorkspace workspace = new();
    private readonly StudioText text;
    private readonly ContentControl page = new();
    private readonly StackPanel navigation = new() { Spacing = 3 };
    private readonly TextBlock title = new();
    private readonly TextBlock subtitle = new();
    private readonly TextBlock status = new();
    private string current = "home";
    private string? lastRenderedSection;
    private readonly AppSettings settingsDraft;
    private readonly Grid body = new();
    private Border? workbenchHost;
    private NativeWebView? workbench;
    private bool workbenchLoaded;
    private bool workbenchReady;
    private LocalWorkbenchServer? webServer;
    private string modelSearch = "";
    private readonly DispatcherTimer saveTimer;
    private bool closeWithoutSaving;
    private bool closeDecisionPending;
    private FileSystemWatcher? receiptWatcher;
    private FileSystemWatcher? activityWatcher;
    private AuroraAudioStudio.Services.WorkbenchActivityService? activityService;
    private string? receiptStorageWarning;
    private readonly StackPanel storageBanner = new() { Spacing = 8, IsVisible = false };
    private static readonly SolidColorBrush Muted = new(Color.Parse("#50635A"));
    private static readonly SolidColorBrush Accent = new(Color.Parse("#145B47"));
    private static readonly SolidColorBrush AccentSoft = new(Color.Parse("#E2F1EA"));
    private static readonly SolidColorBrush OnAccent = new(Colors.White);
    private static readonly SolidColorBrush Line = new(Color.Parse("#D5E1DA"));
    private static readonly SolidColorBrush Surface = new(Color.Parse("#FFFFFF"));
    private static readonly SolidColorBrush Rail = new(Color.Parse("#EDF3EF"));
    private static readonly SolidColorBrush Pane = new(Color.Parse("#F2F6F3"));
    private static readonly SolidColorBrush Canvas = new(Color.Parse("#F7FAF8"));
    private static readonly SolidColorBrush Ink = new(Color.Parse("#131E1A"));
    private readonly List<Action> languageUpdates = [];
    private readonly Dictionary<string, Button> navButtons = [];

    public MainWindow()
    {
        text = new(workspace);
        settingsDraft = JsonSerializer.Deserialize<AppSettings>(JsonSerializer.Serialize(workspace.Settings.Current))!;
        var validation = Environment.GetEnvironmentVariable("AURORA_VALIDATION_MODE") == "1";
        Title = validation ? "Aurora QA · 隔离验证版" : "Aurora Audio Studio";
        Background = Canvas; Foreground = Ink;
        PropertyChanged += (_, e) => { if (e.Property == ActualThemeVariantProperty) UpdatePalette(); };
        ApplyTheme();
        Width = 1260; Height = 840; MinWidth = 900; MinHeight = 640;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        var root = new Grid { ColumnDefinitions = new ColumnDefinitions("234,*") };
        var sidebar = new DockPanel { Margin = new Thickness(12, 16, 12, 12) };
        var brand = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 11, Margin = new Thickness(14, 8, 0, 22) };
        brand.Children.Add(new Image { Source = new Bitmap(AssetLoader.Open(new Uri("avares://Aurora/Assets/AuroraIcon.png"))), Width = 38, Height = 38, VerticalAlignment = VerticalAlignment.Center });
        var brandText = new StackPanel { Spacing = 1, VerticalAlignment = VerticalAlignment.Center };
        brandText.Children.Add(Txt("Aurora", 20, true));
        if (validation) brandText.Children.Add(Txt("QA · 隔离验证版", 13, true));
        brandText.Children.Add(Txt("Audio Studio", 11));
        brand.Children.Add(brandText);
        DockPanel.SetDock(brand, Dock.Top); sidebar.Children.Add(brand);
        sidebar.Children.Add(new ScrollViewer { Content = navigation, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled });
        root.Children.Add(new Border { Background = Rail, BorderBrush = Line, BorderThickness = new Thickness(0, 0, 1, 0), Child = sidebar });
        var main = new Grid { RowDefinitions = new RowDefinitions("Auto,*,Auto") };
        Grid.SetColumn(main, 1); root.Children.Add(main);
        title.FontSize = 24; title.FontWeight = FontWeight.SemiBold;
        subtitle.Foreground = Muted; subtitle.FontSize = 13; subtitle.Margin = new Thickness(0, 4, 0, 0);
        var heading = new StackPanel { Spacing = 0, Children = { title, subtitle } };
        heading.Children.Add(storageBanner);
        var header = new Border { Background = Surface, BorderBrush = Line, BorderThickness = new Thickness(0, 0, 0, 1), Padding = new Thickness(28, 16), Child = heading };
        main.Children.Add(header);
        Grid.SetRow(body, 1); main.Children.Add(body); body.Children.Add(page);
        var footer = new Border { Background = Surface, BorderBrush = Line, BorderThickness = new Thickness(0, 1, 0, 0), Padding = new Thickness(24, 11), Child = status };
        Grid.SetRow(footer, 2); main.Children.Add(footer);
        status.FontSize = 12; status.Foreground = Muted;
        status.TextWrapping = TextWrapping.NoWrap; status.TextTrimming = TextTrimming.CharacterEllipsis;
        Content = root;
        saveTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        saveTimer.Tick += (_, _) => { try { workspace.SaveDrafts(); } catch (Exception ex) { status.Text = text["error"] + ": " + ex.Message; } };
        saveTimer.Start();
        Task? closeCancellation = null;
        bool readyToClose = false;
        Closing += async (_, e) =>
        {
            if (readyToClose) return;
            if (closeCancellation is not null) { e.Cancel = true; return; }
            try { if (!closeWithoutSaving) workspace.SaveDrafts(); }
            catch (Exception ex)
            {
                e.Cancel = true;
                if (!closeDecisionPending) _ = ConfirmCloseWithoutSavingAsync(ex.Message);
                return;
            }
            closeCancellation = workspace.Queue.CancelAllAsync();
            if (closeCancellation.IsCompletedSuccessfully) { readyToClose = true; return; }
            e.Cancel = true;
            IsEnabled = false;
            try { await closeCancellation; }
            catch (Exception ex) { System.Diagnostics.Trace.TraceError(ex.ToString()); }
            readyToClose = true;
            Dispatcher.UIThread.Post(Close);
        };
        KeyDown += (_, e) =>
        {
            if (!e.KeyModifiers.HasFlag(Avalonia.Input.KeyModifiers.Meta)) return;
            if (e.Key == Avalonia.Input.Key.S && MacWorkspace.Features.Contains(current) && !IsModelStudio(current))
            { e.Handled = true; _ = SafeAsync(async () => { await workspace.SaveProjectAsync(workspace.Drafts[current]); status.Text = text["saved"]; }); return; }
            if (e.KeyModifiers != Avalonia.Input.KeyModifiers.Meta) return;
            var target = e.Key switch
            {
                Avalonia.Input.Key.D0 => "home",
                Avalonia.Input.Key.D1 => "music",
                Avalonia.Input.Key.D2 => "voice",
                Avalonia.Input.Key.D3 => "singing",
                Avalonia.Input.Key.D4 => "separation",
                Avalonia.Input.Key.D5 => "transcription",
                Avalonia.Input.Key.D6 => "subtitles",
                Avalonia.Input.Key.D7 => "models",
                Avalonia.Input.Key.D8 => "results",
                Avalonia.Input.Key.D9 => "tasks",
                _ => null
            };
            if (target is not null && target != current) { e.Handled = true; Navigate(target); }
        };
        InitializeReceiptWatcher();
        Closed += (_, _) => { saveTimer.Stop(); receiptWatcher?.Dispose(); activityWatcher?.Dispose(); utilityInspectCancellation?.Cancel(); utilityInspectCancellation?.Dispose(); modelOperation?.Cancel(); appUpdateCancellation?.Cancel(); appUpdateClient.Dispose(); workspace.Runtime.Dispose(); webServer?.Dispose(); utilityPreviewServer?.Dispose(); foreach (var studio in modelStudios.Values) studio.Dispose(); modelFontServer?.Dispose(); };
        workspace.Queue.Changed += (_, _) => Dispatcher.UIThread.Post(() => { if (current is "tasks" or "home") RenderPage(); });
        workspace.Queue.ProgressChanged += (_, task) => Dispatcher.UIThread.Post(() => { status.Text = task.Title + " · " + task.Stage + " · " + task.ProgressDisplay; if (current == "tasks") UpdateTaskProgress(task); });
        ApplyLanguage();
        Opened += async (_, _) => { await SafeAsync(ImportWorkbenchResultsAsync); await SafeAsync(ShowPreviousAppUpdateAsync); await SafeAsync(DailyAppUpdateAsync); if (workspace.Settings.Current.AutoCheckModelUpdates) await SafeAsync(() => ModelBatchAsync("updates")); };
    }

    private void ApplyTheme()
    {
        var variant = workspace.Settings.Current.Theme switch { "dark" => ThemeVariant.Dark, "system" => ThemeVariant.Default, _ => ThemeVariant.Light };
        RequestedThemeVariant = variant;
        if (Application.Current is not null) Application.Current.RequestedThemeVariant = variant;
        UpdatePalette();
    }

    private void UpdatePalette()
    {
        var dark = ActualThemeVariant == ThemeVariant.Dark;
        Canvas.Color = Color.Parse(dark ? "#0F1614" : "#F7FAF8");
        Rail.Color = Color.Parse(dark ? "#131C19" : "#EDF3EF");
        Pane.Color = Color.Parse(dark ? "#16201D" : "#F2F6F3");
        Surface.Color = Color.Parse(dark ? "#1B2723" : "#FFFFFF");
        Accent.Color = Color.Parse(dark ? "#4CC9A1" : "#145B47");
        AccentSoft.Color = Color.Parse(dark ? "#1B372E" : "#E2F1EA");
        OnAccent.Color = Color.Parse(dark ? "#0D201A" : "#FFFFFF");
        Ink.Color = Color.Parse(dark ? "#EDF6F2" : "#131E1A");
        Muted.Color = Color.Parse(dark ? "#93A9A0" : "#50635A");
        Line.Color = Color.Parse(dark ? "#2A3B35" : "#D5E1DA");
        foreach (var studio in modelStudios.Values)
            if (studio.View is not null && studio.Connection is not null && studio.ConnectedModel is not null)
                _ = SyncModelWorkbenchThemeQuietAsync(studio.View);
    }

    private async Task SyncModelWorkbenchThemeQuietAsync(NativeWebView view)
    {
        try { await LocalizeModelWorkbenchAsync(view); }
        catch { }
    }

    private void ApplyLanguage()
    {
        FontFamily = workspace.Settings.EffectiveLanguage() switch
        {
            // WKWebView supports the bundled variable Noto font; native text uses
            // the system fallback to avoid rendering its lightest variable face.
            "ja-JP" => FontFamily.Default,
            "zh-TW" => new FontFamily("PingFang TC"), "zh-CN" => new FontFamily("PingFang SC"), _ => FontFamily.Default
        };
        navigation.Children.Clear();
        navButtons.Clear();
        foreach (var key in new[] { "home", "tasks", "results", "music", "voice", "singing", "separation", "transcription", "subtitles", "models", "maintenance", "settings", "about" })
        {
            if (key is "music" or "separation" or "models" or "settings") navigation.Children.Add(new Border { Height = 1, Background = Line, Margin = new Thickness(10, 9) });
            var button = ActionButton(text[key], () => { Navigate(key); return Task.CompletedTask; }, "nav-" + key);
            button.Classes.Add("nav");
            if (key == current) button.Classes.Add("selected");
            navButtons[key] = button;
            navigation.Children.Add(button);
        }
        RenderPage();
        foreach (var update in languageUpdates) update();
    }

    private void Navigate(string key)
    {
        if (current != key && modelStudios.TryGetValue(current, out var studio)) studio.Startup?.Cancel();
        if (navButtons.TryGetValue(current, out var previous)) previous.Classes.Remove("selected");
        current = key;
        if (navButtons.TryGetValue(current, out var next)) next.Classes.Add("selected");
        RenderPage();
    }

    private void RenderPage()
    {
        taskProgressRows.Clear();
        modelProgressLabel = null;
        RefreshStorageBanner();
        title.Text = current == "workbench" ? text["workbenchCheck"] : text[current];
        subtitle.Text = IsModelStudio(current) ? L("从灵感到成品，一站完成生成、编辑与导出。") : MacWorkspace.Features.Contains(current) ? text[current + "Desc"]
            : current == "workbench" ? text["checkHint"] : current == "home" ? text["homeSubtitle"] : text[current + "Subtitle"];
        status.Text = text["preview"] + "  ·  Apple Silicon  ·  " + CurrentMacVersion;
        utilityPreviewServer?.Dispose(); utilityPreviewServer = null;
        foreach (var pair in modelStudios) pair.Value.Root.IsVisible = current == pair.Key;
        if (workbenchHost is not null) workbenchHost.IsVisible = current == "workbench";
        page.IsVisible = current != "workbench" && !IsModelStudio(current);
        var sectionChanged = lastRenderedSection != current;
        lastRenderedSection = current;
        if (current == "workbench") { ShowWorkbench(); return; }
        if (IsModelStudio(current)) { ShowModelStudio(current); return; }
        page.Transitions = null;
        if (sectionChanged) page.Opacity = 0;
        else page.Opacity = 1;
        page.Content = MacWorkspace.Features.Contains(current) ? UtilityPage(current) : current switch
        {
            "home" => HomePage(), "settings" => SettingsPage(), "models" => ModelsPage(),
            "tasks" => TasksPage(), "results" => ResultsPage(), "maintenance" => MaintenancePage(), _ => AboutPage()
        };
        if (sectionChanged)
        {
            page.Transitions = new Avalonia.Animation.Transitions
            {
                new Avalonia.Animation.DoubleTransition { Property = Visual.OpacityProperty, Duration = TimeSpan.FromMilliseconds(180) }
            };
            Dispatcher.UIThread.Post(() => page.Opacity = 1, DispatcherPriority.Render);
        }
    }

    private void InitializeReceiptWatcher()
    {
        try
        {
            receiptWatcher?.Dispose(); receiptWatcher = null;
            var root = Path.Combine(workspace.Settings.AppDataRoot, "WorkbenchReceipts");
            Directory.CreateDirectory(root);
            receiptWatcher = new FileSystemWatcher(root, "*.json");
            receiptWatcher.Created += (_, _) => Dispatcher.UIThread.Post(() => _ = SafeAsync(ImportWorkbenchResultsAsync));
            receiptWatcher.Renamed += (_, _) => Dispatcher.UIThread.Post(() => _ = SafeAsync(ImportWorkbenchResultsAsync));
            receiptWatcher.Error += (_, _) => Dispatcher.UIThread.Post(() => { receiptStorageWarning = L("resultWatchUnavailable"); RefreshStorageBanner(); });
            receiptWatcher.EnableRaisingEvents = true;
            receiptStorageWarning = null;
            activityWatcher?.Dispose(); activityWatcher = null;
            activityService = new AuroraAudioStudio.Services.WorkbenchActivityService(
                workspace.Settings,
                workspace.Queue,
                workspace.Catalog,
                f => modelStudios.TryGetValue(f, out var s) ? s.Connection?.Instance : null,
                f => modelStudios.TryGetValue(f, out var s) ? s.Connection?.LogPath : null);
            var taskRoot = Path.Combine(workspace.Settings.AppDataRoot, "WorkbenchTasks");
            Directory.CreateDirectory(taskRoot);
            activityWatcher = new FileSystemWatcher(taskRoot, "*.json");
            void OnActivity(object? _, FileSystemEventArgs __) => _ = Task.Run(() =>
            {
                if (activityService?.Import() > 0)
                    Dispatcher.UIThread.Post(() => { if (current is "tasks" or "home") RenderPage(); });
            });
            activityWatcher.Created += OnActivity;
            activityWatcher.Changed += OnActivity;
            activityWatcher.Renamed += OnActivity;
            activityWatcher.EnableRaisingEvents = true;
            _ = Task.Run(() => activityService.Import());
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { receiptStorageWarning = ex.Message; }
    }

    private void RefreshStorageBanner()
    {
        var warning = workspace.StorageWarning ?? receiptStorageWarning;
        storageBanner.IsVisible = warning is not null;
        storageBanner.Children.Clear();
        if (warning is null) return;
        storageBanner.Children.Add(Txt(L("storageUnavailableBody") + "\n" + L(warning), 12));
        storageBanner.Children.Add(ActionButton(L("retryStorage"), async () =>
        {
            workspace.Settings.Load(); workspace.Queue.TryRestoreStorage();
            if (workspace.DraftsNeedRecovery) workspace.TryReloadDrafts();
            InitializeReceiptWatcher();
            await ImportWorkbenchResultsAsync(); RenderPage();
        }));
        if (workspace.Settings.NeedsRecovery || workspace.DraftsNeedRecovery)
            storageBanner.Children.Add(ActionButton(L("recoverStorage"), async () =>
            {
                if (!await ConfirmAsync(L("recoverStorage"), L("recoverSettingsBody"), L("recoverStorage"))) return;
                var backups = new List<string>();
                if (!workspace.Settings.TryRecoverSettings(out var settingsBackup, out var error)) throw new IOException(error);
                if (settingsBackup.Length > 0) backups.Add(settingsBackup);
                if (!workspace.TryRecoverDrafts(out var draftBackup, out error)) throw new IOException(error);
                if (draftBackup.Length > 0) backups.Add(draftBackup);
                status.Text = workspace.Localization.Format("recoverySaved", string.Join("\n", backups));
                RenderPage();
            }));
    }

    private Control HomePage()
    {
        var content = VStack();
        content.Spacing = 20;
        var active = workspace.Queue.Items.Where(t => t.Status is "waiting" or "preparing" or "running").ToArray();
        var recent = workspace.Projects.Recent(8);

        // Mineral Studio (方案 A · 青岚制图): Live Local Pipeline Strip (no giant solid-green banner)
        var welcomeTitle = Txt(text["welcome"], 20, true);
        var welcomeBody = Txt(L("六个功能互相独立，不需要先新建项目。选择功能后，再按提示添加素材、模型和输出位置。"), 13);
        var quickMusic = ActionButton(L("创作音乐"), () => { Navigate("music"); return Task.CompletedTask; }); quickMusic.Classes.Add("primary");
        var quickActions = Row(quickMusic,
            ActionButton(L("制作配音"), () => { Navigate("voice"); return Task.CompletedTask; }),
            ActionButton(L("生成字幕"), () => { Navigate("subtitles"); return Task.CompletedTask; }));
        var topRow = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), RowDefinitions = new RowDefinitions("Auto,Auto"), ColumnSpacing = 18, RowSpacing = 12 };
        var topText = VStack(welcomeTitle, welcomeBody); topText.Spacing = 4; topRow.Children.Add(topText);
        quickActions.VerticalAlignment = VerticalAlignment.Center; Grid.SetColumn(quickActions, 1); topRow.Children.Add(quickActions);
        topRow.SizeChanged += (_, e) =>
        {
            var narrow = e.NewSize.Width < 760;
            topRow.ColumnDefinitions[1].Width = narrow ? new GridLength(0) : GridLength.Auto;
            Grid.SetColumnSpan(topText, narrow ? 2 : 1); Grid.SetColumn(quickActions, narrow ? 0 : 1); Grid.SetRow(quickActions, narrow ? 1 : 0); Grid.SetColumnSpan(quickActions, narrow ? 2 : 1);
        };

        var runningTask = active.FirstOrDefault(t => t.Status == "running");
        var stageValue = runningTask is not null ? Math.Clamp(runningTask.Progress * 100, 35, 95) : active.Length > 0 ? 38 : recent.Count > 0 ? 100 : 25;
        var stageLabel = runningTask is not null ? L(runningTask.Stage) : active.Length > 0 ? workspace.Localization.Format("activeTaskCount", active.Length) : L("在 Aurora 中完成");
        var pipelineHeader = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 12 };
        pipelineHeader.Children.Add(Txt(stageLabel, 13, true));
        var metricText = Txt(runningTask is not null ? runningTask.ProgressDisplay : $"Apple Silicon · {L("ready")}", 12);
        Grid.SetColumn(metricText, 1); pipelineHeader.Children.Add(metricText);
        var progressTrack = new ProgressBar { Minimum = 0, Maximum = 100, Value = stageValue, Height = 3, Foreground = Accent, Background = Line };
        var stages = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*,*,*"), ColumnSpacing = 12 };
        string[] stageTitles = ["源文件与批处理", "创作引擎", "运行状态", "成品库"];
        for (var s = 0; s < 4; s++)
        {
            var reached = stageValue >= (s * 30 + 10);
            var dot = new Border
            {
                Width = 18, Height = 18, CornerRadius = new CornerRadius(9), HorizontalAlignment = HorizontalAlignment.Left,
                Background = reached ? Accent : Surface, BorderBrush = reached ? Accent : Line, BorderThickness = new Thickness(1.5),
                Child = new TextBlock { Text = reached ? "✓" : (s + 1).ToString(), FontSize = 10, Foreground = reached ? OnAccent : Muted, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }
            };
            var node = VStack(dot, Txt(L(stageTitles[s]), 12, reached)); node.Spacing = 5;
            Grid.SetColumn(node, s); stages.Children.Add(node);
        }
        var pipelinePanel = Panel(VStack(topRow, Rule(), pipelineHeader, progressTrack, stages));
        pipelinePanel.CornerRadius = new CornerRadius(10); pipelinePanel.Padding = new Thickness(22, 18);
        content.Children.Add(pipelinePanel);

        // Asymmetric 2-Column Mineral Studio Grid (Left: Structured 6-Workflow Ledger, Right: Recent Works + Queue)
        var ledgerStack = new StackPanel { Spacing = 0 };
        var ledgerHead = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        ledgerHead.Children.Add(Txt(L("第一次使用？直接选择功能"), 14, true));
        var countTag = Txt("6", 12); Grid.SetColumn(countTag, 1); ledgerHead.Children.Add(countTag);
        ledgerStack.Children.Add(new Border { Padding = new Thickness(20, 13), BorderBrush = Line, BorderThickness = new Thickness(0, 0, 0, 1), Child = ledgerHead });

        string[] titles = ["创作音乐", "制作配音", "克隆歌声", "拆分混音", "音频转 MIDI", "生成字幕"];
        string[] hints = ["文字到完整歌曲", "设计与克隆音色", "转换与克隆演唱音色", "人声与乐器分轨", "识别演奏与旋律", "视频语音到时间轴"];
        for (var i = 0; i < MacWorkspace.Features.Length; i++)
        {
            var key = MacWorkspace.Features[i];
            var iconBadge = new Border { Width = 34, Height = 34, CornerRadius = new CornerRadius(8), Background = AccentSoft, Child = FeatureIcon(key) };
            var label = VStack(Txt(L(titles[i]), 14, true), Txt(L(hints[i]), 12)); label.Spacing = 2; label.VerticalAlignment = VerticalAlignment.Center;
            var arrow = Txt("→", 13); arrow.Foreground = i is 0 or 3 ? Accent : Muted; arrow.VerticalAlignment = VerticalAlignment.Center;
            var buttonContent = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), ColumnSpacing = 14 };
            buttonContent.Children.Add(iconBadge); Grid.SetColumn(label, 1); buttonContent.Children.Add(label); Grid.SetColumn(arrow, 2); buttonContent.Children.Add(arrow);
            var button = ActionButton("", () => { Navigate(key); return Task.CompletedTask; }, "feature-" + key);
            AutomationProperties.SetName(button, text[key]);
            button.Classes.Add("ledger");
            button.Content = buttonContent;
            ledgerStack.Children.Add(button);
            if (i < MacWorkspace.Features.Length - 1)
                ledgerStack.Children.Add(new Border { Height = 1, Background = Line });
        }
        var ledgerCard = new Border { CornerRadius = new CornerRadius(10), Background = Surface, BorderBrush = Line, BorderThickness = new Thickness(1), ClipToBounds = true, Child = ledgerStack, VerticalAlignment = VerticalAlignment.Top };

        var recentStack = new StackPanel { Spacing = 0 };
        var recentHeading = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 12 };
        var recentTitle = Txt(L("最近处理记录"), 14, true); recentTitle.VerticalAlignment = VerticalAlignment.Center;
        var openProject = ActionButton(text["openProject"], OpenProjectAsync, "open-project"); openProject.Padding = new Thickness(10, 5); openProject.MinHeight = 30;
        recentHeading.Children.Add(recentTitle); Grid.SetColumn(openProject, 1); recentHeading.Children.Add(openProject);
        recentStack.Children.Add(new Border { Padding = new Thickness(18, 12), BorderBrush = Line, BorderThickness = new Thickness(0, 0, 0, 1), Child = recentHeading });
        if (recent.Count == 0)
            recentStack.Children.Add(new Border { Padding = new Thickness(18, 22), Child = Txt(L("完成分轨、扒谱或字幕任务后，处理记录会出现在这里。"), 12.5) });
        for (var r = 0; r < recent.Count; r++)
        {
            var project = recent[r];
            var button = ActionButton(L("再次处理"),
                () => { workspace.LoadProject(project); Navigate(project.Feature); return Task.CompletedTask; }, "project-" + project.Id);
            button.Padding = new Thickness(10, 4); button.MinHeight = 30; button.VerticalAlignment = VerticalAlignment.Center;
            var meta = Txt(text[project.Feature] + " · " + project.UpdatedDisplay, 12); meta.TextWrapping = TextWrapping.NoWrap; meta.TextTrimming = TextTrimming.CharacterEllipsis; ToolTip.SetTip(meta, project.SourcePath);
            var details = VStack(Txt(project.Name, 13.5, true), meta); details.Spacing = 2;
            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 12 };
            row.Children.Add(details); Grid.SetColumn(button, 1); row.Children.Add(button);
            recentStack.Children.Add(new Border { Padding = new Thickness(18, 11), BorderBrush = Line, BorderThickness = new Thickness(0, 0, 0, r < recent.Count - 1 ? 1 : 0), Child = row });
        }
        var recentCard = new Border { CornerRadius = new CornerRadius(10), Background = Surface, BorderBrush = Line, BorderThickness = new Thickness(1), ClipToBounds = true, Child = recentStack };

        var activity = VStack(Txt(L("正在进行"), 14, true), Txt(active.Length == 0 ? L("当前没有排队任务") : workspace.Localization.Format("activeTaskCount", active.Length), 12.5));
        foreach (var task in active.Take(4)) activity.Children.Add(VStack(Txt(task.Title, 13, true), Txt(L(task.Stage), 12)));
        activity.Children.Add(ActionButton(L("查看全部任务"), () => { Navigate("tasks"); return Task.CompletedTask; }, "home-all-tasks"));
        var activityPanel = Panel(activity, "#EFF7F3"); activityPanel.CornerRadius = new CornerRadius(10); activityPanel.Padding = new Thickness(18, 16);

        var rightCol = VStack(recentCard, activityPanel); rightCol.Spacing = 16;
        var columns = new Grid { ColumnDefinitions = new ColumnDefinitions("7*,5*"), RowDefinitions = new RowDefinitions("Auto,Auto"), ColumnSpacing = 20, RowSpacing = 18 };
        columns.Children.Add(ledgerCard); Grid.SetColumn(rightCol, 1); columns.Children.Add(rightCol);
        columns.SizeChanged += (_, e) =>
        {
            var stacked = e.NewSize.Width < 820;
            columns.ColumnDefinitions[1].Width = stacked ? new GridLength(0) : new GridLength(5, GridUnitType.Star);
            Grid.SetColumnSpan(ledgerCard, stacked ? 2 : 1);
            Grid.SetColumn(rightCol, stacked ? 0 : 1); Grid.SetRow(rightCol, stacked ? 1 : 0);
            Grid.SetColumnSpan(rightCol, stacked ? 2 : 1);
        };
        content.Children.Add(columns);
        return Scroll(content);
    }

    private Control SettingsPage()
    {
        var content = VStack(Txt(text["language"], 20, true));
        string[] languages = ["auto", "zh-CN", "zh-TW", "en-US", "ja-JP"];
        var select = new ComboBox { ItemsSource = new[] { "System / 跟随系统", "简体中文", "繁體中文", "English", "日本語" }, SelectedIndex = Array.IndexOf(languages, workspace.Settings.Current.Language), Width = 280 };
        AutomationProperties.SetAutomationId(select, "language-select");
        select.SelectionChanged += (_, _) =>
        {
            if (select.SelectedIndex < 0) return;
            if (!workspace.Settings.TrySetLanguage(languages[select.SelectedIndex], out var error)) { _ = MessageAsync(text["error"], error); return; }
            ApplyLanguage();
        };
        content.Children.Add(select); content.Children.Add(Txt(text["languageImmediateHint"], 13)); content.Children.Add(Rule());
        var themeKeys = new[] { "light", "dark", "system" };
        var theme = new ComboBox { Width = 280, HorizontalAlignment = HorizontalAlignment.Left, ItemsSource = new[] { L("浅色"), L("深色"), L("跟随系统") }, SelectedIndex = Math.Max(0, Array.IndexOf(themeKeys, settingsDraft.Theme)) };
        AutomationProperties.SetAutomationId(theme, "theme-select");
        theme.SelectionChanged += (_, _) => { if (theme.SelectedIndex >= 0) settingsDraft.Theme = themeKeys[theme.SelectedIndex]; };
        content.Children.Add(Field(L("主题"), theme));
        var confirmLarge = new CheckBox { Content = L("下载大型模型前始终确认"), IsChecked = settingsDraft.ConfirmLargeModelDownloads };
        var autoRelease = new CheckBox { Content = L("自动释放暂不支持，请手动结束引擎"), IsChecked = false, IsEnabled = false };
        confirmLarge.IsCheckedChanged += (_, _) => settingsDraft.ConfirmLargeModelDownloads = confirmLarge.IsChecked == true;
        content.Children.Add(confirmLarge); content.Children.Add(autoRelease);
        var autoModels = new CheckBox { Content = L("启动时检查模型更新"), IsChecked = settingsDraft.AutoCheckModelUpdates };
        autoModels.IsCheckedChanged += (_, _) => settingsDraft.AutoCheckModelUpdates = autoModels.IsChecked == true;
        content.Children.Add(autoModels);
        var autoApp = new CheckBox { Content = L("启动时检查程序更新"), IsChecked = settingsDraft.AutoCheckAppUpdates };
        autoApp.IsCheckedChanged += (_, _) => settingsDraft.AutoCheckAppUpdates = autoApp.IsChecked == true;
        content.Children.Add(autoApp);
        var channel = new ComboBox { ItemsSource = new[] { L("updateStable") }, SelectedIndex = 0, IsEnabled = false, MinWidth = 240, HorizontalAlignment = HorizontalAlignment.Left };
        AutomationProperties.SetAutomationId(channel, "app-update-channel");
        settingsDraft.AppUpdateChannel = "stable";
        content.Children.Add(Field(L("updateChannel"), channel));
        content.Children.Add(Txt(L("updateChannelHint"), 13));
        content.Children.Add(Row(ActionButton(L("检查程序更新"), () => CheckAppUpdateAsync(true)), ActionButton(L("取消更新"), () => { appUpdateCancellation?.Cancel(); return Task.CompletedTask; })));
        content.Children.Add(ActionButton(L("rollbackApp"), () => CheckAppUpdateAsync(true, rollback: true), "rollback-app"));
        content.Children.Add(Txt(L("rollbackHint"), 12));
        var safe = new CheckBox { Content = L("安全模式"), IsChecked = settingsDraft.SafeMode };
        var history = new NumericUpDown { Minimum = 20, Maximum = 500, Increment = 20, Value = settingsDraft.TaskHistoryLimit, Width = 180, HorizontalAlignment = HorizontalAlignment.Left };
        safe.IsCheckedChanged += (_, _) => settingsDraft.SafeMode = safe.IsChecked == true;
        history.ValueChanged += (_, _) => settingsDraft.TaskHistoryLimit = (int)(history.Value ?? 100);
        content.Children.Add(safe);
        content.Children.Add(Txt(L("安全模式下可查看项目、导出成品和校验模型，不能启动推理或修改模型。"), 12));
        content.Children.Add(Field(L("保留的任务历史数量"), history));
        content.Children.Add(Txt(L("音乐与配音工作台可独立保留；歌声克隆会释放二者。退出应用时释放全部模型。"), 12));
        content.Children.Add(Rule());
        content.Children.Add(Txt(text["storage"], 20, true));
        var labels = new[] { "modelFolder", "outputFolder", "projectsFolder" };
        for (var i = 0; i < 3; i++)
        {
            var index = i;
            var value = new[] { settingsDraft.LocalAiRoot, settingsDraft.OutputRoot, settingsDraft.ProjectsRoot }[i];
            var input = Input(value, value => { if (index == 0) settingsDraft.LocalAiRoot = value; else if (index == 1) settingsDraft.OutputRoot = value; else settingsDraft.ProjectsRoot = value; }, "settings-path-" + i); input.VerticalAlignment = VerticalAlignment.Center;
            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 10 };
            row.Children.Add(input);
            var choose = ActionButton(text["chooseFolder"], async () =>
            {
                var picked = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = text["chooseFolder"], AllowMultiple = false });
                if (picked.FirstOrDefault()?.TryGetLocalPath() is { } path) input.Text = path;
            }); choose.VerticalAlignment = VerticalAlignment.Center; Grid.SetColumn(choose, 1); row.Children.Add(choose);
            content.Children.Add(Field(text[labels[i]], row));
        }
        content.Children.Add(Txt(text["storageHint"], 13));
        var save = ActionButton(L("保存设置"), () =>
        {
            var candidate = JsonSerializer.Deserialize<AppSettings>(JsonSerializer.Serialize(settingsDraft))!;
            candidate.Language = workspace.Settings.Current.Language;
            candidate.AppUpdateChannel = "stable";
            candidate.LastAppUpdateCheckDate = candidate.AppUpdateChannel == workspace.Settings.Current.AppUpdateChannel ? workspace.Settings.Current.LastAppUpdateCheckDate : null;
            if (!workspace.TrySaveSettings(candidate, modelOperation is not null || HasActiveStudios, out var error)) throw new IOException(L(error));
            settingsDraft.LocalAiRoot = candidate.LocalAiRoot; settingsDraft.OutputRoot = candidate.OutputRoot; settingsDraft.ProjectsRoot = candidate.ProjectsRoot;
            InvalidateModelCenterCache();
            ApplyTheme(); status.Text = text["settingsSaved"]; return Task.CompletedTask;
        }, "save-settings"); save.Classes.Add("primary"); content.Children.Add(save);
        return Scroll(Panel(content));
    }

    private Control SourcePicker(string label, string path, Action<string> set, string id)
    {
        var stack = VStack();
        stack.Children.Add(Txt(label, 14, true));
        stack.Children.Add(Txt(string.IsNullOrEmpty(path) ? text["emptySource"] : path, 12));
        if (!string.IsNullOrEmpty(path) && !File.Exists(path)) stack.Children.Add(Txt(text["missingSource"], 12));
        stack.Children.Add(ActionButton(text["choose"], async () =>
        {
            var file = await PickAsync([new FilePickerFileType("Audio / Video") { Patterns = ["*.wav", "*.mp3", "*.m4a", "*.flac", "*.aac", "*.ogg", "*.mp4", "*.mov", "*.mkv"], AppleUniformTypeIdentifiers = ["public.audio", "public.movie"] }, FilePickerFileTypes.All]);
            if (file is not null) set(file);
        }, id));
        return stack;
    }

    private async Task OpenProjectAsync()
    {
        var path = await PickAsync([new FilePickerFileType("Aurora project") { Patterns = ["*.arr", "*.aurora"], AppleUniformTypeIdentifiers = ["public.data"] }]);
        if (path is null) return;
        var draft = await workspace.ImportProjectAsync(path);
        Navigate(draft.Feature);
    }

    private async Task<string?> PickAsync(IReadOnlyList<FilePickerFileType> types)
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions { Title = text["choose"], AllowMultiple = false, FileTypeFilter = types });
        return files.FirstOrDefault()?.TryGetLocalPath();
    }

    private static Task OpenPathAsync(string path)
    {
        if (!Path.IsPathFullyQualified(path) || (!File.Exists(path) && !Directory.Exists(path))) throw new FileNotFoundException("File or folder is unavailable.", path);
        var info = new ProcessStartInfo("/usr/bin/open") { UseShellExecute = false };
        info.ArgumentList.Add(path); Process.Start(info)?.Dispose();
        return Task.CompletedTask;
    }

    private async Task SafeAsync(Func<Task> action)
    {
        try { await action(); }
        catch (Exception ex) { await MessageAsync(text["error"], workspace.Localization.Translate(ex.Message)); }
    }

    private Button ActionButton(string label, Func<Task> action, string? id = null)
    {
        var button = new Button { Content = label };
        if (id is not null) AutomationProperties.SetAutomationId(button, id);
        button.Click += async (_, _) => { button.IsEnabled = false; try { await SafeAsync(action); } finally { button.IsEnabled = true; } };
        return button;
    }

    private async Task MessageAsync(string heading, string message)
    {
        var dialog = new Window { Title = heading, Width = 520, Height = 280, MinWidth = 380, Background = Surface, Foreground = Ink, WindowStartupLocation = WindowStartupLocation.CenterOwner };
        var close = new Button { Content = text["ok"], HorizontalAlignment = HorizontalAlignment.Right };
        close.Click += (_, _) => dialog.Close();
        dialog.Content = new ScrollViewer { Content = new StackPanel { Margin = new Thickness(24), Spacing = 20, Children = { Txt(heading, 20, true), Txt(message), close } } };
        await dialog.ShowDialog(this);
    }

    private async Task<bool> ConfirmAsync(string heading, string message, string primary)
    {
        var dialog = new Window { Title = heading, Width = 540, Height = 340, MinWidth = 380, Background = Surface, Foreground = Ink, WindowStartupLocation = WindowStartupLocation.CenterOwner };
        var cancel = new Button { Content = L("cancel") };
        var confirm = new Button { Content = primary };
        cancel.Click += (_, _) => dialog.Close(false);
        confirm.Click += (_, _) => dialog.Close(true);
        dialog.Content = new ScrollViewer { Content = new StackPanel { Margin = new Thickness(24), Spacing = 20,
            Children = { Txt(heading, 20, true), Txt(message), Row(cancel, confirm) } } };
        return await dialog.ShowDialog<bool>(this);
    }

    private async Task ConfirmCloseWithoutSavingAsync(string error)
    {
        closeDecisionPending = true;
        try
        {
            if (await ConfirmAsync(L("draftSaveFailed"), L("closeWithoutSavingBody") + "\n\n" + L(error), L("closeWithoutSaving")))
            {
                closeWithoutSaving = true;
                Close(); // The normal Closed handler still cancels owned work and disposes engines.
            }
        }
        catch (Exception ex) { status.Text = L(ex.Message); }
        finally { closeDecisionPending = false; }
    }

    private static string CssColor(SolidColorBrush brush) => $"#{brush.Color.R:X2}{brush.Color.G:X2}{brush.Color.B:X2}";

    private static TextBlock Txt(string value, double size = 14, bool strong = false) => new() { Text = value, FontSize = size, FontWeight = strong ? FontWeight.SemiBold : FontWeight.Normal, Foreground = strong ? Ink : Muted, TextWrapping = TextWrapping.Wrap };
    private static StackPanel VStack(params Control[] items) { var panel = new StackPanel { Spacing = 12 }; foreach (var item in items) panel.Children.Add(item); return panel; }
    private static WrapPanel Row(params Control[] items) { var panel = new WrapPanel { Orientation = Orientation.Horizontal, ItemSpacing = 10, LineSpacing = 8 }; foreach (var item in items) { item.VerticalAlignment = VerticalAlignment.Center; panel.Children.Add(item); } return panel; }
    private static Border Panel(Control child, string color = "#FFFFFF") => new() { Child = child, Padding = new Thickness(22), CornerRadius = new CornerRadius(10), Background = color == "#EFF7F3" ? Pane : Surface, BorderBrush = Line, BorderThickness = new Thickness(1) };
    private static Border Rule() => new() { Height = 1, Background = Line, Margin = new Thickness(0, 7) };
    private static Control Field(string label, Control child) { var field = VStack(Txt(label, 14, true), child); field.Spacing = 6; return field; }
    private static ScrollViewer Scroll(Control content) => new() { Content = content, Padding = new Thickness(28, 24), HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled };
    private static TextBox Input(string value, Action<string> set, string id)
    {
        var input = new TextBox { Text = value, HorizontalAlignment = HorizontalAlignment.Stretch };
        AutomationProperties.SetAutomationId(input, id);
        input.TextChanged += (_, _) => set(input.Text ?? "");
        return input;
    }
}
