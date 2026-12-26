using System.Text.Json;

namespace AuroraAudioStudio.Services;

/// <summary>
/// Shared chunked WAV export receiver used by both Windows WebView2 and macOS StudioWebView
/// when exporting mixed stems from <see cref="StemMixerHtml"/>. Writes to an isolated staging
/// file beside the chosen destination, validates WAV structure via <see cref="ArtifactValidator"/>,
/// and atomically replaces the destination only after all bytes are verified.
/// </summary>
public sealed class StemMixExportSession : IDisposable
{
    public const long MaxExportBytes = 256L * 1024 * 1024;
    public const int MaxChunkChars = 1_048_576;

    private string? activeId;
    private string? destinationPath;
    private string? stagingPath;
    private FileStream? stream;
    private long expectedBytes;
    private int expectedChunks;
    private int nextChunkIndex;
    private long writtenBytes;

    public static string SanitizeFileName(string? raw)
    {
        var name = Path.GetFileName((raw ?? "").Trim());
        if (string.IsNullOrWhiteSpace(name)) name = "aurora-mix.wav";
        name = string.Concat(name.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c)).Trim('.', ' ');
        if (string.IsNullOrWhiteSpace(name)) name = "aurora-mix.wav";
        if (!name.EndsWith(".wav", StringComparison.OrdinalIgnoreCase)) name += ".wav";
        return name;
    }

    public static bool TryParseBegin(string json, out string id, out string fileName, out long totalBytes, out int totalChunks)
    {
        id = ""; fileName = "aurora-mix.wav"; totalBytes = 0; totalChunks = 0;
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (!string.Equals(root.TryGetProperty("kind", out var k) ? k.GetString() : null, "export-mix-begin", StringComparison.Ordinal))
                return false;
            id = root.GetProperty("id").GetString() ?? "";
            fileName = SanitizeFileName(root.TryGetProperty("filename", out var fn) ? fn.GetString() : null);
            totalBytes = root.GetProperty("totalBytes").GetInt64();
            totalChunks = root.GetProperty("totalChunks").GetInt32();
            return !string.IsNullOrWhiteSpace(id) && totalBytes > 44 && totalBytes <= MaxExportBytes && totalChunks > 0;
        }
        catch { return false; }
    }

    public void Begin(string id, string destination, long totalBytes, int totalChunks)
    {
        Abort();
        if (string.IsNullOrWhiteSpace(id)) throw new InvalidDataException("导出会话 ID 无效。");
        if (totalBytes <= 44 || totalBytes > MaxExportBytes) throw new InvalidDataException("混音 WAV 文件大小超出支持范围。");
        if (totalChunks <= 0) throw new InvalidDataException("混音分块数量无效。");
        var fullDest = Path.GetFullPath(destination);
        var dir = Path.GetDirectoryName(fullDest) ?? throw new InvalidDataException("保存路径无效。");
        Directory.CreateDirectory(dir);
        var staging = Path.Combine(dir, $".aurora-mix-{Guid.NewGuid():N}.tmp");
        stream = new FileStream(staging, FileMode.CreateNew, FileAccess.Write, FileShare.None, 65536, FileOptions.SequentialScan);
        activeId = id;
        destinationPath = fullDest;
        stagingPath = staging;
        expectedBytes = totalBytes;
        expectedChunks = totalChunks;
        nextChunkIndex = 0;
        writtenBytes = 0;
    }

    public int WriteChunk(string id, int index, string base64Data)
    {
        if (stream is null || activeId != id) throw new InvalidOperationException("导出会话已失效。");
        if (index != nextChunkIndex || index >= expectedChunks) throw new InvalidDataException("混音数据分块顺序异常。");
        if (string.IsNullOrEmpty(base64Data) || base64Data.Length > MaxChunkChars) throw new InvalidDataException("混音分块数据无效。");
        var bytes = Convert.FromBase64String(base64Data);
        if (writtenBytes + bytes.Length > expectedBytes || writtenBytes + bytes.Length > MaxExportBytes)
            throw new InvalidDataException("混音数据超出声明大小。");
        stream.Write(bytes, 0, bytes.Length);
        writtenBytes += bytes.Length;
        nextChunkIndex++;
        return nextChunkIndex;
    }

    public string Commit(string id)
    {
        if (stream is null || activeId != id || destinationPath is null || stagingPath is null)
            throw new InvalidOperationException("导出会话已失效。");
        var dest = destinationPath;
        var staging = stagingPath;
        var okLength = writtenBytes == expectedBytes && nextChunkIndex == expectedChunks;
        try
        {
            stream.Flush();
            stream.Dispose();
            stream = null;
            if (!okLength) throw new InvalidDataException("混音 WAV 数据传输不完整。");
            // Validate WAV header & payload structure before promoting to user's chosen path.
            var wavTemp = staging + ".wav";
            File.Move(staging, wavTemp, overwrite: true);
            staging = wavTemp;
            stagingPath = wavTemp;
            ArtifactValidator.Validate(wavTemp);
            File.Move(wavTemp, dest, overwrite: true);
            stagingPath = null;
            ResetFields();
            return dest;
        }
        catch
        {
            try { stream?.Dispose(); } catch { }
            stream = null;
            CleanupStaging(staging);
            ResetFields();
            throw;
        }
    }

    public void Abort()
    {
        try { stream?.Dispose(); } catch { }
        stream = null;
        if (stagingPath is not null) CleanupStaging(stagingPath);
        ResetFields();
    }

    private void ResetFields()
    {
        activeId = null;
        destinationPath = null;
        stagingPath = null;
        expectedBytes = 0;
        expectedChunks = 0;
        nextChunkIndex = 0;
        writtenBytes = 0;
    }

    private static void CleanupStaging(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); } catch { }
    }

    public void Dispose() => Abort();
}
