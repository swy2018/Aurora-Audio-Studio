using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Styling;
using AuroraAudioStudio.Desktop.ViewModels;

namespace AuroraAudioStudio.Desktop.Views;

public sealed partial class MainWindow : Window
{
    private readonly DesktopWorkspace workspace = new();
    private readonly StackPanel navigation = new() { Spacing = 4 };
    private readonly ContentControl pageHost = new();
    private readonly TextBlock headingTitle = new() { FontSize = 26, FontWeight = FontWeight.SemiBold };
    private readonly TextBlock headingSubtitle = new() { FontSize = 13, Margin = new Thickness(0, 4, 0, 0) };
    private readonly TextBlock footerStatus = new() { FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis };
    private string currentSection = "home";
    private string modelSearch = "";
    private FileSystemWatcher? receiptWatcher;
    private FileSystemWatcher? activityWatcher;
    private bool readyToClose;
    private Task? shutdownTask;

    private static readonly SolidColorBrush Accent = new(Color.Parse("#145B47"));
    private static readonly SolidColorBrush OnAccent = new(Colors.White);
    private SolidColorBrush Surface = new(Color.Parse("#FFFFFF"));
    private SolidColorBrush Pane = new(Color.Parse("#EDF3EF"));
    private SolidColorBrush CanvasBrush = new(Color.Parse("#F7FAF8"));
    private SolidColorBrush Line = new(Color.Parse("#D5E1DA"));
    private SolidColorBrush Ink = new(Color.Parse("#131E1A"));
    private SolidColorBrush Muted = new(Color.Parse("#50635A"));

    private static string AppVersion =>
        Assembly.GetExecutingAssembly().GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0] ?? "2.2.0-preview.1";

    public MainWindow()
    {
        Title = "Aurora Audio Studio";
        Width = 1320;
        Height = 860;
        MinWidth = 960;
        MinHeight = 640;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;

        ApplyTheme();
        PropertyChanged += (_, e) => { if (e.Property == ActualThemeVariantProperty) { UpdatePalette(); Render(); } };

        var root = new Grid { ColumnDefinitions = new ColumnDefinitions("240,*") };
        var sidebar = new DockPanel { Margin = new Thickness(12, 16, 12, 12) };
        var brand = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, Margin = new Thickness(10, 4, 0, 20) };
        try
        {
            brand.Children.Add(new Image
            {
                Source = new Bitmap(AssetLoader.Open(new Uri("avares://AuroraAudioStudio.Desktop/Assets/AuroraIcon.png"))),
                Width = 36,
                Height = 36,
                VerticalAlignment = VerticalAlignment.Center
            });
        }
        catch { }
        var brandText = new StackPanel { Spacing = 1, VerticalAlignment = VerticalAlignment.Center };
        brandText.Children.Add(Txt("Aurora", 19, true));
        brandText.Children.Add(Txt("Audio Studio · Unified", 11));
        brand.Children.Add(brandText);
        DockPanel.SetDock(brand, Dock.Top);
        sidebar.Children.Add(brand);
        sidebar.Children.Add(new ScrollViewer { Content = navigation, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled });

        var sidebarBorder = new Border { Background = Pane, BorderBrush = Line, BorderThickness = new Thickness(0, 0, 1, 0), Child = sidebar };
        root.Children.Add(sidebarBorder);

        var main = new Grid { RowDefinitions = new RowDefinitions("Auto,*,Auto") };
        Grid.SetColumn(main, 1);
        root.Children.Add(main);

        var header = new Border
        {
            Background = Surface,
            BorderBrush = Line,
            BorderThickness = new Thickness(0, 0, 0, 1),
            Padding = new Thickness(28, 20),
            Child = new StackPanel { Children = { headingTitle, headingSubtitle } }
        };
        main.Children.Add(header);
        Grid.SetRow(pageHost, 1);
        main.Children.Add(pageHost);

        var footer = new Border
        {
            Background = Surface,
            BorderBrush = Line,
            BorderThickness = new Thickness(0, 1, 0, 0),
            Padding = new Thickness(24, 10),
            Child = footerStatus
        };
        Grid.SetRow(footer, 2);
        main.Children.Add(footer);

        Content = root;
        InitializeWatchers();
        workspace.Runtime.StatusChanged += (_, msg) => Avalonia.Threading.Dispatcher.UIThread.Post(() => footerStatus.Text = workspace.L(msg));
        Closing += async (_, e) =>
        {
            if (readyToClose) return;
            if (shutdownTask is not null) { e.Cancel = true; return; }
            e.Cancel = true;
            IsEnabled = false;
            shutdownTask = ShutdownWindowAsync();
            try { await shutdownTask; } catch { }
            readyToClose = true;
            Avalonia.Threading.Dispatcher.UIThread.Post(Close);
        };
        Closed += (_, _) =>
        {
            receiptWatcher?.Dispose();
            activityWatcher?.Dispose();
            workbenchStartCts?.Cancel();
            workbenchStartCts?.Dispose();
            utilityInspectCts?.Cancel();
            utilityInspectCts?.Dispose();
            modelOperationCts?.Cancel();
            modelOperationCts?.Dispose();
            workspace.Dispose();
        };
        Render();
    }

    private void InitializeWatchers()
    {
        try
        {
            var receiptDir = Path.Combine(workspace.Settings.AppDataRoot, "WorkbenchReceipts");
            Directory.CreateDirectory(receiptDir);
            receiptWatcher = new FileSystemWatcher(receiptDir, "*.json");
            void OnReceipt(object? _, FileSystemEventArgs __) => Avalonia.Threading.Dispatcher.UIThread.Post(async () =>
            {
                if (await workspace.Results.ImportAsync() > 0 && currentSection is "results" or "home") Render();
            });
            receiptWatcher.Created += OnReceipt;
            receiptWatcher.Renamed += OnReceipt;
            receiptWatcher.EnableRaisingEvents = true;

            var taskDir = Path.Combine(workspace.Settings.AppDataRoot, "WorkbenchTasks");
            Directory.CreateDirectory(taskDir);
            activityWatcher = new FileSystemWatcher(taskDir, "*.json");
            void OnActivity(object? _, FileSystemEventArgs __) => Avalonia.Threading.Dispatcher.UIThread.Post(() =>
            {
                if (workspace.Activity.Import() > 0 && currentSection == "tasks") Render();
            });
            activityWatcher.Created += OnActivity;
            activityWatcher.Changed += OnActivity;
            activityWatcher.Renamed += OnActivity;
            activityWatcher.EnableRaisingEvents = true;
        }
        catch { }
    }

    private async Task ShutdownWindowAsync()
    {
        workbenchStartCts?.Cancel();
        utilityInspectCts?.Cancel();
        modelOperationCts?.Cancel();
        await workspace.ShutdownAsync();
    }

    public void BringToFront()
    {
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
    }

    private void ApplyTheme()
    {
        var variant = (workspace.Settings.Current.Theme ?? "system").ToLowerInvariant() switch
        {
            "light" => ThemeVariant.Light,
            "dark" => ThemeVariant.Dark,
            _ => ThemeVariant.Default
        };
        RequestedThemeVariant = variant;
        if (Application.Current is not null) Application.Current.RequestedThemeVariant = variant;
        UpdatePalette();
    }

    private void UpdatePalette()
    {
        var dark = ActualThemeVariant == ThemeVariant.Dark;
        Surface.Color = Color.Parse(dark ? "#1B2723" : "#FFFFFF");
        Pane.Color = Color.Parse(dark ? "#131C19" : "#EDF3EF");
        CanvasBrush.Color = Color.Parse(dark ? "#0F1614" : "#F7FAF8");
        Line.Color = Color.Parse(dark ? "#2A3B35" : "#D5E1DA");
        Ink.Color = Color.Parse(dark ? "#EDF6F2" : "#131E1A");
        Muted.Color = Color.Parse(dark ? "#93A9A0" : "#50635A");
        Accent.Color = Color.Parse(dark ? "#4CC9A1" : "#145B47");
        OnAccent.Color = Color.Parse(dark ? "#0D201A" : "#FFFFFF");
        Background = CanvasBrush;
        Foreground = Ink;
        headingTitle.Foreground = Ink;
        headingSubtitle.Foreground = Muted;
        footerStatus.Foreground = Muted;
    }

    private void Navigate(string section)
    {
        currentSection = section;
        Render();
    }

    private void Render()
    {
        BuildNavigation();
        headingTitle.Text = SectionTitle(currentSection);
        headingSubtitle.Text = SectionSubtitle(currentSection);
        footerStatus.Text = $"{workspace.Platform.PlatformLabel}  ·  v{AppVersion}  ·  {workspace.Catalog.Definitions.Count} models";
        pageHost.Content = currentSection switch
        {
            "home" => HomePage(),
            "music" or "voice" or "singing" => StudioPage(currentSection),
            "separation" or "transcription" or "subtitles" => UtilityPage(currentSection),
            "models" => ModelsPage(),
            "tasks" => TasksPage(),
            "results" => ResultsPage(),
            "maintenance" => MaintenancePage(),
            "settings" => SettingsPage(),
            _ => AboutPage()
        };
    }

    private void BuildNavigation()
    {
        navigation.Children.Clear();
        (string Key, string Label)[] items =
        [
            ("home", workspace.L("首页")),
            ("music", workspace.L("AI 音乐")),
            ("voice", workspace.L("AI 配音")),
            ("singing", workspace.L("AI 歌声克隆")),
            ("separation", workspace.L("音频分轨")),
            ("transcription", workspace.L("音频扒谱")),
            ("subtitles", workspace.L("视频字幕")),
            ("models", workspace.L("模型中心")),
            ("tasks", workspace.L("任务中心")),
            ("results", workspace.L("成品库")),
            ("maintenance", workspace.L("维护与诊断")),
            ("settings", workspace.L("设置")),
            ("about", workspace.L("关于"))
        ];
        foreach (var (key, label) in items)
        {
            var selected = key == currentSection;
            var btn = new Button
            {
                Content = label,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Left,
                Padding = new Thickness(14, 9),
                Background = selected ? Accent : Brushes.Transparent,
                Foreground = selected ? OnAccent : Ink,
                CornerRadius = new CornerRadius(8)
            };
            btn.Click += (_, _) => Navigate(key);
            navigation.Children.Add(btn);
        }
    }

    private string SectionTitle(string key) => key switch
    {
        "home" => workspace.L("首页"),
        "music" => workspace.L("AI 音乐"),
        "voice" => workspace.L("AI 配音"),
        "singing" => workspace.L("AI 歌声克隆"),
        "separation" => workspace.L("音频分轨"),
        "transcription" => workspace.L("音频扒谱"),
        "subtitles" => workspace.L("视频字幕"),
        "models" => workspace.L("模型中心"),
        "tasks" => workspace.L("任务中心"),
        "results" => workspace.L("成品库"),
        "maintenance" => workspace.L("维护与诊断"),
        "settings" => workspace.L("设置"),
        _ => workspace.L("关于")
    };

    private string SectionSubtitle(string key) => key switch
    {
        "home" => workspace.L("六个功能互相独立，不需要先新建项目。"),
        "models" => workspace.L("modelsSubtitle"),
        "results" => workspace.L("预览、导出、多轨混音试听与交互式乐谱预览。"),
        _ => workspace.Platform.PlatformLabel
    };

    private TextBlock Txt(string value, double size = 14, bool strong = false) => new()
    {
        Text = value,
        FontSize = size,
        FontWeight = strong ? FontWeight.SemiBold : FontWeight.Normal,
        Foreground = strong ? Ink : Muted,
        TextWrapping = TextWrapping.Wrap
    };

    private StackPanel VStack(params Control[] items)
    {
        var stack = new StackPanel { Spacing = 12 };
        foreach (var item in items) stack.Children.Add(item);
        return stack;
    }

    private WrapPanel Row(params Control[] items)
    {
        var panel = new WrapPanel { Orientation = Orientation.Horizontal, ItemSpacing = 10, LineSpacing = 8 };
        foreach (var item in items) { item.VerticalAlignment = VerticalAlignment.Center; panel.Children.Add(item); }
        return panel;
    }

    private Border Card(Control child, bool tinted = false) => new()
    {
        Child = child,
        Padding = new Thickness(20),
        CornerRadius = new CornerRadius(12),
        Background = tinted ? Pane : Surface,
        BorderBrush = Line,
        BorderThickness = new Thickness(1)
    };

    private ScrollViewer Scroll(Control content) => new()
    {
        Content = content,
        Padding = new Thickness(28, 22),
        HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled
    };

    private Button ActionButton(string label, Func<Task> action, bool primary = false)
    {
        var btn = new Button
        {
            Content = label,
            Padding = new Thickness(14, 8),
            CornerRadius = new CornerRadius(8),
            Background = primary ? Accent : Surface,
            Foreground = primary ? OnAccent : Ink,
            BorderBrush = primary ? Accent : Line,
            BorderThickness = new Thickness(1)
        };
        btn.Click += async (_, _) =>
        {
            btn.IsEnabled = false;
            try { await action(); }
            catch (Exception ex) { footerStatus.Text = workspace.L(ex.Message); }
            finally { btn.IsEnabled = true; }
        };
        return btn;
    }
}
