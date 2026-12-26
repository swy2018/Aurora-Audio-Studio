using System.Text.Json;

namespace AuroraAudioStudio.Services;

/// <summary>
/// Watches a native (non-Gradio) workbench output directory such as ACE Music V1 Flash
/// and emits standard Aurora WorkbenchReceipts so generated audio automatically enters
/// Results, Tasks, and Model Center verification on both Windows and macOS.
/// </summary>
public sealed class NativeWorkbenchOutputWatcher : IDisposable
{
    private static readonly HashSet<string> AudioExtensions = new(StringComparer.OrdinalIgnoreCase)
        { ".wav" };

    private readonly string outputDir;
    private readonly string receiptsDir;
    private readonly string feature;
    private readonly string modelId;
    private readonly string device;
    private readonly string? modelVersion;
    private readonly string? runtimeSignature;
    private readonly object scanGate = new();
    private readonly Dictionary<string, (long Length, DateTime LastWriteUtc)> known;
    private readonly Dictionary<string, (long Length, DateTime LastWriteUtc, int StableTicks)> pending;
    private readonly CancellationTokenSource cts = new();
    private readonly Task loop;
    private int disposed;

    public NativeWorkbenchOutputWatcher(
        string outputDir,
        string receiptsDir,
        string feature,
        string modelId,
        string device,
        string? modelVersion = null,
        string? runtimeSignature = null)
    {
        this.outputDir = outputDir;
        this.receiptsDir = receiptsDir;
        this.feature = feature;
        this.modelId = modelId;
        this.device = device;
        this.modelVersion = modelVersion;
        this.runtimeSignature = runtimeSignature;
        var comparer = OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
        known = new Dictionary<string, (long, DateTime)>(comparer);
        pending = new Dictionary<string, (long, DateTime, int)>(comparer);
        SnapshotInitial();
        loop = Task.Run(RunAsync);
    }

    private void SnapshotInitial()
    {
        foreach (var file in EnumerateAudioFiles())
        {
            try
            {
                var info = new FileInfo(file);
                known[info.FullName] = (info.Length, info.LastWriteTimeUtc);
            }
            catch { }
        }
    }

    private IEnumerable<string> EnumerateAudioFiles()
    {
        if (!Directory.Exists(outputDir)) yield break;
        var queue = new Queue<(string Dir, int Depth)>();
        queue.Enqueue((outputDir, 0));
        while (queue.Count > 0)
        {
            var (dir, depth) = queue.Dequeue();
            string[] files;
            try { files = Directory.GetFiles(dir); }
            catch { continue; }
            foreach (var file in files)
            {
                var ext = Path.GetExtension(file);
                if (!AudioExtensions.Contains(ext)) continue;
                var name = Path.GetFileName(file);
                if (name.StartsWith('.') || name.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase) || name.EndsWith(".part", StringComparison.OrdinalIgnoreCase))
                    continue;
                yield return file;
            }
            if (depth >= 2) continue;
            try
            {
                foreach (var sub in Directory.GetDirectories(dir))
                {
                    var subName = Path.GetFileName(sub);
                    if (!subName.StartsWith('.')) queue.Enqueue((sub, depth + 1));
                }
            }
            catch { }
        }
    }

    private async Task RunAsync()
    {
        try
        {
            using var timer = new PeriodicTimer(TimeSpan.FromSeconds(2));
            while (await timer.WaitForNextTickAsync(cts.Token))
                ScanOnce(requireStability: true);
        }
        catch (OperationCanceledException) { }
        catch { }
    }

    public void ScanOnce(bool requireStability)
    {
        lock (scanGate)
        {
            foreach (var file in EnumerateAudioFiles())
            {
                try
                {
                    var info = new FileInfo(file);
                    if (!info.Exists || info.Length <= 0) continue;
                    var full = info.FullName;
                    var stamp = (info.Length, info.LastWriteTimeUtc);
                    if (known.TryGetValue(full, out var recorded) && recorded == stamp)
                        continue;

                    if (requireStability)
                    {
                        if (!pending.TryGetValue(full, out var prev) || prev.Length != stamp.Length || prev.LastWriteUtc != stamp.LastWriteTimeUtc)
                        {
                            pending[full] = (stamp.Length, stamp.LastWriteTimeUtc, 0);
                            continue;
                        }
                        if (prev.StableTicks < 1)
                        {
                            pending[full] = (stamp.Length, stamp.LastWriteTimeUtc, prev.StableTicks + 1);
                            continue;
                        }
                    }

                    // Verify readable and structurally valid before emitting a receipt.
                    ArtifactValidator.Inspect(full);
                    EmitReceipt(full);
                    known[full] = stamp;
                    pending.Remove(full);
                }
                catch { }
            }
        }
    }

    private void EmitReceipt(string audioPath)
    {
        Directory.CreateDirectory(receiptsDir);
        var id = Guid.NewGuid().ToString("N");
        var payload = JsonSerializer.Serialize(new
        {
            id,
            feature,
            modelId,
            path = audioPath,
            device,
            modelVersion,
            runtimeSignature
        });
        var temp = Path.Combine(receiptsDir, id + ".tmp");
        var target = Path.Combine(receiptsDir, id + ".json");
        File.WriteAllText(temp, payload);
        File.Move(temp, target, overwrite: true);
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref disposed, 1) != 0) return;
        try { cts.Cancel(); } catch { }
        try { loop.GetAwaiter().GetResult(); } catch { }
        try { ScanOnce(requireStability: false); } catch { }
        cts.Dispose();
    }
}
