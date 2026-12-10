using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;
using Avalonia.Threading;
using AuroraAudioStudio.Desktop.Views;

namespace AuroraAudioStudio.Desktop;

public sealed class App : Application
{
    public override void Initialize()
    {
        RequestedThemeVariant = ThemeVariant.Default;
        Styles.Add(new FluentTheme());
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var window = new MainWindow();
            desktop.MainWindow = window;
            if (Program.Instance is not null)
                Program.Instance.ActivationRequested += () => Dispatcher.UIThread.Post(window.BringToFront);
        }
        base.OnFrameworkInitializationCompleted();
    }
}
