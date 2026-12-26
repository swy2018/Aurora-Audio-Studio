using System.Xml.Linq;
using System.Text.RegularExpressions;
using AuroraAudioStudio.Services;

internal static class LocalizationAudit
{
    public static void Run(string repository)
    {
        var settings = new SettingsService(Path.Combine(Path.GetTempPath(), "Aurora-Strings-" + Guid.NewGuid().ToString("N")));
        settings.Current.Language = "en-US";
        var localization = new LocalizationService(settings);
        var document = XDocument.Load(Path.Combine(repository, "work/audio-studio/AuroraAudioStudio/MainPage.xaml"));
        var keys = document.Descendants().Attributes().Where(a => a.Name.LocalName.StartsWith("LocalizedText.")).Select(a => a.Value).Distinct().ToArray();
        var autonyms = new[] { "简体中文", "繁體中文", "日本語" };
        var missing = keys.Where(key => Regex.IsMatch(key, "[\\p{IsCJKUnifiedIdeographs}]") && localization.Get(key) == key && localization.Translate(key) == key && !key.Contains("苏晚颜") && !autonyms.Contains(key)).ToArray();
        foreach (var key in missing) Console.WriteLine("MISSING " + key);
        Console.WriteLine($"Authored keys: {keys.Length}, missing English translations: {missing.Length}");
        if (missing.Length > 0) Environment.ExitCode = 1;
        using var workbench = System.Text.Json.JsonDocument.Parse(File.ReadAllText(Path.Combine(repository, "work/audio-studio/AuroraAudioStudio/Tools/workbench-i18n.json")));
        var entries = workbench.RootElement.EnumerateObject().ToArray();
        if (entries.Any(entry => entry.Value.GetArrayLength() != 4 || entry.Value.EnumerateArray().Any(value => string.IsNullOrWhiteSpace(value.GetString())))) throw new Exception("Every workbench phrase requires all four translations.");
        var corrupted = entries.Where(entry => entry.Value.EnumerateArray().Any(value => (value.GetString() ?? "").Any(ch => (ch >= '\uE000' && ch <= '\uF8FF') || (char.IsControl(ch) && ch is not '\r' and not '\n' and not '\t')))).Select(e => e.Name).ToArray();
        if (corrupted.Length > 0) throw new Exception("Workbench translations contain PUA or control characters: " + string.Join(", ", corrupted.Take(5)));
        Console.WriteLine($"Workbench translation entries: {entries.Length}, all four languages clean.");
        var capabilitiesPath = Path.Combine(repository, "docs/capabilities.json");
        if (File.Exists(capabilitiesPath))
        {
            using var capabilities = System.Text.Json.JsonDocument.Parse(File.ReadAllText(capabilitiesPath));
            var badEnglish = capabilities.RootElement.GetProperty("models").EnumerateArray()
                .Where(m => Regex.IsMatch(m.GetProperty("nameEn").GetString() ?? "", "[\\p{IsCJKUnifiedIdeographs}]"))
                .Select(m => m.GetProperty("id").GetString())
                .ToArray();
            if (badEnglish.Length > 0) throw new Exception("capabilities.json nameEn contains Chinese characters: " + string.Join(", ", badEnglish));
        }
    }
}
