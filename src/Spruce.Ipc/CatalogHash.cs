using System.Security.Cryptography;
using System.Text;

namespace Spruce.Ipc;

/// <summary>
/// A short fingerprint of a catalog folder (every <c>*.json</c> under it: tweaks, junk, shortcuts), so the app and the
/// helper can tell in their hello whether they loaded the same catalog (docs/HELPER.md §2, hello). SHA-256 over each
/// file's path relative to the folder (lower case, '/' separators, sorted ordinally) and its bytes; the first 16 bytes as
/// lower-case hex. Line endings count: both sides read the same installed files.
/// </summary>
public static class CatalogHash
{
    /// <summary>The fingerprint, or null when the folder doesn't exist or can't be read (then nothing is compared).</summary>
    public static string? TryCompute(string root)
    {
        try
        {
            if (!Directory.Exists(root)) return null;
            var full = Path.GetFullPath(root);
            var files = Directory.EnumerateFiles(full, "*.json", SearchOption.AllDirectories)
                .Select(f => (Rel: Path.GetRelativePath(full, f).Replace('\\', '/').ToLowerInvariant(), Path: f))
                .OrderBy(f => f.Rel, StringComparer.Ordinal)
                .ToList();
            using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            foreach (var (rel, path) in files)
            {
                var name = Encoding.UTF8.GetBytes(rel);
                sha.AppendData(BitConverter.GetBytes(name.Length));
                sha.AppendData(name);
                var bytes = File.ReadAllBytes(path);
                sha.AppendData(BitConverter.GetBytes((long)bytes.Length));
                sha.AppendData(bytes);
            }
            return Convert.ToHexStringLower(sha.GetHashAndReset().AsSpan(0, 16));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return null;
        }
    }

    /// <summary>True when both are known and differ (an unknown side is never a mismatch: older peers send none).</summary>
    public static bool Differ(string? a, string? b) =>
        a is not null && b is not null && !string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
}

/// <summary>
/// The client half of the catalog check. The app sets <see cref="LocalHash"/> once at start-up (before its first hello);
/// <see cref="HelperClient.HelloAsync"/> sends it and refuses a helper that answers with another hash. Tests and tools
/// that never set it send no hash, so nothing is compared.
/// </summary>
public static class CatalogHandshake
{
    /// <summary>The sentence both sides use when the catalogs differ (the app shows it in its helper strip).</summary>
    public const string RepairMessage = "Clean My Windows needs repairing: the app and its helper loaded different catalogs. Reinstall Clean My Windows to fix this.";

    private static volatile string? _local;
    private static volatile bool _mismatch;

    /// <summary>This process's catalog hash, sent in every hello (null = don't check).</summary>
    public static string? LocalHash { get => _local; set => _local = value; }

    /// <summary>Set once a hello failed because the catalogs differ (either side noticed).</summary>
    public static bool MismatchSeen { get => _mismatch; internal set => _mismatch = value; }

    /// <summary>Is this error the catalog refusal?</summary>
    public static bool IsMismatch(HelperException e) =>
        e.Code == IpcErrorCode.VersionMismatch && e.Message.StartsWith("Clean My Windows needs repairing", StringComparison.Ordinal);
}
