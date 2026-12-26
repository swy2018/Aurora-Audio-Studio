using System.Diagnostics;
using System.IO.Compression;
using System.Text.RegularExpressions;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using AuroraAudioStudio.Models;

namespace AuroraAudioStudio.Services;

public sealed partial class BackendService(SettingsService settings)
{
    private static readonly HttpClient SharedProbeClient = new(new SocketsHttpHandler
    {
        AllowAutoRedirect = false,
        PooledConnectionLifetime = TimeSpan.FromMinutes(5)
    })
    { Timeout = TimeSpan.FromSeconds(3) };

    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, Process> processes = new(StringComparer.OrdinalIgnoreCase);
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, NativeWorkbenchOutputWatcher> nativeWatchers = new(StringComparer.OrdinalIgnoreCase);
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, string> nativeOutputDirs = new(StringComparer.OrdinalIgnoreCase);
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, int> workbenchPorts = new(StringComparer.OrdinalIgnoreCase);
    private readonly SemaphoreSlim workbenchGate = new(1, 1);
    private readonly object stopGate = new();
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, string> activeModels = new(StringComparer.OrdinalIgnoreCase);
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, string> workbenchInstances = new(StringComparer.OrdinalIgnoreCase);
    private CancellationTokenSource? navigationCancellation;
    private string? startingKey;
    private string launchModel = "";
    public event EventHandler<string>? StatusChanged;

    public string? ActiveWorkbenchFeature => processes.Keys.FirstOrDefault(k => k is "music" or "voice" or "singing" && IsRunning(k));
    public string? ActiveWorkbenchModel(string feature) => IsRunning(feature) && activeModels.TryGetValue(feature, out var model) ? model : null;

    private readonly LocalizationService localization = new(settings);
    private string Root => settings.Current.LocalAiRoot;
    private string Logs => settings.LogsRoot;
    private string MusicRoot => Path.Combine(Root, "ACE-Step-1.5");
    private string TtsRoot => Path.Combine(Root, "Qwen3-TTS");
    private string SeedRoot => Path.Combine(Root, "Seed-VC");
    private string FfmpegRoot => Path.Combine(Root, "Faster-Whisper-XXL", "Faster-Whisper-XXL");
    public bool HasActiveOperations => processes.Keys.Any(IsRunning);

    public bool CanStartWorkbench(string feature, string model) => !processes.Keys.Any(key =>
        key is "music" or "voice" or "singing" && IsRunning(key)
        && (key != feature || !activeModels.TryGetValue(key, out var active) || active != model));

    public async Task<OperationResult> StartWorkbenchAsync(string feature, string model, string language, CancellationToken cancellationToken = default)
    {
        if (settings.Current.SafeMode) return new(false, "安全模式已启用，无法启动引擎。");
        var catalog = new ModelCatalogService(settings);
        if (catalog.Find(model) is not { IsRunnable: true } definition || definition.Feature != feature) return new(false, "此模型尚未接入当前工作台。");
        await workbenchGate.WaitAsync(cancellationToken);
        using var startup = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        navigationCancellation = startup;
        var previous = processes.GetValueOrDefault(feature);
        var connected = false;
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (settings.Current.SafeMode) return new(false, "安全模式已启用，无法启动引擎。");
            if (!CanStartWorkbench(feature, model)) return new(false, "请返回正在运行的工作台，手动结束引擎后再切换模型。");
            launchModel = model;
            var result = feature switch
            {
                "music" when model.Equals("ace-music-flash", StringComparison.OrdinalIgnoreCase) => await StartAceMusicFlashAsync(language),
                "music" when model.Equals("minimax-music3", StringComparison.OrdinalIgnoreCase) => await StartMiniMaxMusic3Async(language),
                "music" => await StartMusicAsync(language),
                "voice" when model.StartsWith("qwen3-tts-", StringComparison.OrdinalIgnoreCase) => await StartTtsAsync(model),
                "voice" when model.Equals("f5-tts", StringComparison.OrdinalIgnoreCase) => await StartF5TtsAsync(),
                "voice" when model.Equals("indextts-2-5", StringComparison.OrdinalIgnoreCase) => await StartIndexTtsAsync(),
                "singing" => await StartSeedVcAsync(),
                _ => new OperationResult(false, localization.Get("workbenchNotSupported"))
            };
            connected = result.Success;
            return result;
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex)
        {
            WriteLog("backend-error.log", ex.ToString());
            return new OperationResult(false, ex.Message);
        }
        finally
        {
            try
            {
                if (startingKey?.Equals(feature, StringComparison.OrdinalIgnoreCase) == true) startingKey = null;
                if (!connected && processes.TryGetValue(feature, out var owned) && !ReferenceEquals(previous, owned)) Stop(feature);
            }
            finally { if (ReferenceEquals(navigationCancellation, startup)) navigationCancellation = null; workbenchGate.Release(); }
        }
    }

    private static int AllocateLoopbackPort()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        try { return ((IPEndPoint)listener.LocalEndpoint).Port; }
        finally { listener.Stop(); }
    }

    private async Task<OperationResult> StartAceMusicFlashAsync(string language)
    {
        var flashRoot = Path.Combine(Root, "ACE-Music-V1-Flash");
        var exe = Path.Combine(flashRoot, "acemusic.exe");
        var catalog = new ModelCatalogService(settings);
        var healthModel = catalog.Find("ace-music-flash")
            ?? new ModelDefinition("ace-music-flash", "ACE Music V1 Flash · 新一代默认引擎", "music", "ACE-Music-V1-Flash", "acemusic.exe", "ACE-Music · GitHub + Hugging Face", "ace-music-flash", "https://github.com/ACE-Music/ACE-Music-V1-Flash.git", true);
        var missing = ModelHealthPolicy.MissingRequirements(healthModel, Root);
        if (missing.Count > 0) return new OperationResult(false, "ACE Music V1 Flash 安装不完整：" + string.Join("、", missing) + "。请在模型管理中执行安装 / 修复。");
        if (!File.Exists(exe)) return Missing("ACE Music V1 Flash");
        var modelsDir = Path.Combine(flashRoot, "models");
        var baseOutput = OutputFolder("AI音乐");
        int port;
        if (!IsRunning("music") || !activeModels.TryGetValue("music", out var current) || !current.Equals("ace-music-flash", StringComparison.OrdinalIgnoreCase) || !workbenchPorts.TryGetValue("music", out port))
        {
            Stop("music");
            var output = Path.Combine(baseOutput, $"ace-flash-{DateTime.Now:yyyyMMdd-HHmmss}-{Guid.NewGuid().ToString("N")[..6]}");
            Directory.CreateDirectory(output);
            nativeOutputDirs["music"] = output;
            try
            {
                port = AllocateLoopbackPort();
                workbenchPorts["music"] = port;
                processes["music"] = StartNativeHidden("music", exe, ["serve", "--model", "flash", "--port", port.ToString(), "--models", modelsDir, "--out", output], flashRoot,
                    new Dictionary<string, string> { ["PYTHONUTF8"] = "1" });
                activeModels["music"] = "ace-music-flash";
                var version = catalog.GetVersion("ace-music-flash");
                nativeWatchers["music"] = new NativeWorkbenchOutputWatcher(
                    output,
                    Path.Combine(settings.AppDataRoot, "WorkbenchReceipts"),
                    "music",
                    "ace-music-flash",
                    "Local GPU/CPU",
                    version);
            }
            catch
            {
                Stop("music");
                throw;
            }
        }
        var langParam = language.StartsWith("en", StringComparison.OrdinalIgnoreCase) ? "en" : "zh";
        var baseUrl = $"http://127.0.0.1:{port}";
        var uiUrl = $"{baseUrl}/?lang={langParam}";
        var token = navigationCancellation?.Token ?? CancellationToken.None;
        StatusChanged?.Invoke(this, localization.Format("logEngineStarting", "ACE Music V1 Flash"));
        var deadline = DateTimeOffset.UtcNow.AddMinutes(3);
        try
        {
            while (DateTimeOffset.UtcNow < deadline)
            {
                token.ThrowIfCancellationRequested();
                if (!IsRunning("music")) return new OperationResult(false, "ACE Music V1 Flash 服务启动失败，请检查模型目录或显存。");
                try
                {
                    using var response = await SharedProbeClient.GetAsync(baseUrl, token);
                    if (response.IsSuccessStatusCode) return new OperationResult(true, "本地创作引擎已就绪。", Url: uiUrl);
                }
                catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
                catch { }
                await Task.Delay(700, token);
            }
            Stop("music");
            return new OperationResult(false, "ACE Music V1 Flash 启动超时，请检查显卡显存或稍后重试。");
        }
        catch (OperationCanceledException)
        {
            Stop("music");
            throw;
        }
        finally
        {
            if (startingKey?.Equals("music", StringComparison.OrdinalIgnoreCase) == true) startingKey = null;
        }
    }

    private async Task<OperationResult> StartMusicAsync(string language)
    {
        var python = File.Exists(Path.Combine(MusicRoot, "python_embeded", "python.exe"))
            ? Path.Combine(MusicRoot, "python_embeded", "python.exe")
            : Path.Combine(RuntimeEnvironment.Resolve(Path.Combine(MusicRoot, ".venv")), "Scripts", "python.exe");
        var script = Path.Combine(MusicRoot, "acestep", "acestep_v15_pipeline.py");
        var healthModel = new ModelDefinition("ace-step", "ACE-Step 1.5 XL Turbo", "music", "ACE-Step-1.5", @"acestep\acestep_v15_pipeline.py", "GitHub Release + Hugging Face", "github-release-git", "https://github.com/ACE-Step/ACE-Step-1.5.git", true);
        var missing = ModelHealthPolicy.MissingRequirements(healthModel, Root);
        if (missing.Count > 0) return new OperationResult(false, "ACE-Step 安装不完整：" + string.Join("、", missing) + "。请在模型管理中执行检查 / 修复。");
        if (!File.Exists(python) || !File.Exists(script)) return Missing("ACE-Step 1.5 XL Turbo");
        if (!HasXlLoadHeadroom(out var ram, out var commit))
            return new OperationResult(false, localization.Format("engineMemoryRequired", "ACE-Step", ram.ToString("F1"), commit.ToString("F1")));
        if (!IsRunning("music") || !activeModels.TryGetValue("music", out var current) || !current.Equals("ace-step", StringComparison.OrdinalIgnoreCase))
        {
            Stop("music");
            var langArg = language.StartsWith("ja", StringComparison.OrdinalIgnoreCase) ? "ja" : language.StartsWith("en", StringComparison.OrdinalIgnoreCase) ? "en" : "zh";
            processes["music"] = StartHidden("music", python, [script, "--port", "7860", "--server-name", "127.0.0.1", "--language", langArg, "--config_path", "acestep-v15-xl-turbo", "--lm_model_path", "acestep-5Hz-lm-1.7B", "--backend", "pt", "--offload_to_cpu", "true", "--offload_dit_to_cpu", "true", "--init_service", "true"], MusicRoot,
                new Dictionary<string, string>
                {
                    ["HF_HUB_OFFLINE"] = "1",
                    ["ACESTEP_CHECKPOINTS_DIR"] = Path.Combine(MusicRoot, "checkpoints"),
                    ["GRADIO_TEMP_DIR"] = OutputFolder("AI音乐"),
                    ["PYTHONUTF8"] = "1"
                });
            activeModels["music"] = "ace-step";
        }
        return await WaitForUrlAsync("music", "http://127.0.0.1:7860", localization.Format("logEngineStarting", "ACE-Step 1.5 XL Turbo"));
    }

    private async Task<OperationResult> StartMiniMaxMusic3Async(string language)
    {
        var modelRoot = Path.Combine(Root, "MiniMax-Music3");
        var environmentRoot = RuntimeEnvironment.Resolve(Path.Combine(Root, "AudioTools", "minimax-music3-env"));
        var python = Path.Combine(environmentRoot, "Scripts", "python.exe");
        var script = Path.Combine(AppContext.BaseDirectory, "Tools", "minimax_music3_webui.py");
        if (!File.Exists(python) || !File.Exists(Path.Combine(modelRoot, "modular_model_index.json")) || !File.Exists(script)) return Missing("MiniMax-Music3");
        if (!HasXlLoadHeadroom(out var ram, out var commit))
            return new OperationResult(false, localization.Format("engineMemoryRequired", "MiniMax-Music3", ram.ToString("F1"), commit.ToString("F1")));
        if (!IsRunning("music") || !activeModels.TryGetValue("music", out var current) || !current.Equals("minimax-music3", StringComparison.OrdinalIgnoreCase))
        {
            Stop("music");
            var output = OutputFolder("AI音乐");
            processes["music"] = StartHidden("music", python, [script, "--model", modelRoot, "--output", output, "--port", "7860", "--language", language], environmentRoot,
                new Dictionary<string, string> { ["GRADIO_TEMP_DIR"] = output, ["PYTHONUTF8"] = "1", ["HF_HUB_OFFLINE"] = "1" });
            activeModels["music"] = "minimax-music3";
        }
        return await WaitForUrlAsync("music", "http://127.0.0.1:7860", localization.Format("logEngineStarting", "MiniMax-Music3"));
    }

    private async Task<OperationResult> StartTtsAsync(string modelId)
    {
        var ttsRuntime = RuntimeEnvironment.Resolve(Path.Combine(TtsRoot, "Python312"));
        var launcher = Path.Combine(ttsRuntime, "Scripts", "qwen-tts-demo.exe");
        var modelFolder = modelId switch
        {
            "qwen3-tts-base" => "Qwen3-TTS-12Hz-1.7B-Base",
            "qwen3-tts-custom" => "Qwen3-TTS-12Hz-1.7B-CustomVoice",
            "qwen3-tts-design" => "Qwen3-TTS-12Hz-1.7B-VoiceDesign",
            "qwen3-tts-06b-base" => "Qwen3-TTS-12Hz-0.6B-Base",
            "qwen3-tts-06b-custom" => "Qwen3-TTS-12Hz-0.6B-CustomVoice",
            _ => ""
        };
        var checkpoint = Path.Combine(TtsRoot, "models", modelFolder);
        if (!File.Exists(launcher) || !File.Exists(Path.Combine(checkpoint, "model.safetensors"))) return Missing("Qwen3-TTS 1.7B");
        if (!IsRunning("voice") || !activeModels.TryGetValue("voice", out var current) || !current.Equals(modelId, StringComparison.OrdinalIgnoreCase))
        {
            Stop("voice");
            var output = OutputFolder("AI配音");
            var device = await DetectTorchDeviceAsync(RuntimeEnvironment.PythonPath(ttsRuntime), navigationCancellation?.Token ?? CancellationToken.None);
            processes["voice"] = StartHidden("voice", launcher, [checkpoint, "--device", device, "--dtype", device == "cuda" ? "bfloat16" : "float32", "--no-flash-attn", "--ip", "127.0.0.1", "--port", "7861", "--no-share", "--concurrency", "1"], TtsRoot,
                new Dictionary<string, string>
                {
                    ["HF_HUB_OFFLINE"] = "1",
                    ["GRADIO_TEMP_DIR"] = output,
                    ["PYTHONUTF8"] = "1",
                    ["PATH"] = Path.Combine(ttsRuntime, "Scripts") + ";" + Environment.GetEnvironmentVariable("PATH")
                });
            activeModels["voice"] = modelId;
        }
        return await WaitForUrlAsync("voice", "http://127.0.0.1:7861", localization.Format("logEngineStarting", "Qwen3-TTS 1.7B"));
    }

    private async Task<OperationResult> StartF5TtsAsync()
    {
        var root = RuntimeEnvironment.Resolve(Path.Combine(Root, "AudioTools", "f5-tts-env"));
        var launcher = Path.Combine(root, "Scripts", "f5-tts_infer-gradio.exe");
        if (!File.Exists(launcher)) return Missing("F5-TTS");
        if (!IsRunning("voice") || !activeModels.TryGetValue("voice", out var current) || !current.Equals("f5-tts", StringComparison.OrdinalIgnoreCase))
        {
            Stop("voice");
            processes["voice"] = StartHidden("voice", launcher, ["--host", "127.0.0.1", "--port", "7861"], root,
                new Dictionary<string, string> { ["GRADIO_TEMP_DIR"] = OutputFolder("AI配音"), ["PYTHONUTF8"] = "1" });
            activeModels["voice"] = "f5-tts";
        }
        return await WaitForUrlAsync("voice", "http://127.0.0.1:7861", localization.Format("logEngineStarting", "F5-TTS"));
    }

    private async Task<OperationResult> StartIndexTtsAsync()
    {
        var appRoot = Path.Combine(Root, "AudioTools", "indextts-app");
        var modelRoot = Path.Combine(Root, "AudioTools", "indextts-models", "IndexTTS-2.5");
        var envRoot = RuntimeEnvironment.Resolve(Path.Combine(Root, "AudioTools", "indextts-env"));
        var python = Path.Combine(envRoot, "Scripts", "python.exe");
        var script = Path.Combine(appRoot, "webui.py");
        var healthModel = new ModelCatalogService(settings).Find("indextts-2-5")!;
        var missing = ModelHealthPolicy.MissingRequirements(healthModel, Root);
        if (missing.Count > 0) return new OperationResult(false, "IndexTTS-2.5 安装不完整：" + string.Join("、", missing) + "。请在模型管理中执行检查 / 修复。");
        if (!File.Exists(python) || !File.Exists(script)) return Missing("IndexTTS-2.5");
        if (!IsRunning("voice") || !activeModels.TryGetValue("voice", out var current) || !current.Equals("indextts-2-5", StringComparison.OrdinalIgnoreCase))
        {
            Stop("voice");
            var output = OutputFolder("AI配音");
            var device = await DetectTorchDeviceAsync(python, navigationCancellation?.Token ?? CancellationToken.None);
            var args = new List<string> { script, "--host", "127.0.0.1", "--port", "7861", "--model_dir", modelRoot, "--version", "2.5" };
            if (device == "cuda") args.Add("--fp16");
            var ffmpegDir = Path.GetDirectoryName(AudioRuntime.FindFfmpeg(Root));
            var basePath = Environment.GetEnvironmentVariable("PATH") ?? "";
            processes["voice"] = StartHidden("voice", python, args, appRoot,
                new Dictionary<string, string>
                {
                    ["PATH"] = string.IsNullOrWhiteSpace(ffmpegDir) ? basePath : ffmpegDir + ";" + basePath,
                    ["GRADIO_TEMP_DIR"] = output,
                    ["HF_HUB_OFFLINE"] = "1",
                    ["TRANSFORMERS_OFFLINE"] = "1",
                    ["PYTHONUTF8"] = "1"
                });
            activeModels["voice"] = "indextts-2-5";
        }
        return await WaitForUrlAsync("voice", "http://127.0.0.1:7861", localization.Format("logEngineStarting", "IndexTTS-2.5"));
    }

    private async Task<OperationResult> StartSeedVcAsync()
    {
        var python = Path.Combine(RuntimeEnvironment.Resolve(Path.Combine(SeedRoot, ".venv")), "Scripts", "python.exe");
        var script = File.Exists(Path.Combine(SeedRoot, "app_svc.py")) ? Path.Combine(SeedRoot, "app_svc.py") : Path.Combine(SeedRoot, "app_svc_local.py");
        var checkpoint = Path.Combine(SeedRoot, "checkpoints", "manual", "DiT_seed_v2_uvit_whisper_base_f0_44k_bigvgan_pruned_ft_ema_v2.pth");
        var config = Path.Combine(SeedRoot, "checkpoints", "manual", "config_dit_mel_seed_uvit_whisper_base_f0_44k.yml");
        var healthModel = new ModelDefinition("seed-vc", "Seed-VC 44.1k", "singing", "Seed-VC", "app_svc_local.py", "GitHub Release + Hugging Face", "github-release-git", "https://github.com/Plachtaa/seed-vc.git", true);
        var missing = ModelHealthPolicy.MissingRequirements(healthModel, Root);
        if (missing.Count > 0) return new OperationResult(false, "Seed-VC 安装不完整：" + string.Join("、", missing) + "。请在模型管理中执行检查 / 修复。");
        if (!File.Exists(python) || !File.Exists(script) || !File.Exists(checkpoint) || !File.Exists(config)) return Missing("Seed-VC 44.1k");
        if (!IsRunning("singing"))
        {
            var output = OutputFolder("AI歌声克隆");
            var ffmpegDir = Path.GetDirectoryName(AudioRuntime.FindFfmpeg(Root));
            var basePath = Environment.GetEnvironmentVariable("PATH") ?? "";
            var environment = new Dictionary<string, string>
            {
                ["PATH"] = string.IsNullOrWhiteSpace(ffmpegDir) ? basePath : ffmpegDir + ";" + basePath,
                ["GRADIO_SERVER_NAME"] = "127.0.0.1",
                ["GRADIO_SERVER_PORT"] = "7862",
                ["GRADIO_TEMP_DIR"] = output,
                ["AI_OUTPUT_DIR"] = output,
                ["HF_HUB_CACHE"] = Path.Combine(SeedRoot, "checkpoints", "hf_cache"),
                ["HF_HUB_DISABLE_XET"] = "1",
                ["HF_HUB_OFFLINE"] = "1",
                ["TRANSFORMERS_OFFLINE"] = "1",
                ["HF_HUB_DISABLE_TELEMETRY"] = "1",
                ["NUMBA_CACHE_DIR"] = Path.Combine(Root, "AudioTools", "numba-cache"),
                ["PYTHONUTF8"] = "1"
            };
            processes["singing"] = StartHidden("singing", python, [script, "--checkpoint", checkpoint, "--config", config, "--fp16", "True"], SeedRoot, environment);
            activeModels["singing"] = "seed-vc";
        }
        return await WaitForUrlAsync("singing", "http://127.0.0.1:7862", localization.Format("logEngineStarting", "Seed-VC 44.1k"));
    }

    public void CancelWorkbenchStartup()
    {
        navigationCancellation?.Cancel();
        var key = startingKey;
        if (!string.IsNullOrWhiteSpace(key)) Stop(key);
        StatusChanged?.Invoke(this, "创作引擎启动已取消。");
    }

    public int? WorkbenchProcessId(string feature)
    {
        if (!processes.TryGetValue(feature, out var process)) return null;
        try { return !process.HasExited ? process.Id : null; }
        catch (Exception ex) when (ex is ObjectDisposedException or InvalidOperationException) { return null; }
    }
    public string? WorkbenchInstanceId(string feature) => IsRunning(feature) ? workbenchInstances.GetValueOrDefault(feature) : null;

    public void StopWorkbench(string feature, int? expectedPid = null)
    {
        var key = feature switch
        {
            "music" => "music",
            "voice" => "voice",
            "singing" => "singing",
            _ => null
        };
        if (key is not null && (expectedPid is null || WorkbenchProcessId(key) == expectedPid)) Stop(key);
    }

    public void StopAll()
    {
        navigationCancellation?.Cancel();
        foreach (var key in processes.Keys.ToArray()) Stop(key);
        StatusChanged?.Invoke(this, "released");
    }

    private void Stop(string key)
    {
        // Serialize Stop per-service and confirm producer exit BEFORE removing process, metadata, or watcher.
        lock (stopGate)
        {
            var processStillAlive = false;
            if (processes.TryGetValue(key, out var process))
            {
                try
                {
                    if (!process.HasExited)
                    {
                        process.Kill(true);
                        processStillAlive = !process.WaitForExit(3000) && !process.HasExited;
                    }
                }
                catch (Exception ex) when (ex is ObjectDisposedException or InvalidOperationException)
                {
                    processStillAlive = false;
                }
                catch
                {
                    try { processStillAlive = !process.HasExited; }
                    catch (Exception ex) when (ex is ObjectDisposedException or InvalidOperationException) { processStillAlive = false; }
                    catch { processStillAlive = true; }
                }
                if (processStillAlive) return;
                processes.TryRemove(key, out _);
                try { process.Dispose(); } catch { }
            }
            activeModels.TryRemove(key, out _);
            workbenchInstances.TryRemove(key, out _);
            workbenchPorts.TryRemove(key, out _);
            if (nativeWatchers.TryRemove(key, out var watcher))
            {
                try { watcher.Dispose(); } catch { }
            }
            if (nativeOutputDirs.TryRemove(key, out var sessionDir))
            {
                try { if (Directory.Exists(sessionDir) && !Directory.EnumerateFileSystemEntries(sessionDir).Any()) Directory.Delete(sessionDir); } catch { }
            }
        }
    }

    private bool IsRunning(string key)
    {
        if (!processes.TryGetValue(key, out var process)) return false;
        try { return !process.HasExited; }
        catch (Exception ex) when (ex is ObjectDisposedException or InvalidOperationException) { return false; }
    }

    private async Task<OperationResult> WaitForUrlAsync(string key, string url, string message)
    {
        var token = navigationCancellation?.Token ?? CancellationToken.None;
        StatusChanged?.Invoke(this, "loading:" + message);
        var elapsed = Stopwatch.StartNew();
        try
        {
            while (elapsed.Elapsed < TimeSpan.FromMinutes(5) && !token.IsCancellationRequested)
            {
                if (!IsRunning(key))
                {
                    string exitCode;
                    try
                    {
                        exitCode = processes.TryGetValue(key, out var proc) && proc.HasExited ? proc.ExitCode.ToString() : localization.Get("logUnknownExit");
                    }
                    catch { exitCode = localization.Get("logUnknownExit"); }
                    var detail = ReadLogTail(key);
                    return new OperationResult(false, localization.Format("engineStartFailed", exitCode, detail));
                }
                try
                {
                    using var response = await SharedProbeClient.GetAsync(url.TrimEnd('/') + "/config", token);
                    if (response.StatusCode == HttpStatusCode.OK)
                    {
                        var config = await response.Content.ReadAsStringAsync(token);
                        if (!workbenchInstances.TryGetValue(key, out var instance) || !WorkbenchReadiness.IsReady(config, instance))
                            return new(false, "本地端口未提供本次引擎的完整工作台，请检查端口占用或修复引擎。");
                        return new OperationResult(true, localization.Get("engineConnected"), Url: url);
                    }
                }
                catch when (!token.IsCancellationRequested) { }
                await Task.Delay(1000, token);
            }
            return token.IsCancellationRequested
                ? new OperationResult(false, "创作引擎启动已取消。")
                : new OperationResult(false, localization.Get("engineTimeout"));
        }
        catch (OperationCanceledException)
        {
            return new OperationResult(false, "创作引擎启动已取消。");
        }
        finally
        {
            if (startingKey?.Equals(key, StringComparison.OrdinalIgnoreCase) == true) startingKey = null;
        }
    }

    private string ReadLogTail(string key)
    {
        var path = Path.Combine(Logs, key + ".log");
        if (!File.Exists(path)) return localization.Get("logMissing");
        try
        {
            var tail = string.Join(" | ", File.ReadLines(path).Where(line => !string.IsNullOrWhiteSpace(line)).TakeLast(6));
            if (tail.Length > 900) tail = tail[^900..];
            return string.IsNullOrWhiteSpace(tail) ? localization.Get("logEmpty") : localization.Format("logTail", tail);
        }
        catch { return localization.Get("logUnreadable"); }
    }

    private Process StartHidden(string key, string fileName, IReadOnlyList<string> arguments, string workingDirectory, IReadOnlyDictionary<string, string>? environment = null)
    {
        Directory.CreateDirectory(Logs);
        var bridge = Path.Combine(AppContext.BaseDirectory, "Tools", "gradio_result_bridge.py");
        if (!File.Exists(bridge)) throw new FileNotFoundException(localization.Get("applicationBridgeMissing"), bridge);
        var launchArgs = new List<string> { bridge };
        if (Path.GetFileName(fileName).Equals("python.exe", StringComparison.OrdinalIgnoreCase))
        {
            if (arguments.Count == 0 || string.IsNullOrWhiteSpace(arguments[0])) throw new InvalidOperationException(localization.Get("engineLaunchInvalid"));
            launchArgs.Add("--script");
            launchArgs.Add(arguments[0]);
            launchArgs.Add("--");
            for (var i = 1; i < arguments.Count; i++) launchArgs.Add(arguments[i]);
        }
        else
        {
            var name = Path.GetFileNameWithoutExtension(fileName);
            var scripts = Path.GetDirectoryName(fileName)!;
            var parentPython = Path.Combine(Path.GetDirectoryName(scripts)!, "python.exe");
            fileName = File.Exists(parentPython) ? parentPython : Path.Combine(scripts, "python.exe");
            launchArgs.Add("--console-script");
            launchArgs.Add(name);
            launchArgs.Add("--");
            launchArgs.AddRange(arguments);
        }
        var logPath = Path.Combine(Logs, key + ".log");
        AppendLog(logPath, $"[Aurora] {DateTimeOffset.Now:O} {localization.Format("logEngineStarting", launchModel)}");
        AppendLog(logPath, $"[Aurora] {localization.Get("logEngineOutput")}");
        var startInfo = new ProcessStartInfo
        {
            FileName = fileName, WorkingDirectory = workingDirectory,
            UseShellExecute = false, CreateNoWindow = true, WindowStyle = ProcessWindowStyle.Hidden,
            RedirectStandardOutput = true, RedirectStandardError = true,
            StandardOutputEncoding = System.Text.Encoding.UTF8, StandardErrorEncoding = System.Text.Encoding.UTF8
        };
        foreach (var arg in launchArgs) startInfo.ArgumentList.Add(arg);
        var process = new Process { StartInfo = startInfo, EnableRaisingEvents = true };
        if (environment is not null)
            foreach (var item in environment) process.StartInfo.Environment[item.Key] = item.Value;
        process.StartInfo.Environment["AURORA_RESULT_RECEIPTS"] = Path.Combine(settings.AppDataRoot, "WorkbenchReceipts");
        process.StartInfo.Environment["AURORA_TASK_EVENTS"] = Path.Combine(settings.AppDataRoot, "WorkbenchTasks");
        process.StartInfo.Environment["AURORA_OUTPUT_ROOT"] = OutputFolder(key == "music" ? "AI音乐" : key == "voice" ? "AI配音" : "AI歌声克隆");
        process.StartInfo.Environment["AURORA_FEATURE"] = key;
        process.StartInfo.Environment["AURORA_MODEL_ID"] = launchModel;
        var instance = Guid.NewGuid().ToString("N");
        process.StartInfo.Environment["AURORA_WORKBENCH_INSTANCE"] = instance;
        process.StartInfo.Environment["GRADIO_ANALYTICS_ENABLED"] = "False";
        process.StartInfo.Environment["PYTHONUNBUFFERED"] = "1";
        process.StartInfo.Environment["PYTHONIOENCODING"] = "utf-8";
        process.OutputDataReceived += (_, e) => { if (e.Data is not null) AppendLog(logPath, e.Data); };
        process.ErrorDataReceived += (_, e) => { if (e.Data is not null) AppendLog(logPath, e.Data); };
        BackgroundProcess.Start(process);
        startingKey = key;
        workbenchInstances[key] = instance;
        process.BeginOutputReadLine(); process.BeginErrorReadLine();
        return process;
    }

    private Process StartNativeHidden(string key, string fileName, IReadOnlyList<string> arguments, string workingDirectory, IReadOnlyDictionary<string, string>? environment = null)
    {
        Directory.CreateDirectory(Logs);
        var logPath = Path.Combine(Logs, key + ".log");
        AppendLog(logPath, $"[Aurora] {DateTimeOffset.Now:O} {localization.Format("logEngineStarting", launchModel)}");
        var startInfo = new ProcessStartInfo
        {
            FileName = fileName, WorkingDirectory = workingDirectory,
            UseShellExecute = false, CreateNoWindow = true, WindowStyle = ProcessWindowStyle.Hidden,
            RedirectStandardOutput = true, RedirectStandardError = true,
            StandardOutputEncoding = System.Text.Encoding.UTF8, StandardErrorEncoding = System.Text.Encoding.UTF8
        };
        foreach (var arg in arguments) startInfo.ArgumentList.Add(arg);
        var process = new Process { StartInfo = startInfo, EnableRaisingEvents = true };
        if (environment is not null)
            foreach (var item in environment) process.StartInfo.Environment[item.Key] = item.Value;
        var instance = Guid.NewGuid().ToString("N");
        process.OutputDataReceived += (_, e) => { if (e.Data is not null) AppendLog(logPath, e.Data); };
        process.ErrorDataReceived += (_, e) => { if (e.Data is not null) AppendLog(logPath, e.Data); };
        BackgroundProcess.Start(process);
        startingKey = key;
        workbenchInstances[key] = instance;
        process.BeginOutputReadLine(); process.BeginErrorReadLine();
        return process;
    }

    public string? WorkbenchReadyScript(string key)
    {
        if (!workbenchInstances.TryGetValue(key, out var instance)) return null;
        if (activeModels.TryGetValue(key, out var active) && active.Equals("ace-music-flash", StringComparison.OrdinalIgnoreCase))
            return "(() => document.readyState === 'complete' && !!document.body && document.body.children.length > 0)()";
        return WorkbenchReadiness.DomScript(instance);
    }

    private static ProcessStartInfo Hidden(string fileName, string workingDirectory) => new()
    {
        FileName = fileName, WorkingDirectory = workingDirectory, UseShellExecute = false,
        CreateNoWindow = true, WindowStyle = ProcessWindowStyle.Hidden,
        RedirectStandardOutput = true, RedirectStandardError = true,
        StandardOutputEncoding = System.Text.Encoding.UTF8, StandardErrorEncoding = System.Text.Encoding.UTF8,
        Environment = { ["PYTHONIOENCODING"] = "utf-8" }
    };

    private static async Task<(int ExitCode, string Output, string Error)> RunProcessAsync(ProcessStartInfo info, CancellationToken cancellationToken = default)
    {
        using var process = new Process { StartInfo = info };
        BackgroundProcess.Start(process);
        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEndAsync();
        try { await BackgroundProcess.WaitForExitAsync(process, cancellationToken); }
        finally { await Task.WhenAll(output, error).WaitAsync(TimeSpan.FromSeconds(10)); }
        return (process.ExitCode, await output, await error);
    }

    private OperationResult Missing(string name) => new(false, localization.Format("modelInstallRequired", name));
}
