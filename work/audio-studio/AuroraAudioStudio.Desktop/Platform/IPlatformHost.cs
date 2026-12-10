using System.Diagnostics;
using Avalonia.Input;

namespace AuroraAudioStudio.Desktop.Platform;

public interface IPlatformHost
{
    string PlatformLabel { get; }
    KeyModifiers SaveModifier { get; }
    Task OpenPathAsync(string path);
}

public static class PlatformHostFactory
{
    public static IPlatformHost Create() =>
        OperatingSystem.IsMacOS() ? new MacPlatformHost() : new WindowsPlatformHost();
}

internal sealed class WindowsPlatformHost : IPlatformHost
{
    public string PlatformLabel => "Windows · Avalonia Unified";
    public KeyModifiers SaveModifier => KeyModifiers.Control;

    public Task OpenPathAsync(string path)
    {
        if (!Path.IsPathFullyQualified(path) || (!File.Exists(path) && !Directory.Exists(path)))
            throw new FileNotFoundException("File or folder is unavailable.", path);
        var info = new ProcessStartInfo(path) { UseShellExecute = true };
        Process.Start(info)?.Dispose();
        return Task.CompletedTask;
    }
}

internal sealed class MacPlatformHost : IPlatformHost
{
    public string PlatformLabel => "macOS · Avalonia Unified";
    public KeyModifiers SaveModifier => KeyModifiers.Meta;

    public Task OpenPathAsync(string path)
    {
        if (!Path.IsPathFullyQualified(path) || (!File.Exists(path) && !Directory.Exists(path)))
            throw new FileNotFoundException("File or folder is unavailable.", path);
        var info = new ProcessStartInfo("/usr/bin/open") { UseShellExecute = false };
        info.ArgumentList.Add(path);
        Process.Start(info)?.Dispose();
        return Task.CompletedTask;
    }
}
