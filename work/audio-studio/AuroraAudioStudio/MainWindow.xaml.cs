using Microsoft.UI.Xaml;
using Microsoft.UI.Windowing;
using System.Reflection;
using Windows.Graphics;
using System.Runtime.InteropServices;
using AuroraAudioStudio.Services;

// To learn more about WinUI, the WinUI project structure,
// and more about our project templates, see: http://aka.ms/winui-project-info.

namespace AuroraAudioStudio;

/// <summary>
/// The application window. This hosts a Frame that displays pages. Add your
/// UI and logic to MainPage.xaml / MainPage.xaml.cs instead of here so you
/// can use Page features such as navigation events and the Loaded lifecycle.
/// </summary>
public sealed partial class MainWindow : Window
{
    private readonly WindowStateService windowState = new();
    private int normalWidth = 1560;
    private int normalHeight = 960;

    public MainWindow()
    {
        InitializeComponent();

        ExtendsContentIntoTitleBar = true;
        SetTitleBar(AppTitleBar);
        var displayVersion = Assembly.GetExecutingAssembly().GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0] ?? "unknown";
        AppTitleBar.Subtitle = displayVersion;

        var versionedIcon = Path.Combine(AppContext.BaseDirectory, "Assets", $"AppIcon-{displayVersion}.ico");
        AppWindow.SetIcon(File.Exists(versionedIcon)
            ? versionedIcon
            : Path.Combine(AppContext.BaseDirectory, "Assets", "AppIcon.ico"));

        // Navigate the root frame to the main page on startup.
        RootFrame.Navigate(typeof(MainPage));
        var saved = windowState.Load();
        var workArea = DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Primary).WorkArea;
        var maxWidth = Math.Max(960, workArea.Width);
        var maxHeight = Math.Max(640, workArea.Height);
        normalWidth = Math.Clamp(saved.Width, 960, maxWidth);
        normalHeight = Math.Clamp(saved.Height, 640, maxHeight);
        AppWindow.Resize(new SizeInt32(normalWidth, normalHeight));
        if (AppWindow.Presenter is OverlappedPresenter presenter)
        {
            presenter.PreferredMinimumWidth = 960;
            presenter.PreferredMinimumHeight = 640;
            if (saved.IsMaximized) presenter.Maximize();
        }
        AppWindow.Changed += (_, args) =>
        {
            if (!args.DidSizeChange || AppWindow.Presenter is not OverlappedPresenter current || current.State != OverlappedPresenterState.Restored) return;
            normalWidth = Math.Max(960, AppWindow.Size.Width);
            normalHeight = Math.Max(640, AppWindow.Size.Height);
        };
        Task? shutdown = null;
        var readyToClose = false;
        AppWindow.Closing += async (_, e) =>
        {
            if (readyToClose || RootFrame.Content is not MainPage page) return;
            if (shutdown is not null) { e.Cancel = true; return; }
            RootFrame.IsEnabled = false;
            shutdown = page.ShutdownAsync();
            if (shutdown.IsCompletedSuccessfully) { readyToClose = true; return; }
            e.Cancel = true;
            try { await shutdown; }
            catch (Exception ex) { System.Diagnostics.Trace.TraceError(ex.ToString()); }
            readyToClose = true;
            DispatcherQueue.TryEnqueue(Close);
        };
        Closed += async (_, _) =>
        {
            SaveWindowState();
            (Application.Current as App)?.ReleaseSingleInstance();
            if (shutdown is null && RootFrame.Content is MainPage page)
                try { await page.ShutdownAsync(); } catch (Exception ex) { System.Diagnostics.Trace.TraceError(ex.ToString()); }
        };
    }

    public void SaveWindowState()
    {
        try
        {
            var maximized = AppWindow.Presenter is OverlappedPresenter current && current.State == OverlappedPresenterState.Maximized;
            windowState.Save(new WindowState(normalWidth, normalHeight, maximized));
        }
        catch { }
    }

    public void ApplyTitleBarTheme(bool dark)
    {
        try
        {
            var titleBar = AppWindow.TitleBar;
            if (titleBar is null) return;
            titleBar.ButtonBackgroundColor = Microsoft.UI.Colors.Transparent;
            titleBar.ButtonInactiveBackgroundColor = Microsoft.UI.Colors.Transparent;
            titleBar.ButtonForegroundColor = dark
                ? Windows.UI.Color.FromArgb(255, 237, 246, 242)
                : Windows.UI.Color.FromArgb(255, 19, 30, 26);
            titleBar.ButtonInactiveForegroundColor = dark
                ? Windows.UI.Color.FromArgb(255, 147, 169, 160)
                : Windows.UI.Color.FromArgb(255, 80, 99, 90);
            titleBar.ButtonHoverForegroundColor = dark
                ? Windows.UI.Color.FromArgb(255, 255, 255, 255)
                : Windows.UI.Color.FromArgb(255, 19, 30, 26);
            titleBar.ButtonHoverBackgroundColor = dark
                ? Windows.UI.Color.FromArgb(255, 34, 49, 44)
                : Windows.UI.Color.FromArgb(255, 226, 241, 234);
            titleBar.ButtonPressedForegroundColor = titleBar.ButtonHoverForegroundColor;
            titleBar.ButtonPressedBackgroundColor = dark
                ? Windows.UI.Color.FromArgb(255, 42, 59, 53)
                : Windows.UI.Color.FromArgb(255, 213, 225, 218);
        }
        catch { }
    }

    public void BringToFront()
    {
        var handle = WinRT.Interop.WindowNative.GetWindowHandle(this);
        ShowWindow(handle, 9);
        Activate();
        SetForegroundWindow(handle);
    }

    [DllImport("user32.dll")] private static extern bool ShowWindow(nint hWnd, int command);
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(nint hWnd);
}
