using Avalonia.Controls;

namespace AuroraAudioStudio.Mac;

public sealed class StudioWebView : NativeWebView
{
    private bool refreshing;
    public StudioWebView()
    {
        NavigationCompleted += async (_, e) =>
        {
            if (!e.IsSuccess || refreshing || !OperatingSystem.IsMacOSVersionAtLeast(27) || TopLevel.GetTopLevel(this) is not Window window) return;
            if (!window.IsVisible || window.Bounds.Width <= 0) return;
            refreshing = true;
            // macOS 27 can leave an embedded WKWebView unpainted until its
            // window receives a resize. Reapply the window size after navigation has laid out the page.
            var width = double.IsNaN(window.Width) ? window.Bounds.Width : window.Width;
            var closed = false;
            void OnClosed(object? _, EventArgs __) => closed = true;
            window.Closed += OnClosed;
            try
            {
                await Task.Delay(350);
                if (closed || !window.IsVisible || window.Bounds.Width <= 0) return;
                window.Width = window.Bounds.Width + 8;
                await Task.Delay(180);
                if (closed || !window.IsVisible) return;
                window.Width = width;
            }
            finally
            {
                window.Closed -= OnClosed;
                refreshing = false;
            }
        };
    }
}
