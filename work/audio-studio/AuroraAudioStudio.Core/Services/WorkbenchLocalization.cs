using System.Collections.Concurrent;
using System.Text.Json;

namespace AuroraAudioStudio.Services;

public static class WorkbenchLocalization
{
    private static readonly ConcurrentDictionary<string, (long Stamp, string Script)> ScriptCache = new(StringComparer.Ordinal);
    private static readonly object PayloadGate = new();
    private static long cachedPayloadStamp = -1;
    private static string? cachedTranslationsJson;
    private static string? cachedJsTemplate;
    private static string? cachedCssJson;

    public static string Script(LocalizationService localization, string language, bool darkTheme = false)
    {
        var root = Path.Combine(AppContext.BaseDirectory, "Tools");
        var i18nPath = Path.Combine(root, "workbench-i18n.json");
        var jsPath = Path.Combine(root, "workbench-ui.js");
        var cssPath = Path.Combine(root, "workbench-ui.css");
        var stamp = File.GetLastWriteTimeUtc(i18nPath).Ticks
            ^ File.GetLastWriteTimeUtc(jsPath).Ticks
            ^ File.GetLastWriteTimeUtc(cssPath).Ticks;
        var index = language switch { "zh-TW" => 1, "en-US" => 2, "ja-JP" => 3, _ => 0 };
        var theme = darkTheme ? "dark" : "light";
        var cacheKey = $"{root}|{index}|{theme}";
        if (ScriptCache.TryGetValue(cacheKey, out var cached) && cached.Stamp == stamp)
            return cached.Script;

        string translationsJson, jsTemplate, cssJson;
        lock (PayloadGate)
        {
            if (cachedPayloadStamp != stamp || cachedTranslationsJson is null || cachedJsTemplate is null || cachedCssJson is null)
            {
                var entries = JsonSerializer.Deserialize<Dictionary<string, string[]>>(File.ReadAllText(i18nPath))!;
                foreach (var translations in localization.Translations) entries.TryAdd(translations[0], translations);
                cachedTranslationsJson = JsonSerializer.Serialize(entries);
                cachedJsTemplate = File.ReadAllText(jsPath);
                cachedCssJson = JsonSerializer.Serialize(File.ReadAllText(cssPath));
                cachedPayloadStamp = stamp;
            }
            translationsJson = cachedTranslationsJson;
            jsTemplate = cachedJsTemplate;
            cssJson = cachedCssJson;
        }

        var script = jsTemplate
            .Replace("__AURORA_TRANSLATIONS__", translationsJson)
            .Replace("__AURORA_LANGUAGE_INDEX__", index.ToString())
            .Replace("__AURORA_THEME__", JsonSerializer.Serialize(theme))
            .Replace("__AURORA_STYLE__", cssJson);
        ScriptCache[cacheKey] = (stamp, script);
        return script;
    }
}
