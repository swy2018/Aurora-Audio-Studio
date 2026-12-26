using System.Diagnostics;
using System.Collections.ObjectModel;
using System.Reflection;
using AuroraAudioStudio.Models;
using AuroraAudioStudio.Services;
using Windows.ApplicationModel.DataTransfer;
using Windows.Media.Core;
using Windows.Storage;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Automation;
using Microsoft.Web.WebView2.Core;
using Microsoft.UI.Xaml.Media;
using Microsoft.Windows.Storage.Pickers;

namespace AuroraAudioStudio;

public sealed partial class MainPage
{
    private async void OpenWorkbenchButton_Click(object sender, RoutedEventArgs e)
    {
        if (!StorageAvailable) { RefreshStorageWarning(); return; }
        if (ModelPicker.SelectedItem is not ComboBoxItem item || item.Tag is not string modelId || catalog.Find(modelId) is not { } model) return;
        var launchFeature = feature;
        if (!catalog.IsInstalled(model) && !await InstallSelectedModelAsync(model)) return;
        if (feature != launchFeature || !ReferenceEquals(ModelPicker.SelectedItem, item)) return;
        if (settings.Current.SafeMode) { SetStatus("安全模式已启用。关闭安全模式后才能启动创作引擎。"); return; }
        if (!backend.CanStartWorkbench(launchFeature, modelId)) { SetStatus("请返回正在运行的工作台，手动结束引擎后再切换模型。"); return; }
        workbenchStartupCancellation?.Cancel();
        var startup = new CancellationTokenSource();
        workbenchStartupCancellation = startup;
        var previousPid = backend.WorkbenchProcessId(launchFeature);
        connectedWorkbench = null;
        int? launchedPid = null;
        void StopNewEngine()
        {
            if (launchedPid is int pid && pid != previousPid) backend.StopWorkbench(launchFeature, pid);
        }
        workbenchStartingFeature = launchFeature;
        WorkbenchInfo.IsOpen = false;
        WorkbenchStartingPanel.Visibility = Visibility.Visible; WorkbenchProgress.Visibility = Visibility.Visible; WorkbenchProgress.IsActive = true; StudioEmpty.Visibility = Visibility.Collapsed;
        OpenWorkbenchButton.IsEnabled = false; ModelPicker.IsEnabled = false;
        SetStatus("正在启动 " + item.Content + "…");
        try
        {
            var result = await backend.StartWorkbenchAsync(launchFeature, modelId, settings.EffectiveLanguage(), startup.Token);
            launchedPid = backend.WorkbenchProcessId(launchFeature);
            startup.Token.ThrowIfCancellationRequested();
            if (!result.Success || result.Url is null)
            {
                StopNewEngine();
                if (ReferenceEquals(workbenchStartupCancellation, startup)) ShowWorkbenchFailure(result.Message);
                return;
            }

            SetStatus("正在载入 " + item.Content + " 工作台…");
            if (backend.WorkbenchReadyScript(launchFeature) is not { } readyScript)
            {
                StopNewEngine();
                ShowWorkbenchFailure(localization.Get("workbenchStoppedBeforeReady"));
                return;
            }
            await NavigateWorkbenchAsync(result.Url, readyScript, startup.Token);
            if (launchedPid is int readyPid) connectedWorkbench = (launchFeature, modelId, readyPid);
            if (ReferenceEquals(workbenchStartupCancellation, startup)) SetStatus("已连接 " + item.Content);
        }
        catch (OperationCanceledException)
        {
            StopNewEngine();
            if (ReferenceEquals(workbenchStartupCancellation, startup)) ResetWorkbenchStartupUi("创作引擎启动已取消。");
        }
        catch (TimeoutException)
        {
            StopNewEngine();
            if (ReferenceEquals(workbenchStartupCancellation, startup)) ShowWorkbenchFailure("工作台未在 30 秒内显示完整操作区域。请检查引擎日志后重试。");
        }
        catch (Exception ex)
        {
            StopNewEngine();
            if (ReferenceEquals(workbenchStartupCancellation, startup)) ShowWorkbenchFailure("工作台界面加载失败：" + ex.Message);
        }
        finally
        {
            if (ReferenceEquals(workbenchStartupCancellation, startup))
            {
                workbenchStartupCancellation = null;
                workbenchStartingFeature = null;
                WorkbenchProgress.IsActive = false;
                WorkbenchStartingPanel.Visibility = Visibility.Collapsed;
                OpenWorkbenchButton.IsEnabled = true;
                ModelPicker.IsEnabled = true;
            }
            startup.Dispose();
        }
    }

    private void SyncWorkbenchSurfaceTheme()
    {
        var dark = ActualTheme == ElementTheme.Dark;
        try
        {
            Workbench.DefaultBackgroundColor = dark
                ? Windows.UI.Color.FromArgb(255, 15, 22, 20)
                : Windows.UI.Color.FromArgb(255, 247, 250, 248);
            if (Workbench.CoreWebView2?.Profile is { } profile)
                profile.PreferredColorScheme = dark ? CoreWebView2PreferredColorScheme.Dark : CoreWebView2PreferredColorScheme.Light;
        }
        catch { }
        _ = LocalizeWorkbenchAsync();
    }

    private async Task NavigateWorkbenchAsync(string url, string readyScript, CancellationToken cancellationToken)
    {
        SyncWorkbenchSurfaceTheme();
        Workbench.Opacity = 0;
        Workbench.IsHitTestVisible = false;
        Workbench.Visibility = Visibility.Visible;

        if (Workbench.CoreWebView2 is null)
        {
            var userDataFolder = Path.Combine(settings.AppDataRoot, "WebView2");
            Directory.CreateDirectory(userDataFolder);
            var environment = await CoreWebView2Environment.CreateWithOptionsAsync(
                    string.Empty, userDataFolder, new CoreWebView2EnvironmentOptions()).AsTask()
                .WaitAsync(TimeSpan.FromSeconds(30), cancellationToken);
            await Workbench.EnsureCoreWebView2Async(environment).AsTask()
                .WaitAsync(TimeSpan.FromSeconds(30), cancellationToken);
            var wvSettings = Workbench.CoreWebView2!.Settings;
            wvSettings.IsStatusBarEnabled = false;
            wvSettings.IsZoomControlEnabled = false;
            wvSettings.IsSwipeNavigationEnabled = false;
            Workbench.CoreWebView2.SetVirtualHostNameToFolderMapping("aurora-fonts.local", Path.Combine(AppContext.BaseDirectory, "Assets", "Fonts"), CoreWebView2HostResourceAccessKind.Allow);
            Workbench.CoreWebView2.NavigationStarting += (_, args) =>
            {
                if (IsAllowedWorkbenchNavigation(args.Uri)) return;
                args.Cancel = true;
                OpenExternalHttpUri(args.Uri);
            };
            Workbench.CoreWebView2.NewWindowRequested += (_, args) =>
            {
                args.Handled = true;
                OpenExternalHttpUri(args.Uri);
            };
            Workbench.CoreWebView2.DOMContentLoaded += (_, _) => DispatcherQueue.TryEnqueue(() => _ = LocalizeWorkbenchAsync());
            Workbench.CoreWebView2.ProcessFailed += (_, _) => DispatcherQueue.TryEnqueue(() =>
            {
                connectedWorkbench = null;
                ShowWorkbenchFailure(localization.Get("workbenchStoppedBeforeReady"));
            });
        }

        var navigation = new TaskCompletionSource<CoreWebView2NavigationCompletedEventArgs>(TaskCreationOptions.RunContinuationsAsynchronously);
        void NavigationCompleted(WebView2 _, CoreWebView2NavigationCompletedEventArgs args) => navigation.TrySetResult(args);
        Workbench.NavigationCompleted += NavigationCompleted;
        try
        {
            SyncWorkbenchSurfaceTheme();
            Workbench.CoreWebView2!.Navigate(url);
            var completed = await navigation.Task.WaitAsync(TimeSpan.FromSeconds(30), cancellationToken);
            if (!completed.IsSuccess)
                throw new InvalidOperationException($"工作台页面导航失败（{completed.WebErrorStatus}）。");
        }
        finally
        {
            Workbench.NavigationCompleted -= NavigationCompleted;
        }

        await LocalizeWorkbenchAsync();
        using var ready = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        ready.CancelAfter(TimeSpan.FromSeconds(30));
        try
        {
            while (await Workbench.CoreWebView2!.ExecuteScriptAsync(readyScript).AsTask().WaitAsync(ready.Token) != "true")
                await Task.Delay(250, ready.Token);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested) { throw new TimeoutException(); }
        cancellationToken.ThrowIfCancellationRequested();
        await LocalizeWorkbenchAsync();
        // Auto-collapse inspector drawer once studio connects so creator gets full-bleed workspace (toggleable anytime).
        studioInspectorCollapsed = true;
        ApplyStudioInspectorState();
        Workbench.Opacity = 1;
        Workbench.IsHitTestVisible = true;
    }

    private async Task LocalizeWorkbenchAsync()
    {
        if (Workbench.CoreWebView2 is null || Workbench.Visibility != Visibility.Visible) return;
        try
        {
            await Workbench.CoreWebView2.ExecuteScriptAsync(WorkbenchLocalization.Script(localization, settings.EffectiveLanguage(), ActualTheme == ElementTheme.Dark));
        }
        catch { }
    }

    private static bool IsAllowedWorkbenchNavigation(string? rawUri)
    {
        if (string.IsNullOrWhiteSpace(rawUri) || rawUri.Equals("about:blank", StringComparison.OrdinalIgnoreCase)) return true;
        if (!Uri.TryCreate(rawUri, UriKind.Absolute, out var uri)) return false;
        if (uri.Scheme.Equals("blob", StringComparison.OrdinalIgnoreCase) || uri.Scheme.Equals("data", StringComparison.OrdinalIgnoreCase)) return true;
        return uri.Scheme is "http" or "https" && (uri.IsLoopback || uri.Host.Equals("aurora-fonts.local", StringComparison.OrdinalIgnoreCase));
    }

    private static void OpenExternalHttpUri(string? rawUri)
    {
        if (!Uri.TryCreate(rawUri, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https") || uri.IsLoopback) return;
        try { Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true }); } catch { }
    }

    private void ResetWebViewSurface()
    {
        connectedWorkbench = null;
        try { if (Workbench.CoreWebView2 is not null) Workbench.CoreWebView2.Navigate("about:blank"); } catch { }
    }

    private void ShowWorkbenchFailure(string message, bool isWarning = false)
    {
        Workbench.Visibility = Visibility.Collapsed;
        Workbench.Opacity = 1;
        Workbench.IsHitTestVisible = true;
        StudioEmpty.Visibility = Visibility.Visible;
        EmptyTitle.Text = localization.Translate("暂时无法进入工作台");
        EmptyBody.Text = localization.Translate("请按下方提示检查模型，修复后再试。");
        WorkbenchInfo.Severity = isWarning || message.Contains("取消", StringComparison.OrdinalIgnoreCase) ? InfoBarSeverity.Warning : InfoBarSeverity.Error;
        WorkbenchInfo.Message = localization.Translate(message);
        WorkbenchInfo.IsOpen = true;
        SetStatus(message);
    }

    private void CancelWorkbenchButton_Click(object sender, RoutedEventArgs e)
    {
        workbenchStartupCancellation?.Cancel();
        backend.CancelWorkbenchStartup();
        ResetWorkbenchStartupUi("创作引擎启动已取消。");
    }

    private void ResetWorkbenchStartupUi(string message)
    {
        connectedWorkbench = null;
        Workbench.Visibility = Visibility.Collapsed;
        WorkbenchProgress.IsActive = false;
        WorkbenchStartingPanel.Visibility = Visibility.Collapsed;
        OpenWorkbenchButton.IsEnabled = true; ModelPicker.IsEnabled = true;
        StudioEmpty.Visibility = Visibility.Visible;
        studioInspectorCollapsed = StudioView.ActualWidth is > 0 and < 1050;
        ApplyStudioInspectorState();
        WorkbenchInfo.Severity = InfoBarSeverity.Warning;
        WorkbenchInfo.Message = localization.Translate(message);
        WorkbenchInfo.IsOpen = true;
        SetStatus(message);
    }

    private async void InstallWorkbenchModelButton_Click(object sender, RoutedEventArgs e)
    {
        if (ModelPicker.SelectedItem is not ComboBoxItem item || item.Tag is not string modelId || catalog.Find(modelId) is not { } model) return;
        await InstallSelectedModelAsync(model);
    }
    private async Task<bool> InstallSelectedModelAsync(ModelDefinition model)
    {
        var modelRoot = settings.Current.LocalAiRoot;
        while (true)
        {
            var plan = ModelInstallPlanner.Create(model, modelRoot);
            var details = new StackPanel { Spacing = 10, MaxWidth = 460 };
            details.Children.Add(new TextBlock { Text = catalog.DisplayName(model), FontSize = 18, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold });
            details.Children.Add(new TextBlock { Text = $"{localization.Get("modelInstallLocation")}\n{plan.TargetPath}", TextWrapping = TextWrapping.Wrap });
            details.Children.Add(new TextBlock { Text = $"{localization.Get("modelDownloadSize")}：{plan.EstimatedDownload}\n{localization.Get("modelFreeSpace")}：{plan.RecommendedFreeSpace}\n当前可用空间：{plan.AvailableSpace}" });
            if (plan.IsLarge && settings.Current.ConfirmLargeModelDownloads)
                details.Children.Add(new InfoBar { IsOpen = true, IsClosable = false, Severity = InfoBarSeverity.Warning, Message = "这是大型模型部署，可能消耗较多网络流量和磁盘空间。请确认后再开始。" });
            if (!plan.HasEnoughSpace) details.Children.Add(new InfoBar { IsOpen = true, IsClosable = false, Severity = InfoBarSeverity.Error, Message = "当前磁盘空间不足，请更换模型目录后再安装。" });
            details.Children.Add(new TextBlock { Text = localization.Get("modelRootNotice"), TextWrapping = TextWrapping.Wrap, Opacity = 0.72 });
            var dialog = new ContentDialog
            {
                XamlRoot = XamlRoot,
                Title = localization.Get("modelInstallTitle"),
                Content = details,
                PrimaryButtonText = localization.Get("installHere"),
                SecondaryButtonText = localization.Get("changeModelFolder"),
                CloseButtonText = localization.Get("later"),
                DefaultButton = ContentDialogButton.Primary,
                IsPrimaryButtonEnabled = plan.HasEnoughSpace
            };
            var choice = await ShowDialogAsync(dialog);
            if (choice == ContentDialogResult.None) return false;
            if (choice == ContentDialogResult.Secondary)
            {
                var picker = new FolderPicker(App.MainWindow.AppWindow.Id) { SuggestedStartLocation = PickerLocationId.ComputerFolder };
                var folder = await picker.PickSingleFolderAsync();
                if (folder is not null) modelRoot = folder.Path;
                continue;
            }

            if (modelBatchUpdating || !await TryBeginMaintenanceAsync())
            {
                SetStatus("已有维护操作正在进行，请等待完成或取消后再试。");
                return false;
            }
            var previousRoot = settings.Current.LocalAiRoot;
            var rootChanged = !string.Equals(previousRoot, modelRoot, StringComparison.OrdinalIgnoreCase);
            if (rootChanged)
            {
                settings.Current.LocalAiRoot = modelRoot;
                if (!settings.TrySave(settings.Current, out var saveError))
                {
                    settings.Current.LocalAiRoot = previousRoot;
                    updateFlow.End();
                    SetStatus(saveError);
                    return false;
                }
                ModelRootBox.Text = modelRoot;
                modelUpdateChecks.Clear();
                cachedModelStates = null;
            }
            OpenWorkbenchButton.IsEnabled = false;
            InstallWorkbenchModelButton.IsEnabled = false;
            WorkbenchProgress.Visibility = Visibility.Visible;
            WorkbenchProgress.IsActive = true;
            SetStatus(localization.Format("modelInstalling", model.Name));
            var result = await RunModelInstallAsync(model, maintenanceAcquired: true);
            WorkbenchProgress.IsActive = false;
            WorkbenchProgress.Visibility = Visibility.Collapsed;
            RefreshModels();
            UpdateSelectedModelState();
            if (!result.Success)
            {
                SetStatus(result.Message);
                return false;
            }
            if (!catalog.IsInstalled(model))
            {
                SetStatus(localization.Get("modelInstallIncomplete"));
                return false;
            }
            SetStatus(result.Message);
            return true;
        }
    }

}
