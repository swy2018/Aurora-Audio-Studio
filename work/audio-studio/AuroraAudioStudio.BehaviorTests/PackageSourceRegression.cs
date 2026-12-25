using System.Net;
using System.Text.Json;
using AuroraAudioStudio.Services;

internal static class PackageSourceRegression
{
    private sealed class Metadata : HttpMessageHandler
    {
        public string Comparison { get; set; } = "behind";
        public bool Prerelease { get; set; }
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            var path = request.RequestUri!.PathAndQuery;
            object value = path.EndsWith("/releases/latest") ? new { tag_name = "v0.1.5", prerelease = Prerelease, draft = false, published_at = "2026-11-27T00:00:00Z" }
                : path.Contains("/compare/") ? new { status = Comparison }
                : path.Contains("?per_page=") ? new[] { new { sha = new string('b', 40) } }
                : new { sha = new string('a', 40), commit = new { committer = new { date = "2026-11-27T00:00:00Z" } } };
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(JsonSerializer.Serialize(value)) });
        }
    }

    public static async Task RunAsync()
    {
        var root = Path.Combine(Path.GetTempPath(), "Aurora-SourcePolicy-" + Guid.NewGuid().ToString("N"));
        var settings = new SettingsService(Path.Combine(root, "settings"));
        var catalog = new ModelCatalogService(settings);
        var handler = new Metadata();
        using var http = new HttpClient(handler);
        var service = new ModelUpdateService(catalog, settings, metadataTransport: http);
        var model = catalog.Find("roformer")!;
        var info = Path.Combine(root, "Lib", "site-packages", "bs_roformer_infer-0.1.5.dist-info");
        Directory.CreateDirectory(info);
        await File.WriteAllTextAsync(Path.Combine(info, "METADATA"), "Version: 0.1.5\n");
        async Task Check(string expected, string name)
        {
            var result = await service.CheckPackageSourceAsync(model, root, default);
            if (result.Path != expected) throw new Exception(name + ": " + result.Message);
            Console.WriteLine("PASS " + name);
        }
        await Check("current", "legacy PyPI formal version remains current without treating HEAD as a release");
        await File.WriteAllTextAsync(Path.Combine(info, "METADATA"), "Version: 0.1.4\n");
        await Check("available", "older PyPI version can update to pinned formal source");
        await File.WriteAllTextAsync(Path.Combine(info, "METADATA"), "Version: 0.1.6\n");
        await Check("current", "higher local package version is never offered a downgrade");
        await File.WriteAllTextAsync(Path.Combine(info, "direct_url.json"), JsonSerializer.Serialize(new { url = "https://github.com/openmirlab/bs-roformer-infer.git", vcs_info = new { vcs = "git", commit_id = new string('b', 40) } }));
        await Check("current", "manual Git install newer than formal target is preserved");
        handler.Comparison = "ahead";
        await Check("available", "older Git revision can update to the formal target");
        handler.Comparison = "diverged";
        await Check("unverified", "divergent local source is not silently replaced");
        await File.WriteAllTextAsync(Path.Combine(info, "direct_url.json"), "{broken");
        await Check("unverified", "damaged VCS receipt is isolated to its model");
        handler.Prerelease = true;
        try { await service.ResolvePackageSourceAsync(ModelUpdateService.PackageSourceRepository("roformer")!, default); throw new Exception("Prerelease accepted"); }
        catch (IOException) { Console.WriteLine("PASS source resolver rejects a prerelease as a formal target"); }

        await RunRateLimitFallbackChecksAsync();
    }

    private sealed class RateLimitedHandler : HttpMessageHandler
    {
        public HttpStatusCode ApiStatus { get; set; } = HttpStatusCode.Forbidden;
        public string? ReleasesLatestTag200 { get; set; }
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            var url = request.RequestUri!.AbsoluteUri;
            if (url.Contains("api.github.com", StringComparison.OrdinalIgnoreCase))
            {
                if (ReleasesLatestTag200 is not null && url.EndsWith("/releases/latest", StringComparison.OrdinalIgnoreCase))
                    return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(JsonSerializer.Serialize(new { tag_name = ReleasesLatestTag200, draft = false, prerelease = false })) });
                return Task.FromResult(new HttpResponseMessage(ApiStatus) { Content = new StringContent("{\"message\":\"API rate limit exceeded\"}") });
            }
            if (url.Contains("github.com/openmirlab/bs-roformer-infer/releases/latest", StringComparison.OrdinalIgnoreCase))
            {
                var res = new HttpResponseMessage(HttpStatusCode.Found);
                res.Headers.Location = new Uri("https://github.com/openmirlab/bs-roformer-infer/releases/tag/v0.3.0");
                return Task.FromResult(res);
            }
            if (url.Contains("github.com/ACE-Music/ACE-Music-V1-Flash/releases/latest", StringComparison.OrdinalIgnoreCase))
            {
                var res = new HttpResponseMessage(HttpStatusCode.Found);
                res.Headers.Location = new Uri("https://github.com/ACE-Music/ACE-Music-V1-Flash/releases/tag/v0.4.1");
                return Task.FromResult(res);
            }
            if (url.Contains("github.com/SubtitleEdit/subtitleedit/releases/latest", StringComparison.OrdinalIgnoreCase))
            {
                var res = new HttpResponseMessage(HttpStatusCode.Found);
                res.Headers.Location = new Uri("https://github.com/SubtitleEdit/subtitleedit/releases/tag/v5.5.0");
                return Task.FromResult(res);
            }
            if (url.Contains("github.com/Plachtaa/seed-vc/releases/latest", StringComparison.OrdinalIgnoreCase))
            {
                var res = new HttpResponseMessage(HttpStatusCode.Found);
                res.Headers.Location = new Uri("https://github.com/Plachtaa/seed-vc/releases");
                return Task.FromResult(res);
            }
            if (url.Contains("/releases/expanded_assets/Faster-Whisper-XXL", StringComparison.OrdinalIgnoreCase))
            {
                const string html = "<li><a href=\"/Purfview/whisper-standalone-win/releases/download/Faster-Whisper-XXL/Faster-Whisper-XXL_r245.1_windows.7z\">r245.1</a></li>"
                                  + "<li><a href=\"/Purfview/whisper-standalone-win/releases/download/Faster-Whisper-XXL/Faster-Whisper-XXL_r245.4_windows.7z\">r245.4</a></li>"
                                  + "<li><a href=\"/Purfview/whisper-standalone-win/releases/download/Faster-Whisper-XXL/Faster-Whisper-XXL_r999.9_windows.7z.sha256\">decoy</a></li>";
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(html) });
            }
            if (url.Contains("/releases/expanded_assets/v5.5.0", StringComparison.OrdinalIgnoreCase))
            {
                var html = $"<li><a href=\"/SubtitleEdit/subtitleedit/releases/download/v5.5.0/SubtitleEdit-Windows-x64.zip\">zip</a><span>sha256:{new string('f', 64)}</span></li>";
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(html) });
            }
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
        }
    }

    private static async Task RunRateLimitFallbackChecksAsync()
    {
        var root = Path.Combine(Path.GetTempPath(), "Aurora-RateLimit-" + Guid.NewGuid().ToString("N"));
        try
        {
            var settings = new SettingsService(Path.Combine(root, "settings"));
            settings.Current.LocalAiRoot = Path.Combine(root, "LocalAI");
            var catalog = new ModelCatalogService(settings);
            var handler = new RateLimitedHandler();
            using var http = new HttpClient(handler);
            var service = new ModelUpdateService(catalog, settings, metadataTransport: http)
            {
                GitLsRemoteOverride = (repoUrl, args, _) =>
                {
                    if (repoUrl.Contains("bs-roformer-infer", StringComparison.OrdinalIgnoreCase))
                    {
                        if (args.Contains("refs/tags/v0.2.0"))
                            return Task.FromResult<string?>($"{new string('1', 40)}\trefs/tags/v0.2.0\n");
                        if (args.Contains("refs/tags/v0.3.0"))
                            return Task.FromResult<string?>($"{new string('2', 40)}\trefs/tags/v0.3.0\n{new string('3', 40)}\trefs/tags/v0.3.0^{{}}\n");
                        return Task.FromResult<string?>($"{new string('4', 40)}\tHEAD\n");
                    }
                    if (repoUrl.Contains("ACE-Music-V1-Flash", StringComparison.OrdinalIgnoreCase))
                        return Task.FromResult<string?>($"{new string('b', 40)}\trefs/tags/v0.4.1\n");
                    if (repoUrl.Contains("SubtitleEdit/subtitleedit", StringComparison.OrdinalIgnoreCase))
                        return Task.FromResult<string?>($"{new string('d', 40)}\trefs/tags/v5.5.0\n");
                    if (repoUrl.Contains("seed-vc", StringComparison.OrdinalIgnoreCase))
                        return Task.FromResult<string?>($"ref: refs/heads/main\tHEAD\n{new string('e', 40)}\tHEAD\n");
                    return Task.FromResult<string?>(null);
                }
            };

            // 1. Package source (roformer) under 403 rate limit: resolves formal v0.3.0^{} commit (40x'3') + unreleased HEAD
            var resolvedFormal = await service.ResolvePackageSourceAsync(ModelUpdateService.PackageSourceRepository("roformer")!, default);
            if (resolvedFormal.Tag != "v0.3.0" || resolvedFormal.Commit != new string('3', 40))
                throw new Exception($"F14 annotated tag deref mismatch: {resolvedFormal.Tag} / {resolvedFormal.Commit}");
            var rofRoot = Path.Combine(root, "rof");
            var rofMeta = Path.Combine(rofRoot, "Lib", "site-packages", "bs_roformer_infer-0.3.0.dist-info");
            Directory.CreateDirectory(rofMeta);
            await File.WriteAllTextAsync(Path.Combine(rofMeta, "METADATA"), "Version: 0.3.0\n");
            var rofCurrent = await service.CheckPackageSourceAsync(catalog.Find("roformer")!, rofRoot, default);
            if (!rofCurrent.Success || rofCurrent.Path != "current" || !rofCurrent.Message.Contains("44444444"))
                throw new Exception("403 roformer current check failed: " + rofCurrent.Message);
            await File.WriteAllTextAsync(Path.Combine(rofMeta, "METADATA"), "Version: 0.2.0\n");
            var rofAvail = await service.CheckPackageSourceAsync(catalog.Find("roformer")!, rofRoot, default);
            if (!rofAvail.Success || rofAvail.Path != "available")
                throw new Exception("403 roformer available check failed: " + rofAvail.Message);
            // F1: /releases/latest returns 200 for v0.2.0, then /commits/v0.2.0 hits 403 -> must resolve exact v0.2.0 commit, NOT v0.3.0!
            handler.ReleasesLatestTag200 = "v0.2.0";
            var exactResolved = await service.ResolvePackageSourceAsync(ModelUpdateService.PackageSourceRepository("roformer")!, default);
            if (exactResolved.Tag != "v0.2.0" || exactResolved.Commit != new string('1', 40))
                throw new Exception($"F1 exact tag fallback mismatch: {exactResolved.Tag} / {exactResolved.Commit}");
            handler.ReleasesLatestTag200 = null;
            // F2 & F07: installed != null (direct_url.json) under 403 /compare/ -> same-version different-commit AND unparseable dev version must stay unverified
            await File.WriteAllTextAsync(Path.Combine(rofMeta, "METADATA"), "Version: 0.3.0\n");
            await File.WriteAllTextAsync(Path.Combine(rofMeta, "direct_url.json"), JsonSerializer.Serialize(new { url = "https://github.com/openmirlab/bs-roformer-infer.git", vcs_info = new { vcs = "git", commit_id = new string('9', 40) } }));
            var rofSameVerDiffCommit = await service.CheckPackageSourceAsync(catalog.Find("roformer")!, rofRoot, default);
            if (rofSameVerDiffCommit.Success || rofSameVerDiffCommit.Path != "unverified")
                throw new Exception("F07 same-version different-commit under 403 must be unverified: " + rofSameVerDiffCommit.Message);
            await File.WriteAllTextAsync(Path.Combine(rofMeta, "METADATA"), "Version: 0.4.0.dev0\n");
            var rofUnverified = await service.CheckPackageSourceAsync(catalog.Find("roformer")!, rofRoot, default);
            if (rofUnverified.Success || rofUnverified.Path != "unverified")
                throw new Exception("F2 403 compare unparseable dev version should be unverified: " + rofUnverified.Message);
            Console.WriteLine("PASS package source 403 rate-limit fallback resolves exact deref commit, HEAD, and isolates unverified VCS installs");

            // 2. ACE Music V1 Flash under 403 rate limit
            var aceRoot = Path.Combine(root, "ace");
            Directory.CreateDirectory(aceRoot);
            await File.WriteAllTextAsync(Path.Combine(aceRoot, ".aurora-version"), "v0.4.1");
            var checkAce = typeof(ModelUpdateService).GetMethod("CheckAceMusicFlashAsync", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;
            var aceCurrent = await (Task<AuroraAudioStudio.Models.OperationResult>)checkAce.Invoke(service, [catalog.Find("ace-music-flash")!, aceRoot, CancellationToken.None])!;
            if (!aceCurrent.Success || aceCurrent.Path != "current" || !aceCurrent.Message.Contains("v0.4.1"))
                throw new Exception("403 ACE Music current check failed: " + aceCurrent.Message);
            await File.WriteAllTextAsync(Path.Combine(aceRoot, ".aurora-version"), "v0.4.0");
            var aceAvail = await (Task<AuroraAudioStudio.Models.OperationResult>)checkAce.Invoke(service, [catalog.Find("ace-music-flash")!, aceRoot, CancellationToken.None])!;
            if (!aceAvail.Success || aceAvail.Path != "available" || !aceAvail.Message.Contains("v0.4.1"))
                throw new Exception("403 ACE Music available check failed: " + aceAvail.Message);
            Console.WriteLine("PASS ACE Music V1 Flash 403 rate-limit fallback resolves latest tag via git ls-remote");

            // 3. Subtitle Edit (403) and Faster-Whisper XXL (429)
            static async Task<object?> InvokeTaskAsync(System.Reflection.MethodInfo m, object target, object?[] args)
            {
                var task = (Task)m.Invoke(target, args)!;
                await task;
                return task.GetType().GetProperty("Result")!.GetValue(task);
            }
            static string? Prop(object? obj, string name) => obj?.GetType().GetProperty(name)?.GetValue(obj)?.ToString();

            var getAsset = typeof(ModelUpdateService).GetMethod("GetGitHubReleaseAssetAsync", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;
            var seAsset = await InvokeTaskAsync(getAsset, service, [catalog.Find("subtitle-edit")!, CancellationToken.None]);
            if (seAsset is null || Prop(seAsset, "Version") != "5.5.0" || Prop(seAsset, "Url")?.EndsWith("/v5.5.0/SubtitleEdit-Windows-x64.zip") != true || Prop(seAsset, "Digest") != new string('f', 64))
                throw new Exception("403 Subtitle Edit fallback failed");
            handler.ApiStatus = HttpStatusCode.TooManyRequests;
            var fwAsset = await InvokeTaskAsync(getAsset, service, [catalog.Find("faster-whisper")!, CancellationToken.None]);
            if (fwAsset is null || Prop(fwAsset, "Version") != "245.4" || Prop(fwAsset, "Name") != "Faster-Whisper-XXL_r245.4_windows.7z")
                throw new Exception("429 Faster-Whisper XXL expanded_assets fallback failed");
            Console.WriteLine("PASS Subtitle Edit (403) and Faster-Whisper XXL (429) fallbacks resolve official releases");

            // 4. Tagless repo (Seed-VC) under 403/429 falls back to git ls-remote --symref HEAD
            var getRepo = typeof(ModelUpdateService).GetMethod("GetGitHubRepositoryReleaseAsync", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;
            var seedRel = await InvokeTaskAsync(getRepo, service, ["https://github.com/Plachtaa/seed-vc.git", CancellationToken.None]);
            if (seedRel is null || Prop(seedRel, "Branch") != "main" || Prop(seedRel, "Commit") != new string('e', 40))
                throw new Exception("429 tagless Seed-VC fallback failed");
            Console.WriteLine("PASS tagless repository (Seed-VC) 429 fallback resolves default branch and HEAD commit");
        }
        finally
        {
            try { if (Directory.Exists(root)) Directory.Delete(root, true); } catch { }
        }
    }
}
