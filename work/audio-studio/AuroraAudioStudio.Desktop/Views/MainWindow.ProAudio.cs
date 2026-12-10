using Avalonia.Controls;
using Avalonia.Platform.Storage;
using Avalonia.Styling;
using AuroraAudioStudio.Core;
using AuroraAudioStudio.Services;

namespace AuroraAudioStudio.Desktop.Views;

public sealed partial class MainWindow
{
    private async Task ExportArtifactAsync(string source)
    {
        ArtifactValidator.Validate(source);
        var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = workspace.L("导出"),
            AllowMultiple = false
        });
        if (folders.FirstOrDefault()?.TryGetLocalPath() is not { } folder) return;
        var dest = await ArtifactExport.CopyAsync(source, folder);
        footerStatus.Text = workspace.Format("artifactExported", dest);
    }

    private async Task OpenStemMixerAsync(string path)
    {
        var stems = StemMixerHtml.DiscoverSiblingStems(path);
        if (stems.Count == 0) return;
        using var server = new LocalWorkbenchServer();
        var tracks = stems.Select(p => new StemTrack(Path.GetFileNameWithoutExtension(p), server.AddFile(p, StemMixerHtml.MimeType(p)))).ToArray();
        var dark = ActualThemeVariant == ThemeVariant.Dark;
        var title = Path.GetFileName(Path.GetDirectoryName(path) ?? path);
        var pageUri = server.AddPage(StemMixerHtml.Render(title, tracks, dark, workspace.Settings.Current.Language));
        var view = new NativeWebView();
        view.NavigationStarted += (_, e) => e.Cancel = !server.Owns(e.Request);
        view.NewWindowRequested += (_, e) => e.Handled = true;
        var dialog = new Window
        {
            Title = workspace.L("多轨混音试听") + " · " + title,
            Width = 900,
            Height = 600,
            MinWidth = 640,
            MinHeight = 420,
            Background = Surface,
            Foreground = Ink,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Content = view
        };
        view.Source = pageUri;
        await dialog.ShowDialog(this);
    }

    private async Task PickAndPreviewScoreAsync()
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = workspace.L("乐谱预览"),
            AllowMultiple = true,
            FileTypeFilter = [new FilePickerFileType("MIDI") { Patterns = ["*.mid", "*.midi"] }]
        });
        var paths = files.Select(f => f.TryGetLocalPath()).OfType<string>().ToArray();
        if (paths.Length > 0) await OpenScorePreviewAsync(paths);
    }

    private async Task OpenScorePreviewAsync(IEnumerable<string> midiPaths)
    {
        var doc = await Task.Run(() => MidiScore.Read(midiPaths));
        var arrangement = await Task.Run(() => MidiScore.Prepare(doc, new ScoreOptions()));
        using var server = new LocalWorkbenchServer();
        var dark = ActualThemeVariant == ThemeVariant.Dark;
        var pageUri = server.AddPage(ScorePreviewHtml.Render(arrangement, null, dark, workspace.Settings.Current.Language));
        var view = new NativeWebView();
        view.NavigationStarted += (_, e) => e.Cancel = !server.Owns(e.Request);
        view.NewWindowRequested += (_, e) => e.Handled = true;
        var dialog = new Window
        {
            Title = workspace.L("乐谱预览"),
            Width = 940,
            Height = 520,
            MinWidth = 640,
            MinHeight = 420,
            Background = Surface,
            Foreground = Ink,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Content = view
        };
        view.Source = pageUri;
        await dialog.ShowDialog(this);
    }
}
