using System.Diagnostics;
using System.IO.Compression;
using System.Net;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using AuroraAudioStudio.Models;

namespace AuroraAudioStudio.Services;

public sealed partial class BackendService
{
    public string OutputFolder(string name)
    {
        var path = Path.Combine(settings.Current.OutputRoot, name);
        Directory.CreateDirectory(path);
        return path;
    }

    public int DiagnosticsLogCount() => Directory.Exists(Logs) ? Directory.EnumerateFiles(Logs, "*", SearchOption.AllDirectories).Count() : 0;

    public OperationResult CreateDiagnostics()
    {
        try
        {
            var destination = Path.Combine(settings.Current.OutputRoot, $"Aurora-Diagnostics-{DateTime.Now:yyyyMMdd-HHmmss}.zip");
            Directory.CreateDirectory(settings.Current.OutputRoot);
            using var archive = ZipFile.Open(destination, ZipArchiveMode.Create);
            if (Directory.Exists(Logs))
            {
                foreach (var path in Directory.EnumerateFiles(Logs, "*", SearchOption.AllDirectories))
                {
                    var entry = archive.CreateEntry(Path.GetRelativePath(Logs, path), CompressionLevel.Fastest);
                    using var writer = new StreamWriter(entry.Open());
                    using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                    using var reader = new StreamReader(stream);
                    writer.Write(RedactDiagnostics(reader.ReadToEnd()));
                }
            }
            return new OperationResult(true, "diagnosticsExported", destination);
        }
        catch (Exception ex) { return new OperationResult(false, ex.Message); }
    }

    private string RedactDiagnostics(string value)
    {
        // Cover headers, JSON/env fields and URL query parameters before path redaction.
        value = Regex.Replace(value, @"(?im)\bauthorization\s*[:=][^\r\n]+", "Authorization: [REDACTED]", RegexOptions.None, TimeSpan.FromSeconds(1));
        value = Regex.Replace(value, """(?ix)(["']?(?:hf_token|hugging_face_hub_token|api[_-]?key|access[_-]?token|refresh[_-]?token|token|password|secret)["']?\s*[:=]\s*)("[^"]*"|'[^']*'|[^\s&,;]+)""",
            "$1[REDACTED]", RegexOptions.None, TimeSpan.FromSeconds(1));
        var replacements = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            [Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)] = "%USERPROFILE%",
            [settings.Current.LocalAiRoot] = "%AURORA_MODEL_ROOT%",
            [settings.Current.OutputRoot] = "%AURORA_OUTPUT_ROOT%",
            [settings.Current.ProjectsRoot] = "%AURORA_RECORDS_ROOT%"
        };
        foreach (var item in replacements.Where(x => !string.IsNullOrWhiteSpace(x.Key)).OrderByDescending(x => x.Key.Length))
            value = value.Replace(item.Key, item.Value, StringComparison.OrdinalIgnoreCase);
        // Preserve usernames as substrings of unrelated words while redacting standalone account references.
        if (!string.IsNullOrEmpty(Environment.UserName))
            value = Regex.Replace(value, @"(?<![\p{L}\p{N}_])" + Regex.Escape(Environment.UserName) + @"(?![\p{L}\p{N}_])", "%USERNAME%", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
        return value;
    }

    public void OpenFolder(string path)
    {
        if (!Directory.Exists(path)) { StatusChanged?.Invoke(this, "目录不存在，请检查保存位置。"); return; }
        Process.Start(new ProcessStartInfo("explorer.exe", $"\"{path}\"") { UseShellExecute = true });
    }

    private void WriteLog(string name, string text) { Directory.CreateDirectory(Logs); File.AppendAllText(Path.Combine(Logs, name), text + Environment.NewLine); }
    private static readonly object LogGate = new();
    private static void AppendLog(string path, string text) { try { lock (LogGate) File.AppendAllText(path, text + Environment.NewLine); } catch { } }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
    private struct MemoryStatusEx
    {
        public uint Length; public uint MemoryLoad; public ulong TotalPhysical; public ulong AvailablePhysical;
        public ulong TotalPageFile; public ulong AvailablePageFile; public ulong TotalVirtual; public ulong AvailableVirtual; public ulong AvailableExtendedVirtual;
    }
    [DllImport("kernel32.dll", CharSet = CharSet.Auto, SetLastError = true)]
    private static extern bool GlobalMemoryStatusEx(ref MemoryStatusEx buffer);
    private static bool HasXlLoadHeadroom(out double ramGb, out double commitGb)
    {
        var state = new MemoryStatusEx { Length = (uint)Marshal.SizeOf<MemoryStatusEx>() };
        if (!GlobalMemoryStatusEx(ref state)) { ramGb = commitGb = double.MaxValue; return true; }
        const double gb = 1024d * 1024d * 1024d;
        ramGb = state.AvailablePhysical / gb; commitGb = state.AvailablePageFile / gb;
        return ramGb >= 10 && commitGb >= 20;
    }
}
