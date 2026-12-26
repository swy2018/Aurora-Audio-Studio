namespace AuroraAudioStudio.Services;

public static class ModelInstallTransaction
{
    public sealed record CommitReceipt(string Target, bool HadPreviousTarget, string? RotatedPreviousPath, bool RotatedWasTrusted);

    public static string StagingPath(string target) => target + ".aurora-staging";
    public static string PreviousPath(string target) => target + ".aurora-previous";

    private const string RetainedMarker = ".aurora-txn-retained";
    private const string OwnedMarker = ".aurora-txn-owned";

    public static void Prepare(string target, string? identity = null)
    {
        var staging = StagingPath(target);
        var marker = Path.Combine(staging, ".aurora-download-identity");
        if (identity is not null && File.Exists(marker) && File.ReadAllText(marker) == identity) return;
        if (Directory.Exists(staging))
        {
            var trustedOrigin = HasTrustedTransactionOrigin(staging);
            var abandoned = staging + ".abandoned-" + Guid.NewGuid().ToString("N");
            Directory.Move(staging, abandoned);
            if (trustedOrigin) MarkRetainedDirectory(abandoned);
        }
        Directory.CreateDirectory(staging);
        File.WriteAllText(marker, identity ?? ("txn:" + Guid.NewGuid().ToString("N")));
    }

    public static void Commit(string target) => _ = CommitWithReceipt(target);

    public static CommitReceipt CommitWithReceipt(string target)
    {
        var staging = StagingPath(target);
        var previous = PreviousPath(target);
        if (!Directory.Exists(staging)) throw new DirectoryNotFoundException($"Model staging directory was not found: {staging}");

        string? rotatedPrevious = null;
        var rotatedWasTrusted = false;
        var hadPreviousTarget = Directory.Exists(target);
        var movedTargetToPrevious = false;
        try
        {
            if (Directory.Exists(previous))
            {
                rotatedWasTrusted = HasTrustedTransactionOrigin(previous);
                rotatedPrevious = previous + ".retained-" + Guid.NewGuid().ToString("N");
                Directory.Move(previous, rotatedPrevious);
                if (rotatedWasTrusted) MarkRetainedDirectory(rotatedPrevious);
            }
            if (hadPreviousTarget)
            {
                Directory.Move(target, previous);
                movedTargetToPrevious = true;
                MarkOwnedDirectory(previous);
            }
            Directory.Move(staging, target);
        }
        catch
        {
            if (movedTargetToPrevious && !Directory.Exists(target) && Directory.Exists(previous))
                try { Directory.Move(previous, target); } catch { }
            if (rotatedPrevious is not null && !Directory.Exists(previous) && Directory.Exists(rotatedPrevious))
            {
                try
                {
                    RemoveRetainedMarker(rotatedPrevious);
                    Directory.Move(rotatedPrevious, previous);
                    if (rotatedWasTrusted) MarkOwnedDirectory(previous);
                }
                catch { }
            }
            throw;
        }
        try { PruneStaleRetained(target); } catch { }
        return new(target, hadPreviousTarget, rotatedPrevious, rotatedWasTrusted);
    }

    /// <summary>
    /// Atomically reverses a completed <see cref="CommitWithReceipt"/> without deleting read-only files in-place:
    /// isolates the newly promoted candidate to a failed sibling directory, restores the prior active target,
    /// and restores any rotated pre-commit previous snapshot.
    /// </summary>
    public static void RevertCommit(CommitReceipt receipt)
    {
        var target = receipt.Target;
        var previous = PreviousPath(target);
        if (Directory.Exists(target))
        {
            var failed = target + ".aurora-failed.retained-" + Guid.NewGuid().ToString("N");
            Directory.Move(target, failed);
            MarkRetainedDirectory(failed);
        }
        if (receipt.HadPreviousTarget && Directory.Exists(previous) && !Directory.Exists(target))
        {
            Directory.Move(previous, target);
        }
        if (receipt.RotatedPreviousPath is not null && Directory.Exists(receipt.RotatedPreviousPath) && !Directory.Exists(previous))
        {
            RemoveRetainedMarker(receipt.RotatedPreviousPath);
            Directory.Move(receipt.RotatedPreviousPath, previous);
            if (receipt.RotatedWasTrusted) MarkOwnedDirectory(previous);
        }
    }

    public static int PruneStaleRetained(string target, TimeSpan? maxAge = null)
    {
        if (string.IsNullOrWhiteSpace(target) || !Directory.Exists(target)) return 0;
        var fullTarget = Path.TrimEndingDirectorySeparator(Path.GetFullPath(target));
        var parent = Path.GetDirectoryName(fullTarget);
        var baseName = Path.GetFileName(fullTarget);
        if (string.IsNullOrEmpty(parent) || string.IsNullOrEmpty(baseName) || !Directory.Exists(parent)) return 0;
        var cutoffUtc = DateTime.UtcNow - (maxAge ?? TimeSpan.FromDays(7));
        string[] prefixes =
        [
            baseName + ".aurora-previous.retained-",
            baseName + ".aurora-failed.retained-",
            baseName + ".aurora-staging.abandoned-"
        ];
        var pruned = 0;
        foreach (var dir in Directory.EnumerateDirectories(parent, baseName + ".aurora-*", SearchOption.TopDirectoryOnly))
        {
            var name = Path.GetFileName(dir);
            var matchedPrefix = prefixes.FirstOrDefault(p => name.StartsWith(p, StringComparison.OrdinalIgnoreCase));
            if (matchedPrefix is null) continue;
            var suffix = name[matchedPrefix.Length..];
            if (!IsHexGuid32(suffix)) continue;
            if (!File.Exists(Path.Combine(dir, RetainedMarker))) continue;
            try
            {
                var info = new DirectoryInfo(dir);
                if (info.Attributes.HasFlag(FileAttributes.ReparsePoint)) continue;
                if (info.LastWriteTimeUtc > cutoffUtc) continue;
                ClearReadOnlyAttributes(info);
                info.Delete(recursive: true);
                pruned++;
            }
            catch { }
        }
        return pruned;
    }

    public static bool RestorePrevious(string target)
    {
        var previous = PreviousPath(target);
        if (!Directory.Exists(previous)) return false;

        var failed = target + ".aurora-failed";
        if (Directory.Exists(failed))
        {
            var trustedOrigin = HasTrustedTransactionOrigin(failed);
            var retained = failed + ".retained-" + Guid.NewGuid().ToString("N");
            Directory.Move(failed, retained);
            if (trustedOrigin) MarkRetainedDirectory(retained);
        }
        if (Directory.Exists(target))
        {
            Directory.Move(target, failed);
            MarkOwnedDirectory(failed);
        }
        try
        {
            Directory.Move(previous, target);
            if (Directory.Exists(failed))
            {
                Directory.Move(failed, previous);
                MarkOwnedDirectory(previous);
            }
            return true;
        }
        catch
        {
            if (!Directory.Exists(target) && Directory.Exists(failed)) Directory.Move(failed, target);
            throw;
        }
    }

    /// <summary>
    /// Cleanly reverses a completed <see cref="RestorePrevious"/> swap without creating extra
    /// retained directories (swapping active target and previous back to their prior roles).
    /// </summary>
    public static bool RevertRestore(string target)
    {
        var previous = PreviousPath(target);
        if (!Directory.Exists(previous)) return false;
        var temp = target + ".aurora-revert-" + Guid.NewGuid().ToString("N");
        var movedTarget = false;
        var movedPrevious = false;
        try
        {
            if (Directory.Exists(target))
            {
                Directory.Move(target, temp);
                movedTarget = true;
            }
            Directory.Move(previous, target);
            movedPrevious = true;
            if (movedTarget) Directory.Move(temp, previous);
            return true;
        }
        catch
        {
            if (movedPrevious && Directory.Exists(target) && !Directory.Exists(previous))
                try { Directory.Move(target, previous); } catch { }
            if (movedTarget && !Directory.Exists(target) && Directory.Exists(temp))
                try { Directory.Move(temp, target); } catch { }
            throw;
        }
    }

    private static bool IsHexGuid32(string value)
    {
        if (value.Length != 32) return false;
        foreach (var ch in value)
        {
            var isHex = (ch >= '0' && ch <= '9') || (ch >= 'a' && ch <= 'f') || (ch >= 'A' && ch <= 'F');
            if (!isHex) return false;
        }
        return true;
    }

    private static bool HasTrustedTransactionOrigin(string dir)
    {
        try
        {
            var info = new DirectoryInfo(dir);
            if (!info.Exists || info.Attributes.HasFlag(FileAttributes.ReparsePoint)) return false;
        }
        catch { return false; }
        return File.Exists(Path.Combine(dir, ".aurora-download-identity"))
            || File.Exists(Path.Combine(dir, RetainedMarker))
            || File.Exists(Path.Combine(dir, OwnedMarker));
    }

    private static void MarkOwnedDirectory(string path)
    {
        try { File.WriteAllText(Path.Combine(path, OwnedMarker), DateTime.UtcNow.ToString("O")); }
        catch { }
    }

    private static void RemoveRetainedMarker(string path)
    {
        try
        {
            var marker = Path.Combine(path, RetainedMarker);
            if (File.Exists(marker)) File.Delete(marker);
        }
        catch { }
    }

    private static void MarkRetainedDirectory(string path)
    {
        try { File.WriteAllText(Path.Combine(path, RetainedMarker), DateTime.UtcNow.ToString("O")); }
        catch { }
        try { Directory.SetLastWriteTimeUtc(path, DateTime.UtcNow); }
        catch { }
    }

    private static void ClearReadOnlyAttributes(DirectoryInfo root)
    {
        var pending = new Stack<DirectoryInfo>();
        pending.Push(root);
        while (pending.Count > 0)
        {
            var dir = pending.Pop();
            if (dir.Attributes.HasFlag(FileAttributes.ReparsePoint)) continue;
            if (dir.Attributes.HasFlag(FileAttributes.ReadOnly))
            {
                try { dir.Attributes &= ~FileAttributes.ReadOnly; } catch { }
            }
            IEnumerable<FileInfo> files;
            try { files = dir.EnumerateFiles(); }
            catch { continue; }
            foreach (var file in files)
            {
                try
                {
                    if (!file.Attributes.HasFlag(FileAttributes.ReparsePoint) && file.Attributes.HasFlag(FileAttributes.ReadOnly))
                        file.Attributes &= ~FileAttributes.ReadOnly;
                }
                catch { }
            }
            IEnumerable<DirectoryInfo> subdirs;
            try { subdirs = dir.EnumerateDirectories(); }
            catch { continue; }
            foreach (var sub in subdirs) pending.Push(sub);
        }
    }
}
