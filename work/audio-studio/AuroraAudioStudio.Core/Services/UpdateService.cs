using System.Buffers;
using System.Diagnostics;
using System.Net.Http.Headers;
using System.Net;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using AuroraAudioStudio.Models;

namespace AuroraAudioStudio.Services;

public sealed class UpdateService(SettingsService settings, LocalizationService localization, HttpClient? clientOverride = null)
{
#if UPDATE_VALIDATION
    private const string LatestReleaseApi = "https://api.github.com/repos/swy2018/Aurora-Audio-Studio/releases/tags/v0.9.9";
#else
    private const string LatestReleaseApi = WindowsReleasePolicy.ReleasesApi;
#endif
    private static readonly HttpClient SharedClient = CreateClient();
    private static readonly TimeSpan ReleasesCacheTtl = TimeSpan.FromMinutes(5);
    private static (DateTimeOffset At, string Payload)? CachedReleases;
    private readonly HttpClient client = clientOverride ?? SharedClient;
    private readonly bool useReleasesCache = clientOverride is null;

    internal static string ResolveCurrentVersion(Assembly? entryAssembly = null)
    {
        var entry = entryAssembly ?? Assembly.GetEntryAssembly();
        var entryName = entry?.GetName().Name;
        var source = entry is not null && entryName is "Aurora Audio Studio" or "Aurora" or "AuroraAudioStudio" or "AuroraAudioStudio.Mac" or "AuroraAudioStudio.Desktop"
            ? entry
            : typeof(UpdateService).Assembly;
        return source.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0]
            ?? source.GetName().Version?.ToString(3)
            ?? "0.0.0";
    }

    public async Task<AppUpdateInfo> CheckAsync(CancellationToken cancellationToken = default, bool rollback = false)
    {
        var current = ResolveCurrentVersion();
        try
        {
            string payload;
            var cached = CachedReleases;
            if (useReleasesCache && cached is { } hit && DateTimeOffset.UtcNow - hit.At < ReleasesCacheTtl)
            {
                payload = hit.Payload;
            }
            else
            {
                using var request = new HttpRequestMessage(HttpMethod.Get, LatestReleaseApi);
                AttachOptionalGitHubAuth(request);
                using var response = await client.SendAsync(request, cancellationToken);
                if (response.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.TooManyRequests)
                {
                    using var fallback = await client.GetAsync(WindowsReleasePolicy.ReleasesSnapshotUrl, cancellationToken);
                    if (!fallback.IsSuccessStatusCode)
                        throw new HttpRequestException(localization.Translate("GitHub 接口请求次数受限，请稍后重试。"));
                    payload = await fallback.Content.ReadAsStringAsync(cancellationToken);
                }
                else
                {
                    response.EnsureSuccessStatusCode();
                    payload = await response.Content.ReadAsStringAsync(cancellationToken);
                }
                if (useReleasesCache) CachedReleases = (DateTimeOffset.UtcNow, payload);
            }
            var release = WindowsReleasePolicy.Select(payload,
                rollback ? "stable" : settings.Current.AppUpdateChannel, rollback ? current : null);
            if (release is null) return new(false, current, current, "https://github.com/swy2018/Aurora-Audio-Studio/releases",
                null, null, localization.Get(rollback ? "rollbackUnavailable" : "updateUnavailable"));
            var latestText = release.TagName.Trim().TrimStart('v', 'V');
            var available = rollback || AppReleaseVersion.Parse(latestText) is { } latest && AppReleaseVersion.Parse(current) is { } installed && latest > installed;
            var installer = release.Assets.First(a => a.Name == WindowsReleasePolicy.InstallerName(release.TagName));
            var checksum = release.Assets.FirstOrDefault(a => a.Name == installer.Name + ".sha256")
                ?? release.Assets.FirstOrDefault(a => a.Name == "SHA256SUMS.txt");
            var releaseUrl = string.IsNullOrWhiteSpace(release.HtmlUrl)
                ? $"https://github.com/swy2018/Aurora-Audio-Studio/releases/tag/{release.TagName}"
                : release.HtmlUrl;
            var message = available
                ? installer is null || checksum is null ? localization.Get("updateAssetsIncomplete") : localization.Get("updateReady")
                : localization.Get("updateUpToDate");
            return new(available, current, latestText, releaseUrl, installer?.BrowserDownloadUrl, checksum?.BrowserDownloadUrl,
                rollback && checksum is not null ? localization.Get("rollbackAvailable") : message, IsRollback: rollback);
        }
        catch (Exception ex)
        {
            return new(false, current, current, "https://github.com/swy2018/Aurora-Audio-Studio/releases", null, null, localization.Format("updateCheckFailed", ex.Message), false);
        }
    }

    public async Task<OperationResult> DownloadAndInstallAsync(AppUpdateInfo update, IProgress<AppUpdateProgress>? progress = null, CancellationToken cancellationToken = default, Func<bool>? canInstall = null)
    {
        if (!update.UpdateAvailable || update.InstallerUrl is null || update.ChecksumUrl is null)
            return new(false, localization.Get("updateUnavailable"));
        var parsedLatest = AppReleaseVersion.Parse(update.LatestVersion);
        var parsedCurrent = AppReleaseVersion.Parse(update.CurrentVersion);
        if (parsedLatest is null)
            return new(false, localization.Get("updateUnavailable"));
        if (update.IsRollback)
        {
            if (!AppReleaseVersion.IsPreviousStable(update.LatestVersion, false, update.CurrentVersion))
                return new(false, localization.Get("rollbackUnavailable"));
        }
        else if (parsedCurrent is not null && parsedLatest <= parsedCurrent)
        {
            return new(false, localization.Get("updateUpToDate"));
        }
        var installerName = WindowsReleasePolicy.InstallerName(update.LatestVersion);
        string? clientLogPath = null;
        try
        {
            WindowsReleasePolicy.ValidateAssetUrl(update.InstallerUrl, installerName);
            WindowsReleasePolicy.ValidateChecksumUrl(update.ChecksumUrl, installerName);
            var safeVersionDir = update.LatestVersion.Trim().TrimStart('v', 'V');
            var updateRoot = Path.Combine(settings.UpdatesRoot, safeVersionDir);
            Directory.CreateDirectory(updateRoot);
            var installerPath = Path.Combine(updateRoot, "Aurora-Audio-Studio-Setup-x64.exe");
            clientLogPath = Path.Combine(settings.LogsRoot, $"update-client-{DateTime.Now:yyyyMMdd-HHmmss}.log");
            WriteLog(clientLogPath, $"Update requested: {update.CurrentVersion} -> {update.LatestVersion}");
            progress?.Report(new(2, localization.Get("updateChecking"), true));
            var checksumText = await GetStringWithRetryAsync(update.ChecksumUrl, clientLogPath, cancellationToken);
            var expected = WindowsReleasePolicy.ReadChecksum(checksumText,
                installerName,
                new Uri(update.ChecksumUrl).AbsolutePath.EndsWith(".exe.sha256", StringComparison.Ordinal));

            progress?.Report(new(8, localization.Format("updateDownloading", update.LatestVersion)));
            await DownloadWithResumeAsync(update.InstallerUrl, installerPath, expected, clientLogPath, progress, update.LatestVersion, cancellationToken);
            WriteLog(clientLogPath, "Download completed.");
            progress?.Report(new(88, localization.Get("updateVerifying"), true));
            var actual = await HashFileAsync(installerPath, cancellationToken);
            if (!actual.Equals(expected, StringComparison.OrdinalIgnoreCase))
            {
                File.Delete(installerPath);
                DeleteIfExists(installerPath + ".partial.sha256");
                WriteLog(clientLogPath, $"Verification failed: expected={expected}, actual={actual}");
                return new(false, localization.Get("updateVerificationFailed"));
            }
            DeleteIfExists(installerPath + ".partial.sha256");
            WriteLog(clientLogPath, $"Verification succeeded: sha256={actual}");
            if (canInstall is not null && !canInstall()) return new(false, localization.Get("appInstallBusy"));
            var logPath = Path.Combine(settings.LogsRoot, $"update-{DateTime.Now:yyyyMMdd-HHmmss}.log");
            progress?.Report(new(95, localization.Get("updatePreparingInstall"), true));
            var automaticRestart = UpdateFlowGuard.SupportsSafeRestart(update.LatestVersion);
            var arguments = UpdateFlowGuard.BuildInstallerArguments(Environment.ProcessId, logPath, automaticRestart);
            WriteLog(clientLogPath, $"Launching installer: {arguments}");
            var installer = Process.Start(new ProcessStartInfo(installerPath, arguments)
            {
                // Let Setup request its own elevation so Inno retains the original user.
                UseShellExecute = true
            }) ?? throw new InvalidOperationException("The verified installer process could not be started.");
            await Task.Delay(500, CancellationToken.None);
            if (installer.HasExited && installer.ExitCode != 0)
                throw new InvalidOperationException($"The installer exited before handoff with code {installer.ExitCode}.");
            progress?.Report(new(100, localization.Get("updateInstallerHandoff")));
            WriteLog(clientLogPath, $"Installer handoff succeeded: pid={installer.Id}");
            return new(true, localization.Get(automaticRestart ? "updateStarted" : "updateManualRestart"), installerPath);
        }
        catch (Exception ex)
        {
            if (clientLogPath is not null) WriteLog(clientLogPath, $"Update failed: {ex}");
            return new(false, localization.Format("updateInstallFailed", ex.Message));
        }
    }

    private async Task<string> GetStringWithRetryAsync(string url, string logPath, CancellationToken cancellationToken)
    {
        Exception? lastError = null;
        for (var attempt = 1; attempt <= 4; attempt++)
        {
            try { return await client.GetStringAsync(url, cancellationToken); }
            catch (Exception ex) when (ex is HttpRequestException or IOException && attempt < 4)
            {
                lastError = ex;
                WriteLog(logPath, $"Metadata request interrupted; retry {attempt}/3: {ex.Message}");
                await Task.Delay(TimeSpan.FromSeconds(attempt * 2), cancellationToken);
            }
        }
        throw lastError ?? new HttpRequestException("The update metadata request failed.");
    }

    private async Task DownloadWithResumeAsync(
        string url,
        string installerPath,
        string expectedSha256,
        string logPath,
        IProgress<AppUpdateProgress>? progress,
        string version,
        CancellationToken cancellationToken)
    {
        var markerPath = installerPath + ".partial.sha256";
        var markerMatches = File.Exists(markerPath)
            && string.Equals((await File.ReadAllTextAsync(markerPath, cancellationToken)).Trim(), expectedSha256, StringComparison.OrdinalIgnoreCase);
        if (!markerMatches)
        {
            DeleteIfExists(installerPath);
            await File.WriteAllTextAsync(markerPath, expectedSha256, cancellationToken);
        }

        Exception? lastError = null;
        for (var attempt = 1; attempt <= 8; attempt++)
        {
            var existingLength = File.Exists(installerPath) ? new FileInfo(installerPath).Length : 0;
            try
            {
                using var request = new HttpRequestMessage(HttpMethod.Get, url);
                if (existingLength > 0) request.Headers.Range = new RangeHeaderValue(existingLength, null);
                using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
                if (response.StatusCode == HttpStatusCode.RequestedRangeNotSatisfiable && existingLength > 0)
                {
                    var completedHash = await HashFileAsync(installerPath, cancellationToken);
                    if (completedHash.Equals(expectedSha256, StringComparison.OrdinalIgnoreCase))
                    {
                        WriteLog(logPath, $"Existing partial file is already complete: bytes={existingLength}.");
                        return;
                    }
                    DeleteIfExists(installerPath);
                    WriteLog(logPath, "Server rejected the saved range and the local file was incomplete; restarting the download.");
                    continue;
                }
                response.EnsureSuccessStatusCode();

                var isResume = existingLength > 0 && response.StatusCode == HttpStatusCode.PartialContent;
                if (isResume && response.Content.Headers.ContentRange?.From != existingLength)
                {
                    DeleteIfExists(installerPath);
                    WriteLog(logPath, $"Server returned mismatched 206 range offset ({response.Content.Headers.ContentRange?.From?.ToString() ?? "null"} != {existingLength}); restarting clean.");
                    continue;
                }
                if (!isResume) existingLength = 0;
                var total = response.Content.Headers.ContentRange?.Length
                    ?? (response.Content.Headers.ContentLength is long remaining ? existingLength + remaining : null);
                WriteLog(logPath, $"Download attempt {attempt}/8: offset={existingLength}, bytes={total?.ToString() ?? "unknown"}, resumed={isResume}");

                await using var input = await response.Content.ReadAsStreamAsync(cancellationToken);
                await using var output = new FileStream(
                    installerPath,
                    isResume ? FileMode.Append : FileMode.Create,
                    FileAccess.Write,
                    FileShare.Read,
                    1024 * 128,
                    FileOptions.Asynchronous | FileOptions.SequentialScan);
                var buffer = ArrayPool<byte>.Shared.Rent(1024 * 128);
                var received = existingLength;
                try
                {
                    int read;
                    while ((read = await input.ReadAsync(buffer.AsMemory(0, 1024 * 128), cancellationToken)) > 0)
                    {
                        await output.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
                        received += read;
                        if (total > 0) progress?.Report(new(8 + (double)received / total.Value * 76, localization.Format("updateDownloading", version)));
                    }
                }
                finally { ArrayPool<byte>.Shared.Return(buffer); }
                await output.FlushAsync(cancellationToken);
                if (total is null || received >= total.Value) return;
                throw new EndOfStreamException($"The update stream ended at {received} of {total.Value} bytes.");
            }
            catch (Exception ex) when (ex is HttpRequestException or IOException && attempt < 8)
            {
                lastError = ex;
                var saved = File.Exists(installerPath) ? new FileInfo(installerPath).Length : 0;
                WriteLog(logPath, $"Download interrupted; saved={saved}, retry={attempt}/7: {ex.Message}");
                progress?.Report(new(8, localization.Format("updateDownloading", version), true));
                await Task.Delay(TimeSpan.FromSeconds(Math.Min(attempt * 2, 12)), cancellationToken);
            }
        }
        throw lastError ?? new IOException("The update download could not be completed.");
    }

    private static void AttachOptionalGitHubAuth(HttpRequestMessage request)
    {
        if (request.RequestUri is not { } uri || !uri.Host.Equals("api.github.com", StringComparison.OrdinalIgnoreCase)) return;
        var token = Environment.GetEnvironmentVariable("GITHUB_TOKEN");
        if (string.IsNullOrWhiteSpace(token)) token = Environment.GetEnvironmentVariable("GH_TOKEN");
        if (!string.IsNullOrWhiteSpace(token) && AuthenticationHeaderValue.TryParse("Bearer " + token.Trim(), out var auth))
            request.Headers.Authorization = auth;
    }

    private static HttpClient CreateClient()
    {
        var value = new HttpClient(new SocketsHttpHandler { PooledConnectionLifetime = TimeSpan.FromMinutes(5) })
        {
            Timeout = TimeSpan.FromMinutes(30),
            DefaultRequestVersion = HttpVersion.Version11,
            DefaultVersionPolicy = HttpVersionPolicy.RequestVersionExact
        };
        value.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("Aurora-Audio-Studio", ResolveCurrentVersion().Split('-')[0]));
        value.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        return value;
    }

    private static async Task<string> HashFileAsync(string path, CancellationToken token)
    {
        // File.OpenRead uses FileShare.Read; close it before deleting an invalid Windows cache.
        // https://learn.microsoft.com/dotnet/api/system.io.fileshare
        await using var stream = File.OpenRead(path);
        return Convert.ToHexString(await SHA256.HashDataAsync(stream, token));
    }

    private static void DeleteIfExists(string path)
    {
        if (File.Exists(path)) File.Delete(path);
    }

    private static void WriteLog(string path, string message)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.AppendAllText(path, $"[{DateTimeOffset.Now:O}] {message}{Environment.NewLine}");
        }
        catch { }
    }
}
