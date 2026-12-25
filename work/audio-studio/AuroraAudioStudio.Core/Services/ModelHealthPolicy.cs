using AuroraAudioStudio.Models;

namespace AuroraAudioStudio.Services;

public static class ModelHealthPolicy
{
    internal const string YourMt3ModelFolder = "mc13_256_g4_all_v7_mt3f_sqr_rms_moe_wf4_n8k2_silu_rope_rp_b36_nops";
    internal const string YourMt3CheckpointSha256 = "ae38e415c79efd5592dcb9b658cdb99ddb11d4c4e1eaa364cab04a052473fc25";
    internal static string YourMt3CheckpointPath(string modelRoot) => Path.Combine(modelRoot, "AudioTools", "mt3-models", "yourmt3", YourMt3ModelFolder, "last.ckpt");

    public static bool IsReady(ModelDefinition model, string localAiRoot) => MissingRequirements(model, localAiRoot).Count == 0;

    public static IReadOnlyList<string> MissingRequirements(ModelDefinition model, string localAiRoot, string? deploymentRoot = null)
    {
        var root = deploymentRoot ?? Path.Combine(localAiRoot, model.RelativeRoot);
        if (model.UpdateKind == "uv-package") root = RuntimeEnvironment.Resolve(root);
        if (model.Id.StartsWith("whisper-", StringComparison.OrdinalIgnoreCase) && !File.Exists(Path.Combine(root, model.Marker)))
        {
            var folder = Path.GetFileName(root);
            const string prefix = "faster-whisper-";
            if (folder.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                var legacy = Path.Combine(Path.GetDirectoryName(root)!, folder[prefix.Length..]);
                if (File.Exists(Path.Combine(legacy, model.Marker))) root = legacy;
            }
        }
        var required = new List<(string Label, string Path)>
        {
            ("模型标记", Path.Combine(root, model.Marker))
        };

        switch (model.Id)
        {
            case "ace-music-flash":
                break;
            case "ace-step":
                if (!File.Exists(Path.Combine(root, "python_embeded", "python.exe")) && !File.Exists(Path.Combine(RuntimeEnvironment.Resolve(Path.Combine(root, ".venv")), "Scripts", "python.exe")))
                    required.Add(("Python 运行环境", Path.Combine(root, "python_embeded", "python.exe")));
                break;
            case "transkun":
                required.Add(("TransKun setuptools 运行组件", Path.Combine(root, "Lib", "site-packages", "pkg_resources", "__init__.py")));
                required.Add(("TransKun 音频运行组件", Path.Combine(root, "Lib", "site-packages", "torchaudio", "lib", "libtorchaudio.pyd")));
                break;
            case "roformer":
                required.Add(("BS-RoFormer-SW 权重", Path.Combine(localAiRoot, "AudioTools", "roformer-models", "roformer-model-bs-roformer-sw-by-jarredou", "BS-Rofo-SW-Fixed.ckpt")));
                required.Add(("BS-RoFormer-SW 配置", Path.Combine(localAiRoot, "AudioTools", "roformer-models", "roformer-model-bs-roformer-sw-by-jarredou", "BS-Rofo-SW-Fixed.yaml")));
                break;
            case "roformer-vocals":
                required.Add(("分轨共享运行环境", Path.Combine(RuntimeEnvironment.Resolve(Path.Combine(localAiRoot, "AudioTools", "roformer-env")), "Scripts", "bs-roformer-infer.exe")));
                break;
            case "piano":
                required.Add(("钢琴运行环境", Path.Combine(RuntimeEnvironment.Resolve(Path.Combine(localAiRoot, "AudioTools", "piano-env")), "Scripts", "python.exe")));
                break;
            case "yourmt3":
                required.Add(("YourMT3+ 多乐器权重", YourMt3CheckpointPath(localAiRoot)));
                break;
            case "seed-vc":
                required.Add(("Python 运行环境", Path.Combine(RuntimeEnvironment.Resolve(Path.Combine(root, ".venv")), "Scripts", "python.exe")));
                required.Add(("Seed-VC 权重", Path.Combine(root, "checkpoints", "manual", "DiT_seed_v2_uvit_whisper_base_f0_44k_bigvgan_pruned_ft_ema_v2.pth")));
                required.Add(("Seed-VC 配置", Path.Combine(root, "checkpoints", "manual", "config_dit_mel_seed_uvit_whisper_base_f0_44k.yml")));
                break;
            case "qwen3-tts-base":
            case "qwen3-tts-custom":
            case "qwen3-tts-design":
            case "qwen3-tts-06b-base":
            case "qwen3-tts-06b-custom":
                required.Add(("Qwen3-TTS 启动器", Path.Combine(RuntimeEnvironment.Resolve(Path.Combine(localAiRoot, "Qwen3-TTS", "Python312")), "Scripts", "qwen-tts-demo.exe")));
                break;
            case "whisper-small":
            case "whisper-large-v3-turbo":
            case "whisper-large-v3":
                required.Add(("Faster-Whisper XXL", Path.Combine(localAiRoot, "Faster-Whisper-XXL", "Faster-Whisper-XXL", "faster-whisper-xxl.exe")));
                break;
            case "minimax-music3":
                required.Add(("MiniMax Python 运行环境", Path.Combine(RuntimeEnvironment.Resolve(Path.Combine(localAiRoot, "AudioTools", "minimax-music3-env")), "Scripts", "python.exe")));
                break;
        }

        var missing = required.Where(item => !HasNonemptyFile(item.Path)).Select(item => item.Label).ToList();
        var indexedRoot = model.Id is "ace-step" or "seed-vc" ? Path.Combine(root, "checkpoints") : root;
        foreach (var index in model.UpdateKind != "uv-package" && Directory.Exists(indexedRoot) ? EnumerateIndexFiles(indexedRoot) : [])
        {
            try
            {
                using var document = System.Text.Json.JsonDocument.Parse(File.ReadAllText(index));
                if (document.RootElement.TryGetProperty("weight_map", out var map))
                    foreach (var shard in map.EnumerateObject().Select(p => p.Value.GetString()).Where(p => p is not null).Distinct())
                        if (!HasNonemptyFile(Path.Combine(Path.GetDirectoryName(index)!, shard!))) missing.Add("模型分片 " + shard);
            }
            catch { missing.Add("模型索引无效"); }
        }
        if (model.Id.Equals("transkun", StringComparison.OrdinalIgnoreCase) && !TorchAudioVersionsMatch(root)) missing.Add("TransKun PyTorch / torchaudio 版本匹配");
        if (model.Id.StartsWith("qwen3-tts-", StringComparison.OrdinalIgnoreCase) && !ExecutableOnPath("sox.exe")) missing.Add("Qwen3-TTS SoX 音频组件");
        if (model.Id.Equals("ace-music-flash", StringComparison.OrdinalIgnoreCase))
        {
            var modelsDir = Path.Combine(root, "models");
            var hasWeights = Directory.Exists(modelsDir)
                && Directory.EnumerateFiles(modelsDir, "*.*", SearchOption.AllDirectories)
                    .Any(f => (f.EndsWith(".safetensors", StringComparison.OrdinalIgnoreCase)
                            || f.EndsWith(".gguf", StringComparison.OrdinalIgnoreCase))
                        && HasNonemptyFile(f));
            if (!hasWeights) missing.Add("ACE Music V1 Flash 模型权重");
        }
        if (model.Id.Equals("ace-step", StringComparison.OrdinalIgnoreCase))
        {
            foreach (var folder in new[] { "acestep-v15-xl-turbo", "acestep-5Hz-lm-1.7B", "Qwen3-Embedding-0.6B", "vae" })
            {
                var checkpoint = Path.Combine(root, "checkpoints", folder);
                if (!HasCompleteModelWeights(checkpoint)) missing.Add("ACE-Step 权重 " + folder);
            }
        }
        if (model.Id.Equals("seed-vc", StringComparison.OrdinalIgnoreCase))
        {
            var checkpoints = Path.Combine(root, "checkpoints");
            var hubCache = Path.Combine(checkpoints, "hf_cache");
            if (!HuggingFaceSnapshotContains(checkpoints, "models--funasr--campplus", "campplus_cn_common.bin"))
                missing.Add("Seed-VC CAMPPlus 声纹模型");
            if (!HuggingFaceSnapshotContains(checkpoints, "models--lj1995--VoiceConversionWebUI", "rmvpe.pt"))
                missing.Add("Seed-VC RMVPE 音高模型");
            if (!HuggingFaceSnapshotContains(hubCache, "models--nvidia--bigvgan_v2_44khz_128band_512x", "bigvgan_generator.pt", "config.json"))
                missing.Add("Seed-VC BigVGAN 声码器");
            if (!HuggingFaceSnapshotContains(hubCache, "models--openai--whisper-small", "model.safetensors", "config.json", "preprocessor_config.json"))
                missing.Add("Seed-VC Whisper 编码器");
        }
        return missing.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    private static readonly HashSet<string> SkippedIndexDirectories = new(StringComparer.OrdinalIgnoreCase)
    {
        ".cache", ".git", ".venv", "venv", "python_embeded", "_internal", "__pycache__", "node_modules", "output", "logs"
    };

    private static IEnumerable<string> EnumerateIndexFiles(string root)
    {
        var pending = new Stack<string>();
        pending.Push(root);
        while (pending.Count > 0)
        {
            var current = pending.Pop();
            IEnumerable<string> files;
            try { files = Directory.EnumerateFiles(current, "*.index.json", SearchOption.TopDirectoryOnly); }
            catch { continue; }
            foreach (var file in files) yield return file;
            IEnumerable<string> directories;
            try { directories = Directory.EnumerateDirectories(current, "*", SearchOption.TopDirectoryOnly); }
            catch { continue; }
            foreach (var directory in directories)
            {
                var name = Path.GetFileName(directory);
                if (!string.IsNullOrEmpty(name) && !SkippedIndexDirectories.Contains(name))
                    pending.Push(directory);
            }
        }
    }

    internal static bool HasCompleteModelWeights(string directory)
    {
        if (!Directory.Exists(directory)) return false;
        try
        {
            foreach (var name in new[] { "model.safetensors", "pytorch_model.bin", "diffusion_pytorch_model.safetensors", "diffusion_pytorch_model.bin" })
            {
                if (HasNonemptyFile(Path.Combine(directory, name))) return true;
                var index = Path.Combine(directory, name + ".index.json");
                if (!HasNonemptyFile(index)) continue;
                using var document = System.Text.Json.JsonDocument.Parse(File.ReadAllText(index));
                if (!document.RootElement.TryGetProperty("weight_map", out var map) || map.ValueKind != System.Text.Json.JsonValueKind.Object) continue;
                var shards = map.EnumerateObject().Select(entry => entry.Value.GetString()).Distinct().ToArray();
                var boundary = Path.TrimEndingDirectorySeparator(Path.GetFullPath(directory)) + Path.DirectorySeparatorChar;
                if (shards.Length > 0 && shards.All(shard => !string.IsNullOrWhiteSpace(shard) && !Path.IsPathRooted(shard)
                    && Path.GetFullPath(Path.Combine(directory, shard)).StartsWith(boundary, StringComparison.OrdinalIgnoreCase)
                    && HasNonemptyFile(Path.Combine(directory, shard)))) return true;
            }
            return false;
        }
        catch { return false; }
    }

    private static bool HuggingFaceSnapshotContains(string cacheRoot, string repositoryCache, params string[] files)
    {
        try
        {
            var repositoryRoot = Path.Combine(cacheRoot, repositoryCache);
            var reference = Path.Combine(repositoryRoot, "refs", "main");
            if (!File.Exists(reference)) return false;
            var revision = File.ReadAllText(reference).Trim();
            if (string.IsNullOrWhiteSpace(revision) || revision.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) return false;
            var snapshot = Path.Combine(repositoryRoot, "snapshots", revision);
            return files.All(file =>
            {
                var path = Path.Combine(snapshot, file);
                return HasNonemptyFile(path);
            });
        }
        catch { return false; }
    }

    internal static bool HasNonemptyFile(string path)
    {
        try
        {
            FileInfo? file = new(path);
            // On Windows FileInfo.Length can report the link itself (zero bytes).
            // Hugging Face snapshots legitimately link to nonempty shared blobs.
            // https://learn.microsoft.com/dotnet/api/system.io.filesysteminfo.resolvelinktarget
            if (file.LinkTarget is not null) file = file.ResolveLinkTarget(true) as FileInfo;
            return file is { Exists: true, Length: > 0 };
        }
        catch (IOException) { return false; }
        catch (UnauthorizedAccessException) { return false; }
    }

    private static bool TorchAudioVersionsMatch(string root)
    {
        var sitePackages = Path.Combine(root, "Lib", "site-packages");
        if (!Directory.Exists(sitePackages)) return false;
        try
        {
            var torch = PackageSeries(sitePackages, "torch");
            var audio = PackageSeries(sitePackages, "torchaudio");
            return torch.Count == 1 && audio.Count == 1 && torch.SetEquals(audio);
        }
        catch { return false; }
    }

    private static HashSet<string> PackageSeries(string sitePackages, string package)
        => Directory.EnumerateDirectories(sitePackages, $"{package}-*.dist-info", SearchOption.TopDirectoryOnly)
            .Select(Path.GetFileName)
            .Where(name => !string.IsNullOrWhiteSpace(name))
            .Select(name => name![package.Length..^".dist-info".Length].TrimStart('-').Split('+')[0].Split('.'))
            .Where(parts => parts.Length >= 2)
            .Select(parts => parts[0] + "." + parts[1])
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

    private static bool ExecutableOnPath(string fileName)
    {
        if (BundledTools.Find(Path.GetFileNameWithoutExtension(fileName)) is not null) return true;
        var paths = string.Join(';', new[]
        {
            Environment.GetEnvironmentVariable("PATH"),
            Environment.GetEnvironmentVariable("PATH", EnvironmentVariableTarget.User),
            Environment.GetEnvironmentVariable("PATH", EnvironmentVariableTarget.Machine)
        }.Where(value => !string.IsNullOrWhiteSpace(value)));
        foreach (var directory in paths.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            try { if (File.Exists(Path.Combine(directory.Trim('"'), fileName))) return true; } catch { }
        }
        return false;
    }
}
