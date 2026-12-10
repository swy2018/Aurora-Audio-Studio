using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Threading;
using AuroraAudioStudio.Models;
using AuroraAudioStudio.Services;

namespace AuroraAudioStudio.Desktop.Views;

public sealed partial class MainWindow
{
    private readonly Dictionary<string, OperationResult> modelUpdateChecks = new(StringComparer.OrdinalIgnoreCase);
    private CancellationTokenSource? modelOperationCts;
    private string? activeModelOpText;
    private double activeModelOpProgress;
    private string maintenanceReport = "";

    private Control ModelsPage()
    {
        var search = new TextBox { Text = modelSearch, PlaceholderText = workspace.L("搜索模型名称或功能…"), MinWidth = 260 };
        search.TextChanged += (_, _) => { modelSearch = search.Text ?? ""; Render(); };

        var checkAllBtn = ActionButton(workspace.L("检查全部更新"), RunCheckAllModelsAsync, primary: true);
        checkAllBtn.IsEnabled = modelOperationCts is null;

        var toolbar = Row(search, checkAllBtn);
        if (modelOperationCts is not null)
        {
            toolbar.Children.Add(ActionButton(workspace.L("取消"), () =>
            {
                modelOperationCts?.Cancel();
                return Task.CompletedTask;
            }));
        }

        var content = VStack(toolbar);
        if (!string.IsNullOrWhiteSpace(activeModelOpText))
        {
            content.Children.Add(Card(VStack(
                Txt(activeModelOpText, 13, true),
                new ProgressBar { Minimum = 0, Maximum = 1, Value = activeModelOpProgress, IsIndeterminate = activeModelOpProgress <= 0, Height = 8 }
            ), tinted: true));
        }

        var states = workspace.Catalog.GetStates()
            .Where(s => string.IsNullOrWhiteSpace(modelSearch)
                || s.Name.Contains(modelSearch, StringComparison.OrdinalIgnoreCase)
                || s.Feature.Contains(modelSearch, StringComparison.OrdinalIgnoreCase)
                || s.Id.Contains(modelSearch, StringComparison.OrdinalIgnoreCase))
            .ToArray();

        var busy = modelOperationCts is not null || workspace.Settings.Current.SafeMode;
        foreach (var m in states)
        {
            modelUpdateChecks.TryGetValue(m.Id, out var check);
            var updateBadge = check is null ? "" : $"  ·  {workspace.L(check.Message)}";
            var hasUpdate = check is { Success: true } && !string.IsNullOrWhiteSpace(check.Url);
            var actions = Row();

            if (!m.Installed)
            {
                var install = ActionButton(workspace.L("下载安装"), () => RunModelActionAsync(m.Id, "install"), primary: true);
                install.IsEnabled = !busy;
                actions.Children.Add(install);
            }
            else
            {
                var updateLabel = hasUpdate ? workspace.L("更新模型") : workspace.L("检查/修复");
                var primaryAct = ActionButton(updateLabel, () => RunModelActionAsync(m.Id, "update"), primary: hasUpdate);
                primaryAct.IsEnabled = !busy;
                actions.Children.Add(primaryAct);

                if (m.CanRollback)
                {
                    var rb = ActionButton(workspace.L("回滚"), () => RunModelActionAsync(m.Id, "rollback"));
                    rb.IsEnabled = !busy;
                    actions.Children.Add(rb);
                }
            }

            content.Children.Add(Card(VStack(
                Txt($"{m.Name}  ·  {m.FeatureDisplay}", 15, true),
                Txt($"{workspace.L(m.Status)}{updateBadge}  ·  {m.RecommendedVram}  ·  {m.License}", 12),
                Txt(m.LocalPath, 11),
                actions
            )));
        }
        return Scroll(content);
    }

    private async Task RunCheckAllModelsAsync()
    {
        if (modelOperationCts is not null) return;
        modelOperationCts = new CancellationTokenSource();
        activeModelOpText = workspace.L("正在检查模型更新…");
        activeModelOpProgress = 0;
        Render();
        try
        {
            var progress = new Progress<ModelCheckProgress>(p => Dispatcher.UIThread.Post(() =>
            {
                activeModelOpProgress = p.Total > 0 ? (double)p.Completed / p.Total : 0;
                activeModelOpText = $"{p.Completed}/{p.Total} · {p.ModelName}";
                footerStatus.Text = activeModelOpText;
            }));
            var checks = await workspace.ModelUpdater.CheckAllAsync(progress, modelOperationCts.Token);
            modelUpdateChecks.Clear();
            foreach (var kv in checks) modelUpdateChecks[kv.Key] = kv.Value;
            footerStatus.Text = workspace.L("模型更新检查完成。");
        }
        catch (OperationCanceledException) { footerStatus.Text = workspace.L("已取消检查。"); }
        catch (Exception ex) { footerStatus.Text = workspace.L(ex.Message); }
        finally
        {
            modelOperationCts?.Dispose();
            modelOperationCts = null;
            activeModelOpText = null;
            Dispatcher.UIThread.Post(Render);
        }
    }

    private async Task RunModelActionAsync(string modelId, string action)
    {
        if (modelOperationCts is not null)
        {
            footerStatus.Text = workspace.L("已有模型操作正在进行，请等待完成后再试。");
            return;
        }
        var definition = workspace.Catalog.Find(modelId);
        if (definition is null) return;
        modelOperationCts = new CancellationTokenSource();
        activeModelOpText = $"{definition.Name}: {action}…";
        activeModelOpProgress = 0;
        Render();
        try
        {
            var progress = new Progress<ModelInstallProgress>(p => Dispatcher.UIThread.Post(() =>
            {
                activeModelOpProgress = (p.Percentage ?? 0) / 100d;
                activeModelOpText = $"{definition.Name} · {workspace.L(p.Detail)}";
                footerStatus.Text = activeModelOpText;
            }));
            OperationResult result = action switch
            {
                "rollback" => await workspace.ModelUpdater.RollbackAsync(definition),
                _ => await workspace.ModelUpdater.UpdateAsync(definition, progress, modelOperationCts.Token)
            };
            footerStatus.Text = workspace.L(result.Message);
        }
        catch (OperationCanceledException) { footerStatus.Text = workspace.L("操作已取消。"); }
        catch (Exception ex) { footerStatus.Text = workspace.L(ex.Message); }
        finally
        {
            modelOperationCts?.Dispose();
            modelOperationCts = null;
            activeModelOpText = null;
            Dispatcher.UIThread.Post(Render);
        }
    }

    private Control TasksPage()
    {
        var pauseLabel = workspace.Queue.IsPaused ? workspace.L("继续队列") : workspace.L("暂停队列");
        var controls = Row(ActionButton(pauseLabel, () =>
        {
            if (workspace.Queue.IsPaused) workspace.Queue.Resume(); else workspace.Queue.Pause();
            Render();
            return Task.CompletedTask;
        }));
        var content = VStack(controls);
        if (workspace.Queue.Items.Count == 0)
        {
            content.Children.Add(Card(Txt(workspace.L("当前没有任务记录。"), 14)));
            return Scroll(content);
        }
        foreach (var task in workspace.Queue.Items.Take(50))
        {
            var actions = Row();
            if (task.CanCancel)
                actions.Children.Add(ActionButton(workspace.L("取消"), async () => { await workspace.Queue.CancelAsync(task.Id); Render(); }));
            if (task.CanRetry && !workspace.Settings.Current.SafeMode)
            {
                actions.Children.Add(ActionButton(workspace.L("重试"), async () =>
                {
                    await workspace.Queue.RetryAsync(task, (progress, token) =>
                        workspace.Backend.RunUtilityAsync(task.Feature, task.InputPath, task.ModelId, task.SourceLanguage, progress, token, task.TrackMode));
                    Render();
                }));
            }
            if (!string.IsNullOrWhiteSpace(task.LogPath) && File.Exists(task.LogPath))
                actions.Children.Add(ActionButton(workspace.L("查看日志"), () => workspace.Platform.OpenPathAsync(task.LogPath)));

            var cardBody = VStack(
                Txt($"{task.Title}  ·  {workspace.L(task.Status)}", 15, true),
                Txt($"{task.ModelId}  ·  {workspace.L(task.Message)}", 12)
            );
            if (task.Status is AuroraTaskStates.Running or AuroraTaskStates.Preparing)
                cardBody.Children.Add(new ProgressBar { Minimum = 0, Maximum = 1, Value = task.Progress, Height = 6 });
            if (actions.Children.Count > 0) cardBody.Children.Add(actions);
            content.Children.Add(Card(cardBody));
        }
        return Scroll(content);
    }

    private Control MaintenancePage()
    {
        var actions = Row(
            ActionButton(workspace.L("运行环境自检"), async () =>
            {
                footerStatus.Text = workspace.L("正在执行环境自检…");
                var items = await Task.Run(() => workspace.Maintenance.Scan());
                var gpu = await workspace.Maintenance.GpuSummaryAsync();
                maintenanceReport = $"GPU: {gpu}\n" + string.Join(Environment.NewLine, items.Select(i => $"[{workspace.L(i.State)}] {workspace.L(i.Name)}: {workspace.L(i.Detail)}"));
                footerStatus.Text = workspace.L("环境自检已完成。");
                Render();
            }, primary: true),
            ActionButton(workspace.L("导出诊断包"), async () =>
            {
                var result = await Task.Run(() => workspace.Backend.CreateDiagnostics());
                maintenanceReport = workspace.L(result.Message) + (string.IsNullOrWhiteSpace(result.Path) ? "" : "\n" + result.Path);
                footerStatus.Text = workspace.L(result.Message);
                Render();
            }),
            ActionButton(workspace.L("检查应用更新"), async () =>
            {
                footerStatus.Text = workspace.L("updateChecking");
                var check = await workspace.AppUpdater.CheckAsync();
                maintenanceReport = check.UpdateAvailable
                    ? workspace.Format("updateFound", check.LatestVersion, check.Message)
                    : workspace.L(check.Message);
                footerStatus.Text = maintenanceReport;
                Render();
            })
        );

        var body = VStack(
            Card(VStack(
                Txt(workspace.L("存储与安全模式状态"), 16, true),
                Txt($"LocalAiRoot: {workspace.Settings.Current.LocalAiRoot}", 13),
                Txt($"OutputRoot: {workspace.Settings.Current.OutputRoot}", 13),
                Txt($"SafeMode: {workspace.Settings.Current.SafeMode}", 13),
                actions
            ))
        );
        if (!string.IsNullOrWhiteSpace(maintenanceReport))
            body.Children.Add(Card(new ScrollViewer { MaxHeight = 360, Content = Txt(maintenanceReport, 12) }, tinted: true));
        return Scroll(body);
    }
}
