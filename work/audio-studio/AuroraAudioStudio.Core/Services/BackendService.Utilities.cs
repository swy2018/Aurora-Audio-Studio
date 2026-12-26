using System.Diagnostics;
using System.IO.Compression;
using System.Net;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using AuroraAudioStudio.Models;

namespace AuroraAudioStudio.Services;

public sealed partial class BackendService
{
    public async Task<OperationResult> RunUtilityAsync(string feature, string inputPath, string modelId, string language, IProgress<TaskExecutionProgress>? progress = null, CancellationToken cancellationToken = default, string? trackMode = null)
    {
        if (feature == "separation" && trackMode is not null && trackMode != (modelId == "roformer-vocals" ? "two-stem" : "multi-stem"))
            return new(false, "分轨模式与引擎不匹配，请重新选择后提交任务。");
        if (settings.Current.SafeMode) return new(false, "安全模式已启用，无法执行或重试任务。");
        if (!File.Exists(inputPath)) return new(false, "素材文件不存在，请重新选择素材。");
        var catalog = new ModelCatalogService(settings);
        if (catalog.Find(modelId) is not { IsRunnable: true } definition || definition.Feature != feature) return new(false, "此模型尚未接入当前功能。");
        if (!catalog.IsInstalled(definition)) return new(false, "引擎所需文件不完整，请在模型中心执行检查 / 修复。");
        cancellationToken.ThrowIfCancellationRequested();
        if (IsRunning("utility")) return new OperationResult(false, localization.Get("taskAlreadyRunning"));
        progress?.Report(new(.02, "正在检查素材音轨与解码能力"));
        var input = await MediaInputPolicy.InspectAsync(inputPath, Root, cancellationToken);
        progress?.Report(new(.03, "素材音轨检查通过", $"{input.Codec} · {input.SampleRate} Hz · {input.Channels} ch · {input.DurationSeconds:0.##} s"));
        var result = feature switch
        {
            "separation" => await SeparateAsync(inputPath, modelId, progress, cancellationToken),
            "transcription" => await TranscribeAsync(inputPath, modelId, progress, cancellationToken),
            "subtitles" => await SubtitleAsync(inputPath, modelId, language, progress, cancellationToken),
            _ => new OperationResult(false, localization.Get("taskNotSupported"))
        };
        return result with { InputInfo = input };
    }

    private async Task<OperationResult> SeparateAsync(string source, string modelId, IProgress<TaskExecutionProgress>? progress, CancellationToken cancellationToken)
    {
        var exe = Path.Combine(RuntimeEnvironment.Resolve(Path.Combine(Root, "AudioTools", "roformer-env")), "Scripts", "bs-roformer-infer.exe");
        var models = Path.Combine(Root, "AudioTools", "roformer-models");
        var tempFolder = Path.Combine(Path.GetTempPath(), "Aurora-RoFormer-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempFolder);
        var prepared = Path.Combine(tempFolder, Path.GetFileNameWithoutExtension(source) + ".wav");
        try
        {
            progress?.Report(new(.05, "正在准备音频素材"));
            await PrepareAudioAsync(source, prepared, cancellationToken);
            var audioSeconds = ArtifactValidator.Inspect(prepared).DurationSeconds;
            if (modelId.Equals("demucs", StringComparison.OrdinalIgnoreCase))
            {
                var demucs = Path.Combine(RuntimeEnvironment.Resolve(Path.Combine(Root, "AudioTools", "demucs-env")), "Scripts", "demucs.exe");
                if (!File.Exists(demucs)) return Missing("Demucs 4");
                var demucsOutput = ArtifactValidator.CreateRunDirectory(settings.Current.OutputRoot, "AI分轨", source);
                var demucsInfo = Hidden(demucs, demucsOutput);
                var demucsDevice = await DetectTorchDeviceAsync(Path.Combine(Path.GetDirectoryName(demucs)!, "python.exe"), cancellationToken);
                demucsInfo.ArgumentList.Add("--device"); demucsInfo.ArgumentList.Add(demucsDevice);
                demucsInfo.ArgumentList.Add("-o"); demucsInfo.ArgumentList.Add(demucsOutput); demucsInfo.ArgumentList.Add(prepared);
                demucsInfo.Environment["PYTHONUTF8"] = "1";
                return (await RunCapturedAsync("utility", demucsInfo, "demucs", demucsOutput, progress, cancellationToken, modelId, audioSeconds)) with { Device = demucsDevice };
            }

            if (!File.Exists(exe) || !Directory.Exists(models)) return Missing("BS-RoFormer-SW");
            var output = ArtifactValidator.CreateRunDirectory(settings.Current.OutputRoot, "AI分轨", source);
            var info = Hidden(exe, output);
            var device = await DetectTorchDeviceAsync(Path.Combine(Path.GetDirectoryName(exe)!, "python.exe"), cancellationToken);
            info.ArgumentList.Add("--device"); info.ArgumentList.Add(device);
            info.ArgumentList.Add("--input_folder"); info.ArgumentList.Add(tempFolder);
            info.ArgumentList.Add("--store_dir"); info.ArgumentList.Add(output);
            info.ArgumentList.Add("--models_dir"); info.ArgumentList.Add(models);
            if (modelId.Equals("roformer-vocals", StringComparison.OrdinalIgnoreCase))
            {
                info.ArgumentList.Add("--model");
                info.ArgumentList.Add("roformer-model-bs-roformer-vocals-revive-v3e-by-unwa");
            }
            var ffmpegDir = Path.GetDirectoryName(AudioRuntime.FindFfmpeg(Root));
            var basePath = Environment.GetEnvironmentVariable("PATH") ?? "";
            info.Environment["PATH"] = string.IsNullOrWhiteSpace(ffmpegDir) ? basePath : ffmpegDir + ";" + basePath;
            return (await RunCapturedAsync("utility", info, "separator", output, progress, cancellationToken, modelId, audioSeconds)) with { Device = device };
        }
        finally
        {
            if (File.Exists(prepared)) File.Delete(prepared);
            if (Directory.Exists(tempFolder) && !Directory.EnumerateFileSystemEntries(tempFolder).Any()) Directory.Delete(tempFolder);
        }
    }

    private async Task<OperationResult> TranscribeAsync(string source, string modelId, IProgress<TaskExecutionProgress>? progress, CancellationToken cancellationToken)
    {
        if (modelId.Equals("basic-pitch", StringComparison.OrdinalIgnoreCase))
        {
            var basicPitchRoot = RuntimeEnvironment.Resolve(Path.Combine(Root, "AudioTools", "basic-pitch-env"));
            var basicPitch = Path.Combine(basicPitchRoot, "Scripts", "basic-pitch.exe");
            if (!File.Exists(basicPitch)) return Missing("Spotify Basic Pitch");
            var basicPitchOutput = ArtifactValidator.CreateRunDirectory(settings.Current.OutputRoot, "AI扒谱", source);
            var basicPitchInfo = Hidden(basicPitch, basicPitchOutput);
            basicPitchInfo.ArgumentList.Add(basicPitchOutput); basicPitchInfo.ArgumentList.Add(source);
            var usesOnnx = File.Exists(Path.Combine(basicPitchRoot, ".aurora-basic-pitch-onnx"));
            if (usesOnnx) { basicPitchInfo.ArgumentList.Add("--model-serialization"); basicPitchInfo.ArgumentList.Add("onnx"); }
            basicPitchInfo.Environment["PYTHONUTF8"] = "1";
            return (await RunCapturedAsync("utility", basicPitchInfo, "basic-pitch", basicPitchOutput, progress, cancellationToken)) with { Device = usesOnnx ? "cpu (ONNX)" : "cpu (TensorFlow)" };
        }
        if (modelId.Equals("transkun", StringComparison.OrdinalIgnoreCase))
        {
            var transkunRoot = RuntimeEnvironment.Resolve(Path.Combine(Root, "AudioTools", "transkun-env"));
            var transkun = Path.Combine(transkunRoot, "Scripts", "transkun.exe");
            if (!File.Exists(transkun)) return Missing("TransKun V2");
            var transkunOutput = ArtifactValidator.CreateRunDirectory(settings.Current.OutputRoot, "AI扒谱", source);
            var transkunMidi = Path.Combine(transkunOutput, $"{Path.GetFileNameWithoutExtension(source)}-{DateTime.Now:yyyyMMdd-HHmmss}.mid");
            var transkunPython = Path.Combine(transkunRoot, "Scripts", "python.exe");
            var device = await DetectTorchDeviceAsync(transkunPython, cancellationToken);
            progress?.Report(new(.02, device == "cuda" ? "TransKun 将使用 GPU" : "未检测到可用的 CUDA PyTorch，TransKun 将使用 CPU"));
            var transkunInfo = Hidden(transkun, transkunOutput);
            transkunInfo.ArgumentList.Add(source);
            transkunInfo.ArgumentList.Add(transkunMidi);
            transkunInfo.ArgumentList.Add("--device");
            transkunInfo.ArgumentList.Add(device);
            transkunInfo.Environment["PYTHONUTF8"] = "1";
            return (await RunCapturedAsync("utility", transkunInfo, "transkun", transkunOutput, progress, cancellationToken)) with { Device = device };
        }
        var piano = modelId.Equals("piano", StringComparison.OrdinalIgnoreCase);
        var output = ArtifactValidator.CreateRunDirectory(settings.Current.OutputRoot, "AI扒谱", source);
        var midi = Path.Combine(output, $"{Path.GetFileNameWithoutExtension(source)}-{DateTime.Now:yyyyMMdd-HHmmss}.mid");
        ProcessStartInfo info;
        string executionDevice;
        string? prepared = null;
        string? tempFolder = null;
        if (piano)
        {
            var python = Path.Combine(RuntimeEnvironment.Resolve(Path.Combine(Root, "AudioTools", "piano-env")), "Scripts", "python.exe");
            var checkpoint = Path.Combine(Root, "AudioTools", "piano-models", "note_F1=0.9677_pedal_F1=0.9186.pth");
            if (!File.Exists(python) || !File.Exists(checkpoint)) return Missing("ByteDance Piano");
            executionDevice = await DetectTorchDeviceAsync(python, cancellationToken);
            tempFolder = Path.Combine(Path.GetTempPath(), "Aurora-Piano-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempFolder);
            prepared = Path.Combine(tempFolder, Path.GetFileNameWithoutExtension(source) + ".wav");
            progress?.Report(new(.05, "正在准备钢琴音频"));
            await PrepareAudioAsync(source, prepared, cancellationToken);
            info = PianoCommand(python, prepared, midi, checkpoint, executionDevice, output);
        }
        else
        {
            var exe = Path.Combine(RuntimeEnvironment.Resolve(Path.Combine(Root, "AudioTools", "mt3-env")), "Scripts", "mt3-infer.exe");
            if (!File.Exists(exe)) return Missing("YourMT3+");
            executionDevice = await DetectTorchDeviceAsync(Path.Combine(Path.GetDirectoryName(exe)!, "python.exe"), cancellationToken);
            info = Hidden(exe, output);
            info.ArgumentList.Add("transcribe"); info.ArgumentList.Add(source);
            info.ArgumentList.Add("-o"); info.ArgumentList.Add(midi);
            info.ArgumentList.Add("-m"); info.ArgumentList.Add("yourmt3");
            info.ArgumentList.Add("--device"); info.ArgumentList.Add(executionDevice);
            info.ArgumentList.Add("--no-download");
            info.Environment["MT3_CHECKPOINT_DIR"] = Path.Combine(Root, "AudioTools", "mt3-models");
        }
        info.Environment["PYTHONUTF8"] = "1";
        info.Environment["HF_HUB_OFFLINE"] = "1";
        progress?.Report(new(.05, localization.Format("executionDevice", executionDevice.ToUpperInvariant())));
        try { return (await RunCapturedAsync("utility", info, piano ? "piano" : "yourmt3", output, progress, cancellationToken)) with { Device = executionDevice }; }
        finally
        {
            if (prepared is not null && File.Exists(prepared)) File.Delete(prepared);
            if (tempFolder is not null && Directory.Exists(tempFolder) && !Directory.EnumerateFileSystemEntries(tempFolder).Any()) Directory.Delete(tempFolder);
        }
    }

    internal static ProcessStartInfo PianoCommand(string python, string source, string midi, string checkpoint, string device, string output)
    {
        var info = Hidden(python, output);
        info.ArgumentList.Add("-c");
        info.ArgumentList.Add("from piano_transcription_inference import PianoTranscription,sample_rate; import soundfile as sf,numpy as np,math,sys; from scipy.signal import resample_poly; audio,sr=sf.read(sys.argv[1],dtype='float32'); audio=audio.mean(axis=1) if audio.ndim>1 else audio; g=math.gcd(sr,sample_rate); audio=resample_poly(audio,sample_rate//g,sr//g).astype(np.float32) if sr!=sample_rate else audio; PianoTranscription(device=sys.argv[4],checkpoint_path=sys.argv[3]).transcribe(audio,sys.argv[2])");
        foreach (var value in new[] { source, midi, checkpoint, device }) info.ArgumentList.Add(value);
        // Disabling @jit breaks librosa's compiled gufunc calls during pad_center import.
        // Keep this child on Numba's default; no external C compiler is needed by its wheels.
        // https://numba.readthedocs.io/en/stable/reference/envvars.html#envvar-NUMBA_DISABLE_JIT
        info.Environment["NUMBA_DISABLE_JIT"] = "0";
        return info;
    }

    private async Task<OperationResult> SubtitleAsync(string source, string modelId, string language, IProgress<TaskExecutionProgress>? progress, CancellationToken cancellationToken)
    {
        if (modelId is "qwen3-asr-06b" or "qwen3-asr-17b")
            return await RunQwen3AsrSubtitleAsync(source, modelId, language, progress, cancellationToken);
        var exe = Path.Combine(FfmpegRoot, "faster-whisper-xxl.exe");
        if (!File.Exists(exe)) return Missing("Faster-Whisper XXL");
        var output = ArtifactValidator.CreateRunDirectory(settings.Current.OutputRoot, "AI字幕", source);
        var modelName = modelId switch
        {
            "whisper-small" => "small",
            "whisper-large-v3-turbo" => "large-v3-turbo",
            "whisper-large-v3" => "large-v3",
            _ => null
        };
        if (modelName is null) return new OperationResult(false, $"不支持的字幕模型：{modelId}。请在视频 AI 字幕中选择可运行的字幕模型。");
        var modelsRoot = Path.Combine(Root, "Faster-Whisper-XXL", "Models");
        var layout = EnsureWhisperModelLayout(modelsRoot, modelName);
        if (!layout.Success) return layout with { Message = localization.Translate(layout.Message) };

        ProcessStartInfo BuildInfo(string device, string computeType)
        {
            var info = Hidden(exe, output);
            info.ArgumentList.Add(source);
            info.ArgumentList.Add("-pp"); info.ArgumentList.Add("-o"); info.ArgumentList.Add(output);
            info.ArgumentList.Add("--standard");
            info.ArgumentList.Add("-f"); info.ArgumentList.Add("json"); info.ArgumentList.Add("srt");
            info.ArgumentList.Add("--model_dir"); info.ArgumentList.Add(modelsRoot);
            info.ArgumentList.Add("-m"); info.ArgumentList.Add(modelName);
            info.ArgumentList.Add("--device"); info.ArgumentList.Add(device);
            info.ArgumentList.Add("--compute_type"); info.ArgumentList.Add(computeType);
            if (!string.IsNullOrWhiteSpace(language) && !language.Equals("auto", StringComparison.OrdinalIgnoreCase))
            {
                info.ArgumentList.Add("-l"); info.ArgumentList.Add(language.Split('-')[0]);
            }
            info.Environment["HF_HUB_OFFLINE"] = "1";
            info.Environment["PYTHONUTF8"] = "1";
            return info;
        }

        var started = DateTime.UtcNow;
        var gpu = await RunCapturedAsync("utility", BuildInfo("cuda", "float32"), "subtitles-gpu", output, progress, cancellationToken);
        if (gpu.Success && WhisperOutputIsFresh(output, source, started)) return gpu with { Device = "cuda" };
        cancellationToken.ThrowIfCancellationRequested();
        progress?.Report(new(.04, "GPU 字幕引擎未生成有效结果，正在自动切换到 CPU"));
        started = DateTime.UtcNow;
        var cpu = await RunCapturedAsync("utility", BuildInfo("cpu", "int8"), "subtitles-cpu", output, progress, cancellationToken);
        if (cpu.Success && WhisperOutputIsFresh(output, source, started)) return cpu with { Message = "字幕已通过 CPU 回退完成。", Device = "cpu" };
        if (!cpu.Success) return cpu;
        return new OperationResult(false, "字幕引擎已退出，但没有生成新的 SRT 与 JSON。请查看 Aurora 日志。", output);
    }

    private async Task<OperationResult> RunQwen3AsrSubtitleAsync(string source, string modelId, string language, IProgress<TaskExecutionProgress>? progress, CancellationToken cancellationToken)
    {
        var envRoot = RuntimeEnvironment.Resolve(Path.Combine(Root, "AudioTools", "qwen3-asr-env"));
        var python = Path.Combine(envRoot, "Scripts", "python.exe");
        var runner = Path.Combine(AppContext.BaseDirectory, "Tools", "qwen3_asr_runner.py");
        var folder = modelId == "qwen3-asr-06b" ? "Qwen3-ASR-0.6B-hf" : "Qwen3-ASR-1.7B-hf";
        var modelDir = Path.Combine(Root, "AudioTools", "qwen3-asr-models", folder);
        if (!File.Exists(python) || !File.Exists(runner) || (!File.Exists(Path.Combine(modelDir, "model.safetensors")) && !File.Exists(Path.Combine(modelDir, "model.safetensors.index.json"))))
            return Missing(modelId == "qwen3-asr-06b" ? "Qwen3-ASR 0.6B" : "Qwen3-ASR 1.7B");
        var output = ArtifactValidator.CreateRunDirectory(settings.Current.OutputRoot, "AI字幕", source);
        var device = await DetectTorchDeviceAsync(python, cancellationToken);
        progress?.Report(new(.04, localization.Format("executionDevice", device.ToUpperInvariant())));
        var info = Hidden(python, output);
        info.ArgumentList.Add("-B");
        info.ArgumentList.Add(runner);
        info.ArgumentList.Add("--model-dir"); info.ArgumentList.Add(modelDir);
        info.ArgumentList.Add("--source"); info.ArgumentList.Add(source);
        info.ArgumentList.Add("--output"); info.ArgumentList.Add(output);
        info.ArgumentList.Add("--language"); info.ArgumentList.Add(string.IsNullOrWhiteSpace(language) ? "auto" : language);
        info.ArgumentList.Add("--events"); info.ArgumentList.Add("text");
        var alignerDir = Path.Combine(Root, "AudioTools", "qwen3-asr-models", "Qwen3-ForcedAligner-0.6B-hf");
        if (File.Exists(Path.Combine(alignerDir, "model.safetensors")) || File.Exists(Path.Combine(alignerDir, "model.safetensors.index.json")))
        {
            info.ArgumentList.Add("--aligner-dir");
            info.ArgumentList.Add(alignerDir);
        }
        var ffmpegDir = Path.GetDirectoryName(AudioRuntime.FindFfmpeg(Root));
        var basePath = Environment.GetEnvironmentVariable("PATH") ?? "";
        info.Environment["PATH"] = string.IsNullOrWhiteSpace(ffmpegDir) ? basePath : ffmpegDir + ";" + basePath;
        info.Environment["HF_HUB_OFFLINE"] = "1";
        info.Environment["TRANSFORMERS_OFFLINE"] = "1";
        info.Environment["PYTHONUTF8"] = "1";
        var started = DateTime.UtcNow;
        var result = await RunCapturedAsync("utility", info, "subtitles-qwen3", output, progress, cancellationToken);
        if (result.Success && WhisperOutputIsFresh(output, source, started))
            return result with { Device = device };
        if (!result.Success) return result;
        return new OperationResult(false, "Qwen3-ASR 已退出，但没有生成新的 SRT 与 JSON。请查看 Aurora 日志。", output);
    }

    private static OperationResult EnsureWhisperModelLayout(string modelsRoot, string modelName)
    {
        var canonical = Path.Combine(modelsRoot, "faster-whisper-" + modelName);
        if (File.Exists(Path.Combine(canonical, "model.bin"))) return new OperationResult(true, "Whisper 模型目录已就绪。", canonical);
        var legacy = Path.Combine(modelsRoot, modelName);
        if (!File.Exists(Path.Combine(legacy, "model.bin"))) return new(false, $"尚未安装 Faster-Whisper {modelName}，请前往模型中心安装。");
        try
        {
            Directory.Move(legacy, canonical);
            return new OperationResult(true, "Whisper 旧模型目录已兼容迁移。", canonical);
        }
        catch (Exception ex)
        {
            return new OperationResult(false, $"Whisper 模型目录需要迁移，但操作失败：{ex.Message}。请关闭占用模型文件的程序后重试。");
        }
    }

    private static bool WhisperOutputIsFresh(string output, string source, DateTime started)
    {
        var name = Path.GetFileNameWithoutExtension(source);
        return new[] { ".srt", ".json" }.All(extension =>
        {
            var file = Path.Combine(output, name + extension);
            return File.Exists(file) && File.GetLastWriteTimeUtc(file) >= started.AddSeconds(-2);
        });
    }

    private async Task PrepareAudioAsync(string source, string destination, CancellationToken cancellationToken)
    {

        var ffmpeg = AudioRuntime.FindFfmpeg(Root) ?? throw new FileNotFoundException("缺少 FFmpeg 音频组件，请在模型中心执行检查 / 修复。");
        if (!File.Exists(ffmpeg)) throw new FileNotFoundException("FFmpeg was not found.", ffmpeg);
        var info = Hidden(ffmpeg, Path.GetDirectoryName(destination)!);
        info.ArgumentList.Add("-y"); info.ArgumentList.Add("-i"); info.ArgumentList.Add(source);
        info.ArgumentList.Add("-map"); info.ArgumentList.Add("0:a:0"); info.ArgumentList.Add("-vn"); info.ArgumentList.Add("-c:a"); info.ArgumentList.Add("pcm_s16le");
        info.ArgumentList.Add("-ar"); info.ArgumentList.Add("44100"); info.ArgumentList.Add("-ac"); info.ArgumentList.Add("2"); info.ArgumentList.Add(destination);
        var result = await RunProcessAsync(info, cancellationToken);
        if (result.ExitCode != 0) throw new InvalidOperationException(result.Error);
    }

    private static async Task<string> DetectTorchDeviceAsync(string python, CancellationToken cancellationToken)
    {
        if (!File.Exists(python)) return "cpu";
        var info = Hidden(python, Path.GetDirectoryName(python)!);
        info.ArgumentList.Add("-c");
        info.ArgumentList.Add("import torch; print('cuda' if torch.cuda.is_available() else 'cpu')");
        using var process = new Process { StartInfo = info };
        try
        {
            BackgroundProcess.Start(process);
            var output = process.StandardOutput.ReadToEndAsync();
            var error = process.StandardError.ReadToEndAsync();
            try { await BackgroundProcess.WaitForExitAsync(process, cancellationToken); }
            finally { await Task.WhenAll(output, error).WaitAsync(TimeSpan.FromSeconds(10)); }
            return process.ExitCode == 0 && (await output).Trim().Equals("cuda", StringComparison.OrdinalIgnoreCase) ? "cuda" : "cpu";
        }
        catch (OperationCanceledException) { throw; }
        catch { return "cpu"; }
    }

    private async Task<OperationResult> RunCapturedAsync(string key, ProcessStartInfo info, string logPrefix, string output, IProgress<TaskExecutionProgress>? progress = null, CancellationToken cancellationToken = default, string? separationModelId = null, double? decodedDuration = null)
    {
        StatusChanged?.Invoke(this, "running:" + logPrefix);
        var logPath = Path.Combine(Logs, $"{logPrefix}-{DateTime.Now:yyyyMMdd-HHmmss}.log");
        using var process = new Process { StartInfo = info };
        Directory.CreateDirectory(Logs);
        processes[key] = process;
        try
        {
            progress?.Report(new(.04, "正在启动本地引擎"));
            BackgroundProcess.Start(process);
            await using var writer = new StreamWriter(logPath, false);
            await writer.WriteLineAsync($"[Aurora] {DateTimeOffset.Now:O} {localization.Format("logTaskStarting", logPrefix)}");
            await writer.WriteLineAsync($"[Aurora] {localization.Get("logEngineOutput")}");
            using var logGate = new SemaphoreSlim(1, 1);
            async Task CaptureAsync(StreamReader reader)
            {
                while (await reader.ReadLineAsync() is { } line)
                {
                    if (string.IsNullOrWhiteSpace(line)) continue;
                    await logGate.WaitAsync();
                    try { await writer.WriteLineAsync(line); await writer.FlushAsync(); }
                    finally { logGate.Release(); }
                    progress?.Report(ParseProgress(line));
                }
            }
            var capture = Task.WhenAll(CaptureAsync(process.StandardOutput), CaptureAsync(process.StandardError));
            try { await BackgroundProcess.WaitForExitAsync(process, cancellationToken); }
            finally { await capture.WaitAsync(TimeSpan.FromSeconds(10)); }
            var success = process.ExitCode == 0;
            IReadOnlyList<string> outputs = [];
            if (success)
            {
                var feature = logPrefix.StartsWith("subtitles") ? "subtitles" : logPrefix is "transkun" or "yourmt3" or "piano" or "basic-pitch" ? "transcription" : "separation";
                try
                {
                    outputs = ArtifactValidator.Collect(feature, output);
                    if (separationModelId is not null) StemOutputValidation.Validate(separationModelId, outputs, decodedDuration);
                }
                catch (Exception ex)
                {
                    await writer.WriteLineAsync($"[Aurora] {localization.Get("logOperationFailed")}");
                    await writer.WriteLineAsync(ex.ToString());
                    return new(false, localization.Format("taskOutputInvalid", ex.Message), logPath);
                }
            }
            StatusChanged?.Invoke(this, success ? "completed:" + logPrefix : "failed:" + logPrefix);
            var message = success ? localization.Get("logTaskComplete") : localization.Format("logTaskExit", process.ExitCode);
            await writer.WriteLineAsync($"[Aurora] {DateTimeOffset.Now:O} {message}");
            return new OperationResult(success, message, success ? output : logPath, Outputs: outputs);
        }
        catch (OperationCanceledException)
        {
            AppendLog(logPath, $"[Aurora] {DateTimeOffset.Now:O} {localization.Get("logTaskCanceled")}");
            throw;
        }
        catch (Exception ex)
        {
            AppendLog(logPath, $"[Aurora] {localization.Get("logOperationFailed")}\n{ex}");
            throw;
        }
        finally
        {
            ((ICollection<KeyValuePair<string, Process>>)processes).Remove(new(key, process));
        }
    }

    [GeneratedRegex(@"\s+")]
    private static partial Regex WhitespaceCollapseRegex();

    [GeneratedRegex(@"(?<!\d)(?<value>\d{1,3}(?:\.\d+)?)\s*%")]
    private static partial Regex ProgressPercentRegex();

    private static TaskExecutionProgress ParseProgress(string line)
    {
        var compact = WhitespaceCollapseRegex().Replace(line.Trim(), " ");
        if (compact.Length > 220) compact = compact[..220];
        var match = ProgressPercentRegex().Match(compact);
        if (match.Success && double.TryParse(match.Groups["value"].Value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var percentage))
            return new(Math.Clamp(percentage / 100d, .04, .99), "正在本机处理", compact);
        return new(null, "正在本机处理", compact);
    }

}
