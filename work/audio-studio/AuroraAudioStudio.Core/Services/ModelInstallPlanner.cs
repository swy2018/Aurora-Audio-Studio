using AuroraAudioStudio.Models;

namespace AuroraAudioStudio.Services;

public sealed record ModelInstallPlan(string TargetPath, string EstimatedDownload, string RecommendedFreeSpace, string AvailableSpace, bool HasEnoughSpace, bool IsLarge);

public static class ModelInstallPlanner
{
    public static ModelInstallPlan Create(ModelDefinition model, string modelRoot)
    {
        var target = Path.GetFullPath(Path.Combine(modelRoot, model.RelativeRoot));
        var required = RecommendedBytes(model.Id);
        var download = EstimatedDownload(model.Id);
        var space = RecommendedFreeSpace(model.Id);
        if (OperatingSystem.IsWindows() && WindowsRuntimeBudget(model.Id, modelRoot) is { } bootstrap)
        {
            required = bootstrap.Bytes;
            download = bootstrap.Download;
            space = "≈ " + FormatBytes(required);
        }
        try
        {
            var drive = new DriveInfo(Path.GetPathRoot(target)!);
            return new(target, download, space, FormatBytes(drive.AvailableFreeSpace), drive.AvailableFreeSpace >= required, required >= 4L * 1024 * 1024 * 1024);
        }
        catch { return new(target, download, space, "未知", true, required >= 4L * 1024 * 1024 * 1024); }
    }

    private static (long Bytes, string Download)? WindowsRuntimeBudget(string id, string modelRoot)
    {
        const long gib = 1024L * 1024 * 1024;
        // These are conservative first-install estimates, not weight-file sizes.
        // r245.4 alone downloads 1.42 GB and extracts several GB before model weights.
        if (id is "faster-whisper" or "whisper-small" or "whisper-large-v3-turbo" or "whisper-large-v3")
        {
            if (id == "faster-whisper") return (8 * gib, "≈ 1.4 GB");
            var shared = Path.Combine(modelRoot, "Faster-Whisper-XXL", "Faster-Whisper-XXL", "faster-whisper-xxl.exe");
            if (!HasContent(shared)) return id switch
            {
                "whisper-small" => (8 * gib, "≈ 2 GB"),
                "whisper-large-v3-turbo" => (10 * gib, "≈ 3 GB"),
                _ => (12 * gib, "≈ 4.5 GB")
            };
        }
        if (id.StartsWith("qwen3-tts-", StringComparison.OrdinalIgnoreCase))
        {
            var scripts = Path.Combine(RuntimeEnvironment.Resolve(Path.Combine(modelRoot, "Qwen3-TTS", "Python312")), "Scripts");
            if (!HasContent(Path.Combine(scripts, "python.exe")) || !HasContent(Path.Combine(scripts, "qwen-tts-demo.exe")))
                return id.StartsWith("qwen3-tts-06b-", StringComparison.OrdinalIgnoreCase)
                    ? (12 * gib, "≈ 5–7 GB") : (16 * gib, "≈ 8–10 GB");
        }
        // Piano provisioning creates a new native environment on every install/repair.
        if (id == "piano") return (12 * gib, "≈ 4–7 GB");
        if (id is "qwen3-asr-06b" or "qwen3-asr-17b")
        {
            var asrPython = Path.Combine(RuntimeEnvironment.Resolve(Path.Combine(modelRoot, "AudioTools", "qwen3-asr-env")), "Scripts", "python.exe");
            if (!HasContent(asrPython))
                return id == "qwen3-asr-06b" ? (10 * gib, "≈ 4.5–7 GB") : (14 * gib, "≈ 7–10 GB");
        }
        if (id == "indextts-2-5")
        {
            var indexPython = Path.Combine(RuntimeEnvironment.Resolve(Path.Combine(modelRoot, "AudioTools", "indextts-env")), "Scripts", "python.exe");
            if (!HasContent(indexPython)) return (26 * gib, "≈ 12–14 GB");
        }
        return null;
    }

    private static bool HasContent(string path)
    {
        try { return File.Exists(path) && new FileInfo(path).Length > 0; }
        catch (IOException) { return false; }
        catch (UnauthorizedAccessException) { return false; }
    }

    public static string EstimatedDownload(string id) => id switch
    {
        "whisper-small" => "≈ 470 MB",
        "whisper-large-v3-turbo" => "≈ 1.6 GB",
        "whisper-large-v3" => "≈ 3.1 GB",
        "qwen3-tts-base" or "qwen3-tts-custom" or "qwen3-tts-design" => "≈ 4 GB",
        "qwen3-tts-06b-base" or "qwen3-tts-06b-custom" => "≈ 1.5 GB",
        "minimax-music3" => "≈ 27 GB",
        "heartmula-3b" => "≈ 15.8 GB",
        "indextts-2-5" => "≈ 9.5 GB",
        "soulx-singer-svc" => "≈ 2.8 GB",
        "qwen3-asr-06b" => "≈ 1.6 GB",
        "qwen3-asr-17b" => "≈ 4.1 GB",
        "qwen3-forced-aligner" => "≈ 1.9 GB",
        "transkun" => "≈ 4.5 GB",
        "roformer" or "yourmt3" => "≈ 4–7 GB",
        "roformer-vocals" => "≈ 0.6–7 GB",
        "piano" => "≈ 165 MB",
        "faster-whisper" => "≈ 1.4 GB",
        "subtitle-edit" => "≈ 110 MB",
        "ace-music-flash" => "≈ 14 GB",
        "ace-step" => "≈ 32–36 GB",
        "seed-vc" => "≈ 8–10 GB",
        "f5-tts" or "demucs" => "≈ 4–7 GB",
        "basic-pitch" => "≈ 1 GB",
        _ => "—"
    };

    private static string RecommendedFreeSpace(string id) => id switch
    {
        "whisper-small" => "≈ 1 GB",
        "whisper-large-v3-turbo" => "≈ 3 GB",
        "whisper-large-v3" => "≈ 6 GB",
        "qwen3-tts-base" or "qwen3-tts-custom" or "qwen3-tts-design" => "≈ 8 GB",
        "qwen3-tts-06b-base" or "qwen3-tts-06b-custom" => "≈ 3 GB",
        "minimax-music3" => "≈ 55 GB",
        "heartmula-3b" => "≈ 32 GB",
        "indextts-2-5" => "≈ 20 GB",
        "soulx-singer-svc" => "≈ 6 GB",
        "qwen3-asr-06b" => "≈ 4 GB",
        "qwen3-asr-17b" => "≈ 9 GB",
        "qwen3-forced-aligner" => "≈ 4 GB",
        "transkun" => "≈ 10 GB",
        "roformer" or "yourmt3" => "≈ 12 GB",
        "roformer-vocals" => "≈ 12 GB",
        "piano" => "≈ 500 MB",
        "faster-whisper" => "≈ 3 GB",
        "subtitle-edit" => "≈ 300 MB",
        "ace-music-flash" => "≈ 28 GB",
        "ace-step" => "≈ 50 GB",
        "seed-vc" => "≈ 20 GB",
        "f5-tts" or "demucs" => "≈ 12 GB",
        "basic-pitch" => "≈ 3 GB",
        _ => "请参考模型来源"
    };

    internal static long RecommendedBytes(string id) => id switch
    {
        "whisper-small" => 1L * 1024 * 1024 * 1024,
        "whisper-large-v3-turbo" => 3L * 1024 * 1024 * 1024,
        "whisper-large-v3" => 6L * 1024 * 1024 * 1024,
        "qwen3-tts-base" or "qwen3-tts-custom" or "qwen3-tts-design" => 8L * 1024 * 1024 * 1024,
        "qwen3-tts-06b-base" or "qwen3-tts-06b-custom" => 3L * 1024 * 1024 * 1024,
        "minimax-music3" => 55L * 1024 * 1024 * 1024,
        "heartmula-3b" => 32L * 1024 * 1024 * 1024,
        "indextts-2-5" => 20L * 1024 * 1024 * 1024,
        "soulx-singer-svc" => 6L * 1024 * 1024 * 1024,
        "qwen3-asr-06b" => 4L * 1024 * 1024 * 1024,
        "qwen3-asr-17b" => 9L * 1024 * 1024 * 1024,
        "qwen3-forced-aligner" => 4L * 1024 * 1024 * 1024,
        "transkun" => 10L * 1024 * 1024 * 1024,
        "roformer" or "yourmt3" or "roformer-vocals" => 12L * 1024 * 1024 * 1024,
        "piano" => 512L * 1024 * 1024,
        "faster-whisper" => 3L * 1024 * 1024 * 1024,
        "subtitle-edit" => 512L * 1024 * 1024,
        "ace-music-flash" => 28L * 1024 * 1024 * 1024,
        "ace-step" => 50L * 1024 * 1024 * 1024,
        "seed-vc" => 20L * 1024 * 1024 * 1024,
        "f5-tts" or "demucs" => 12L * 1024 * 1024 * 1024,
        "basic-pitch" => 3L * 1024 * 1024 * 1024,
        _ => 2L * 1024 * 1024 * 1024
    };

    private static string FormatBytes(long value) => value >= 1024L * 1024 * 1024
        ? $"{value / 1073741824d:0.#} GB"
        : $"{value / 1048576d:0.#} MB";
}
