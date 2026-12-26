using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using System.Security.Cryptography;
using AuroraAudioStudio.Models;
using AuroraAudioStudio.Services;

namespace AuroraAudioStudio.Core;

public sealed record MacModelInfo(string Family, double Gb, bool DownloadOnly = false, string[]? Required = null);
public sealed record MacModelStatus(bool Installed, string Version, string Health, bool HasUpdate, string UpdateMessage);

public sealed class MacRuntime : IDisposable
{
    private const string NativeReadyScript = "(() => document.readyState === 'complete' && !!document.body && document.body.children.length > 0)()";
    private static readonly HttpClient SharedProbeClient = new(new SocketsHttpHandler
    {
        AllowAutoRedirect = false,
        PooledConnectionLifetime = TimeSpan.FromMinutes(5)
    })
    { Timeout = TimeSpan.FromSeconds(3) };

    private readonly SettingsService settings;
    public string Scripts { get; }
    public Dictionary<string, MacModelInfo> Models { get; } = [];
    private readonly HashSet<Process> processes = [];
    private readonly SemaphoreSlim maintenanceGate = new(1, 1);
    public string? BusyModel { get; private set; }
    public string LastMessage { get; private set; } = "";
    public event Action<string>? Log;
    public string Root => settings.Current.LocalAiRoot;
    public string Current(string id) => Path.Combine(Root, "models", id, "current");
    public string EnvironmentRoot(string family)
    {
        var basePath = Path.Combine(Root, "envs");
        var pointer = Path.Combine(basePath, family + ".active");
        if (File.Exists(pointer) && (File.GetAttributes(pointer) & FileAttributes.ReparsePoint) != 0) throw new InvalidDataException("Invalid runtime pointer.");
        var name = File.Exists(pointer) ? File.ReadAllText(pointer).Trim() : family;
        if (!System.Text.RegularExpressions.Regex.IsMatch(name, "^" + System.Text.RegularExpressions.Regex.Escape(family) + "(?:-[0-9a-f]{32})?$"))
            throw new InvalidDataException("Invalid runtime selection.");
        var path = Path.Combine(basePath, name);
        if (Directory.Exists(path) && (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0) throw new InvalidDataException("Invalid runtime directory.");
        return path;
    }
    public string Python(string family) => Path.Combine(EnvironmentRoot(family), "bin", "python");

    public MacRuntime(SettingsService settings, string? scripts = null)
    {
        this.settings = settings;
        Scripts = scripts ?? Path.Combine(AppContext.BaseDirectory, "Runtime");
        var catalog = Path.Combine(Scripts, "catalog.json");
        if (!File.Exists(catalog)) return;
        using var doc = JsonDocument.Parse(File.ReadAllText(catalog));
        foreach (var item in doc.RootElement.EnumerateObject())
            Models[item.Name] = new(item.Value.GetProperty("family").GetString()!, item.Value.GetProperty("gb").GetDouble(),
                item.Value.TryGetProperty("download_only", out var downloadOnly) && downloadOnly.GetBoolean(),
                item.Value.TryGetProperty("required", out var required) ? required.EnumerateArray().Select(x => x.GetString()!).ToArray() : []);
    }

    public bool IsReady(string id)
        => Models.TryGetValue(id, out var model) && !model.DownloadOnly && BusyModel != id && IsInstalled(id) && !HasFailedHealth(id);

    public bool IsInstalled(string id)
    {
        if (!Models.TryGetValue(id, out var model)) return false;
        if (id == "ace-music-flash")
            return FindAceMusicFlashBinary() is not null && FindAceMusicFlashModelsDir() is not null;
        try
        {
            var receipt = Path.Combine(Current(id), "receipt.json");
            if (!File.Exists(receipt)) return false;
            if (!model.DownloadOnly && (!File.Exists(Python(model.Family)) || !File.Exists(Path.Combine(EnvironmentRoot(model.Family), "aurora-runtime.json")))) return false;
            if (id == "indextts-2-5" && !File.Exists(Path.Combine(Root, "sources", "index-tts", "webui.py"))) return false;
            if ((model.Required ?? []).Any(name => !File.Exists(Path.Combine(Current(id), name)) || new FileInfo(Path.Combine(Current(id), name)).Length == 0)) return false;
            using var doc = JsonDocument.Parse(File.ReadAllText(receipt));
            if (doc.RootElement.GetProperty("files").GetArrayLength() == 0) return false;
            return doc.RootElement.GetProperty("files").EnumerateArray().All(f =>
            {
                var path = Path.GetFullPath(Path.Combine(Current(id), f.GetProperty("path").GetString()!));
                if (!path.StartsWith(Path.GetFullPath(Current(id)) + Path.DirectorySeparatorChar, StringComparison.Ordinal)) return false;
                var file = new FileInfo(path);
                return file.Exists && file.Length == f.GetProperty("size").GetInt64();
            });
        }
        catch { return false; }
    }

    private bool HasFailedHealth(string id)
    {
        var path = Path.Combine(Current(id), "health.json");
        if (!File.Exists(path)) return false;
        try { using var document = JsonDocument.Parse(File.ReadAllText(path)); return document.RootElement.TryGetProperty("failed", out var failed) && failed.GetBoolean(); }
        catch { return true; }
    }

    internal string? FindAceMusicFlashBinary()
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        string[] candidates =
        [
            Path.Combine(Current("ace-music-flash"), "acemusic"),
            Path.Combine(Root, "ACE-Music-V1-Flash", "acemusic"),
            Path.Combine(home, ".local", "bin", "acemusic"),
            "/opt/homebrew/bin/acemusic",
            "/usr/local/bin/acemusic",
            "/Applications/ACE Music.app/Contents/MacOS/acemusic",
            "/Applications/ACE Music.app/Contents/Resources/acemusic"
        ];
        return candidates.FirstOrDefault(p => File.Exists(p) && new FileInfo(p).Length > 0);
    }

    internal string? FindAceMusicFlashModelsDir()
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var candidates = new List<string>
        {
            Path.Combine(Current("ace-music-flash"), "models"),
            Path.Combine(Current("ace-music-flash"), "weights"),
            Path.Combine(Root, "ACE-Music-V1-Flash", "models"),
            Path.Combine(home, ".local", "share", "acemusic", "models"),
            Path.Combine(home, "Library", "Application Support", "acemusic", "models"),
            Path.Combine(home, ".config", "acemusic", "models"),
            Path.Combine(home, "acemusic", "models")
        };
        try
        {
            var cfg = Path.Combine(home, ".config", "acemusic", "settings.json");
            if (File.Exists(cfg))
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(cfg));
                foreach (var prop in new[] { "models_dir", "modelsDir", "models" })
                {
                    if (doc.RootElement.TryGetProperty(prop, out var val) && val.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(val.GetString()))
                        candidates.Insert(0, val.GetString()!);
                }
            }
        }
        catch { }
        return candidates.FirstOrDefault(dir => Directory.Exists(dir) && Directory.EnumerateFiles(dir, "*.*", SearchOption.AllDirectories)
            .Any(f => (f.EndsWith(".safetensors", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".gguf", StringComparison.OrdinalIgnoreCase)) && new FileInfo(f).Length > 0));
    }

    public MacModelStatus ModelStatus(string id)
    {
        var installed = IsInstalled(id);
        var downloadOnly = Models.TryGetValue(id, out var model) && model.DownloadOnly;
        string version = "—", health = installed ? (id == "ace-music-flash" && !File.Exists(Path.Combine(Current(id), "receipt.json")) ? "已检测到本机独立安装 · 可直接运行" : "文件齐全 · 待运行验证") : "未安装或需要修复", message = "";
        if (installed && downloadOnly) health = id == "subtitle-edit" ? "外部字幕编辑器"
            : id == "qwen3-forced-aligner" ? "字幕词级时间轴对齐组件"
            : "仅模型管理 · 尚未接入工作台";
        var available = false;
        if (id == "ace-music-flash" && installed && !File.Exists(Path.Combine(Current(id), "receipt.json")))
        {
            var bin = FindAceMusicFlashBinary();
            if (bin is not null)
            {
                try { version = "external · " + File.GetLastWriteTime(bin).ToString("yyyy.MM.dd"); } catch { version = "external"; }
            }
            var runFile = Path.Combine(settings.AppDataRoot, "ModelVerification", "mac-ace-music-flash.json");
            if (File.Exists(runFile))
            {
                try
                {
                    using var run = JsonDocument.Parse(File.ReadAllText(runFile));
                    if (run.RootElement.GetProperty("signature").GetString() == VerificationSignature(id))
                        health = "短任务已验证 · " + run.RootElement.GetProperty("device").GetString() + " · " + run.RootElement.GetProperty("at").GetString();
                }
                catch { }
            }
            return new(installed, version, health, false, "本机独立安装（非 Aurora 托管），请通过官方工具更新或点击安装迁入托管目录。");
        }
        try
        {
            using var receipt = JsonDocument.Parse(File.ReadAllText(Path.Combine(Current(id), "receipt.json")));
            version = string.Join(" / ", receipt.RootElement.GetProperty("assets").EnumerateArray().Select(a => a.GetProperty("revision").GetString()!).Distinct().Select(r => r[..Math.Min(8, r.Length)]));
            if (version.Length == 0 && receipt.RootElement.TryGetProperty("version", out var verProp) && verProp.ValueKind == JsonValueKind.String)
                version = verProp.GetString() ?? "";
            if (version.Length == 0) version = DateTimeOffset.FromUnixTimeSeconds((long)receipt.RootElement.GetProperty("installed_at").GetDouble()).ToLocalTime().ToString("yyyy.MM.dd");
            var healthFile = Path.Combine(Current(id), "health.json");
            if (installed && File.Exists(healthFile))
            {
                using var check = JsonDocument.Parse(File.ReadAllText(healthFile));
                health = (downloadOnly ? "模型文件已校验" : "文件与运行环境已校验") + " · " + DateTimeOffset.FromUnixTimeSeconds((long)check.RootElement.GetProperty("at").GetDouble()).ToLocalTime().ToString("MM-dd HH:mm");
            }
            var runFile = Path.Combine(Current(id), "run-verification.json");
            if (installed && !downloadOnly && File.Exists(runFile))
            {
                using var run = JsonDocument.Parse(File.ReadAllText(runFile));
                if (run.RootElement.GetProperty("signature").GetString() == VerificationSignature(id))
                    health = "短任务已验证 · " + run.RootElement.GetProperty("device").GetString() + " · " + run.RootElement.GetProperty("at").GetString();
            }
            var updateFile = Path.Combine(Current(id), "update-status.json");
            if (File.Exists(updateFile))
            {
                using var check = JsonDocument.Parse(File.ReadAllText(updateFile));
                available = check.RootElement.GetProperty("available").GetBoolean();
                message = check.RootElement.GetProperty("message").GetString() ?? "";
            }
        }
        catch (Exception ex) when (ex is IOException or JsonException or InvalidOperationException or KeyNotFoundException) { }
        if (installed && HasFailedHealth(id)) health = "需要修复 · 上次校验未通过";
        return new(installed, version, health, available, message);
    }

    private string VerificationSignature(string id)
    {
        if (id == "ace-music-flash")
        {
            var bin = FindAceMusicFlashBinary() ?? "";
            var receiptPath = Path.Combine(Current(id), "receipt.json");
            var receiptText = File.Exists(receiptPath) ? File.ReadAllText(receiptPath) : "";
            var stamp = File.Exists(bin) ? $"{bin}|{new FileInfo(bin).Length}|{File.GetLastWriteTimeUtc(bin).Ticks}" : bin;
            return Convert.ToHexString(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes("acemusic|" + stamp + "|" + receiptText)));
        }
        var receipt = File.ReadAllText(Path.Combine(Current(id), "receipt.json"));
        var environment = File.ReadAllText(Path.Combine(EnvironmentRoot(Models[id].Family), "aurora-runtime.json"));
        return Convert.ToHexString(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(receipt + environment)));
    }

    public void RecordSuccessfulRun(string id, string device, string? expectedSignature = null)
    {
        if (!IsInstalled(id) || Models[id].DownloadOnly) return;
        var sig = VerificationSignature(id);
        if (expectedSignature is not null && expectedSignature != sig) return;
        var target = id == "ace-music-flash" && !File.Exists(Path.Combine(Current(id), "receipt.json"))
            ? Path.Combine(settings.AppDataRoot, "ModelVerification", "mac-ace-music-flash.json")
            : Path.Combine(Current(id), "run-verification.json");
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        var temp = target + ".tmp-" + Guid.NewGuid().ToString("N");
        File.WriteAllText(temp, JsonSerializer.Serialize(new { signature = sig, device, at = DateTime.Now.ToString("yyyy-MM-dd HH:mm") }));
        File.Move(temp, target, true);
    }

    public async Task ManageAsync(string id, string action, IProgress<string> progress, CancellationToken token)
    {
        if (!Models.ContainsKey(id)) throw new InvalidOperationException("此模型尚未提供 Mac 适配器。");
        if (settings.Current.SafeMode && action != "check" && action != "updates") throw new InvalidOperationException("安全模式已启用。");
        await maintenanceGate.WaitAsync(token);
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(TimeSpan.FromHours(4));
        using var pulseCancellation = CancellationTokenSource.CreateLinkedTokenSource(deadline.Token);
        var elapsed = Stopwatch.StartNew();
        async Task Pulse()
        {
            using var timer = new PeriodicTimer(TimeSpan.FromSeconds(10));
            try
            {
                while (await timer.WaitForNextTickAsync(pulseCancellation.Token))
                    progress.Report(new LocalizationService(settings).Format("maintenanceWaiting", elapsed.Elapsed.ToString(@"hh\:mm\:ss")));
            }
            catch (OperationCanceledException) when (pulseCancellation.IsCancellationRequested) { }
        }
        var pulse = Pulse();
        try
        {
            BusyModel = id;
            var python = Path.Combine(Root, ".manager", "bin", "python");
            var uv = BundledTools.Find("uv", Scripts)
                ?? throw new IOException(new LocalizationService(settings).Format("maintenanceMissingTool", "uv"));
            if (action is "install" or "repair" or "update")
                foreach (var tool in new[] { "git", "ffmpeg", "ffprobe", "sox" })
                    if (BundledTools.Find(tool, Scripts) is null)
                        throw new IOException(new LocalizationService(settings).Format("maintenanceMissingTool", tool));
            var managerReady = false;
            if (File.Exists(python))
            {
                try { await RunAsync(python, ["-c", "import huggingface_hub, filelock"], progress, deadline.Token); managerReady = true; }
                catch (IOException) { /* An interrupted first install is repaired below. */ }
            }
            if (!managerReady)
            {
                if (!File.Exists(python))
                    await RunAsync(uv, ["venv", "--python", "3.11", Path.Combine(Root, ".manager")], progress, deadline.Token);
                await RunAsync(uv, ["pip", "install", "--python", python, "huggingface_hub>=0.34,<2", "filelock"], progress, deadline.Token);
                await RunAsync(python, ["-c", "import huggingface_hub, filelock"], progress, deadline.Token);
            }
            await RunAsync(python, [Path.Combine(Scripts, "manage.py"), "--root", Root, "--model", id, "--action", action], progress, deadline.Token);
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested) { throw new IOException(new LocalizationService(settings).Get("maintenanceTimeout")); }
        finally
        {
            await pulseCancellation.CancelAsync();
            try { await pulse; }
            finally { BusyModel = null; maintenanceGate.Release(); }
        }
    }

    public Process Start(string executable, IEnumerable<string> arguments, IReadOnlyDictionary<string, string>? environment = null)
    {
        var info = new ProcessStartInfo(executable) { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true, WorkingDirectory = Root };
        Directory.CreateDirectory(Root);
        foreach (var arg in arguments) info.ArgumentList.Add(arg);
        BundledTools.ConfigureInstaller(info, Root, Scripts);
        info.Environment["PYTHONUNBUFFERED"] = "1";
        // Imported manager modules live in the signed app; keep that bundle immutable.
        info.Environment["PYTHONDONTWRITEBYTECODE"] = "1";
        info.Environment["PYTORCH_ENABLE_MPS_FALLBACK"] = "1";
        info.Environment["HF_HOME"] = Path.Combine(Root, "cache", "huggingface");
        info.Environment["TORCH_HOME"] = Path.Combine(Root, "cache", "torch");
        info.Environment["HF_HUB_DISABLE_TELEMETRY"] = "1";
        info.Environment["GRADIO_ANALYTICS_ENABLED"] = "False";
        info.Environment["DO_NOT_TRACK"] = "1";
        info.Environment["TOKENIZERS_PARALLELISM"] = "false";
        info.Environment["HF_HUB_DOWNLOAD_TIMEOUT"] = "60";
        if (environment is not null) foreach (var item in environment) info.Environment[item.Key] = item.Value;
        info.RedirectStandardInput = true;
        var process = Process.Start(info) ?? throw new IOException("无法启动本地引擎。");
        process.StandardInput.Close();
        lock (processes) processes.Add(process);
        return process;
    }

    public void Stop(Process process)
    {
        try
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
                if (!process.WaitForExit(3000) && !process.HasExited) return;
            }
        }
        catch (InvalidOperationException) { }
        catch (System.ComponentModel.Win32Exception ex) { Report(ex.Message); return; }
        lock (processes) processes.Remove(process);
    }

    public async Task RunAsync(string executable, IEnumerable<string> arguments, IProgress<string> progress, CancellationToken token)
    {
        using var process = Start(executable, arguments);
        var errors = new Queue<string>();
        async Task Read(StreamReader reader)
        {
            while (await reader.ReadLineAsync() is { } line)
            {
                lock (errors) { errors.Enqueue(line); while (errors.Count > 15) errors.Dequeue(); }
                progress.Report(line);
            }
        }
        try
        {
            await Task.WhenAll(Read(process.StandardOutput), Read(process.StandardError), BackgroundProcess.WaitForExitAsync(process, token));
            token.ThrowIfCancellationRequested();
            if (process.ExitCode != 0) throw new IOException(string.Join(Environment.NewLine, errors));
        }
        finally { Stop(process); }
    }

    public void Report(string line)
    {
        LastMessage = line;
        Log?.Invoke(line);
    }

    private string AttachProcessLogs(Process process, string id)
    {
        var logDir = Path.Combine(settings.AppDataRoot, "EngineLogs");
        Directory.CreateDirectory(logDir);
        var logfile = Path.Combine(logDir, id + "-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".log");
        var localization = new LocalizationService(settings);
        try { File.AppendAllText(logfile, $"[Aurora] {DateTimeOffset.Now:O} {localization.Format("logEngineStarting", id)}\n[Aurora] {localization.Get("logEngineOutput")}\n"); }
        catch (Exception ex) { Report(localization.Format("logWriteFailed", ex.Message)); }
        var logGate = new object();
        async Task Read(StreamReader reader)
        {
            try
            {
                while (await reader.ReadLineAsync() is { } line)
                {
                    lock (logGate) { try { File.AppendAllText(logfile, line + Environment.NewLine); } catch { } }
                    Report(line);
                }
            }
            catch (Exception ex) { Report(ex.Message); }
        }
        _ = Read(process.StandardOutput);
        _ = Read(process.StandardError);
        return logfile;
    }

    public async Task<ModelWorkbenchConnection> OpenWorkbenchAsync(string id, string language, CancellationToken token)
    {
        if (settings.Current.SafeMode) throw new InvalidOperationException("安全模式已启用。");
        if (!IsReady(id)) throw new InvalidOperationException("模型或运行环境未完整安装，请先安装或修复。");
        using var startupDeadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        startupDeadline.CancelAfter(TimeSpan.FromMinutes(5));
        var ct = startupDeadline.Token;
        if (id == "ace-music-flash")
        {
            var bin = FindAceMusicFlashBinary() ?? throw new IOException("未找到 acemusic 可执行文件。");
            var modelsDir = FindAceMusicFlashModelsDir() ?? throw new IOException("未找到 ACE Music V1 Flash 模型权重目录。");
            var baseOutDir = Path.Combine(settings.Current.OutputRoot, "AI音乐");
            var outDir = Path.Combine(baseOutDir, $"ace-flash-{DateTime.Now:yyyyMMdd-HHmmss}-{Guid.NewGuid().ToString("N")[..6]}");
            Directory.CreateDirectory(outDir);
            Process? flashProc = null;
            NativeWorkbenchOutputWatcher? watcher = null;
            try
            {
                var flashListener = new TcpListener(IPAddress.Loopback, 0); flashListener.Start();
                var flashPort = ((IPEndPoint)flashListener.LocalEndpoint).Port; flashListener.Stop();
                flashProc = Start(bin, ["serve", "--model", "flash", "--port", flashPort.ToString(), "--models", modelsDir, "--out", outDir]);
                var flashLog = AttachProcessLogs(flashProc, id);
                var ownedProc = flashProc;
                using var flashCanceled = ct.Register(() => Stop(ownedProc));
                var baseUri = new Uri($"http://127.0.0.1:{flashPort}/");
                var uiUri = new Uri($"http://127.0.0.1:{flashPort}/?lang={(language.StartsWith("en", StringComparison.OrdinalIgnoreCase) ? "en" : "zh")}");
                var status = ModelStatus(id);
                var sig = VerificationSignature(id);
                while (true)
                {
                    ct.ThrowIfCancellationRequested();
                    if (flashProc.HasExited) throw new IOException(new LocalizationService(settings).Format("engineLogFailure", flashLog, LastMessage));
                    try { using var r = await SharedProbeClient.GetAsync(baseUri, ct); if (r.IsSuccessStatusCode) break; }
                    catch (HttpRequestException) { }
                    catch (TaskCanceledException) when (!ct.IsCancellationRequested) { }
                    await Task.Delay(700, ct);
                }
                watcher = new NativeWorkbenchOutputWatcher(
                    outDir,
                    Path.Combine(settings.AppDataRoot, "WorkbenchReceipts"),
                    "music",
                    id,
                    "Apple Silicon / Local",
                    status.Version,
                    sig);
                var capturedWatcher = watcher;
                return new ModelWorkbenchConnection(
                    uiUri,
                    () =>
                    {
                        // Confirm producer process exit before disposing watcher so late-flushed WAVs are captured.
                        Stop(ownedProc);
                        bool exited;
                        lock (processes) { exited = !processes.Contains(ownedProc); if (exited) ownedProc.Dispose(); }
                        if (!exited) return;
                        try { capturedWatcher.Dispose(); } catch { }
                        try { if (Directory.Exists(outDir) && !Directory.EnumerateFileSystemEntries(outDir).Any()) Directory.Delete(outDir); } catch { }
                    },
                    Guid.NewGuid().ToString("N"),
                    NativeReadyScript,
                    flashLog);
            }
            catch
            {
                var exited = true;
                if (flashProc is not null)
                {
                    Stop(flashProc);
                    lock (processes) { exited = !processes.Contains(flashProc); if (exited) try { flashProc.Dispose(); } catch { } }
                }
                if (exited)
                {
                    try { watcher?.Dispose(); } catch { }
                    try { if (Directory.Exists(outDir) && !Directory.EnumerateFileSystemEntries(outDir).Any()) Directory.Delete(outDir); } catch { }
                }
                throw;
            }
        }
        var listener = new TcpListener(IPAddress.Loopback, 0); listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port; listener.Stop();
        var instance = Guid.NewGuid().ToString("N");
        var process = Start(Python(Models[id].Family), [Path.Combine(Scripts, "workbench.py"), "--root", Root, "--model", id, "--output", settings.Current.OutputRoot, "--port", port.ToString(), "--language", language],
            new Dictionary<string, string> {
                ["AURORA_WORKBENCH_INSTANCE"] = instance,
                ["AURORA_RESULT_RECEIPTS"] = Path.Combine(settings.AppDataRoot, "WorkbenchReceipts"),
                ["AURORA_TASK_EVENTS"] = Path.Combine(settings.AppDataRoot, "WorkbenchTasks"),
                ["AURORA_MODEL_VERSION"] = ModelStatus(id).Version,
                ["AURORA_RUNTIME_SIGNATURE"] = VerificationSignature(id)
            });
        var localization = new LocalizationService(settings);
        var uri = new Uri($"http://127.0.0.1:{port}/");
        try
        {
            var logfile = AttachProcessLogs(process, id);
            using var canceled = ct.Register(() => Stop(process));
            while (true)
            {
                ct.ThrowIfCancellationRequested();
                if (process.HasExited) throw new IOException(localization.Format("engineLogFailure", logfile, LastMessage));
                try { using var response = await SharedProbeClient.GetAsync(new Uri(uri, "config"), ct); if (response.IsSuccessStatusCode && WorkbenchReadiness.IsReady(await response.Content.ReadAsStringAsync(ct), instance)) break; }
                catch (HttpRequestException) { }
                catch (TaskCanceledException) when (!ct.IsCancellationRequested) { }
                await Task.Delay(700, ct);
            }
            return new ModelWorkbenchConnection(uri, () => { Stop(process); lock (processes) { if (!processes.Contains(process)) process.Dispose(); } }, instance, logPath: logfile);
        }
        catch
        {
            Stop(process);
            lock (processes) { if (!processes.Contains(process)) try { process.Dispose(); } catch { } }
            throw;
        }
    }

    public void Dispose()
    {
        Process[] running;
        lock (processes) running = processes.ToArray();
        foreach (var process in running)
        {
            Stop(process);
            lock (processes) { if (!processes.Contains(process)) try { process.Dispose(); } catch { } }
        }
    }
}

public sealed class MacWorkbenchAdapter(MacRuntime runtime, string id) : IModelWorkbench
{
    public string ModelId => id;
    public bool IsReady => runtime.IsReady(id);
    public Task<ModelWorkbenchConnection> StartAsync(string language, CancellationToken cancellationToken) => runtime.OpenWorkbenchAsync(id, language, cancellationToken);
}

public sealed class MacUtilityAdapter(MacRuntime runtime, SettingsService settings, string id) : IStudioEngine
{
    public string ModelId => id;
    public bool IsReady => runtime.IsReady(id);
    public static string OutputPath(string root, string feature, string source)
    {
        var group = feature switch { "separation" => "AI分轨", "transcription" => "AI扒谱", "subtitles" => "AI字幕", _ => throw new ArgumentException("Unsupported utility feature.", nameof(feature)) };
        var name = string.Concat(Path.GetFileNameWithoutExtension(source).Where(c => !Path.GetInvalidFileNameChars().Contains(c)));
        if (name.Length > 60) name = name[..60];
        // Match ArtifactValidator.CreateRunDirectory without creating it: Python owns creation.
        return Path.Combine(root, group, $"{DateTime.Now:yyyyMMdd-HHmmss}-{name}-{Guid.NewGuid():N}");
    }
    public async Task<OperationResult> ExecuteAsync(StudioDraft draft, IProgress<TaskExecutionProgress> progress, CancellationToken token)
    {
        if (draft.Feature == "separation" && draft.TrackMode != (id == "roformer-vocals" ? "two-stem" : "multi-stem"))
            throw new InvalidOperationException("分轨模式与引擎不匹配，请重新选择后提交任务。");
        if (!IsReady) throw new InvalidOperationException("请先安装或修复选中的模型。");
        if (!File.Exists(draft.Source)) throw new FileNotFoundException("素材文件不存在。", draft.Source);
        progress.Report(new(.02, "正在检查素材音轨与解码能力"));
        var input = await MediaInputPolicy.InspectAsync(draft.Source, settings.Current.LocalAiRoot, token);
        var output = OutputPath(settings.Current.OutputRoot, draft.Feature, draft.Source);
        string[]? outputs = null;
        double? decodedSeconds = null;
        var message = "处理完成";
        var device = "unknown";
        var reporter = new InlineProgress<string>(line =>
        {
            if (line.StartsWith('{'))
            {
                try
                {
                    using var doc = JsonDocument.Parse(line); var value = doc.RootElement;
                    if (value.TryGetProperty("aurora", out var kind))
                    {
                        if (kind.GetString() == "result")
                        {
                            if (value.TryGetProperty("decoded_seconds", out var duration) && duration.ValueKind == JsonValueKind.Number) decodedSeconds = duration.GetDouble();
                            outputs = value.GetProperty("outputs").EnumerateArray().Select(x => x.GetString()!).ToArray();
                            if (value.TryGetProperty("message", out var resultMessage)) message = resultMessage.GetString() ?? message;
                            if (value.TryGetProperty("device", out var resultDevice)) device = resultDevice.GetString() ?? "unknown";
                        }
                        else if (kind.GetString() == "progress") progress.Report(new(value.GetProperty("progress").GetDouble(), value.GetProperty("stage").GetString()!, line));
                        return;
                    }
                }
                catch (JsonException) { }
            }
            progress.Report(new(null, "正在处理", line));
        });
        await runtime.RunAsync(runtime.Python(runtime.Models[id].Family), [Path.Combine(runtime.Scripts, "utility.py"), "--root", runtime.Root, "--model", id, "--source", draft.Source, "--output", output, "--language", draft.SourceLanguage], reporter, token);
        if (outputs is null || outputs.Length == 0) throw new InvalidDataException("引擎没有返回有效结果。");
        foreach (var file in outputs) ArtifactValidator.Validate(file);
        if (draft.Feature == "separation")
        {
            if (decodedSeconds is not > 0 || !double.IsFinite(decodedSeconds.Value)) throw new InvalidDataException("分轨音频无效：" + id);
            StemOutputValidation.Validate(id, outputs, decodedSeconds);
        }
        runtime.RecordSuccessfulRun(id, device);
        return new OperationResult(true, message, output, Outputs: outputs, Device: device, InputInfo: input);
    }
}

public sealed class InlineProgress<T>(Action<T> report) : IProgress<T> { public void Report(T value) => report(value); }
