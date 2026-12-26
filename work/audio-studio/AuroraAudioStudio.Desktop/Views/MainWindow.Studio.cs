using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Threading;
using AuroraAudioStudio.Models;

namespace AuroraAudioStudio.Desktop.Views;

public sealed partial class MainWindow
{
    private readonly Dictionary<string, string> selectedStudioModel = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, Uri> activeWorkbenchUris = new(StringComparer.OrdinalIgnoreCase);
    private NativeWebView? studioWebView;
    private CancellationTokenSource? workbenchStartCts;
    private bool workbenchBusy;

    private Control StudioPage(string feature)
    {
        var models = workspace.Runtime.GetModelStates()
            .Where(m => m.Feature == feature && workspace.Runtime.IsModelRunnable(m.Id))
            .ToArray();
        if (models.Length == 0)
            return Scroll(Card(Txt(workspace.L("当前功能暂无可用模型。"), 14)));

        var currentId = selectedStudioModel.GetValueOrDefault(feature);
        var selected = models.FirstOrDefault(m => m.Id == currentId)
            ?? models.FirstOrDefault(m => m.Installed)
            ?? models[0];
        selectedStudioModel[feature] = selected.Id;

        var selector = new ComboBox
        {
            ItemsSource = models.Select(m => $"{m.Name}  ({(m.Installed ? workspace.L("已安装") : workspace.L("未安装"))})").ToArray(),
            SelectedIndex = Math.Max(0, Array.IndexOf(models, selected)),
            MinWidth = 300
        };
        selector.SelectionChanged += (_, _) =>
        {
            if (selector.SelectedIndex >= 0 && selector.SelectedIndex < models.Length)
            {
                selectedStudioModel[feature] = models[selector.SelectedIndex].Id;
                Render();
            }
        };

        var isRunning = activeWorkbenchUris.TryGetValue(feature, out var runningUri);
        var toolbar = Row(selector);

        if (!selected.Installed)
        {
            toolbar.Children.Add(ActionButton(workspace.L("下载并安装模型"), async () =>
            {
                await RunModelActionAsync(selected.Id, "install");
                Render();
            }, primary: true));
        }
        else if (!isRunning)
        {
            var startBtn = ActionButton(workspace.L("进入工作台"), () => StartStudioWorkbenchAsync(feature, selected.Id), primary: true);
            startBtn.IsEnabled = !workbenchBusy && !workspace.Settings.Current.SafeMode;
            toolbar.Children.Add(startBtn);
        }
        else
        {
            toolbar.Children.Add(ActionButton(workspace.L("释放显存"), () => StopStudioWorkbenchAsync(feature)));
        }

        toolbar.Children.Add(ActionButton(workspace.L("模型管理"), () => { Navigate("models"); return Task.CompletedTask; }));
        toolbar.Children.Add(ActionButton(workspace.L("打开成品目录"), () => workspace.Platform.OpenPathAsync(workspace.Settings.Current.OutputRoot)));

        var statusLine = Txt(
            isRunning
                ? $"{selected.Name}  ·  {workspace.L("已连接")}  ({runningUri})"
                : $"{selected.Name}  ·  {workspace.L(selected.Status)}  ·  {selected.RecommendedVram}",
            12);

        var grid = new Grid { RowDefinitions = new RowDefinitions("Auto,*"), RowSpacing = 12, Margin = new Thickness(24, 18) };
        grid.Children.Add(Card(VStack(toolbar, statusLine), tinted: true));

        if (isRunning && runningUri is not null)
        {
            studioWebView ??= CreateLoopbackWebView();
            if (studioWebView.Parent is Decorator previousHost)
                previousHost.Child = null;
            studioWebView.Source = runningUri;
            var host = new Border
            {
                BorderBrush = Line,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(12),
                ClipToBounds = true,
                Child = studioWebView
            };
            Grid.SetRow(host, 1);
            grid.Children.Add(host);
        }
        else
        {
            var placeholder = Card(VStack(
                Txt(selected.Installed ? workspace.L("点击“进入工作台”在本地启动并嵌入 AI 引擎。") : workspace.L("该模型尚未安装，点击上方按钮可直接下载安装，或在模型中心管理。"), 15, true),
                Txt($"{workspace.L("本地路径")}: {selected.LocalPath}", 12),
                Txt($"{workspace.L("许可")}: {selected.License}", 12)
            ));
            Grid.SetRow(placeholder, 1);
            grid.Children.Add(placeholder);
        }

        return grid;
    }

    private NativeWebView CreateLoopbackWebView()
    {
        var view = new NativeWebView();
        view.NavigationStarted += (_, e) =>
        {
            if (e.Request is null || (!e.Request.IsLoopback && e.Request.Scheme != "about"))
                e.Cancel = true;
        };
        view.NewWindowRequested += (_, e) => e.Handled = true;
        return view;
    }

    private async Task StartStudioWorkbenchAsync(string feature, string modelId)
    {
        if (workbenchBusy) return;
        workbenchBusy = true;
        workbenchStartCts?.Cancel();
        workbenchStartCts?.Dispose();
        workbenchStartCts = new CancellationTokenSource();
        footerStatus.Text = workspace.L("正在启动本地创作引擎…");
        try
        {
            var result = await workspace.Runtime.StartWorkbenchAsync(feature, modelId, workspace.Settings.Current.Language, workbenchStartCts.Token);
            if (!result.Success || string.IsNullOrWhiteSpace(result.Url) || !Uri.TryCreate(result.Url, UriKind.Absolute, out var uri))
            {
                footerStatus.Text = workspace.L(result.Message);
                return;
            }
            activeWorkbenchUris[feature] = uri;
            footerStatus.Text = workspace.L("本地创作引擎已就绪。");
            Dispatcher.UIThread.Post(Render);
        }
        finally
        {
            workbenchBusy = false;
        }
    }

    private Task StopStudioWorkbenchAsync(string feature)
    {
        workbenchStartCts?.Cancel();
        activeWorkbenchUris.Remove(feature);
        if (studioWebView is not null)
        {
            try { studioWebView.Source = new Uri("about:blank"); } catch { }
        }
        workspace.Runtime.StopWorkbench(feature);
        footerStatus.Text = workspace.L("创作引擎已结束，显存已释放。");
        Render();
        return Task.CompletedTask;
    }
}
