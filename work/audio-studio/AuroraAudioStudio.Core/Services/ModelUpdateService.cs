using System.Buffers;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO.Compression;
using System.Net;
using System.Net.Http.Headers;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using System.Reflection;
using System.Text.RegularExpressions;
using AuroraAudioStudio.Models;

namespace AuroraAudioStudio.Services;

public sealed partial class ModelUpdateService(ModelCatalogService catalog, SettingsService settings,
    HttpClient? downloadClient = null, HttpClient? metadataTransport = null)
{
    private const string ManifestUrl = "https://raw.githubusercontent.com/swy2018/Aurora-Audio-Studio/main/model-manifest.json";
    private static readonly TimeSpan GitHubMetadataCacheTtl = TimeSpan.FromMinutes(5);
    private static readonly ConcurrentDictionary<string, (DateTimeOffset At, string Body)> GitHubMetadataCache = new(StringComparer.OrdinalIgnoreCase);
    private static readonly HttpClient SharedDownloadClient = CreateClient();
    private static readonly HttpClient SharedMetadataClient = CreateMetadataClient();
    private readonly HttpClient client = downloadClient ?? SharedDownloadClient;
    private readonly HttpClient metadataClient = metadataTransport ?? SharedMetadataClient;
    private readonly bool useGitHubMetadataCache = metadataTransport is null;
    internal Func<string, string, CancellationToken, Task<string?>>? GitLsRemoteOverride { get; set; }

    private static bool IsGitHubRateLimit(HttpStatusCode status) => status is HttpStatusCode.Forbidden or HttpStatusCode.TooManyRequests;

    private async Task<(HttpStatusCode Status, string Body)> GetGitHubApiAsync(string url, CancellationToken cancellationToken)
    {
        if (useGitHubMetadataCache && GitHubMetadataCache.TryGetValue(url, out var cached)
            && DateTimeOffset.UtcNow - cached.At < GitHubMetadataCacheTtl)
            return (HttpStatusCode.OK, cached.Body);

        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        if (Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Host.Equals("api.github.com", StringComparison.OrdinalIgnoreCase))
        {
            var rawToken = Environment.GetEnvironmentVariable("GITHUB_TOKEN");
            if (string.IsNullOrWhiteSpace(rawToken)) rawToken = Environment.GetEnvironmentVariable("GH_TOKEN");
            if (!string.IsNullOrWhiteSpace(rawToken)
                && AuthenticationHeaderValue.TryParse("Bearer " + rawToken.Trim(), out var auth))
                request.Headers.Authorization = auth;
        }
        using var response = await metadataClient.SendAsync(request, cancellationToken);
        var body = await response.Content.ReadAsStringAsync(cancellationToken);
        if (response.StatusCode == HttpStatusCode.OK && useGitHubMetadataCache)
            GitHubMetadataCache[url] = (DateTimeOffset.UtcNow, body);
        return (response.StatusCode, body);
    }

    private async Task<string?> RunGitLsRemoteAsync(string repositoryUrl, string arguments, CancellationToken cancellationToken)
    {
        if (GitLsRemoteOverride is not null)
            return await GitLsRemoteOverride(repositoryUrl, arguments, cancellationToken);
        try
        {
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            deadline.CancelAfter(TimeSpan.FromSeconds(30));
            var info = new ProcessStartInfo(BundledTools.Find("git") ?? "git")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            info.ArgumentList.Add("ls-remote");
            var refs = new List<string>();
            foreach (var part in arguments.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                if (part.StartsWith('-')) info.ArgumentList.Add(part);
                else refs.Add(part);
            }
            info.ArgumentList.Add(repositoryUrl);
            foreach (var r in refs) info.ArgumentList.Add(r);
            info.Environment["GIT_TERMINAL_PROMPT"] = "0";
            using var process = new Process { StartInfo = info };
            BackgroundProcess.Start(process);
            var outputTask = process.StandardOutput.ReadToEndAsync();
            var errorTask = process.StandardError.ReadToEndAsync();
            try { await BackgroundProcess.WaitForExitAsync(process, deadline.Token); }
            finally { await Task.WhenAll(outputTask, errorTask).WaitAsync(TimeSpan.FromSeconds(10)); }
            return process.ExitCode == 0 ? await outputTask : null;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
        catch { return null; }
    }

    [GeneratedRegex(@"^\d+(?:\.\d+){1,3}$", RegexOptions.CultureInvariant)]
    private static partial Regex StrictVersionRegex();
    [GeneratedRegex(@"/releases/tag/([^/?#]+)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ReleaseTagPathRegex();
    [GeneratedRegex(@"/releases/?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ReleasesIndexPathRegex();
    [GeneratedRegex(@"^[0-9a-fA-F]{40}$", RegexOptions.CultureInvariant)]
    private static partial Regex Sha1HexRegex();
    [GeneratedRegex(@"^[0-9a-fA-F]{64}$", RegexOptions.CultureInvariant)]
    private static partial Regex Sha256HexRegex();
    [GeneratedRegex(@"<li\b[^>]*>[\s\S]*?</li>", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex HtmlListItemRegex();
    [GeneratedRegex(@"sha256:([0-9a-f]{64})", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Sha256DigestRegex();
    [GeneratedRegex(@"^\s*(torch|torchvision|torchaudio|resemblyzer)(\s|[=<>!~\[]|$)", RegexOptions.CultureInvariant)]
    private static partial Regex SeedVcSkipReqRegex();
    [GeneratedRegex(@"/Purfview/whisper-standalone-win/releases/download/Faster-Whisper-XXL/(?<name>Faster-Whisper-XXL_r(?<version>\d+(?:\.\d+)+)_windows\.7z)[""']", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex WhisperExpandedAssetRegex();
    [GeneratedRegex(@"_r(?<version>\d+(?:\.\d+)+)_windows\.7z$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex WhisperAssetVersionRegex();
    [GeneratedRegex(@"\d+(?:\.\d+)+", RegexOptions.CultureInvariant)]
    private static partial Regex NumericVersionRegex();
    [GeneratedRegex(@"\b(\d+\.\d+\.\d+)\b", RegexOptions.CultureInvariant)]
    private static partial Regex SemVerTripletRegex();

    private static bool TryParseStrictVersion(string? raw, out Version version)
    {
        version = new Version(0, 0);
        var trimmed = (raw ?? "").Trim().TrimStart('v', 'V');
        return StrictVersionRegex().IsMatch(trimmed) && Version.TryParse(trimmed, out version!);
    }

    private async Task<GitHubRepositoryRelease?> ResolveGitHubRepositoryViaGitAsync(string owner, string repository, CancellationToken cancellationToken)
    {
        var repoUrl = $"https://github.com/{owner}/{repository}.git";
        string? formalTag = null;
        bool confirmedNoFormalRelease = false;
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, $"https://github.com/{owner}/{repository}/releases/latest");
            using var resp = await metadataClient.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
            Uri? targetUri = resp.StatusCode is HttpStatusCode.Found or HttpStatusCode.MovedPermanently or HttpStatusCode.RedirectKeepVerb or HttpStatusCode.TemporaryRedirect
                ? resp.Headers.Location
                : resp.IsSuccessStatusCode ? resp.RequestMessage?.RequestUri : null;
            if (targetUri is not null)
            {
                var path = targetUri.IsAbsoluteUri ? targetUri.AbsolutePath : targetUri.OriginalString;
                var tagMatch = ReleaseTagPathRegex().Match(path);
                if (tagMatch.Success)
                    formalTag = Uri.UnescapeDataString(tagMatch.Groups[1].Value);
                else if (ReleasesIndexPathRegex().IsMatch(path))
                    confirmedNoFormalRelease = true;
            }
        }
        catch (OperationCanceledException) { throw; }
        catch { return null; }

        if (!string.IsNullOrWhiteSpace(formalTag))
        {
            var commit = await ResolveGitTagCommitViaLsRemoteAsync(owner, repository, formalTag, cancellationToken);
            if (string.IsNullOrWhiteSpace(commit)) return null;
            return new(owner, repository, formalTag, "", commit, "");
        }

        if (!confirmedNoFormalRelease) return null;

        var headOutput = await RunGitLsRemoteAsync(repoUrl, "--symref HEAD", cancellationToken);
        if (!string.IsNullOrWhiteSpace(headOutput))
        {
            var branch = "main";
            var commit = "";
            foreach (var rawLine in headOutput.Split('\n', StringSplitOptions.RemoveEmptyEntries))
            {
                var line = rawLine.Trim();
                if (line.StartsWith("ref: refs/heads/", StringComparison.Ordinal))
                {
                    var tab = line.IndexOf('\t');
                    if (tab > "ref: refs/heads/".Length)
                        branch = line["ref: refs/heads/".Length..tab].Trim();
                }
                else
                {
                    var parts = line.Split('\t', 2);
                    if (parts.Length == 2 && parts[1].Trim() == "HEAD" && Sha1HexRegex().IsMatch(parts[0].Trim()))
                        commit = parts[0].Trim().ToLowerInvariant();
                }
            }
            if (commit.Length == 40)
                return new(owner, repository, "", branch, commit, "");
        }
        return null;
    }

    private static bool IsSafeGitRefName(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return false;
        if (value.StartsWith('-') || value.Contains("..", StringComparison.Ordinal) || value.Contains('\\') || value.Contains(':')) return false;
        foreach (var ch in value)
            if (char.IsWhiteSpace(ch) || char.IsControl(ch)) return false;
        return true;
    }

    private static string SafeFileToken(string raw)
    {
        var chars = raw.Select(c => char.IsLetterOrDigit(c) || c is '.' or '-' or '_' ? c : '_').ToArray();
        var cleaned = new string(chars).Trim('.', '_');
        return string.IsNullOrWhiteSpace(cleaned) ? "latest" : cleaned;
    }

    private async Task<string?> ResolveGitTagCommitViaLsRemoteAsync(string owner, string repository, string tag, CancellationToken cancellationToken)
    {
        if (!IsSafeGitRefName(tag)) return null;
        var output = await RunGitLsRemoteAsync($"https://github.com/{owner}/{repository}.git", $"--tags refs/tags/{tag} refs/tags/{tag}^{{}}", cancellationToken);
        if (string.IsNullOrWhiteSpace(output)) return null;
        string? direct = null;
        string? deref = null;
        var exactRef = "refs/tags/" + tag;
        var derefRef = exactRef + "^{}";
        foreach (var rawLine in output.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var parts = rawLine.Trim().Split('\t', 2);
            if (parts.Length != 2) continue;
            var sha = parts[0].Trim();
            if (!Sha1HexRegex().IsMatch(sha)) continue;
            var refName = parts[1].Trim();
            if (refName.Equals(derefRef, StringComparison.Ordinal)) deref = sha.ToLowerInvariant();
            else if (refName.Equals(exactRef, StringComparison.Ordinal)) direct = sha.ToLowerInvariant();
        }
        return deref ?? direct;
    }

    private async Task<(bool Found, string? Sha256)> TryResolveExpandedAssetAsync(string owner, string repository, string tag, string exactAssetName, CancellationToken cancellationToken)
    {
        var html = await metadataClient.GetStringAsync(
            $"https://github.com/{owner}/{repository}/releases/expanded_assets/{Uri.EscapeDataString(tag)}",
            cancellationToken);
        var escapedName = Regex.Escape(Uri.EscapeDataString(exactAssetName));
        var rawName = Regex.Escape(exactAssetName);
        foreach (Match li in HtmlListItemRegex().Matches(html))
        {
            if (!Regex.IsMatch(li.Value, $@"/releases/download/[^""'\s]+/(?:{escapedName}|{rawName})[""']", RegexOptions.IgnoreCase))
                continue;
            var digestMatch = Sha256DigestRegex().Match(li.Value);
            return (true, digestMatch.Success ? digestMatch.Groups[1].Value.ToLowerInvariant() : null);
        }
        return (false, null);
    }

    private async Task<string?> ResolveGitHeadViaLsRemoteAsync(string owner, string repository, CancellationToken cancellationToken)
    {
        var output = await RunGitLsRemoteAsync($"https://github.com/{owner}/{repository}.git", "HEAD", cancellationToken);
        if (string.IsNullOrWhiteSpace(output)) return null;
        foreach (var rawLine in output.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var parts = rawLine.Trim().Split('\t', 2);
            if (parts.Length == 2 && Sha1HexRegex().IsMatch(parts[0].Trim()))
                return parts[0].Trim().ToLowerInvariant();
        }
        return null;
    }
    public string? FindRunningProcess(ModelDefinition model)
    {
        var root = Path.Combine(settings.Current.LocalAiRoot, model.RelativeRoot);
        var runtime = model.Id.StartsWith("qwen3-tts-") ? Path.Combine(settings.Current.LocalAiRoot, "Qwen3-TTS", "Python312")
            : model.Id.StartsWith("whisper-") ? Path.Combine(settings.Current.LocalAiRoot, "Faster-Whisper-XXL")
            : model.Id == "roformer-vocals" ? Path.Combine(settings.Current.LocalAiRoot, "AudioTools", "roformer-env")
            : model.Id == "piano" ? Path.Combine(settings.Current.LocalAiRoot, "AudioTools", "piano-env")
            : model.Id == "minimax-music3" ? Path.Combine(settings.Current.LocalAiRoot, "AudioTools", "minimax-music3-env")
            : model.Id == "indextts-2-5" ? Path.Combine(settings.Current.LocalAiRoot, "AudioTools", "indextts-env")
            : model.Id is "qwen3-asr-06b" or "qwen3-asr-17b" ? Path.Combine(settings.Current.LocalAiRoot, "AudioTools", "qwen3-asr-env")
            : model.Id is "ace-step" or "seed-vc" ? Path.Combine(root, ".venv") : root;
        return RunningProcessGuard.FindInRoot(root)
            ?? RunningProcessGuard.FindInRoot(RuntimeEnvironment.Resolve(runtime))
            ?? (model.Id == "indextts-2-5" ? RunningProcessGuard.FindInRoot(Path.Combine(settings.Current.LocalAiRoot, "AudioTools", "indextts-app")) : null);
    }

    public async Task<OperationResult> CheckAsync(ModelDefinition model, CancellationToken cancellationToken = default)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(TimeSpan.FromSeconds(45));
        try
        {
            var result = await CheckCoreAsync(model, deadline.Token);
            deadline.Token.ThrowIfCancellationRequested();
            return result;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
        catch (OperationCanceledException) { return new(false, "检查超时，请检查网络后重试。", "timeout"); }
        catch (Exception ex) { return new(false, "检查未完成：" + ex.Message, "failed"); }
    }

    private async Task<OperationResult> CheckCoreAsync(ModelDefinition model, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var root = ResolveExistingModelRoot(model, Path.Combine(settings.Current.LocalAiRoot, model.RelativeRoot));
        if (!catalog.IsInstalled(model)) return new(false, "尚未安装或运行环境不完整", "not-installed");
        if (PackageSourceRepository(model.Id) is not null)
            return await CheckPackageSourceAsync(model, root, cancellationToken);
        if (model.UpdateKind.Equals("fixed-file", StringComparison.OrdinalIgnoreCase))
            return await CheckFixedFileAsync(model, root, cancellationToken);
        if (model.UpdateKind.Equals("roformer-registry", StringComparison.OrdinalIgnoreCase))
            return new(true, "已安装；模型校验由 BS-RoFormer 官方注册表管理", "current");
        if (model.UpdateKind.Equals("ace-music-flash", StringComparison.OrdinalIgnoreCase))
            return await CheckAceMusicFlashAsync(model, root, cancellationToken);
        if (model.UpdateKind.Equals("github-release", StringComparison.OrdinalIgnoreCase))
            return await CheckGitHubReleaseAsync(model, root, cancellationToken);
        if (model.UpdateKind.Equals("github-release-git", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(model.Repository))
            return await CheckGitHubRepositoryReleaseAsync(model, root, cancellationToken);
        if ((model.UpdateKind.Equals("huggingface", StringComparison.OrdinalIgnoreCase)
                || model.UpdateKind.Equals("minimax-music3", StringComparison.OrdinalIgnoreCase)
                || model.UpdateKind.Equals("indextts-2-5", StringComparison.OrdinalIgnoreCase))
            && !string.IsNullOrWhiteSpace(model.Repository))
        {
            var remoteVersion = await GetHuggingFaceVersionAsync(model.Repository, cancellationToken);
            if (remoteVersion is null) return new(false, "暂时无法连接 Hugging Face");
            var localRevision = ReadModelRevision(root);
            var weightsCurrent = localRevision.Equals(remoteVersion.Revision, StringComparison.OrdinalIgnoreCase);
            if (model.UpdateKind.Equals("indextts-2-5", StringComparison.OrdinalIgnoreCase))
            {
                var appRoot = Path.Combine(settings.Current.LocalAiRoot, "AudioTools", "indextts-app");
                var appRelease = await GetGitHubRepositoryReleaseAsync("https://github.com/index-tts/index-tts.git", cancellationToken);
                if (appRelease is null) return new(false, "暂时无法检查 IndexTTS-2.5 推理代码版本。", "failed");
                var targetAppCommit = await ResolveGitHubReleaseCommitAsync(appRelease, cancellationToken);
                if (string.IsNullOrWhiteSpace(targetAppCommit))
                    return new(false, "暂时无法验证 IndexTTS-2.5 推理代码修订。", "failed");
                var localAppRev = ReadModelRevision(appRoot);
                var appCurrent = !string.IsNullOrWhiteSpace(localAppRev) && localAppRev.Equals(targetAppCommit, StringComparison.OrdinalIgnoreCase);
                if (!appCurrent)
                {
                    var label = !string.IsNullOrWhiteSpace(appRelease.Tag) ? appRelease.Tag : appRelease.DateVersion;
                    return new(true, $"发现新版本 {label}", "available");
                }
            }
            return new(true, weightsCurrent ? $"已是最新日期版 {remoteVersion.DateVersion}" : $"发现日期版 {remoteVersion.DateVersion}",
                weightsCurrent ? "current" : "available");
        }
        var entry = await FindManifestEntryAsync(model.Id, cancellationToken);
        if (entry is not null)
        {
            var localVersion = ReadInstalledVersion(model.Id);
            return new(true, localVersion == entry.Version ? "已是最新版本" : $"发现新版本 {entry.Version}", localVersion == entry.Version ? "current" : "available");
        }
        if (model.UpdateKind.Equals("uv-package", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(model.Repository))
            return await CheckPyPiPackageAsync(model, root, cancellationToken);
        if (model.UpdateKind.StartsWith("git", StringComparison.OrdinalIgnoreCase) && Directory.Exists(Path.Combine(root, ".git")))
        {
            var fetch = await RunGitAsync(root, ["fetch", "--quiet", "origin"], cancellationToken);
            if (!fetch.Success) return fetch;
            var local = await RunGitAsync(root, ["rev-parse", "HEAD"], cancellationToken);
            var remote = await RunGitAsync(root, ["rev-parse", "@{u}"], cancellationToken);
            if (!local.Success || !remote.Success) return new(false, "暂时无法比较版本");
            return new(true, local.Path == remote.Path ? "已是最新版本" : "发现新版本", local.Path == remote.Path ? "current" : "available");
        }
        return new(false, model.UpdateKind switch
        {
            "python-tool" => "此固定运行组件随 Aurora 安装程序升级",
            "github-release" => "此独立程序需使用上游安装包升级",
            "direct" => "此固定模型需随 Aurora 安装程序升级",
            _ => "此组件暂不支持自动升级"
        }, "manual");
    }

    public async Task<OperationResult> UpdateAsync(ModelDefinition model, IProgress<ModelInstallProgress>? progress = null, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Directory.CreateDirectory(settings.LogsRoot);
        var logPath = Path.Combine(settings.LogsRoot, $"model-maintenance-{DateTime.UtcNow:yyyyMMdd-HHmmss}-{Guid.NewGuid():N}.log");
        using var log = TextWriter.Synchronized(new StreamWriter(logPath) { AutoFlush = true });
        var localization = new LocalizationService(settings);
        log.WriteLine($"[Aurora] {DateTimeOffset.Now:O} {localization.Format("logMaintenanceStarting", model.Name)} ({model.Id})");
        log.WriteLine($"[Aurora] {localization.Get("logEngineOutput")}");
        using var recorded = new OperationProgress<ModelInstallProgress>(value =>
        {
            var stage = localization.Translate(value.Stage);
            if (!string.IsNullOrWhiteSpace(stage)) log.WriteLine($"[Aurora] {DateTimeOffset.Now:O} {stage}");
            if (value.LogLine is not null) log.WriteLine(value.LogLine);
            progress?.Report(value with { Stage = stage });
        }, action => action(), cancellationToken);
        try
        {
            var result = await UpdateCoreAsync(model, recorded, cancellationToken);
            var message = localization.Translate(result.Message);
            log.WriteLine($"[Aurora] {DateTimeOffset.Now:O} {localization.Get(result.Success ? "logOperationComplete" : "logOperationFailed")} {message}");
            return result with { Message = message };
        }
        catch (OperationCanceledException ex) when (!cancellationToken.IsCancellationRequested)
        {
            log.WriteLine($"[Aurora] {localization.Get("logOperationFailed")}");
            log.WriteLine(ex.ToString());
            return new(false, localization.Translate("安装请求超时，请检查网络后重试；详情见维护日志。"), "timeout");
        }
        catch (OperationCanceledException)
        {
            log.WriteLine($"[Aurora] {DateTimeOffset.Now:O} {localization.Get("logTaskCanceled")}");
            throw;
        }
        catch (Exception ex) { log.WriteLine($"[Aurora] {localization.Get("logOperationFailed")}"); log.WriteLine(ex.ToString()); throw; }
    }

    private async Task<OperationResult> UpdateCoreAsync(ModelDefinition model, IProgress<ModelInstallProgress>? progress, CancellationToken cancellationToken)
    {
        if (FindRunningProcess(model) is { } running) return new(false, $"{running} 正在使用此模型，请保存工作并结束引擎后再更新。", "available");
        if (model.IsRunnable)
        {
            var audio = await EnsureFfmpegAsync(progress, cancellationToken);
            if (!audio.Success) return audio;
        }
        var root = Path.Combine(settings.Current.LocalAiRoot, model.RelativeRoot);
        var migration = MigrateLegacyWhisperRoot(model, root);
        if (!migration.Success) return migration;
        root = migration.Path ?? root;
        if (model.UpdateKind.Equals("ace-music-flash", StringComparison.OrdinalIgnoreCase))
            return await InstallAceMusicFlashAsync(model, root, progress, cancellationToken);
        if (model.UpdateKind.Equals("minimax-music3", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(model.Repository))
            return await InstallMiniMaxMusic3Async(model, root, progress, cancellationToken);
        if (model.UpdateKind.Equals("indextts-2-5", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(model.Repository))
            return await InstallIndexTtsAsync(model, root, progress, cancellationToken);
        if (model.UpdateKind.Equals("huggingface", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(model.Repository))
            return await UpdateHuggingFaceAsync(model, root, progress, cancellationToken);
        if (model.UpdateKind.Equals("uv-package", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(model.Repository))
            return await InstallUvPackageAsync(model, root, progress, cancellationToken);
        if (model.UpdateKind.Equals("fixed-file", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(model.Repository))
            return await InstallFixedFileAsync(model, root, progress, cancellationToken);
        if (model.UpdateKind.Equals("roformer-registry", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(model.Repository))
            return await InstallRoformerRegistryModelAsync(model, root, progress, cancellationToken);
        if (model.UpdateKind.Equals("github-release", StringComparison.OrdinalIgnoreCase))
            return await InstallGitHubReleaseAsync(model, root, progress, cancellationToken);
        if (model.UpdateKind.Equals("github-release-git", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(model.Repository))
            return await InstallGitHubRepositoryReleaseAsync(model, root, progress, cancellationToken);
        var entry = await FindManifestEntryAsync(model.Id, cancellationToken);
        if (entry is not null) return await InstallManifestEntryAsync(model, entry, root, progress, cancellationToken);
        if (!catalog.IsInstalled(model)) return new(false, "此引擎需要通过 Aurora 安装程序添加运行环境。");
        if (model.UpdateKind.StartsWith("git", StringComparison.OrdinalIgnoreCase) && Directory.Exists(Path.Combine(root, ".git")))
            return await RunGitAsync(root, ["pull", "--ff-only"], cancellationToken);
        return new(false, "当前没有可安装的新版本。");
    }

    private const string PianoCheckpointSha256 = "C3FA9730725BF4A762F1C14BC80CD5986EACDA01B026F5A4A2525CD607876141";

    private async Task<OperationResult> CheckFixedFileAsync(ModelDefinition model, string root, CancellationToken cancellationToken)
    {
        var path = Path.Combine(root, model.Marker);
        try
        {
            await using var stream = File.OpenRead(path);
            var actual = Convert.ToHexString(await SHA256.HashDataAsync(stream, cancellationToken));
            return actual.Equals(PianoCheckpointSha256, StringComparison.OrdinalIgnoreCase)
                ? new(true, "已是上游固定版本，校验通过", "current")
                : new(true, "文件校验异常，可自动修复", "available");
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex) { return new(false, $"无法校验固定模型：{ex.Message}", "available"); }
    }

    private async Task<OperationResult> InstallFixedFileAsync(ModelDefinition model, string root, IProgress<ModelInstallProgress>? progress, CancellationToken cancellationToken)
    {
        if (model.Id == "piano")
        {
            var environment = new ModelDefinition("piano-runtime", "ByteDance Piano runtime", "transcription", @"AudioTools\piano-env", @"Scripts\python.exe", "PyPI", "uv-package", "piano-transcription-inference");
            var runtime = await InstallUvPackageAsync(environment, Path.Combine(settings.Current.LocalAiRoot, environment.RelativeRoot), progress, cancellationToken);
            if (!runtime.Success) return runtime;
        }
        ModelInstallTransaction.Prepare(root, model.Id + ":" + PianoCheckpointSha256);
        var staging = ModelInstallTransaction.StagingPath(root);
        var destination = Path.Combine(staging, model.Marker);
        Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
        await DownloadFileAsync(model.Repository!, destination, progress, cancellationToken);
        progress?.Report(new(null, "正在校验官方模型文件"));
        await using (var stream = File.OpenRead(destination))
        {
            var actual = Convert.ToHexString(await SHA256.HashDataAsync(stream, cancellationToken));
            if (!actual.Equals(PianoCheckpointSha256, StringComparison.OrdinalIgnoreCase))
                return new(false, "官方模型文件校验失败，正式模型目录未被修改。");
        }
        ModelInstallTransaction.Commit(root);
        WriteInstalledVersion(model.Id, "Zenodo 4034264");
        return new(true, $"{model.Name} 已安装并通过 SHA-256 校验", "current");
    }

    private async Task<OperationResult> InstallRoformerRegistryModelAsync(ModelDefinition model, string root, IProgress<ModelInstallProgress>? progress, CancellationToken cancellationToken)
    {
        var downloader = Path.Combine(RuntimeEnvironment.Resolve(Path.Combine(settings.Current.LocalAiRoot, "AudioTools", "roformer-env")), "Scripts", "bs-roformer-download.exe");
        if (!File.Exists(downloader))
        {
            var environment = catalog.Find("roformer")!;
            var runtime = await InstallUvPackageAsync(environment, Path.Combine(settings.Current.LocalAiRoot, environment.RelativeRoot), progress, cancellationToken, false);
            if (!runtime.Success) return runtime;
            downloader = Path.Combine(RuntimeEnvironment.Resolve(Path.Combine(settings.Current.LocalAiRoot, "AudioTools", "roformer-env")), "Scripts", "bs-roformer-download.exe");
        }
        var modelsRoot = Path.GetDirectoryName(root)!;
        var info = new ProcessStartInfo(downloader) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var value in new[] { "--output-dir", modelsRoot, "--model", model.Repository! }) info.ArgumentList.Add(value);
        progress?.Report(new(null, $"正在从 BS-RoFormer 官方注册表下载 {model.Name}"));
        var result = await RunProcessAsync(info, cancellationToken, progress);
        if (result.ExitCode != 0) return new(false, string.IsNullOrWhiteSpace(result.Error) ? "分轨模型下载失败。" : result.Error);
        if (!catalog.IsInstalled(model)) return new(false, "下载已结束，但模型校验未通过。");
        WriteInstalledVersion(model.Id, "registry");
        return new(true, $"{model.Name} 已安装并通过上游校验", "current");
    }

    private sealed record GitHubReleaseAsset(string Version, string Name, string Url, long Size, string? Digest, string PackageKind);
    private sealed record GitHubRepositoryRelease(string Owner, string Repository, string Tag, string Branch, string Commit, string DateVersion);

    private async Task<OperationResult> CheckGitHubRepositoryReleaseAsync(ModelDefinition model, string root, CancellationToken cancellationToken)
    {
        var release = await GetGitHubRepositoryReleaseAsync(model.Repository!, cancellationToken);
        if (release is null) return new(false, "暂时无法读取 GitHub 上游版本");
        var local = await RunGitAsync(root, ["rev-parse", "HEAD"], cancellationToken);
        if (!local.Success || string.IsNullOrWhiteSpace(local.Path)) return new(false, $"暂时无法读取已安装的 {model.Name} 版本");
        if (string.IsNullOrWhiteSpace(release.Tag))
        {
            var current = local.Path.Equals(release.Commit, StringComparison.OrdinalIgnoreCase);
            var label = string.IsNullOrWhiteSpace(release.DateVersion)
                ? $"提交 {release.Commit[..Math.Min(8, release.Commit.Length)]}"
                : $"日期版 {release.DateVersion}";
            return new(true, current ? $"已是最新{label}" : $"发现{label}", current ? "current" : "available");
        }
        if (release.Commit.Length == 40 && local.Path.Equals(release.Commit, StringComparison.OrdinalIgnoreCase))
            return new(true, $"已是最新正式版 {release.Tag}", "current");
        try
        {
            var compareUrl = $"https://api.github.com/repos/{release.Owner}/{release.Repository}/compare/{local.Path}...{Uri.EscapeDataString(release.Tag)}";
            var (statusCode, body) = await GetGitHubApiAsync(compareUrl, cancellationToken);
            if (IsGitHubRateLimit(statusCode))
            {
                if (release.Commit.Length == 40 && Directory.Exists(Path.Combine(root, ".git")))
                {
                    var ancestor = await RunGitAsync(root, ["merge-base", "--is-ancestor", release.Commit, local.Path], cancellationToken);
                    if (ancestor.Success)
                        return new(true, $"已是最新正式版 {release.Tag}", "current");
                }
                var localTag = File.Exists(Path.Combine(root, ".aurora-version"))
                    ? File.ReadAllText(Path.Combine(root, ".aurora-version")).Trim()
                    : "";
                if (TryParseStrictVersion(localTag, out var localVer) && TryParseStrictVersion(release.Tag, out var remoteVer) && localVer != remoteVer)
                {
                    var newerAvailable = localVer < remoteVer;
                    return new(true, newerAvailable ? $"发现正式版 {release.Tag}" : $"已是最新正式版 {release.Tag}", newerAvailable ? "available" : "current");
                }
                return new(false, $"暂时无法比较 {model.Name} 正式版", "unverified");
            }
            if (statusCode != HttpStatusCode.OK)
                return new(false, $"暂时无法比较 {model.Name} 正式版");
            using var document = JsonDocument.Parse(body);
            var status = document.RootElement.GetProperty("status").GetString();
            var available = status is "ahead" or "diverged";
            return new(true, available ? $"发现正式版 {release.Tag}" : $"已是最新正式版 {release.Tag}", available ? "available" : "current");
        }
        catch (OperationCanceledException) { throw; }
        catch { return new(false, $"暂时无法比较 {model.Name} 正式版"); }
    }

    private async Task<OperationResult> InstallGitHubRepositoryReleaseAsync(ModelDefinition model, string root, IProgress<ModelInstallProgress>? progress, CancellationToken cancellationToken)
    {
        var release = await GetGitHubRepositoryReleaseAsync(model.Repository!, cancellationToken);
        if (release is null) return new(false, "暂时无法读取 GitHub 上游版本");
        if (Directory.Exists(Path.Combine(root, ".git")))
        {
            var dirty = await RunGitAsync(root, ["status", "--porcelain", "--untracked-files=no"], cancellationToken);
            if (!dirty.Success) return dirty;
            if (!string.IsNullOrWhiteSpace(dirty.Path)) return new(false, $"{model.Name} 存在本地代码修改，为避免覆盖，已停止更新。", "available");
        }

        progress?.Report(new(null, new LocalizationService(settings).Format("maintenanceCode", model.Name)));
        ModelInstallTransaction.Prepare(root, model.Id + ":" + release.Tag + release.Commit);
        var staging = ModelInstallTransaction.StagingPath(root);
        if (!Directory.Exists(Path.Combine(staging, ".git")))
        {
            // Prepare's identity file makes the staging folder nonempty; initialize and fetch explicitly.
            var init = await RunGitAsync(staging, ["init", "--quiet"], cancellationToken);
            if (!init.Success) return init;
            var remote = await RunGitAsync(staging, ["remote", "add", "origin", "--", model.Repository!], cancellationToken);
            if (!remote.Success) return remote;
        }
        OperationResult checkout;
        if (!string.IsNullOrWhiteSpace(release.Tag))
        {
            if (!IsSafeGitRefName(release.Tag))
                return new(false, $"{model.Name} 上游正式版标签名无效，已停止安装。");
            var expectedCommit = release.Commit;
            if (!Sha1HexRegex().IsMatch(expectedCommit))
            {
                var commitUrl = $"https://api.github.com/repos/{release.Owner}/{release.Repository}/commits/{Uri.EscapeDataString(release.Tag)}";
                var (commitStatus, commitBody) = await GetGitHubApiAsync(commitUrl, cancellationToken);
                if (commitStatus == HttpStatusCode.OK)
                {
                    using var commitDoc = JsonDocument.Parse(commitBody);
                    expectedCommit = commitDoc.RootElement.GetProperty("sha").GetString() ?? "";
                }
                else if (IsGitHubRateLimit(commitStatus))
                {
                    expectedCommit = await ResolveGitTagCommitViaLsRemoteAsync(release.Owner, release.Repository, release.Tag, cancellationToken) ?? "";
                }
            }
            if (!Sha1HexRegex().IsMatch(expectedCommit))
                return new(false, $"暂时无法验证 {model.Name} 正式版标签修订，已停止安装。");
            var tagRef = $"refs/tags/{release.Tag}";
            var fetch = await RunGitAsync(staging, ["fetch", "--quiet", "--force", "origin", "--", $"{tagRef}:{tagRef}"], cancellationToken, TimeSpan.FromMinutes(5));
            if (!fetch.Success) return fetch;
            checkout = await RunGitAsync(staging, ["checkout", "--detach", tagRef, "--"], cancellationToken, TimeSpan.FromMinutes(5));
            if (checkout.Success)
            {
                var headCheck = await RunGitAsync(staging, ["rev-parse", "HEAD"], cancellationToken);
                if (!headCheck.Success || !string.Equals(headCheck.Path, expectedCommit, StringComparison.OrdinalIgnoreCase))
                    return new(false, $"{model.Name} 上游标签修订与校验值不一致，已停止安装。");
                release = release with { Commit = expectedCommit.ToLowerInvariant() };
            }
        }
        else
        {
            if (!IsSafeGitRefName(release.Branch) || !Sha1HexRegex().IsMatch(release.Commit))
                return new(false, $"{model.Name} 上游分支或提交修订无效，已停止安装。");
            var fetch = await RunGitAsync(staging, ["fetch", "--quiet", "--force", "origin", "--", $"refs/heads/{release.Branch}"], cancellationToken, TimeSpan.FromMinutes(5));
            if (!fetch.Success) return fetch;
            checkout = await RunGitAsync(staging, ["checkout", "--detach", release.Commit, "--"], cancellationToken, TimeSpan.FromMinutes(5));
        }
        if (!checkout.Success) return checkout;

        var provision = await ProvisionGitRepositoryAsync(model, staging, progress, cancellationToken);
        if (!provision.Success) return provision;
        cancellationToken.ThrowIfCancellationRequested();
        var version = !string.IsNullOrWhiteSpace(release.Tag)
            ? release.Tag
            : !string.IsNullOrWhiteSpace(release.DateVersion)
                ? release.DateVersion
                : release.Commit[..Math.Min(8, release.Commit.Length)];
        var kindLabel = !string.IsNullOrWhiteSpace(release.Tag) ? "正式版"
            : !string.IsNullOrWhiteSpace(release.DateVersion) ? "日期版" : "提交";
        File.WriteAllText(Path.Combine(staging, ".aurora-revision"), string.IsNullOrWhiteSpace(release.Commit) ? release.Tag : release.Commit);
        File.WriteAllText(Path.Combine(staging, ".aurora-version"), version);
        ModelInstallTransaction.Commit(root);
        try
        {
            var finalProbe = await ProbeGitRuntimeAsync(model, root, cancellationToken);
            if (!finalProbe.Success)
            {
                ModelInstallTransaction.RestorePrevious(root);
                return finalProbe;
            }
        }
        catch
        {
            try { ModelInstallTransaction.RestorePrevious(root); } catch { }
            throw;
        }
        WriteInstalledVersion(model.Id, version);
        return new(true, $"{model.Name} 已安装并配置至 {kindLabel} {version}", "current");
    }

    private async Task<OperationResult> ProvisionGitRepositoryAsync(ModelDefinition model, string root, IProgress<ModelInstallProgress>? progress, CancellationToken cancellationToken)
    {
        var uv = await EnsureUvExecutableAsync(progress, cancellationToken);
        if (uv is null) return new(false, "无法安装或找到模型部署组件 uv。");
        if (model.Id.Equals("ace-step", StringComparison.OrdinalIgnoreCase))
        {
            progress?.Report(new(null, "正在配置 ACE-Step 隔离运行环境"));
            var sync = CreateInstaller(uv);
            var runtimeRoot = ExistingOrNewGitRuntime(root);
            foreach (var value in new[] { "sync", "--project", root, "--no-editable" }) sync.ArgumentList.Add(value);
            sync.Environment["UV_PROJECT_ENVIRONMENT"] = runtimeRoot;
            var syncResult = await RunProcessAsync(sync, cancellationToken, progress);
            if (syncResult.ExitCode != 0) return new(false, string.IsNullOrWhiteSpace(syncResult.Error) ? "ACE-Step 运行环境配置失败。" : syncResult.Error);
            RuntimeEnvironment.Activate(Path.Combine(root, ".venv"), runtimeRoot);
            var downloader = Path.Combine(runtimeRoot, "Scripts", "acestep-download.exe");
            if (!File.Exists(downloader)) return new(false, "ACE-Step 官方模型下载器未生成，正式目录未被修改。");
            var baseDownload = AceDownloadCommand(downloader, root, false);
            progress?.Report(new(null, "正在下载 ACE-Step 基础权重"));
            var baseResult = await RunProcessAsync(baseDownload, cancellationToken, progress);
            if (baseResult.ExitCode != 0) return new(false, string.IsNullOrWhiteSpace(baseResult.Error) ? "ACE-Step 基础权重下载失败。" : baseResult.Error);

            var download = AceDownloadCommand(downloader, root, true);
            progress?.Report(new(null, "正在下载 ACE-Step 1.5 XL Turbo 官方权重"));
            var downloadResult = await RunProcessAsync(download, cancellationToken, progress);
            if (downloadResult.ExitCode != 0) return new(false, string.IsNullOrWhiteSpace(downloadResult.Error) ? "ACE-Step 官方权重下载失败。" : downloadResult.Error);
            return await ProbeGitRuntimeAsync(model, root, cancellationToken);
        }

        if (model.Id.Equals("seed-vc", StringComparison.OrdinalIgnoreCase))
        {
            progress?.Report(new(null, "正在配置 Seed-VC Python 3.10 隔离环境"));
            var runtimeRoot = ExistingOrNewGitRuntime(root);
            var python = Path.Combine(runtimeRoot, "Scripts", "python.exe");
            var create = CreateInstaller(uv);
            foreach (var value in new[] { "venv", "--python", "3.10", runtimeRoot }) create.ArgumentList.Add(value);
            if (!File.Exists(python))
            {
                var createResult = await RunProcessAsync(create, cancellationToken, progress);
                if (createResult.ExitCode != 0) return new(false, string.IsNullOrWhiteSpace(createResult.Error) ? "Seed-VC 隔离环境创建失败。" : createResult.Error);
            }
            RuntimeEnvironment.Activate(Path.Combine(root, ".venv"), runtimeRoot);
            File.Copy(Path.Combine(AppContext.BaseDirectory, "Tools", "seed_vc_entry.py"), Path.Combine(root, "app_svc_local.py"), true);
            // Upstream mixes nightly switches and an older CPU/GPU trio. Aurora owns the
            // tested Windows CUDA trio. Resemblyzer is used only by upstream eval.py;
            // it pulls the obsolete pre-Python-3.5 typing backport, not needed by app_svc.
            var requirements = Path.Combine(root, ".aurora-seed-requirements.txt");
            File.WriteAllLines(requirements, File.ReadLines(Path.Combine(root, "requirements.txt")).Where(line => !SeedVcSkipReqRegex().IsMatch(line)));
            var install = new ProcessStartInfo(uv) { WorkingDirectory = root, UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
            // Resolve Gradio/Pillow/NumPy and CUDA together; a later --upgrade torch
            // silently upgraded Pillow beyond Gradio's supported range.
            foreach (var value in new[] { "pip", "install", "--python", python, "-r", requirements, "torch==2.8.0+cu128", "torchaudio==2.8.0+cu128", "torchvision==0.23.0+cu128", "--extra-index-url", "https://download.pytorch.org/whl/cu128" }) install.ArgumentList.Add(value);
            var installResult = await RunProcessAsync(install, cancellationToken, progress);
            if (installResult.ExitCode != 0) return new(false, string.IsNullOrWhiteSpace(installResult.Error) ? "Seed-VC 依赖安装失败。" : installResult.Error);
            var dependencyCheck = CreateInstaller(uv);
            foreach (var value in new[] { "pip", "check", "--python", python }) dependencyCheck.ArgumentList.Add(value);
            var checkedDependencies = await RunProcessAsync(dependencyCheck, cancellationToken, progress);
            if (checkedDependencies.ExitCode != 0) return new(false, "Seed-VC 依赖检查失败：" + checkedDependencies.Error);
            await FreezeRuntimeAsync(uv, python, runtimeRoot, cancellationToken);
            var bootstrap = await EnsureHuggingFaceBootstrapAsync(progress, cancellationToken);
            if (!bootstrap.Success || string.IsNullOrWhiteSpace(bootstrap.Path)) return bootstrap;
            var manual = Path.Combine(root, "checkpoints", "manual");
            Directory.CreateDirectory(manual);
            var weights = HubDownloadCommand(bootstrap.Path, "Plachta/Seed-VC", manual,
                files: ["DiT_seed_v2_uvit_whisper_base_f0_44k_bigvgan_pruned_ft_ema_v2.pth", "config_dit_mel_seed_uvit_whisper_base_f0_44k.yml"]);
            progress?.Report(new(null, "正在下载 Seed-VC 官方权重与配置"));
            var weightResult = await RunProcessAsync(weights, cancellationToken, progress);
            if (weightResult.ExitCode != 0) return new(false, string.IsNullOrWhiteSpace(weightResult.Error) ? "Seed-VC 官方权重下载失败。" : weightResult.Error);

            var checkpoints = Path.Combine(root, "checkpoints");
            foreach (var dependency in new[]
            {
                (Repository: "funasr/campplus", CacheRoot: checkpoints, Files: new[] { "campplus_cn_common.bin" }, Label: "CAMPPlus 声纹模型"),
                (Repository: "lj1995/VoiceConversionWebUI", CacheRoot: checkpoints, Files: new[] { "rmvpe.pt" }, Label: "RMVPE 音高模型"),
                (Repository: "nvidia/bigvgan_v2_44khz_128band_512x", CacheRoot: Path.Combine(checkpoints, "hf_cache"), Files: new[] { "bigvgan_generator.pt", "config.json" }, Label: "BigVGAN 声码器"),
                (Repository: "openai/whisper-small", CacheRoot: Path.Combine(checkpoints, "hf_cache"), Files: new[] { "model.safetensors", "config.json", "preprocessor_config.json" }, Label: "Whisper 编码器")
            })
            {
                var dependencyInfo = HubDownloadCommand(bootstrap.Path, dependency.Repository, files: dependency.Files);
                dependencyInfo.ArgumentList.Add("--cache-dir");
                dependencyInfo.ArgumentList.Add(dependency.CacheRoot);
                dependencyInfo.Environment["HF_HUB_DISABLE_XET"] = "1";
                dependencyInfo.Environment["HF_HUB_DOWNLOAD_TIMEOUT"] = "300";
                progress?.Report(new(null, $"正在下载 Seed-VC {dependency.Label}"));
                var dependencyResult = await RunProcessAsync(dependencyInfo, cancellationToken, progress);
                if (dependencyResult.ExitCode != 0) return new(false, string.IsNullOrWhiteSpace(dependencyResult.Error) ? $"Seed-VC {dependency.Label}下载失败。" : dependencyResult.Error);
            }
            return await ProbeGitRuntimeAsync(model, root, cancellationToken);
        }
        return File.Exists(Path.Combine(root, model.Marker)) ? new(true, "组件已配置", "current") : new(false, "组件完整性检查失败。");
    }

    internal static ProcessStartInfo AceDownloadCommand(string executable, string root, bool xl)
    {
        var checkpoints = Path.Combine(root, "checkpoints");
        var info = new ProcessStartInfo(executable) { WorkingDirectory = root, UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
        if (xl) { info.ArgumentList.Add("--model"); info.ArgumentList.Add("acestep-v15-xl-turbo"); }
        info.ArgumentList.Add("--dir"); info.ArgumentList.Add(checkpoints);
        var components = xl ? new[] { "acestep-v15-xl-turbo" } : new[] { "acestep-v15-turbo", "vae", "Qwen3-Embedding-0.6B", "acestep-5Hz-lm-1.7B" };
        // Upstream otherwise treats an existing directory/index as complete. Its
        // --force bypasses that early return; snapshot download still reuses valid cache.
        if (components.Any(component => !ModelHealthPolicy.HasCompleteModelWeights(Path.Combine(checkpoints, component))))
            info.ArgumentList.Add("--force");
        return info;
    }

    private string ExistingOrNewGitRuntime(string deploymentRoot)
    {
        var markerRoot = Path.Combine(deploymentRoot, ".venv");
        var existing = RuntimeEnvironment.Resolve(markerRoot);
        return File.Exists(Path.Combine(existing, "Scripts", "python.exe")) && !existing.StartsWith(deploymentRoot + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)
            ? existing : RuntimeEnvironment.CreateCandidate(settings.Current.LocalAiRoot);
    }

    private async Task<OperationResult> ProbeGitRuntimeAsync(ModelDefinition model, string root, CancellationToken cancellationToken)
    {
        var missing = ModelHealthPolicy.MissingRequirements(model, settings.Current.LocalAiRoot, root);
        if (missing.Count > 0) return new(false, "候选安装不完整：" + string.Join("、", missing));
        var python = Path.Combine(RuntimeEnvironment.Resolve(Path.Combine(root, ".venv")), "Scripts", "python.exe");
        if (!File.Exists(python)) python = Path.Combine(root, "python_embeded", "python.exe");
        var probe = new ProcessStartInfo(python) { WorkingDirectory = root, UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
        probe.Environment["HF_HUB_OFFLINE"] = "1";
        probe.Environment["TRANSFORMERS_OFFLINE"] = "1";
        probe.ArgumentList.Add("-B"); probe.ArgumentList.Add("-c");
        probe.ArgumentList.Add(model.Id == "seed-vc" ? "import torch,torchaudio,gradio,app_svc; print('AURORA_RUNTIME_OK')" : "import torch,gradio,acestep; print('AURORA_RUNTIME_OK')");
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(TimeSpan.FromMinutes(2));
        var result = await RunProcessAsync(probe, deadline.Token);
        return result.ExitCode == 0 ? new(true, "运行环境导入检查通过。", "current") : new(false, "候选运行环境导入失败：" + result.Error);
    }

    private async Task<GitHubRepositoryRelease?> GetGitHubRepositoryReleaseAsync(string repositoryUrl, CancellationToken cancellationToken = default)
    {
        try
        {
            var uri = new Uri(repositoryUrl);
            var segments = uri.AbsolutePath.Trim('/').Split('/');
            if (segments.Length != 2) return null;
            var owner = segments[0];
            var repository = segments[1].EndsWith(".git", StringComparison.OrdinalIgnoreCase) ? segments[1][..^4] : segments[1];
            var apiRoot = $"https://api.github.com/repos/{owner}/{repository}";
            var (status, body) = await GetGitHubApiAsync(apiRoot + "/releases/latest", cancellationToken);
            if (IsGitHubRateLimit(status))
                return await ResolveGitHubRepositoryViaGitAsync(owner, repository, cancellationToken);
            if (status == HttpStatusCode.NotFound)
            {
                var (repoStatus, repoBody) = await GetGitHubApiAsync(apiRoot, cancellationToken);
                if (IsGitHubRateLimit(repoStatus))
                    return await ResolveGitHubRepositoryViaGitAsync(owner, repository, cancellationToken);
                if (repoStatus != HttpStatusCode.OK) return null;
                using var repositoryDocument = JsonDocument.Parse(repoBody);
                var branch = repositoryDocument.RootElement.GetProperty("default_branch").GetString();
                if (string.IsNullOrWhiteSpace(branch)) return null;
                var (commitStatus, commitBody) = await GetGitHubApiAsync(apiRoot + "/commits/" + Uri.EscapeDataString(branch), cancellationToken);
                if (IsGitHubRateLimit(commitStatus))
                    return await ResolveGitHubRepositoryViaGitAsync(owner, repository, cancellationToken);
                if (commitStatus != HttpStatusCode.OK) return null;
                using var commitDocument = JsonDocument.Parse(commitBody);
                var commit = commitDocument.RootElement.GetProperty("sha").GetString();
                var dateText = commitDocument.RootElement.GetProperty("commit").GetProperty("committer").GetProperty("date").GetString();
                if (string.IsNullOrWhiteSpace(commit) || !DateTimeOffset.TryParse(dateText, out var date)) return null;
                return new(owner, repository, "", branch, commit, date.UtcDateTime.ToString("yyyy.MM.dd"));
            }
            if (status != HttpStatusCode.OK) return null;
            using var document = JsonDocument.Parse(body);
            if (document.RootElement.TryGetProperty("draft", out var draft) && draft.GetBoolean()
                || document.RootElement.TryGetProperty("prerelease", out var prerelease) && prerelease.GetBoolean()) return null;
            var tag = document.RootElement.GetProperty("tag_name").GetString();
            return string.IsNullOrWhiteSpace(tag) ? null : new(owner, repository, tag, "", "", "");
        }
        catch (OperationCanceledException) { throw; }
        catch { return null; }
    }

    private async Task<string?> ResolveGitHubReleaseCommitAsync(GitHubRepositoryRelease release, CancellationToken cancellationToken)
    {
        if (Sha1HexRegex().IsMatch(release.Commit)) return release.Commit;
        if (string.IsNullOrWhiteSpace(release.Tag) || !IsSafeGitRefName(release.Tag)) return null;
        var commitUrl = $"https://api.github.com/repos/{release.Owner}/{release.Repository}/commits/{Uri.EscapeDataString(release.Tag)}";
        var (commitStatus, commitBody) = await GetGitHubApiAsync(commitUrl, cancellationToken);
        if (commitStatus == HttpStatusCode.OK)
        {
            using var commitDoc = JsonDocument.Parse(commitBody);
            var sha = commitDoc.RootElement.GetProperty("sha").GetString();
            return !string.IsNullOrWhiteSpace(sha) && Sha1HexRegex().IsMatch(sha) ? sha : null;
        }
        if (IsGitHubRateLimit(commitStatus))
        {
            var sha = await ResolveGitTagCommitViaLsRemoteAsync(release.Owner, release.Repository, release.Tag, cancellationToken);
            return !string.IsNullOrWhiteSpace(sha) && Sha1HexRegex().IsMatch(sha) ? sha : null;
        }
        return null;
    }

    private async Task<OperationResult> CheckGitHubReleaseAsync(ModelDefinition model, string root, CancellationToken cancellationToken)
    {
        var release = await GetGitHubReleaseAssetAsync(model, cancellationToken);
        if (release is null) return new(false, "暂时无法读取 GitHub Release");
        var local = InstalledFileVersion(Path.Combine(root, model.Marker));
        var same = VersionsEqual(local, release.Version);
        return new(true, same ? $"已是最新版本 {release.Version}" : $"发现新版本 {release.Version}", same ? "current" : "available");
    }

    private async Task<OperationResult> InstallGitHubReleaseAsync(ModelDefinition model, string root, IProgress<ModelInstallProgress>? progress, CancellationToken cancellationToken)
    {
        var release = await GetGitHubReleaseAssetAsync(model, cancellationToken);
        if (release is null) return new(false, "暂时无法读取 GitHub Release");
        if (release.Size <= 0 && string.IsNullOrWhiteSpace(release.Digest))
            return new(false, $"当前受 GitHub API 限流影响，无法获取 {model.Name} 的官方校验摘要与文件大小，请稍后重试或配置 GITHUB_TOKEN 后再安装。");
        var folder = Path.Combine(settings.UpdatesRoot, "Models", model.Id, release.Version);
        Directory.CreateDirectory(folder);
        var package = Path.Combine(folder, release.Name);
        await DownloadFileAsync(release.Url, package, progress, cancellationToken, release.Size > 0 ? release.Size : null);
        var packageInfo = new FileInfo(package);
        if (release.Size > 0 && packageInfo.Length != release.Size) return new(false, "下载文件大小与 GitHub Release 不一致，已停止更新。");
        if (!string.IsNullOrWhiteSpace(release.Digest))
        {
            progress?.Report(new(null, "正在校验 GitHub Release 摘要"));
            await using var stream = File.OpenRead(package);
            var actual = Convert.ToHexString(await SHA256.HashDataAsync(stream, cancellationToken));
            if (!actual.Equals(release.Digest, StringComparison.OrdinalIgnoreCase))
                return new(false, "GitHub Release SHA-256 校验失败，正式目录未被修改。");
        }

        try
        {
            ModelInstallTransaction.Prepare(root);
        }
        catch (IOException)
        {
            return new(false, $"{model.Name} 正在运行或文件被占用。请保存并关闭后重试；Aurora 不会强制关闭它。", "available");
        }
        var staging = ModelInstallTransaction.StagingPath(root);
        progress?.Report(new(null, $"正在安装 {model.Name}"));
        if (release.PackageKind == "zip")
        {
            ZipFile.ExtractToDirectory(package, staging, true);
        }
        else
        {
            var tar = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "System32", "tar.exe");
            if (!File.Exists(tar)) return new(false, "Windows 解压组件缺失，无法安装 7z 更新包。");
            var extract = new ProcessStartInfo(tar) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
            foreach (var value in new[] { "-xf", package, "-C", staging }) extract.ArgumentList.Add(value);
            var result = await RunProcessAsync(extract, cancellationToken, progress);
            if (result.ExitCode != 0) return new(false, string.IsNullOrWhiteSpace(result.Error) ? "更新包解压失败。" : result.Error);
        }

        var marker = Path.Combine(staging, model.Marker);
        if (!File.Exists(marker) && !NormalizeNestedPackageRoot(staging, model.Marker))
            return new(false, "更新包已解压，但完整性检查未通过。正式目录未被修改。");
        if (model.Id.Equals("subtitle-edit", StringComparison.OrdinalIgnoreCase))
        {
            var oldSettings = Path.Combine(root, "Settings.json");
            var newSettings = Path.Combine(staging, "Settings.json");
            if (File.Exists(oldSettings) && !File.Exists(newSettings)) File.Copy(oldSettings, newSettings);
        }
        try
        {
            ModelInstallTransaction.Commit(root);
        }
        catch (IOException)
        {
            return new(false, $"{model.Name} 正在运行或文件被占用。请保存并关闭后重试；Aurora 不会强制关闭它。", "available");
        }
        WriteInstalledVersion(model.Id, release.Version);
        return new(true, $"{model.Name} 已更新至 {release.Version}", "current");
    }

    private async Task<GitHubReleaseAsset?> GetGitHubReleaseAssetAsync(ModelDefinition model, CancellationToken cancellationToken = default)
    {
        try
        {
            var isSubtitleEdit = model.Id.Equals("subtitle-edit", StringComparison.OrdinalIgnoreCase);
            var endpoint = isSubtitleEdit
                ? "https://api.github.com/repos/SubtitleEdit/subtitleedit/releases/latest"
                : "https://api.github.com/repos/Purfview/whisper-standalone-win/releases/tags/Faster-Whisper-XXL";
            var (status, body) = await GetGitHubApiAsync(endpoint, cancellationToken);
            if (IsGitHubRateLimit(status))
            {
                if (isSubtitleEdit)
                {
                    var gitRelease = await ResolveGitHubRepositoryViaGitAsync("SubtitleEdit", "subtitleedit", cancellationToken);
                    if (gitRelease is null || string.IsNullOrWhiteSpace(gitRelease.Tag)) return null;
                    var (found, sha256) = await TryResolveExpandedAssetAsync("SubtitleEdit", "subtitleedit", gitRelease.Tag, "SubtitleEdit-Windows-x64.zip", cancellationToken);
                    if (!found) return null;
                    var fallbackVersion = gitRelease.Tag.TrimStart('v', 'V');
                    return new(fallbackVersion, "SubtitleEdit-Windows-x64.zip",
                        $"https://github.com/SubtitleEdit/subtitleedit/releases/download/{Uri.EscapeDataString(gitRelease.Tag)}/SubtitleEdit-Windows-x64.zip",
                        0, sha256, "zip");
                }
                var expandedHtml = await metadataClient.GetStringAsync(
                    "https://github.com/Purfview/whisper-standalone-win/releases/expanded_assets/Faster-Whisper-XXL",
                    cancellationToken);
                var matches = new List<(string Name, Version Version, string? Digest)>();
                foreach (Match li in HtmlListItemRegex().Matches(expandedHtml))
                {
                    var hrefMatch = WhisperExpandedAssetRegex().Match(li.Value);
                    if (!hrefMatch.Success) continue;
                    var digestMatch = Sha256DigestRegex().Match(li.Value);
                    matches.Add((
                        hrefMatch.Groups["name"].Value,
                        Version.Parse(hrefMatch.Groups["version"].Value),
                        digestMatch.Success ? digestMatch.Groups[1].Value.ToLowerInvariant() : null));
                }
                var best = matches.DistinctBy(x => x.Name, StringComparer.OrdinalIgnoreCase)
                    .OrderByDescending(x => x.Version)
                    .FirstOrDefault();
                if (best.Name is null) return null;
                return new(best.Version.ToString(), best.Name,
                    $"https://github.com/Purfview/whisper-standalone-win/releases/download/Faster-Whisper-XXL/{Uri.EscapeDataString(best.Name)}",
                    0, best.Digest, "7z");
            }
            if (status != HttpStatusCode.OK) return null;
            using var document = JsonDocument.Parse(body);
            var assets = document.RootElement.GetProperty("assets").EnumerateArray().ToArray();
            JsonElement asset;
            string version;
            string kind;
            if (isSubtitleEdit)
            {
                asset = assets.First(x => x.GetProperty("name").GetString() == "SubtitleEdit-Windows-x64.zip");
                version = (document.RootElement.GetProperty("tag_name").GetString() ?? "").TrimStart('v', 'V');
                kind = "zip";
            }
            else
            {
                var candidates = assets.Select(x => new
                {
                    Asset = x,
                    Name = x.GetProperty("name").GetString() ?? "",
                    Match = WhisperAssetVersionRegex().Match(x.GetProperty("name").GetString() ?? "")
                })
                    .Where(x => x.Match.Success)
                    .Select(x => new { x.Asset, x.Name, Version = Version.Parse(x.Match.Groups["version"].Value) })
                    .OrderByDescending(x => x.Version)
                    .ToList();
                if (candidates.Count == 0) return null;
                asset = candidates[0].Asset;
                version = candidates[0].Version.ToString();
                kind = "7z";
            }
            var digest = asset.TryGetProperty("digest", out var digestElement) ? digestElement.GetString() : null;
            if (digest?.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase) == true) digest = digest[7..];
            return new(version, asset.GetProperty("name").GetString()!, asset.GetProperty("browser_download_url").GetString()!,
                asset.GetProperty("size").GetInt64(), digest, kind);
        }
        catch (OperationCanceledException) { throw; }
        catch { return null; }
    }

    private static bool NormalizeNestedPackageRoot(string staging, string marker)
    {
        var found = Directory.EnumerateFiles(staging, Path.GetFileName(marker), SearchOption.AllDirectories)
            .FirstOrDefault(path => Path.GetRelativePath(Path.GetDirectoryName(path)!, path).Equals(marker, StringComparison.OrdinalIgnoreCase)
                || Path.GetFileName(path).Equals(Path.GetFileName(marker), StringComparison.OrdinalIgnoreCase));
        if (found is null) return false;
        var packageRoot = Path.GetDirectoryName(found)!;
        while (!Path.GetRelativePath(packageRoot, found).Equals(marker, StringComparison.OrdinalIgnoreCase)
            && !packageRoot.Equals(staging, StringComparison.OrdinalIgnoreCase))
            packageRoot = Path.GetDirectoryName(packageRoot)!;
        if (packageRoot.Equals(staging, StringComparison.OrdinalIgnoreCase)) return File.Exists(Path.Combine(staging, marker));
        var normalized = staging + ".normalized";
        if (Directory.Exists(normalized)) Directory.Delete(normalized, true);
        Directory.Move(packageRoot, normalized);
        Directory.Delete(staging, true);
        Directory.Move(normalized, staging);
        return File.Exists(Path.Combine(staging, marker));
    }
    private static string InstalledFileVersion(string path)
    {
        try
        {
            var info = FileVersionInfo.GetVersionInfo(path);
            return info.ProductVersion ?? info.FileVersion ?? "";
        }
        catch { return ""; }
    }

    private static bool VersionsEqual(string local, string remote)
    {
        static string Normalize(string value)
        {
            var match = NumericVersionRegex().Match(value ?? "");
            if (!match.Success) return "";
            return Version.TryParse(match.Value, out var parsed) ? parsed.ToString() : match.Value;
        }
        return Normalize(local).Equals(Normalize(remote), StringComparison.OrdinalIgnoreCase);
    }
    private async Task<OperationResult> InstallUvPackageAsync(ModelDefinition model, string root, IProgress<ModelInstallProgress>? progress, CancellationToken cancellationToken, bool includeWeights = true)
    {
        progress?.Report(new(null, "正在检查模型部署组件"));
        var uv = ResolveUvExecutable();
        if (uv is null) return MissingBundledTool("uv");

        var logicalRoot = root;
        root = RuntimeEnvironment.CreateCandidate(settings.Current.LocalAiRoot);
        var python = Path.Combine(root, "Scripts", "python.exe");
        var environment = await EnsureUvEnvironmentAsync(uv, root, python, progress, cancellationToken);
        if (!environment.Success) return environment;
        PackageSource? packageSource = null;
        string packageVersion;
        if (PackageSourceRepository(model.Id) is { } sourceRepository)
        {
            packageSource = await ResolvePackageSourceAsync(sourceRepository, cancellationToken);
            packageVersion = packageSource.Version;
        }
        else
        {
            using var packageDocument = JsonDocument.Parse(await metadataClient.GetStringAsync($"https://pypi.org/pypi/{Uri.EscapeDataString(PyPiPackageName(model.Repository!))}/json", cancellationToken));
            packageVersion = packageDocument.RootElement.GetProperty("info").GetProperty("version").GetString()!;
        }
        progress?.Report(new(null, $"正在部署 {model.Name}"));
        if (model.Id == "basic-pitch" && packageVersion == "0.4.0")
            await EnsureBasicPitchOnnxWheelAsync(progress, cancellationToken);
        var install = PackageInstallCommand(uv, model, python, packageVersion, packageSource);
        var installResult = await RunProcessAsync(install, cancellationToken, progress);
        if (installResult.ExitCode != 0) return new(false, string.IsNullOrWhiteSpace(installResult.Error) ? $"{model.Name} 部署失败。" : installResult.Error);
        if (includeWeights && model.Id.Equals("roformer", StringComparison.OrdinalIgnoreCase))
        {
            var downloader = Path.Combine(root, "Scripts", "bs-roformer-download.exe");
            var modelsRoot = Path.Combine(settings.Current.LocalAiRoot, "AudioTools", "roformer-models");
            Directory.CreateDirectory(modelsRoot);
            var assets = new ProcessStartInfo(downloader) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
            foreach (var value in new[] { "--output-dir", modelsRoot, "--model", "roformer-model-bs-roformer-sw-by-jarredou" }) assets.ArgumentList.Add(value);
            assets.Environment["PYTHONUTF8"] = "1";
            progress?.Report(new(null, "正在下载 BS-RoFormer-SW 多轨权重"));
            var assetResult = await RunProcessAsync(assets, cancellationToken, progress);
            if (assetResult.ExitCode != 0) return new(false, string.IsNullOrWhiteSpace(assetResult.Error) ? "BS-RoFormer-SW 权重下载失败。" : assetResult.Error);
        }
        if (model.Id.Equals("yourmt3", StringComparison.OrdinalIgnoreCase))
        {
            // Import the actual inference module: --help does not load its T5 dependencies.
            var inferenceProbe = await ProbePythonRuntimeAsync(python, "from mt3_infer.models.yourmt3.inference_loader import load_model_for_inference", cancellationToken);
            if (!inferenceProbe.Success) return inferenceProbe;
            if (includeWeights)
            {
                progress?.Report(new(null, "正在下载 YourMT3+ 多乐器权重"));
                await EnsureYourMt3WeightsAsync(progress, cancellationToken);
            }
        }
        if (includeWeights && ModelHealthPolicy.MissingRequirements(model, settings.Current.LocalAiRoot, root).Count > 0) return new(false, $"{model.Name} 的候选运行环境未通过完整性检查，现有环境已保留。");
        if (model.Id == "piano-runtime")
        {
            var pianoProbe = await ProbePythonRuntimeAsync(python, "import torch, torchaudio, piano_transcription_inference", cancellationToken);
            if (!pianoProbe.Success) return pianoProbe;
        }
        if (model.Id == "transkun")
        {
            var nativeProbe = await ProbePythonRuntimeAsync(python,
                "import numpy as np; from ncls import FNCLS; tree=FNCLS(np.array([0., 2.]), np.array([1., 3.]), np.array([42, 43], dtype=np.int64)); queries, hits=tree.all_overlaps_both(np.array([0.5]), np.array([0.75]), np.array([7], dtype=np.int64)); assert queries.tolist() == [7] and hits.tolist() == [42]", cancellationToken);
            if (!nativeProbe.Success) return nativeProbe;
        }
        if (model.Id == "basic-pitch" && packageVersion == "0.4.0")
        {
            var onnxProbe = await ProbePythonRuntimeAsync(python,
                "from importlib.resources import files; from basic_pitch.inference import Model; import importlib.util; assert importlib.util.find_spec('tensorflow') is None; Model(str(files('basic_pitch')/'saved_models/icassp_2022/nmp.onnx'))", cancellationToken);
            if (!onnxProbe.Success) return onnxProbe;
            File.WriteAllText(Path.Combine(root, ".aurora-basic-pitch-onnx"), BasicPitchOnnxVersion);
        }
        var dependencyCheck = CreateInstaller(uv);
        foreach (var value in new[] { "pip", "check", "--python", python }) dependencyCheck.ArgumentList.Add(value);
        var dependencyResult = await RunProcessAsync(dependencyCheck, cancellationToken, progress);
        if (dependencyResult.ExitCode != 0) return new(false, "候选环境存在依赖冲突，现有环境已保留：" + dependencyResult.Error);
        var probe = new ProcessStartInfo(Path.Combine(root, model.Marker)) { WorkingDirectory = root, UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
        probe.ArgumentList.Add("--help");
        var probeResult = await RunProcessAsync(probe, cancellationToken, progress);
        if (probeResult.ExitCode != 0) return new(false, "候选引擎无法启动：" + probeResult.Error);
        var freeze = CreateInstaller(uv);
        foreach (var value in new[] { "pip", "freeze", "--python", python }) freeze.ArgumentList.Add(value);
        var frozen = await RunProcessAsync(freeze, cancellationToken);
        if (frozen.ExitCode != 0) return new(false, "无法记录候选环境的依赖组合。");
        File.WriteAllText(Path.Combine(root, "requirements.aurora.txt"), frozen.Output);
        File.WriteAllText(Path.Combine(root, ".aurora-version"), packageVersion);
        if (packageSource is not null) File.WriteAllText(Path.Combine(root, ".aurora-source.json"), JsonSerializer.Serialize(packageSource));
        RuntimeEnvironment.Activate(logicalRoot, root);
        WriteInstalledVersion(model.Id, packageVersion);
        return new(true, $"{model.Name} 已下载并部署完成", "current");
    }

    internal ProcessStartInfo PackageInstallCommand(string uv, ModelDefinition model, string python, string version, PackageSource? source = null)
    {
        var info = CreateInstaller(uv);
        var requirement = model.Id == "basic-pitch" && version == "0.4.0" ? BasicPitchOnnxWheelPath
            : source is null ? model.Repository! + "==" + version : $"{PyPiPackageName(model.Repository!)} @ git+{source.Repository}@{source.Commit}";
        foreach (var value in new[] { "pip", "install", "--python", python, requirement }) info.ArgumentList.Add(value);
        if (model.Id == "basic-pitch" && version == "0.4.0")
        {
            // Its resampy 0.4.2 still imports pkg_resources; match the Mac runtime constraint.
            info.ArgumentList.Add("setuptools<81");
        }
        if (model.Id == "transkun")
        {
            // NCLS 0.0.70 has no Windows wheel. The official 0.0.68 cp311 wheel
            // supports TransKun's FNCLS API and uses the NumPy 1.x binary ABI.
            // https://pypi.org/project/ncls/0.0.68/#files
            foreach (var value in new[] { "setuptools<81", "ncls==0.0.68", "numpy<2", "--only-binary=ncls" }) info.ArgumentList.Add(value);
        }
        if (model.Id == "yourmt3")
        {
            // Its vendored T5 implementation requires the Transformers 4 API.
            // A fresh install with unbounded 5.x fails on model_parallel_utils.
            foreach (var value in new[] { "transformers==4.44.2", "numpy<2", "setuptools<81" }) info.ArgumentList.Add(value);
        }
        if (model.Id == "demucs")
        {
            // Demucs 4.1.0 imports NumPy but only declares it for Intel macOS.
            // https://pypi.org/pypi/demucs/4.1.0/json
            info.ArgumentList.Add("numpy<2");
        }
        if (model.Id is "transkun" or "roformer" or "yourmt3" or "demucs" or "f5-tts" or "piano-runtime")
        {
            // Resolve the model and matching GPU wheels together; do not install CPU torch first.
            // https://docs.astral.sh/uv/guides/integration/pytorch/#automatic-backend-selection
            foreach (var value in new[] { "torch==2.8.0", "torchaudio==2.8.0", "--torch-backend=cu128" }) info.ArgumentList.Add(value);
        }
        if (model.Id == "f5-tts")
        {
            // This installer creates CPython 3.11 x64 environments. TorchCodec 0.7 matches torch 2.8;
            // its Windows audio wheel is on PyPI, not the CUDA index selected above. Inference stays CUDA.
            // https://github.com/meta-pytorch/torchcodec/tree/v0.10.0#installing-torchcodec
            info.ArgumentList.Add("torchcodec @ https://files.pythonhosted.org/packages/1f/80/04f23dff2c7ac406d2d6b24a52be7654a946d2fdfe158b19341a524dae20/torchcodec-0.7.0-cp311-cp311-win_amd64.whl#sha256=a68765cd29159da3cf36eb5716481c617ad9d168fe06418bcde2a9360cc7eb5e");
            // Datasets 2.14 can resolve with current PyArrow but fails during F5's imports.
            // https://github.com/huggingface/datasets/blob/3.0.0/src/datasets/features/features.py
            info.ArgumentList.Add("datasets>=3");
        }
        return info;
    }

    internal async Task EnsureYourMt3WeightsAsync(IProgress<ModelInstallProgress>? progress, CancellationToken token)
    {
        // Same official checkpoint and hash as mt3-infer 0.2.0's registry. Fetch the
        // individual file instead of invoking its Git LFS + temporary clone workflow.
        const string revision = "5e66c1ea173a8186e0d20432b841d3180cc015b5";
        const string sha256 = ModelHealthPolicy.YourMt3CheckpointSha256;
        const long size = 561544628;
        var destination = RepairDestination(settings.Current.LocalAiRoot,
            Path.GetRelativePath(settings.Current.LocalAiRoot, ModelHealthPolicy.YourMt3CheckpointPath(settings.Current.LocalAiRoot)));
        var existingHash = await FileHashAsync(destination, token);
        if (string.Equals(existingHash, sha256, StringComparison.OrdinalIgnoreCase)) return;
        var pending = destination + ".aurora-download";
        var url = $"https://huggingface.co/spaces/mimbres/YourMT3/resolve/{revision}/amt/logs/2024/{ModelHealthPolicy.YourMt3ModelFolder}/checkpoints/last.ckpt";
        Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
        await DownloadFileAsync(url, pending, progress, token, size);
        if (!string.Equals(await FileHashAsync(pending, token), sha256, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("修复文件校验失败，原模型未被覆盖。");
        token.ThrowIfCancellationRequested();
        if (FindRunningProcess(catalog.Find("yourmt3")!) is not null)
            throw new IOException("模型使用状态或版本已改变，修复文件已保留。");
        RepairDestination(settings.Current.LocalAiRoot, Path.GetRelativePath(settings.Current.LocalAiRoot, destination));
        if (!string.Equals(await FileHashAsync(destination, token), existingHash, StringComparison.OrdinalIgnoreCase))
            throw new IOException("目标文件已改变，请重新检查。");
        if (File.Exists(destination)) File.Move(destination, destination + ".replaced-" + Guid.NewGuid().ToString("N"));
        File.Move(pending, destination);
    }

    private async Task<OperationResult> CheckPyPiPackageAsync(ModelDefinition model, string root, CancellationToken cancellationToken)
    {
        root = RuntimeEnvironment.Resolve(root);
        var python = Path.Combine(root, "Scripts", "python.exe");
        if (!File.Exists(python)) return new(false, "隔离运行环境不完整", "manual");
        var package = PyPiPackageName(model.Repository!);
        var localInfo = new ProcessStartInfo(python) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
        localInfo.ArgumentList.Add("-c");
        localInfo.ArgumentList.Add("import importlib.metadata as m,sys; print(m.version(sys.argv[1]))");
        localInfo.ArgumentList.Add(package);
        var local = await RunProcessAsync(localInfo, cancellationToken);
        if (local.ExitCode != 0 || string.IsNullOrWhiteSpace(local.Output)) return new(false, "无法读取已安装版本", "manual");
        try
        {
            using var document = JsonDocument.Parse(await metadataClient.GetStringAsync($"https://pypi.org/pypi/{Uri.EscapeDataString(package)}/json", cancellationToken));
            var latest = document.RootElement.GetProperty("info").GetProperty("version").GetString() ?? "";
            var current = local.Output.Trim().Split('\n', StringSplitOptions.RemoveEmptyEntries).LastOrDefault()?.Trim() ?? "";
            if (model.Id == "basic-pitch" && latest == "0.4.0")
            {
                if (!File.Exists(Path.Combine(root, ".aurora-basic-pitch-onnx")))
                    return new(true, new LocalizationService(settings).Get("basicPitchOnnxAvailable"), "available");
                if (current == BasicPitchOnnxVersion) current = "0.4.0";
            }
            var same = current.Equals(latest, StringComparison.OrdinalIgnoreCase);
            return new(true, same ? $"已是最新版本 {current}" : $"发现新版本 {latest}", same ? "current" : "available");
        }
        catch (OperationCanceledException) { throw; }
        catch { return new(false, "暂时无法连接 PyPI"); }
    }

    public static string PyPiPackageName(string repository)
    {
        var end = repository.IndexOfAny(['[', '=', '<', '>', ' ', ';']);
        return (end < 0 ? repository : repository[..end]).Trim();
    }

    private async Task<OperationResult> EnsureUvEnvironmentAsync(string uv, string root, string python, IProgress<ModelInstallProgress>? progress, CancellationToken cancellationToken)
    {
        if (File.Exists(python)) return new(true, "隔离运行环境已就绪", "current");
        Directory.CreateDirectory(Path.GetDirectoryName(root)!);
        var create = CreateInstaller(uv);
        foreach (var value in new[] { "venv", "--python", "3.11", root }) create.ArgumentList.Add(value);
        progress?.Report(new(null, "正在创建隔离运行环境"));
        var result = await RunProcessAsync(create, cancellationToken, progress);
        return result.ExitCode == 0 && File.Exists(python)
            ? new(true, "隔离运行环境已就绪", "current")
            : new(false, string.IsNullOrWhiteSpace(result.Error) ? "无法创建模型隔离环境。" : result.Error);
    }

    private async Task<OperationResult> CheckAceMusicFlashAsync(ModelDefinition model, string root, CancellationToken cancellationToken)
    {
        var tag = "";
        var (status, body) = await GetGitHubApiAsync("https://api.github.com/repos/ACE-Music/ACE-Music-V1-Flash/releases/latest", cancellationToken);
        if (IsGitHubRateLimit(status))
        {
            var gitRelease = await ResolveGitHubRepositoryViaGitAsync("ACE-Music", "ACE-Music-V1-Flash", cancellationToken);
            tag = gitRelease?.Tag ?? "";
        }
        else if (status == HttpStatusCode.OK)
        {
            using var document = JsonDocument.Parse(body);
            tag = document.RootElement.GetProperty("tag_name").GetString() ?? "";
        }
        if (string.IsNullOrWhiteSpace(tag)) return new(false, "暂时无法读取 ACE Music V1 Flash 官方版本。");
        var localVersion = File.Exists(Path.Combine(root, ".aurora-version"))
            ? File.ReadAllText(Path.Combine(root, ".aurora-version")).Trim()
            : "";
        if (string.IsNullOrWhiteSpace(localVersion))
        {
            var exe = Path.Combine(root, "acemusic.exe");
            if (File.Exists(exe))
            {
                var probe = await RunProcessAsync(new ProcessStartInfo(exe, "--version")
                { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true }, cancellationToken);
                var m = SemVerTripletRegex().Match(probe.Output ?? "");
                if (m.Success) localVersion = "v" + m.Groups[1].Value;
            }
        }
        var current = localVersion.TrimStart('v', 'V').Equals(tag.TrimStart('v', 'V'), StringComparison.OrdinalIgnoreCase);
        return new(true, current ? $"已是最新版本 {tag}" : $"发现新版本 {tag}", current ? "current" : "available");
    }

    private async Task<OperationResult> InstallAceMusicFlashAsync(ModelDefinition model, string root, IProgress<ModelInstallProgress>? progress, CancellationToken cancellationToken)
    {
        progress?.Report(new(null, "正在获取 ACE Music V1 Flash 官方发行版"));
        string tag;
        string url;
        long? size = null;
        string expectedDigest = "";
        var (status, body) = await GetGitHubApiAsync("https://api.github.com/repos/ACE-Music/ACE-Music-V1-Flash/releases/latest", cancellationToken);
        if (IsGitHubRateLimit(status))
        {
            var gitRelease = await ResolveGitHubRepositoryViaGitAsync("ACE-Music", "ACE-Music-V1-Flash", cancellationToken);
            tag = gitRelease?.Tag ?? "";
            if (string.IsNullOrWhiteSpace(tag))
                return new(false, "暂时无法读取 ACE Music V1 Flash 官方版本。");
            var (found, sha256) = await TryResolveExpandedAssetAsync("ACE-Music", "ACE-Music-V1-Flash", tag, "acemusic-windows-amd64.zip", cancellationToken);
            if (!found)
                return new(false, "官方发行版缺少 acemusic-windows-amd64.zip 安装包。");
            if (string.IsNullOrWhiteSpace(sha256))
                return new(false, "当前受 GitHub API 限流影响且无法读取官方 SHA-256 校验摘要，已停止安装 ACE Music V1 Flash。");
            expectedDigest = sha256;
            url = $"https://github.com/ACE-Music/ACE-Music-V1-Flash/releases/download/{Uri.EscapeDataString(tag)}/acemusic-windows-amd64.zip";
        }
        else if (status == HttpStatusCode.OK)
        {
            using var document = JsonDocument.Parse(body);
            tag = document.RootElement.GetProperty("tag_name").GetString() ?? "";
            var assets = document.RootElement.GetProperty("assets").EnumerateArray().ToArray();
            var asset = assets.FirstOrDefault(a => string.Equals(a.GetProperty("name").GetString(), "acemusic-windows-amd64.zip", StringComparison.OrdinalIgnoreCase));
            if (asset.ValueKind == JsonValueKind.Undefined)
                return new(false, "官方发行版缺少 acemusic-windows-amd64.zip 安装包。");
            url = asset.GetProperty("browser_download_url").GetString() ?? "";
            size = asset.TryGetProperty("size", out var sizeProp) ? sizeProp.GetInt64() : (long?)null;
            expectedDigest = asset.TryGetProperty("digest", out var digestProp) ? digestProp.GetString() ?? "" : "";
            if (expectedDigest.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase)) expectedDigest = expectedDigest[7..];
            if (!Sha256HexRegex().IsMatch(expectedDigest))
                return new(false, "官方发行版缺少有效的 SHA-256 校验摘要，已停止安装 ACE Music V1 Flash。");
        }
        else
        {
            return new(false, $"暂时无法读取 ACE Music V1 Flash 官方版本（HTTP {(int)status}）。");
        }

        var downloadDir = Path.Combine(settings.AppDataRoot, "Downloads");
        Directory.CreateDirectory(downloadDir);
        var archivePath = Path.Combine(downloadDir, $"acemusic-windows-amd64-{SafeFileToken(tag)}.zip");
        var pending = archivePath + ".aurora-download";
        progress?.Report(new(null, $"正在下载 ACE Music V1 Flash {tag} 程序包"));
        await DownloadFileAsync(url, pending, progress, cancellationToken, size);
        if (!string.IsNullOrWhiteSpace(expectedDigest))
        {
            var actual = await FileHashAsync(pending, cancellationToken);
            if (!string.Equals(actual, expectedDigest, StringComparison.OrdinalIgnoreCase))
            {
                try { File.Delete(pending); } catch { }
                return new(false, "ACE Music V1 Flash 程序包 SHA-256 校验失败，已中止安装。");
            }
        }
        File.Move(pending, archivePath, overwrite: true);

        ModelInstallTransaction.Prepare(root, model.Id + ":" + tag + ":" + expectedDigest);
        var staging = ModelInstallTransaction.StagingPath(root);
        var extractStage = Path.Combine(downloadDir, "acemusic-extract-" + Guid.NewGuid().ToString("N"));
        try
        {
            System.IO.Compression.ZipFile.ExtractToDirectory(archivePath, extractStage, overwriteFiles: true);
            var extractedExe = Directory.EnumerateFiles(extractStage, "acemusic.exe", SearchOption.AllDirectories).FirstOrDefault();
            if (extractedExe is null) return new(false, "解压后的程序包中未找到 acemusic.exe。");
            File.Copy(extractedExe, Path.Combine(staging, "acemusic.exe"), overwrite: true);
        }
        finally
        {
            try { if (Directory.Exists(extractStage)) Directory.Delete(extractStage, true); } catch { }
        }

        var exe = Path.Combine(staging, "acemusic.exe");
        var modelsDir = Path.Combine(staging, "models");
        Directory.CreateDirectory(modelsDir);
        var liveModels = Path.Combine(root, "models");
        if (Directory.Exists(liveModels) && !Directory.EnumerateFileSystemEntries(modelsDir).Any())
        {
            foreach (var srcFile in Directory.EnumerateFiles(liveModels, "*", SearchOption.AllDirectories))
            {
                var rel = Path.GetRelativePath(liveModels, srcFile);
                var dst = Path.Combine(modelsDir, rel);
                Directory.CreateDirectory(Path.GetDirectoryName(dst)!);
                LinkOrCopyFile(srcFile, dst);
            }
        }

        var setupInfo = CreateInstaller(exe);
        setupInfo.WorkingDirectory = staging;
        foreach (var arg in new[] { "setup", "--model", "flash", "--models", modelsDir }) setupInfo.ArgumentList.Add(arg);
        progress?.Report(new(null, "正在自动配置 ACE Music V1 Flash 运行环境"));
        var setupResult = await RunProcessAsync(setupInfo, cancellationToken, progress);
        if (setupResult.ExitCode != 0)
            return new(false, string.IsNullOrWhiteSpace(setupResult.Error) ? "ACE Music V1 Flash 环境自动配置失败。" : setupResult.Error);

        var downloadInfo = CreateInstaller(exe);
        downloadInfo.WorkingDirectory = staging;
        foreach (var arg in new[] { "download", "--model", "flash", "--models", modelsDir, "--source", "auto" }) downloadInfo.ArgumentList.Add(arg);
        progress?.Report(new(null, "正在自动下载适配本机显卡的 ACE Music V1 Flash 权重"));
        var dlResult = await RunProcessAsync(downloadInfo, cancellationToken, progress);
        if (dlResult.ExitCode != 0)
            return new(false, string.IsNullOrWhiteSpace(dlResult.Error) ? "ACE Music V1 Flash 模型权重下载失败。" : dlResult.Error);

        var missing = ModelHealthPolicy.MissingRequirements(model, settings.Current.LocalAiRoot, staging);
        if (missing.Count > 0)
            return new(false, "ACE Music V1 Flash 候选安装不完整：" + string.Join("、", missing) + "。正式目录未被修改。");

        File.WriteAllText(Path.Combine(staging, ".aurora-version"), tag);
        ModelInstallTransaction.Commit(root);
        WriteInstalledVersion(model.Id, tag);
        return new(true, $"ACE Music V1 Flash {tag} 已安装、自动配置并可在音乐创作中启用", "current");
    }

    private async Task<OperationResult> InstallMiniMaxMusic3Async(ModelDefinition model, string root, IProgress<ModelInstallProgress>? progress, CancellationToken cancellationToken)
    {
        var uv = ResolveUvExecutable();
        if (uv is null) return MissingBundledTool("uv");
        var logicalEnvironment = Path.Combine(settings.Current.LocalAiRoot, "AudioTools", "minimax-music3-env");
        var environmentRoot = RuntimeEnvironment.CreateCandidate(settings.Current.LocalAiRoot);
        var python = Path.Combine(environmentRoot, "Scripts", "python.exe");
        var environment = await EnsureUvEnvironmentAsync(uv, environmentRoot, python, progress, cancellationToken);
        if (!environment.Success) return environment;

        progress?.Report(new(null, "正在下载并配置 MiniMax-Music3 CUDA 运行环境（PyTorch 组件较大，请耐心等待）"));
        var dependencies = MiniMaxInstallCommand(uv, python);
        var dependencyResult = await RunProcessAsync(dependencies, cancellationToken, progress);
        if (dependencyResult.ExitCode != 0) return new(false, string.IsNullOrWhiteSpace(dependencyResult.Error) ? "MiniMax-Music3 依赖配置失败。" : dependencyResult.Error);
        var probe = await ProbePythonRuntimeAsync(python, "import torch, torchaudio, gradio; from diffusers import ModularPipeline", cancellationToken);
        if (!probe.Success) return probe;
        await FreezeRuntimeAsync(uv, python, environmentRoot, cancellationToken);

        var version = await GetHuggingFaceVersionAsync(model.Repository!, cancellationToken);
        if (version is null) return new(false, "暂时无法读取 MiniMax-Music3 官方版本。");
        var hf = Path.Combine(environmentRoot, "Scripts", "hf.exe");
        if (!File.Exists(hf)) return new(false, "MiniMax-Music3 下载组件未正确安装。");
        ModelInstallTransaction.Prepare(root, model.Id + ":" + version.Revision);
        var staging = ModelInstallTransaction.StagingPath(root);
        var download = HubDownloadCommand(hf, model.Repository!, staging, version.Revision,
            includes: ["modular_model_index.json", "config.json", "condition_encoder/*", "language_model/*", "rvq_depth_decoder/*", "scheduler/*", "tokenizer/*", "transformer/*", "vocoder/*"]);
        download.Environment["HF_XET_HIGH_PERFORMANCE"] = "1";
        download.Environment["HF_HUB_DOWNLOAD_TIMEOUT"] = "300";
        progress?.Report(new(null, "正在下载 MiniMax-Music3 官方模型（约 27 GB）"));
        var result = await RunProcessAsync(download, cancellationToken, progress);
        if (result.ExitCode != 0) return new(false, string.IsNullOrWhiteSpace(result.Error) ? "MiniMax-Music3 下载失败。" : result.Error);
        if (!File.Exists(Path.Combine(staging, model.Marker)) || !Directory.Exists(Path.Combine(staging, "language_model")) || !Directory.Exists(Path.Combine(staging, "transformer")))
            return new(false, "MiniMax-Music3 下载完成，但完整性检查未通过。正式模型目录未被修改。");
        File.WriteAllText(Path.Combine(staging, ".aurora-revision"), version.Revision);
        File.WriteAllText(Path.Combine(staging, ".aurora-version"), version.DateVersion);
        File.WriteAllText(Path.Combine(staging, ".aurora-paired-runtime"), Path.GetFullPath(environmentRoot));
        var minimaxReceipt = ModelInstallTransaction.CommitWithReceipt(root);
        try
        {
            RuntimeEnvironment.Activate(logicalEnvironment, environmentRoot);
        }
        catch (Exception ex)
        {
            try { ModelInstallTransaction.RevertCommit(minimaxReceipt); }
            catch (Exception revertEx) { throw new AggregateException("MiniMax-Music3 环境激活与回滚均失败。", ex, revertEx); }
            throw;
        }
        WriteInstalledVersion(model.Id, version.DateVersion);
        return new(true, "MiniMax-Music3 已安装、自动配置并可在音乐创作中启用", "current");
    }

    internal ProcessStartInfo MiniMaxInstallCommand(string uv, string python)
    {
        var info = CreateInstaller(uv);
        // An unconstrained second --upgrade replaced CUDA torch with the PyPI CPU build.
        foreach (var value in new[] { "pip", "install", "--python", python, "torch==2.8.0", "torchaudio==2.8.0", "--torch-backend=cu128",
            "git+https://github.com/huggingface/diffusers@dafe3733fcfdbf3c48915fe77be3aef65b5d6a2d", "transformers", "accelerate", "soundfile", "gradio", "huggingface_hub[hf_xet]" })
            info.ArgumentList.Add(value);
        return info;
    }

    private async Task<OperationResult> InstallIndexTtsAsync(ModelDefinition model, string root, IProgress<ModelInstallProgress>? progress, CancellationToken cancellationToken)
    {
        const string repoUrl = "https://github.com/index-tts/index-tts.git";
        var uv = ResolveUvExecutable();
        if (uv is null) return MissingBundledTool("uv");
        var appRoot = Path.Combine(settings.Current.LocalAiRoot, "AudioTools", "indextts-app");
        var logicalEnvironment = Path.Combine(settings.Current.LocalAiRoot, "AudioTools", "indextts-env");
        var release = await GetGitHubRepositoryReleaseAsync(repoUrl, cancellationToken);
        if (release is null) return new(false, "暂时无法读取 IndexTTS-2.5 上游代码版本。");
        progress?.Report(new(null, "正在获取 IndexTTS-2.5 官方推理代码"));
        ModelInstallTransaction.Prepare(appRoot, "indextts-app:" + release.Tag + release.Commit);
        var appStaging = ModelInstallTransaction.StagingPath(appRoot);
        if (!Directory.Exists(Path.Combine(appStaging, ".git")))
        {
            var init = await RunGitAsync(appStaging, ["init", "--quiet"], cancellationToken);
            if (!init.Success) return init;
        }
        var setOrigin = await RunGitAsync(appStaging, ["remote", "set-url", "origin", "--", repoUrl], cancellationToken);
        if (!setOrigin.Success)
        {
            var addOrigin = await RunGitAsync(appStaging, ["remote", "add", "origin", "--", repoUrl], cancellationToken);
            if (!addOrigin.Success) return addOrigin;
        }
        OperationResult checkout;
        string verifiedCommit;
        if (!string.IsNullOrWhiteSpace(release.Tag) && IsSafeGitRefName(release.Tag))
        {
            var expectedCommit = await ResolveGitHubReleaseCommitAsync(release, cancellationToken) ?? "";
            if (!Sha1HexRegex().IsMatch(expectedCommit))
                return new(false, "暂时无法验证 IndexTTS-2.5 正式版标签修订，已停止安装。");
            var tagRef = $"refs/tags/{release.Tag}";
            var fetch = await RunGitAsync(appStaging, ["fetch", "--quiet", "--force", "origin", "--", $"{tagRef}:{tagRef}"], cancellationToken, TimeSpan.FromMinutes(5));
            if (!fetch.Success) return fetch;
            checkout = await RunGitAsync(appStaging, ["checkout", "--force", "--detach", tagRef, "--"], cancellationToken, TimeSpan.FromMinutes(5));
            if (checkout.Success)
            {
                var headCheck = await RunGitAsync(appStaging, ["rev-parse", "HEAD"], cancellationToken);
                if (!headCheck.Success || !string.Equals(headCheck.Path, expectedCommit, StringComparison.OrdinalIgnoreCase))
                    return new(false, "IndexTTS-2.5 上游标签修订与校验值不一致，已停止安装。");
            }
            verifiedCommit = expectedCommit;
        }
        else if (IsSafeGitRefName(release.Branch) && Sha1HexRegex().IsMatch(release.Commit))
        {
            var fetch = await RunGitAsync(appStaging, ["fetch", "--quiet", "--force", "origin", "--", $"refs/heads/{release.Branch}"], cancellationToken, TimeSpan.FromMinutes(5));
            if (!fetch.Success) return fetch;
            checkout = await RunGitAsync(appStaging, ["checkout", "--force", "--detach", release.Commit, "--"], cancellationToken, TimeSpan.FromMinutes(5));
            verifiedCommit = release.Commit;
        }
        else
        {
            return new(false, "IndexTTS-2.5 上游分支或提交修订无效，已停止安装。");
        }
        if (!checkout.Success) return checkout;
        // Guarantee a clean, untampered worktree even when resuming an existing staging checkout.
        var reset = await RunGitAsync(appStaging, ["reset", "--hard", verifiedCommit], cancellationToken);
        if (!reset.Success) return reset;
        var clean = await RunGitAsync(appStaging, ["clean", "-fdx", "-e", ".aurora-download-identity"], cancellationToken);
        if (!clean.Success) return clean;
        if (!File.Exists(Path.Combine(appStaging, "webui.py")))
            return new(false, "IndexTTS-2.5 代码缺少 webui.py，正式目录未被修改。");

        var environmentRoot = RuntimeEnvironment.CreateCandidate(settings.Current.LocalAiRoot);
        progress?.Report(new(null, "正在配置 IndexTTS-2.5 Python 3.11 运行环境"));
        var sync = CreateInstaller(uv);
        foreach (var value in new[] { "sync", "--project", appStaging, "--extra", "webui", "--no-editable" }) sync.ArgumentList.Add(value);
        sync.Environment["UV_PROJECT_ENVIRONMENT"] = environmentRoot;
        var syncResult = await RunProcessAsync(sync, cancellationToken, progress);
        if (syncResult.ExitCode != 0) return new(false, string.IsNullOrWhiteSpace(syncResult.Error) ? "IndexTTS-2.5 运行环境配置失败。" : syncResult.Error);
        var python = Path.Combine(environmentRoot, "Scripts", "python.exe");
        var probe = await ProbePythonRuntimeAsync(python, "import sys, torch, gradio; sys.path.insert(0, " + JsonSerializer.Serialize(appStaging) + "); from indextts.infer_v2_5 import IndexTTS2", cancellationToken);
        if (!probe.Success) return probe;
        await FreezeRuntimeAsync(uv, python, environmentRoot, cancellationToken);

        var version = await GetHuggingFaceVersionAsync(model.Repository!, cancellationToken);
        if (version is null) return new(false, "暂时无法读取 IndexTTS-2.5 模型版本。");
        var bootstrap = await EnsureHuggingFaceBootstrapAsync(progress, cancellationToken);
        if (!bootstrap.Success || string.IsNullOrWhiteSpace(bootstrap.Path)) return bootstrap;
        ModelInstallTransaction.Prepare(root, model.Id + ":" + version.Revision);
        var staging = ModelInstallTransaction.StagingPath(root);
        var download = HubDownloadCommand(bootstrap.Path, model.Repository!, staging, version.Revision);
        download.Environment["HF_XET_HIGH_PERFORMANCE"] = "1";
        download.Environment["HF_HUB_DOWNLOAD_TIMEOUT"] = "300";
        progress?.Report(new(null, "正在从 Hugging Face 下载 IndexTTS-2.5 主模型权重（约 5.5 GB）"));
        var dlResult = await RunProcessAsync(download, cancellationToken, progress);
        if (dlResult.ExitCode != 0) return new(false, string.IsNullOrWhiteSpace(dlResult.Error) ? "IndexTTS-2.5 模型下载失败。" : dlResult.Error);

        // Pre-download all 4 offline auxiliary models required by indextts/infer_v2_5.py into {staging}/hf_cache/.
        var hfCache = Path.Combine(staging, "hf_cache");
        Directory.CreateDirectory(hfCache);
        (string Repo, string Dest, string[]? Files, string Stage)[] auxiliaryDownloads =
        [
            ("facebook/w2v-bert-2.0", Path.Combine(hfCache, "w2v-bert-2.0"), null, "正在下载 IndexTTS-2.5 辅助模型 w2v-bert-2.0"),
            ("amphion/MaskGCT", Path.Combine(hfCache, ".maskgct-tmp"), ["semantic_codec/model.safetensors"], "正在下载 IndexTTS-2.5 辅助模型 MaskGCT"),
            ("funasr/campplus", hfCache, ["campplus_cn_common.bin"], "正在下载 IndexTTS-2.5 辅助模型 CAMPPlus"),
            ("nvidia/bigvgan_v2_22khz_80band_256x", Path.Combine(hfCache, "bigvgan"), ["config.json", "bigvgan_generator.pt"], "正在下载 IndexTTS-2.5 辅助模型 BigVGAN")
        ];
        foreach (var aux in auxiliaryDownloads)
        {
            Directory.CreateDirectory(aux.Dest);
            var auxCmd = HubDownloadCommand(bootstrap.Path, aux.Repo, aux.Dest, files: aux.Files);
            auxCmd.Environment["HF_XET_HIGH_PERFORMANCE"] = "1";
            auxCmd.Environment["HF_HUB_DOWNLOAD_TIMEOUT"] = "300";
            progress?.Report(new(null, aux.Stage));
            var auxRes = await RunProcessAsync(auxCmd, cancellationToken, progress);
            if (auxRes.ExitCode != 0) return new(false, string.IsNullOrWhiteSpace(auxRes.Error) ? $"IndexTTS-2.5 辅助模型 {aux.Repo} 下载失败。" : auxRes.Error);
        }
        var maskGctSrc = Path.Combine(hfCache, ".maskgct-tmp", "semantic_codec", "model.safetensors");
        var maskGctDst = Path.Combine(hfCache, "semantic_codec_model.safetensors");
        if (ModelHealthPolicy.HasNonemptyFile(maskGctSrc))
        {
            File.Copy(maskGctSrc, maskGctDst, overwrite: true);
            try { Directory.Delete(Path.Combine(hfCache, ".maskgct-tmp"), recursive: true); } catch { }
        }

        foreach (var reqFile in new[]
        {
            "config.yaml", "gpt.pth", "s2mel.pth", "codec.pth",
            "multilingual_zh_ja_yue_char_del.tiktoken", "wav2vec2bert_stats.pt",
            "feat1.pt", "feat2.pt",
            Path.Combine("qwen0.6bemo4-merge", "model.safetensors"),
            Path.Combine("hf_cache", "w2v-bert-2.0", "config.json"),
            Path.Combine("hf_cache", "w2v-bert-2.0", "model.safetensors"),
            Path.Combine("hf_cache", "semantic_codec_model.safetensors"),
            Path.Combine("hf_cache", "campplus_cn_common.bin"),
            Path.Combine("hf_cache", "bigvgan", "config.json"),
            Path.Combine("hf_cache", "bigvgan", "bigvgan_generator.pt")
        })
        {
            if (!ModelHealthPolicy.HasNonemptyFile(Path.Combine(staging, reqFile)))
                return new(false, $"IndexTTS-2.5 缺少必需文件 {reqFile}，正式模型目录未被修改。");
        }
        File.WriteAllText(Path.Combine(appStaging, ".aurora-revision"), verifiedCommit);
        File.WriteAllText(Path.Combine(staging, ".aurora-revision"), version.Revision);
        File.WriteAllText(Path.Combine(staging, ".aurora-version"), version.DateVersion);
        File.WriteAllText(Path.Combine(staging, ".aurora-paired-runtime"), Path.GetFullPath(environmentRoot));
        ModelInstallTransaction.CommitReceipt? appReceipt = null;
        ModelInstallTransaction.CommitReceipt? weightsReceipt = null;
        try
        {
            appReceipt = ModelInstallTransaction.CommitWithReceipt(appRoot);
            weightsReceipt = ModelInstallTransaction.CommitWithReceipt(root);
            RuntimeEnvironment.Activate(logicalEnvironment, environmentRoot);
        }
        catch (Exception ex)
        {
            var revertErrors = new List<Exception>();
            if (weightsReceipt is not null)
            {
                try { ModelInstallTransaction.RevertCommit(weightsReceipt); }
                catch (Exception revertEx) { revertErrors.Add(revertEx); }
            }
            if (appReceipt is not null)
            {
                try { ModelInstallTransaction.RevertCommit(appReceipt); }
                catch (Exception revertEx) { revertErrors.Add(revertEx); }
            }
            if (revertErrors.Count > 0)
                throw new AggregateException("IndexTTS-2.5 联合提交失败，且部分回滚未能自动恢复。", [ex, .. revertErrors]);
            throw;
        }
        WriteInstalledVersion(model.Id, version.DateVersion);
        return new(true, "IndexTTS-2.5 已安装、自动配置并可在配音工作台中启用", "current");
    }

    private async Task<OperationResult> EnsureQwen3AsrRuntimeAsync(IProgress<ModelInstallProgress>? progress, CancellationToken cancellationToken, bool forceRebuild = false, bool activateImmediately = true)
    {
        var root = Path.Combine(settings.Current.LocalAiRoot, "AudioTools", "qwen3-asr-env");
        var current = RuntimeEnvironment.Resolve(root);
        var currentPython = RuntimeEnvironment.PythonPath(current);
        const string probeExpr = "import torch, soundfile, soxr, nagisa, soynlp; from transformers import AutoProcessor, AutoModelForMultimodalLM, AutoModelForTokenClassification";
        if (!forceRebuild && File.Exists(currentPython))
        {
            var ready = await ProbePythonRuntimeAsync(currentPython, probeExpr, cancellationToken);
            if (ready.Success) return new(true, ready.Message, null);
        }
        var uv = await EnsureUvExecutableAsync(progress, cancellationToken);
        if (uv is null) return new(false, "无法安装或找到模型部署组件 uv，无法创建 Qwen3-ASR 运行环境。");
        var candidate = RuntimeEnvironment.CreateCandidate(settings.Current.LocalAiRoot);
        var python = Path.Combine(candidate, "Scripts", "python.exe");
        var create = CreateInstaller(uv);
        foreach (var value in new[] { "venv", "--python", "3.11", candidate }) create.ArgumentList.Add(value);
        progress?.Report(new(null, "正在创建 Qwen3-ASR Python 3.11 隔离环境"));
        var createResult = await RunProcessAsync(create, cancellationToken, progress);
        if (createResult.ExitCode != 0) return new(false, string.IsNullOrWhiteSpace(createResult.Error) ? "Qwen3-ASR 隔离环境创建失败。" : createResult.Error);
        var install = CreateInstaller(uv);
        foreach (var value in new[] { "pip", "install", "--python", python, "torch==2.8.0", "torchaudio==2.8.0", "--torch-backend=cu128", "transformers>=5.13.0", "accelerate", "soundfile", "soxr", "nagisa", "--only-binary=nagisa", "soynlp", "numpy", "huggingface_hub[hf_xet]" })
            install.ArgumentList.Add(value);
        progress?.Report(new(null, "正在安装 Qwen3-ASR 推理依赖（PyTorch + Transformers）"));
        var installResult = await RunProcessAsync(install, cancellationToken, progress);
        if (installResult.ExitCode != 0) return new(false, string.IsNullOrWhiteSpace(installResult.Error) ? "Qwen3-ASR 运行环境配置失败。" : installResult.Error);
        var checkCmd = CreateInstaller(uv);
        foreach (var value in new[] { "pip", "check", "--python", python }) checkCmd.ArgumentList.Add(value);
        var checkResult = await RunProcessAsync(checkCmd, cancellationToken, progress);
        if (checkResult.ExitCode != 0) return new(false, "Qwen3-ASR 依赖检查失败：" + checkResult.Error);
        var candidateProbe = await ProbePythonRuntimeAsync(python, probeExpr, cancellationToken);
        if (!candidateProbe.Success) return candidateProbe;
        await FreezeRuntimeAsync(uv, python, candidate, cancellationToken);
        if (activateImmediately) RuntimeEnvironment.Activate(root, candidate);
        return new(true, "Qwen3-ASR 运行环境已就绪", candidate);
    }

    internal static ProcessStartInfo HubDownloadCommand(string executable, string repository, string? destination = null,
        string? revision = null, IReadOnlyList<string>? files = null, IReadOnlyList<string>? includes = null)
    {
        if (files is { Count: > 0 } && includes is { Count: > 0 }) throw new ArgumentException("Explicit filenames and patterns must not be mixed.");
        var info = new ProcessStartInfo(executable) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
        info.ArgumentList.Add("download");
        info.ArgumentList.Add(repository);
        foreach (var file in files ?? []) info.ArgumentList.Add(file);
        if (revision is not null) { info.ArgumentList.Add("--revision"); info.ArgumentList.Add(revision); }
        if (destination is not null) { info.ArgumentList.Add("--local-dir"); info.ArgumentList.Add(destination); }
        // hf 1.x uses a repeatable single-value option; a trailing value otherwise
        // becomes a positional filename and causes the include filter to be ignored.
        foreach (var pattern in includes ?? []) { info.ArgumentList.Add("--include"); info.ArgumentList.Add(pattern); }
        return info;
    }

    private string? ResolveUvExecutable()
    {
        if (BundledTools.Find("uv") is { } bundled) return bundled;
        var candidates = new[]
        {
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Microsoft", "WinGet", "Links", "uv.exe"),
            Path.Combine(settings.Current.LocalAiRoot, "Qwen3-TTS", "Python312", "Scripts", "uv.exe")
        };
        foreach (var candidate in candidates) if (File.Exists(candidate)) return candidate;
        foreach (var folder in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            var candidate = Path.Combine(folder.Trim(), "uv.exe");
            if (File.Exists(candidate)) return candidate;
        }
        return null;
    }

    private Task<string?> EnsureUvExecutableAsync(IProgress<ModelInstallProgress>? progress, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult<string?>(ResolveUvExecutable() ?? throw new IOException(MissingBundledTool("uv").Message));
    }

    private OperationResult MissingBundledTool(string tool) => new(false, new LocalizationService(settings).Format("maintenanceMissingTool", tool));

    private ProcessStartInfo CreateInstaller(string executable)
    {
        var info = new ProcessStartInfo(executable) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
        BundledTools.ConfigureInstaller(info, settings.Current.LocalAiRoot);
        return info;
    }

    public async Task<IReadOnlyDictionary<string, OperationResult>> CheckAllAsync(IProgress<ModelCheckProgress>? progress = null, CancellationToken cancellationToken = default)
    {
        var result = new System.Collections.Concurrent.ConcurrentDictionary<string, OperationResult>(StringComparer.OrdinalIgnoreCase);
        using var gate = new SemaphoreSlim(4, 4);
        var completed = 0;
        var tasks = catalog.Definitions.Select(async model =>
        {
            await gate.WaitAsync(cancellationToken);
            try { result[model.Id] = await CheckAsync(model, cancellationToken); }
            finally
            {
                gate.Release();
                progress?.Report(new ModelCheckProgress(Interlocked.Increment(ref completed), catalog.Definitions.Count, model.Name));
            }
        });
        await Task.WhenAll(tasks);
        return result;
    }

    private async Task<OperationResult> InstallManifestEntryAsync(ModelDefinition model, ModelUpdateEntry entry, string root, IProgress<ModelInstallProgress>? progress, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(entry.Url) || entry.Sha256.Length != 64) return new(false, "更新清单不完整，已停止更新。");
        var folder = Path.Combine(settings.UpdatesRoot, "Models", model.Id, entry.Version);
        Directory.CreateDirectory(folder);
        var package = Path.Combine(folder, entry.PackageKind.Equals("zip", StringComparison.OrdinalIgnoreCase) ? "package.zip" : "package.bin");
        await DownloadFileAsync(entry.Url, package, progress, cancellationToken);
        progress?.Report(new(null, "正在校验模型包完整性"));
        await using (var stream = File.OpenRead(package))
        {
            var actual = Convert.ToHexString(await SHA256.HashDataAsync(stream, cancellationToken));
            if (!actual.Equals(entry.Sha256, StringComparison.OrdinalIgnoreCase)) { File.Delete(package); return new(false, "更新包校验失败，已安全停止。"); }
        }
        ModelInstallTransaction.Prepare(root);
        var installRoot = ModelInstallTransaction.StagingPath(root);
        progress?.Report(new(null, "正在安装模型文件"));
        if (entry.PackageKind.Equals("zip", StringComparison.OrdinalIgnoreCase)) ZipFile.ExtractToDirectory(package, installRoot, true);
        else
        {
            if (string.IsNullOrWhiteSpace(entry.RelativePath)) return new(false, "更新清单缺少安装位置。");
            var destination = Path.GetFullPath(Path.Combine(installRoot, entry.RelativePath));
            var installBoundary = Path.TrimEndingDirectorySeparator(Path.GetFullPath(installRoot)) + Path.DirectorySeparatorChar;
            if (!destination.StartsWith(installBoundary, StringComparison.OrdinalIgnoreCase)) return new(false, "更新路径不安全，已停止更新。");
            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            File.Copy(package, destination, true);
        }
        if (!File.Exists(Path.Combine(installRoot, model.Marker))) return new(false, "模型包已解压，但完整性检查未通过。正式模型目录未被修改。");
        ModelInstallTransaction.Commit(root);
        WriteInstalledVersion(model.Id, entry.Version);
        return new(true, $"{model.Name} 已更新至 {entry.Version}");
    }

    private async Task<ModelUpdateEntry?> FindManifestEntryAsync(string id, CancellationToken cancellationToken = default)
    {
        try
        {
            var json = await metadataClient.GetStringAsync(ManifestUrl, cancellationToken);
            var manifest = JsonSerializer.Deserialize<ModelUpdateManifest>(json);
            return manifest?.Models.FirstOrDefault(x => x.Id.Equals(id, StringComparison.OrdinalIgnoreCase));
        }
        catch (OperationCanceledException) { throw; }
        catch { return null; }
    }

    private sealed record HuggingFaceVersion(string Revision, string DateVersion);

    private async Task<HuggingFaceVersion?> GetHuggingFaceVersionAsync(string repository, CancellationToken cancellationToken = default)
    {
        try
        {
            var json = await metadataClient.GetStringAsync("https://huggingface.co/api/models/" + repository, cancellationToken);
            using var document = JsonDocument.Parse(json);
            var revision = document.RootElement.TryGetProperty("sha", out var sha) ? sha.GetString() : null;
            var modified = document.RootElement.TryGetProperty("lastModified", out var lastModified) ? lastModified.GetString() : null;
            if (string.IsNullOrWhiteSpace(revision) || !DateTimeOffset.TryParse(modified, out var date)) return null;
            return new(revision, date.UtcDateTime.ToString("yyyy.MM.dd"));
        }
        catch (OperationCanceledException) { throw; }
        catch { return null; }
    }

    private async Task<OperationResult> UpdateHuggingFaceAsync(ModelDefinition model, string root, IProgress<ModelInstallProgress>? progress, CancellationToken cancellationToken)
    {
        progress?.Report(new(null, "正在读取模型版本"));
        var version = await GetHuggingFaceVersionAsync(model.Repository!, cancellationToken);
        if (version is null) return new(false, "暂时无法连接 Hugging Face");
        return await DownloadHuggingFaceRevisionAsync(model, root, version.Revision, progress, cancellationToken, version.DateVersion);
    }

    public Task<OperationResult> RollbackAsync(ModelDefinition model)
    {
        if (FindRunningProcess(model) is { } running) return Task.FromResult(new OperationResult(false, $"请先结束 {running} 再回退模型。"));
        var root = Path.Combine(settings.Current.LocalAiRoot, model.RelativeRoot);
        try
        {
            if (model.Id.Equals("minimax-music3", StringComparison.OrdinalIgnoreCase)
                || model.Id.Equals("indextts-2-5", StringComparison.OrdinalIgnoreCase))
            {
                var envFolder = model.Id.Equals("minimax-music3", StringComparison.OrdinalIgnoreCase) ? "minimax-music3-env" : "indextts-env";
                var envRoot = Path.Combine(settings.Current.LocalAiRoot, "AudioTools", envFolder);
                var prevWeights = ModelInstallTransaction.PreviousPath(root);
                var hasPrevWeights = Directory.Exists(prevWeights);
                if (hasPrevWeights)
                {
                    string? targetEnv = null;
                    var pairedFile = Path.Combine(prevWeights, ".aurora-paired-runtime");
                    if (File.Exists(pairedFile))
                    {
                        var pairedPath = File.ReadAllText(pairedFile).Trim();
                        if (string.IsNullOrWhiteSpace(pairedPath) || !Path.IsPathFullyQualified(pairedPath) || !File.Exists(RuntimeEnvironment.PythonPath(pairedPath)))
                            return Task.FromResult(new OperationResult(false, "上一个版本配对的运行环境已缺失，已保留当前可用版本与运行环境。"));
                        targetEnv = Path.GetFullPath(pairedPath);
                    }
                    else if (RuntimeEnvironment.CanRollback(envRoot))
                    {
                        var prevEnvFile = Path.Combine(envRoot, ".aurora-previous-runtime");
                        if (File.Exists(prevEnvFile))
                        {
                            var prevEnvPath = File.ReadAllText(prevEnvFile).Trim();
                            if (!string.IsNullOrWhiteSpace(prevEnvPath) && Path.IsPathFullyQualified(prevEnvPath) && File.Exists(RuntimeEnvironment.PythonPath(prevEnvPath)))
                                targetEnv = Path.GetFullPath(prevEnvPath);
                        }
                    }
                    var currentEnv = RuntimeEnvironment.Resolve(envRoot);
                    var needEnvSwitch = targetEnv is not null && !string.Equals(targetEnv, currentEnv, StringComparison.OrdinalIgnoreCase);
                    var appRoot = model.Id.Equals("indextts-2-5", StringComparison.OrdinalIgnoreCase)
                        ? Path.Combine(settings.Current.LocalAiRoot, "AudioTools", "indextts-app")
                        : null;
                    if (appRoot is not null)
                    {
                        var prevApp = ModelInstallTransaction.PreviousPath(appRoot);
                        if (!Directory.Exists(prevApp) || !File.Exists(Path.Combine(prevApp, "webui.py")))
                            return Task.FromResult(new OperationResult(false, "上一个版本配对的 IndexTTS-2.5 推理代码已缺失，已保留当前可用版本与运行环境。"));
                    }
                    if (ModelInstallTransaction.RestorePrevious(root))
                    {
                        var restoredApp = false;
                        try
                        {
                            if (appRoot is not null)
                                restoredApp = ModelInstallTransaction.RestorePrevious(appRoot);
                            if (needEnvSwitch) RuntimeEnvironment.Activate(envRoot, targetEnv!);
                        }
                        catch
                        {
                            if (restoredApp && appRoot is not null) try { ModelInstallTransaction.RevertRestore(appRoot); } catch { }
                            try { ModelInstallTransaction.RevertRestore(root); } catch { }
                            throw;
                        }
                        var restoredRevision = ReadModelRevision(root);
                        if (!string.IsNullOrWhiteSpace(restoredRevision)) WriteInstalledVersion(model.Id, restoredRevision);
                        var msg = needEnvSwitch
                            ? $"{model.Name} 已联合恢复至上一个可用版本与运行环境。"
                            : $"{model.Name} 已恢复到上一个可用版本。";
                        return Task.FromResult(new OperationResult(true, msg, "current"));
                    }
                }
                if (RuntimeEnvironment.CanRollback(envRoot) && RuntimeEnvironment.Rollback(envRoot))
                {
                    try
                    {
                        var pairedFile = Path.Combine(root, ".aurora-paired-runtime");
                        var pairedTmp = pairedFile + ".tmp";
                        File.WriteAllText(pairedTmp, Path.GetFullPath(RuntimeEnvironment.Resolve(envRoot)));
                        File.Move(pairedTmp, pairedFile, true);
                    }
                    catch
                    {
                        try { RuntimeEnvironment.Rollback(envRoot); } catch { }
                        throw;
                    }
                    return Task.FromResult(new OperationResult(true, $"{model.Name} 已恢复到上一个运行环境。", "current"));
                }
                if (model.Id.Equals("indextts-2-5", StringComparison.OrdinalIgnoreCase))
                {
                    var appRoot = Path.Combine(settings.Current.LocalAiRoot, "AudioTools", "indextts-app");
                    if (ModelInstallTransaction.RestorePrevious(appRoot))
                        return Task.FromResult(new OperationResult(true, $"{model.Name} 已恢复到上一个可用版本。", "current"));
                }
            }
            if (model.Id is "qwen3-asr-06b" or "qwen3-asr-17b")
            {
                var asrEnv = Path.Combine(settings.Current.LocalAiRoot, "AudioTools", "qwen3-asr-env");
                var prevWeights = ModelInstallTransaction.PreviousPath(root);
                if (Directory.Exists(prevWeights))
                {
                    string? targetEnv = null;
                    var pairedFile = Path.Combine(prevWeights, ".aurora-paired-runtime");
                    if (File.Exists(pairedFile))
                    {
                        var pairedPath = File.ReadAllText(pairedFile).Trim();
                        if (string.IsNullOrWhiteSpace(pairedPath) || !Path.IsPathFullyQualified(pairedPath) || !File.Exists(RuntimeEnvironment.PythonPath(pairedPath)))
                            return Task.FromResult(new OperationResult(false, "上一个版本配对的运行环境已缺失，已保留当前可用版本与运行环境。"));
                        targetEnv = Path.GetFullPath(pairedPath);
                    }
                    var currentEnv = RuntimeEnvironment.Resolve(asrEnv);
                    var needEnvSwitch = targetEnv is not null && !string.Equals(targetEnv, currentEnv, StringComparison.OrdinalIgnoreCase);
                    if (ModelInstallTransaction.RestorePrevious(root))
                    {
                        if (needEnvSwitch)
                        {
                            try
                            {
                                RuntimeEnvironment.Activate(asrEnv, targetEnv!);
                                SyncQwenAsrPairedRuntimeFiles(asrEnv, targetEnv!);
                            }
                            catch
                            {
                                try { ModelInstallTransaction.RevertRestore(root); } catch { }
                                throw;
                            }
                        }
                        var restoredRevision = ReadModelRevision(root);
                        if (!string.IsNullOrWhiteSpace(restoredRevision)) WriteInstalledVersion(model.Id, restoredRevision);
                        var msg = needEnvSwitch
                            ? $"{model.Name} 已联合恢复至上一个可用版本与运行环境。"
                            : $"{model.Name} 已恢复到上一个可用版本。";
                        return Task.FromResult(new OperationResult(true, msg, "current"));
                    }
                }
                if (RuntimeEnvironment.CanRollback(asrEnv) && RuntimeEnvironment.Rollback(asrEnv))
                {
                    SyncQwenAsrPairedRuntimeFiles(asrEnv, RuntimeEnvironment.Resolve(asrEnv));
                    return Task.FromResult(new OperationResult(true, $"{model.Name} 已恢复到上一个运行环境。", "current"));
                }
            }
            if (RuntimeEnvironment.Rollback(root)) return Task.FromResult(new OperationResult(true, $"{model.Name} 已恢复到上一个运行环境。", "current"));
            if (ModelInstallTransaction.RestorePrevious(root))
            {
                var restoredRevision = ReadModelRevision(root);
                if (!string.IsNullOrWhiteSpace(restoredRevision)) WriteInstalledVersion(model.Id, restoredRevision);
                return Task.FromResult(new OperationResult(true, $"{model.Name} 已恢复到上一个可用版本。", "current"));
            }
        }
        catch (Exception ex) { return Task.FromResult(new OperationResult(false, $"恢复失败：{ex.Message}")); }
        return Task.FromResult(new OperationResult(false, "此模型还没有可恢复的版本快照。"));
    }

    private void SyncQwenAsrPairedRuntimeFiles(string logicalEnvironment, string targetRuntimePath)
    {
        var fullTarget = Path.GetFullPath(targetRuntimePath);
        var pairedBackups = new List<(string FilePath, bool Existed, string? PreviousContent)>();
        try
        {
            foreach (var siblingId in new[] { "qwen3-asr-06b", "qwen3-asr-17b" })
            {
                var sibling = catalog.Find(siblingId);
                if (sibling is null) continue;
                var siblingRoot = Path.Combine(settings.Current.LocalAiRoot, sibling.RelativeRoot);
                if (!Directory.Exists(siblingRoot)) continue;
                var pairedFile = Path.Combine(siblingRoot, ".aurora-paired-runtime");
                var existed = File.Exists(pairedFile);
                var prevContent = existed ? File.ReadAllText(pairedFile) : null;
                pairedBackups.Add((pairedFile, existed, prevContent));
                var pairedTmp = pairedFile + ".tmp";
                File.WriteAllText(pairedTmp, fullTarget);
                File.Move(pairedTmp, pairedFile, true);
            }
        }
        catch
        {
            foreach (var (filePath, existed, prevContent) in pairedBackups)
            {
                try
                {
                    if (existed && prevContent is not null) File.WriteAllText(filePath, prevContent);
                    else if (!existed && File.Exists(filePath)) File.Delete(filePath);
                }
                catch { }
            }
            try { RuntimeEnvironment.Rollback(logicalEnvironment); } catch { }
            throw;
        }
    }

    private async Task<OperationResult> DownloadHuggingFaceRevisionAsync(ModelDefinition model, string root, string revision, IProgress<ModelInstallProgress>? progress, CancellationToken cancellationToken, string? dateVersion = null)
    {
        if (model.Id.StartsWith("whisper-", StringComparison.OrdinalIgnoreCase))
        {
            var installed = await EnsureWhisperRuntimeAsync(progress, cancellationToken);
            if (!installed.Success) return installed;
        }
        if (model.Id.StartsWith("qwen3-tts-", StringComparison.OrdinalIgnoreCase))
        {
            var runtime = await EnsureQwenTtsRuntimeAsync(progress, cancellationToken);
            if (!runtime.Success) return runtime;
        }
        var isQwenAsr = model.Id is "qwen3-asr-06b" or "qwen3-asr-17b";
        var bootstrap = await EnsureHuggingFaceBootstrapAsync(progress, cancellationToken);
        if (!bootstrap.Success || string.IsNullOrWhiteSpace(bootstrap.Path)) return bootstrap;
        ModelInstallTransaction.Prepare(root, model.Id + ":" + revision);
        var staging = ModelInstallTransaction.StagingPath(root);
        var info = HubDownloadCommand(bootstrap.Path, model.Repository!, staging, revision,
            files: model.Id.Equals("soulx-singer-svc", StringComparison.OrdinalIgnoreCase) ? ["model-svc.pt", "config.yaml", "README.md"] : null);
        info.Environment["HF_XET_HIGH_PERFORMANCE"] = "1";
        info.Environment["HF_HUB_DOWNLOAD_TIMEOUT"] = "300";
        File.WriteAllText(Path.Combine(staging, ".aurora-installing"), DateTimeOffset.UtcNow.ToString("O"));
        progress?.Report(new(null, $"正在从 Hugging Face 下载 {model.Name}"));
        var result = await RunProcessAsync(info, cancellationToken, progress);
        if (result.ExitCode != 0) return new(false, string.IsNullOrWhiteSpace(result.Error) ? "模型更新失败" : result.Error);

        string? pendingAsrCandidate = null;
        if (isQwenAsr)
        {
            // Prepare candidate runtime only after weights download succeeds, and activate atomically with commit.
            var runtime = await EnsureQwen3AsrRuntimeAsync(progress, cancellationToken, forceRebuild: false, activateImmediately: false);
            if (!runtime.Success) return runtime;
            pendingAsrCandidate = runtime.Path;
        }
        var missing = ModelHealthPolicy.MissingRequirements(model, settings.Current.LocalAiRoot, staging)
            .Where(item => !(pendingAsrCandidate is not null && item == "Qwen3-ASR Python 运行环境"))
            .ToList();
        if (missing.Count > 0) return new(false, "模型完整性检查未通过：" + string.Join("、", missing) + "。正式模型目录未被修改。");
        File.WriteAllText(Path.Combine(staging, ".aurora-revision"), revision);
        if (!string.IsNullOrWhiteSpace(dateVersion)) File.WriteAllText(Path.Combine(staging, ".aurora-version"), dateVersion);
        if (isQwenAsr)
        {
            var asrEnvRoot = Path.Combine(settings.Current.LocalAiRoot, "AudioTools", "qwen3-asr-env");
            var pairedAsrEnv = pendingAsrCandidate ?? RuntimeEnvironment.Resolve(asrEnvRoot);
            File.WriteAllText(Path.Combine(staging, ".aurora-paired-runtime"), Path.GetFullPath(pairedAsrEnv));
        }
        File.Delete(Path.Combine(staging, ".aurora-installing"));
        var hfReceipt = ModelInstallTransaction.CommitWithReceipt(root);
        if (pendingAsrCandidate is not null)
        {
            var asrEnvRoot = Path.Combine(settings.Current.LocalAiRoot, "AudioTools", "qwen3-asr-env");
            try
            {
                RuntimeEnvironment.Activate(asrEnvRoot, pendingAsrCandidate);
                SyncQwenAsrPairedRuntimeFiles(asrEnvRoot, pendingAsrCandidate);
            }
            catch (Exception ex)
            {
                try { ModelInstallTransaction.RevertCommit(hfReceipt); }
                catch (Exception revertEx) { throw new AggregateException("Qwen3-ASR 环境激活与回滚均失败。", ex, revertEx); }
                throw;
            }
        }
        return new(true, $"{model.Name} 已安装并校验", "current");
    }

    private async Task<OperationResult> EnsureHuggingFaceBootstrapAsync(IProgress<ModelInstallProgress>? progress, CancellationToken cancellationToken)
    {
        var uv = await EnsureUvExecutableAsync(progress, cancellationToken);
        if (uv is null) return new(false, "无法安装或找到模型部署组件 uv。");
        var root = Path.Combine(settings.Current.LocalAiRoot, "AudioTools", "aurora-download-env");
        var python = Path.Combine(root, "Scripts", "python.exe");
        var environment = await EnsureUvEnvironmentAsync(uv, root, python, progress, cancellationToken);
        if (!environment.Success) return environment;
        var launcher = Path.Combine(root, "Scripts", "hf.exe");
        if (!File.Exists(launcher))
        {
            progress?.Report(new(null, "正在配置独立模型下载组件"));
            var install = CreateInstaller(uv);
            foreach (var value in new[] { "pip", "install", "--upgrade", "--python", python, "huggingface_hub[hf_xet]" }) install.ArgumentList.Add(value);
            var result = await RunProcessAsync(install, cancellationToken, progress);
            if (result.ExitCode != 0) return new(false, string.IsNullOrWhiteSpace(result.Error) ? "独立模型下载组件配置失败。" : result.Error);
        }
        return File.Exists(launcher) ? new(true, "模型下载组件已就绪", launcher) : new(false, "模型下载组件未正确生成。");
    }

    private async Task<OperationResult> EnsureQwenTtsRuntimeAsync(IProgress<ModelInstallProgress>? progress, CancellationToken cancellationToken)
    {
        var sox = await EnsureSoxAsync(progress, cancellationToken);
        if (!sox.Success) return sox;
        var root = Path.Combine(settings.Current.LocalAiRoot, "Qwen3-TTS", "Python312");
        var current = RuntimeEnvironment.Resolve(root);
        if (File.Exists(Path.Combine(current, "Scripts", "qwen-tts-demo.exe")))
        {
            var ready = await ProbePythonRuntimeAsync(RuntimeEnvironment.PythonPath(current), "import torch, torchaudio, qwen_tts, gradio", cancellationToken);
            if (ready.Success) return ready;
        }
        var uv = await EnsureUvExecutableAsync(progress, cancellationToken);
        if (uv is null) return new(false, "无法安装或找到模型部署组件 uv，无法创建 Qwen3-TTS 运行环境。");
        var candidate = RuntimeEnvironment.CreateCandidate(settings.Current.LocalAiRoot);
        var python = Path.Combine(candidate, "Scripts", "python.exe");
        var launcher = Path.Combine(candidate, "Scripts", "qwen-tts-demo.exe");
        var create = CreateInstaller(uv);
        foreach (var value in new[] { "venv", "--python", "3.12", candidate }) create.ArgumentList.Add(value);
        progress?.Report(new(null, "正在创建 Qwen3-TTS Python 3.12 隔离环境"));
        var createResult = await RunProcessAsync(create, cancellationToken, progress);
        if (createResult.ExitCode != 0) return new(false, string.IsNullOrWhiteSpace(createResult.Error) ? "Qwen3-TTS 隔离环境创建失败。" : createResult.Error);
        var install = CreateInstaller(uv);
        foreach (var value in new[] { "pip", "install", "--python", python, "torch==2.8.0", "torchaudio==2.8.0", "--torch-backend=cu128", "qwen-tts==0.1.1", "huggingface_hub[hf_xet]" }) install.ArgumentList.Add(value);
        var installResult = await RunProcessAsync(install, cancellationToken, progress);
        if (installResult.ExitCode != 0 || !File.Exists(launcher)) return new(false, string.IsNullOrWhiteSpace(installResult.Error) ? "Qwen3-TTS 运行环境配置失败。" : installResult.Error);
        var checkCmd = CreateInstaller(uv);
        foreach (var value in new[] { "pip", "check", "--python", python }) checkCmd.ArgumentList.Add(value);
        var checkResult = await RunProcessAsync(checkCmd, cancellationToken, progress);
        if (checkResult.ExitCode != 0) return new(false, "Qwen3-TTS 依赖检查失败：" + checkResult.Error);
        var candidateProbe = await ProbePythonRuntimeAsync(python, "import torch, torchaudio, qwen_tts, gradio", cancellationToken);
        if (!candidateProbe.Success) return candidateProbe;
        await FreezeRuntimeAsync(uv, python, candidate, cancellationToken);
        RuntimeEnvironment.Activate(root, candidate);
        return new(true, "Qwen3-TTS 运行环境已就绪", "current");
    }

    private async Task<OperationResult> ProbePythonRuntimeAsync(string python, string imports, CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromMinutes(2));
        var info = new ProcessStartInfo(python) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
        info.Environment["HF_HUB_OFFLINE"] = "1";
        info.Environment["TRANSFORMERS_OFFLINE"] = "1";
        info.Environment["PYTHONUTF8"] = "1";
        foreach (var value in new[] { "-B", "-c", imports + "; print('AURORA_RUNTIME_OK')" }) info.ArgumentList.Add(value);
        var result = await RunProcessAsync(info, timeout.Token);
        return result.ExitCode == 0 ? new(true, "运行环境导入检查通过。") : new(false, "运行环境导入检查失败：" + result.Error);
    }

    private async Task FreezeRuntimeAsync(string uv, string python, string root, CancellationToken cancellationToken)
    {
        var info = CreateInstaller(uv);
        foreach (var value in new[] { "pip", "freeze", "--python", python }) info.ArgumentList.Add(value);
        var result = await RunProcessAsync(info, cancellationToken);
        if (result.ExitCode != 0) throw new InvalidOperationException("无法记录候选运行环境依赖。" + result.Error);
        await File.WriteAllTextAsync(Path.Combine(root, "requirements.aurora.txt"), result.Output, cancellationToken);
    }

    private Task<OperationResult> EnsureSoxAsync(IProgress<ModelInstallProgress>? progress, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(BundledTools.Find("sox") is not null || ExecutableOnPath("sox.exe")
            ? new OperationResult(true, "SoX 音频组件已就绪", "current") : MissingBundledTool("SoX"));
    }

    private Task<OperationResult> EnsureWhisperRuntimeAsync(IProgress<ModelInstallProgress>? progress, CancellationToken cancellationToken)
    {
        var runtime = catalog.Find("faster-whisper")!;
        return catalog.IsInstalled(runtime) ? Task.FromResult(new OperationResult(true, "字幕运行组件已就绪"))
            : InstallGitHubReleaseAsync(runtime, Path.Combine(settings.Current.LocalAiRoot, runtime.RelativeRoot), progress, cancellationToken);
    }

    private Task<OperationResult> EnsureFfmpegAsync(IProgress<ModelInstallProgress>? progress, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(AudioRuntime.FindFfmpeg(settings.Current.LocalAiRoot) is not null && AudioRuntime.FindFfprobe(settings.Current.LocalAiRoot) is not null
            ? new OperationResult(true, "FFmpeg 已就绪。") : MissingBundledTool("FFmpeg / ffprobe"));
    }

    private static bool ExecutableOnPath(string fileName)
    {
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

    private static string ResolveExistingModelRoot(ModelDefinition model, string root)
    {
        if (!model.Id.StartsWith("whisper-", StringComparison.OrdinalIgnoreCase) || File.Exists(Path.Combine(root, model.Marker))) return root;
        var legacy = LegacyWhisperRoot(root);
        return legacy is not null && File.Exists(Path.Combine(legacy, model.Marker)) ? legacy : root;
    }

    private static OperationResult MigrateLegacyWhisperRoot(ModelDefinition model, string root)
    {
        if (!model.Id.StartsWith("whisper-", StringComparison.OrdinalIgnoreCase) || File.Exists(Path.Combine(root, model.Marker)))
            return new OperationResult(true, "模型目录已就绪。", root);
        var legacy = LegacyWhisperRoot(root);
        if (legacy is null || !File.Exists(Path.Combine(legacy, model.Marker)))
            return new OperationResult(true, "模型目录无需迁移。", root);
        if (Directory.Exists(root))
            return new OperationResult(false, "Whisper 新旧模型目录同时存在，且新目录不完整。为避免覆盖数据，Aurora 已停止更新；请在模型管理中执行检查 / 修复。");
        try
        {
            Directory.Move(legacy, root);
            return new OperationResult(true, "Whisper 旧模型目录已兼容迁移。", root);
        }
        catch (Exception ex)
        {
            return new OperationResult(false, $"Whisper 模型目录迁移失败：{ex.Message}。请关闭占用模型文件的程序后重试。");
        }
    }

    private static string? LegacyWhisperRoot(string root)
    {
        var folder = Path.GetFileName(root);
        const string prefix = "faster-whisper-";
        return folder.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
            ? Path.Combine(Path.GetDirectoryName(root)!, folder[prefix.Length..])
            : null;
    }

    private static string ReadModelRevision(string root)
    {
        try
        {
            var path = Path.Combine(root, ".aurora-revision");
            if (File.Exists(path)) return File.ReadAllText(path).Trim();
            var downloadMetadata = Path.Combine(root, ".cache", "huggingface", "download", "model.safetensors.metadata");
            return File.Exists(downloadMetadata) ? File.ReadLines(downloadMetadata).FirstOrDefault()?.Trim() ?? "" : "";
        }
        catch { return ""; }
    }

    private string ReadInstalledVersion(string id)
    {
        var path = Path.Combine(settings.AppDataRoot, "Models", id + ".version");
        try { return File.Exists(path) ? File.ReadAllText(path).Trim() : ""; } catch { return ""; }
    }

    private void WriteInstalledVersion(string id, string version)
    {
        var folder = Path.Combine(settings.AppDataRoot, "Models");
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, id + ".version"), version);
    }

    private static async Task<OperationResult> RunGitAsync(string root, IReadOnlyList<string> arguments, CancellationToken cancellationToken = default, TimeSpan? timeout = null)
    {
        try
        {
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            deadline.CancelAfter(timeout ?? TimeSpan.FromMinutes(2));
            var info = new ProcessStartInfo(BundledTools.Find("git") ?? "git") { WorkingDirectory = root, UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
            foreach (var arg in arguments) info.ArgumentList.Add(arg);
            BundledTools.Configure(info);
            using var process = new Process { StartInfo = info };
            BackgroundProcess.Start(process);
            var outputTask = process.StandardOutput.ReadToEndAsync(); var errorTask = process.StandardError.ReadToEndAsync();
            try { await BackgroundProcess.WaitForExitAsync(process, deadline.Token); }
            finally { await Task.WhenAll(outputTask, errorTask).WaitAsync(TimeSpan.FromSeconds(10)); }
            var output = (await outputTask).Trim(); var error = (await errorTask).Trim();
            return process.ExitCode == 0 ? new(true, string.IsNullOrWhiteSpace(output) ? "更新完成" : output, output) : new(false, string.IsNullOrWhiteSpace(error) ? "更新失败" : error);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
        catch (OperationCanceledException) { return new(false, "Git 操作超时，已安全停止。"); }
        catch (Exception ex) { return new(false, ex.Message); }
    }

    private async Task DownloadFileAsync(string url, string destination, IProgress<ModelInstallProgress>? progress, CancellationToken cancellationToken, long? expectedLength = null)
    {
        var partial = destination + ".part";
        for (var attempt = 0; attempt < 2; attempt++)
        {
            var existing = File.Exists(partial) ? new FileInfo(partial).Length : 0;
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            if (existing > 0) request.Headers.Range = new RangeHeaderValue(existing, null);
            using var networkDeadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            networkDeadline.CancelAfter(TimeSpan.FromSeconds(60));
            using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, networkDeadline.Token);
            if (response.StatusCode == System.Net.HttpStatusCode.RequestedRangeNotSatisfiable && existing > 0)
            {
                var serverLength = response.Content.Headers.ContentRange?.Length;
                if (DownloadResumeGuard.CanPromotePartial(response.StatusCode, existing, expectedLength ?? serverLength))
                {
                    File.Move(partial, destination, true);
                    return;
                }
                File.Delete(partial);
                continue;
            }
            response.EnsureSuccessStatusCode();
            var resumed = response.StatusCode == System.Net.HttpStatusCode.PartialContent;
            if (resumed && response.Content.Headers.ContentRange?.From != existing)
                throw new IOException("服务器返回了不匹配的断点范围，临时文件已保留。");
            if (!resumed) existing = 0;
            long? total = response.Content.Headers.ContentLength is { } length ? length + existing : null;
            await using var input = await response.Content.ReadAsStreamAsync(cancellationToken);
            await using var output = new FileStream(partial, resumed ? FileMode.Append : FileMode.Create, FileAccess.Write, FileShare.Read, 1024 * 1024, true);
            var buffer = ArrayPool<byte>.Shared.Rent(1024 * 1024);
            var received = existing;
            var watch = Stopwatch.StartNew();
            var lastReport = TimeSpan.Zero;
            try
            {
                while (true)
                {
                    // Reset on received bytes: a slow but active download is not a stalled one.
                    networkDeadline.CancelAfter(TimeSpan.FromSeconds(60));
                    var read = await input.ReadAsync(buffer.AsMemory(0, 1024 * 1024), networkDeadline.Token);
                    if (read == 0) break;
                    await output.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
                    received += read;
                    if (watch.Elapsed - lastReport < TimeSpan.FromMilliseconds(180)) continue;
                    lastReport = watch.Elapsed;
                    var speed = (received - existing) / Math.Max(.1, watch.Elapsed.TotalSeconds);
                    progress?.Report(new(total is > 0 ? received * 100d / total.Value : null, "正在下载模型包", received, total, speed));
                }
            }
            finally { ArrayPool<byte>.Shared.Return(buffer); }
            await output.FlushAsync(cancellationToken);
            // Windows does not allow renaming this FileShare.Read handle while it is open.
            await output.DisposeAsync();
            cancellationToken.ThrowIfCancellationRequested();
            if ((total.HasValue && received != total.Value) || (expectedLength.HasValue && received != expectedLength.Value))
                throw new IOException("下载尚未完整，临时文件已保留，请重试。");
            File.Move(partial, destination, true);
            return;
        }
        throw new IOException("服务器拒绝了断点位置，重新下载仍未成功。");
    }

    private async Task<(int ExitCode, string Output, string Error)> RunProcessAsync(ProcessStartInfo info, CancellationToken cancellationToken = default, IProgress<ModelInstallProgress>? progress = null)
    {
        BundledTools.ConfigureInstaller(info, settings.Current.LocalAiRoot);
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(TimeSpan.FromHours(4));
        using var process = new Process { StartInfo = info };
        var output = new Queue<string>();
        var errors = new Queue<string>();
        const int MaxBufferedLines = 400;
        var sync = new object();
        void RecordLine(Queue<string> destination, string value)
        {
            lock (sync)
            {
                destination.Enqueue(value);
                while (destination.Count > MaxBufferedLines) destination.Dequeue();
            }
            if (!IsProgressNoise(value)) progress?.Report(new(null, "", 0, null, 0, value));
        }
        process.OutputDataReceived += (_, args) => { if (!string.IsNullOrWhiteSpace(args.Data)) RecordLine(output, args.Data); };
        process.ErrorDataReceived += (_, args) => { if (!string.IsNullOrWhiteSpace(args.Data)) RecordLine(errors, args.Data); };
        BackgroundProcess.Start(process);
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        using var pulseCancellation = CancellationTokenSource.CreateLinkedTokenSource(deadline.Token);
        var elapsed = Stopwatch.StartNew();
        async Task Pulse()
        {
            using var timer = new PeriodicTimer(TimeSpan.FromSeconds(10));
            try
            {
                while (await timer.WaitForNextTickAsync(pulseCancellation.Token))
                    progress?.Report(new(null, "", LogLine: new LocalizationService(settings).Format("maintenanceWaiting", elapsed.Elapsed.ToString(@"hh\:mm\:ss"))));
            }
            catch (OperationCanceledException) when (pulseCancellation.IsCancellationRequested) { }
        }
        var pulse = Pulse();
        try
        {
            await BackgroundProcess.WaitForExitAsync(process, deadline.Token);
            // WaitForExitAsync drains both redirected event streams before completing.
            // https://learn.microsoft.com/dotnet/api/system.diagnostics.process.waitforexitasync
            lock (sync) return (process.ExitCode, string.Join(Environment.NewLine, output), string.Join(Environment.NewLine, errors));
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        { throw new TimeoutException(new LocalizationService(settings).Get("maintenanceTimeout")); }
        finally { await pulseCancellation.CancelAsync(); await pulse; }
    }

    private static bool IsProgressNoise(string value) =>
        value.StartsWith("Using Python ", StringComparison.OrdinalIgnoreCase)
        && value.Contains(" environment at:", StringComparison.OrdinalIgnoreCase);

    private static string LogLine(string value) => value.Length > 180 ? value[..180] : value;

    private static void LinkOrCopyFile(string source, string destination)
    {
        if (File.Exists(destination)) File.Delete(destination);
        if (OperatingSystem.IsWindows() && CreateHardLinkW(destination, source, IntPtr.Zero)) return;
        File.Copy(source, destination, overwrite: true);
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CreateHardLinkW(string lpFileName, string lpExistingFileName, IntPtr lpSecurityAttributes);

    private static HttpClient CreateClient()
    {
        var value = new HttpClient(new SocketsHttpHandler { PooledConnectionLifetime = TimeSpan.FromMinutes(5) }) { Timeout = TimeSpan.FromHours(8) };
        value.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("Aurora-Audio-Studio", Assembly.GetExecutingAssembly().GetName().Version?.ToString(3) ?? "2.3.1"));
        return value;
    }

    private static HttpClient CreateMetadataClient()
    {
        var value = CreateClient();
        value.Timeout = TimeSpan.FromSeconds(30);
        return value;
    }
}
