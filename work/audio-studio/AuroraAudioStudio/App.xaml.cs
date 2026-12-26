using Windows.ApplicationModel;
using Windows.ApplicationModel.Activation;
using Windows.Foundation;
using Windows.Foundation.Collections;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Data;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Navigation;
using Microsoft.UI.Xaml.Shapes;
using AuroraAudioStudio.Services;

// To learn more about WinUI, the WinUI project structure,
// and more about our project templates, see: http://aka.ms/winui-project-info.

namespace AuroraAudioStudio;

/// <summary>
/// Provides application-specific behavior to supplement the default Application class.
/// </summary>
public partial class App : Application
{
    public static MainWindow MainWindow { get; private set; } = null!;
    private readonly SingleInstanceGuard singleInstance;

    /// <summary>
    /// Initializes the singleton application object.  This is the first line of authored code
    /// executed, and as such is the logical equivalent of main() or WinMain().
    /// </summary>
    public App()
    {
        UpdateRelaunch.HandleBeforeStartup();
        var defaultRoot = System.IO.Path.TrimEndingDirectorySeparator(System.IO.Path.GetFullPath(
            System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Aurora Audio Studio")));
        var activeRoot = System.IO.Path.TrimEndingDirectorySeparator(System.IO.Path.GetFullPath(SettingsService.DefaultDataRoot));
        var instanceKey = string.Equals(activeRoot, defaultRoot, StringComparison.OrdinalIgnoreCase)
            ? SingleInstanceGuard.ApplicationKey
            : SingleInstanceGuard.ApplicationKey + "." + Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(activeRoot.ToUpperInvariant())))[..12];
        singleInstance = new(instanceKey);
        Microsoft.Windows.Globalization.ApplicationLanguages.PrimaryLanguageOverride = new SettingsService().EffectiveLanguage();
        InitializeComponent();
        UnhandledException += (_, args) =>
        {
            try
            {
                var folder = System.IO.Path.Combine(SettingsService.DefaultDataRoot, "Logs");
                Directory.CreateDirectory(folder);
                File.AppendAllText(System.IO.Path.Combine(folder, "crash.log"), $"[{DateTimeOffset.Now:O}] {args.Exception}\r\n");
            }
            catch { }
        };
    }

    /// <summary>
    /// Invoked when the application is launched.
    /// </summary>
    /// <param name="args">Details about the launch request and process.</param>
    public void ReleaseSingleInstance()
    {
        try { singleInstance.Dispose(); } catch { }
    }

    protected override void OnLaunched(Microsoft.UI.Xaml.LaunchActivatedEventArgs args)
    {
        if (!singleInstance.IsPrimary) { singleInstance.SignalPrimary(); ReleaseSingleInstance(); Exit(); return; }
        MainWindow = new MainWindow();
        if (Environment.GetEnvironmentVariable("AURORA_NO_ACTIVATE") == "1") MainWindow.AppWindow.Show(false);
        else MainWindow.Activate();
        singleInstance.Listen(() => MainWindow.DispatcherQueue.TryEnqueue(MainWindow.BringToFront));
    }
}
