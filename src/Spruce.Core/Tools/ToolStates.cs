using System.Security.Cryptography;
using Spruce.Core.Abstractions;
using Spruce.Core.IO;
using Spruce.Core.Journal;

namespace Spruce.Core.Tools;

/// <summary>Reading back and restoring the My Tools journal states (<see cref="DnsState"/>, <see cref="PowerSettingState"/>,
/// <see cref="FileState"/>). Only the helper writes these; its journal folder is SYSTEM/Administrators-only.</summary>
public static class ToolStates
{
    /// <summary>Whether the target holds exactly <paramref name="state"/> now; null when it can't be read here.</summary>
    public static bool? Holds(StepState state, SystemAccess sys)
    {
        switch (state)
        {
            case DnsState d:
                if (sys.Dns is not { } dns) return null;
                var now = dns.Read(d.AdapterId);
                return now is null ? null : SameDns(d.ToConfig(), now);
            case PowerSettingState p:
                return sys.Power?.Query(p.Scheme, p.Subgroup, p.Setting) is { } v ? v.Ac == p.AcValue : null;
            case FileState f:
                try { return File.Exists(f.Path) ? string.Equals(Sha256Of(File.ReadAllBytes(f.Path)), f.Sha256, StringComparison.OrdinalIgnoreCase) : false; }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
            default:
                return null;
        }
    }

    /// <summary>Puts the recorded state back. Throws with a plain sentence when it can't.</summary>
    public static async Task RestoreAsync(StepState prior, SystemAccess sys, CancellationToken ct)
    {
        switch (prior)
        {
            case DnsState d:
            {
                var dns = sys.Dns ?? throw new NotSupportedException("DNS settings can't be changed from here.");
                if (dns.Read(d.AdapterId) is null)
                    throw new InvalidOperationException($"The network adapter \"{d.Name}\" is no longer on this PC, so its DNS servers were left as they are.");
                await dns.SetAsync(d.ToConfig(), ct).ConfigureAwait(false);
                await dns.FlushCacheAsync(ct).ConfigureAwait(false);
                break;
            }
            case PowerSettingState p:
            {
                var power = sys.Power ?? throw new NotSupportedException("Power settings can't be changed from here.");
                if (power.Query(p.Scheme, p.Subgroup, p.Setting) is null)
                    throw new InvalidOperationException("The power plan this change was made on is no longer on this PC.");
                await power.SetAcAsync(p.Scheme, p.Subgroup, p.Setting, p.AcValue, ct).ConfigureAwait(false);
                break;
            }
            case FileState f:
            {
                if (f.BackupPath is null || !File.Exists(f.BackupPath))
                    throw new InvalidOperationException("The saved copy of this file is gone, so it can't be put back.");
                var bytes = await File.ReadAllBytesAsync(f.BackupPath, ct).ConfigureAwait(false);
                if (!string.Equals(Sha256Of(bytes), f.Sha256, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException("The saved copy of this file has changed since it was made, so it was not used.");
                WriteAtomically(f.Path, bytes);
                if (sys.Dns is { } dns) await dns.FlushCacheAsync(ct).ConfigureAwait(false);
                break;
            }
            default:
                throw new NotSupportedException(prior.GetType().Name);
        }
    }

    /// <summary>Same automatic flags and, where static, the same servers in the same order (IPv6 only where the adapter has it).</summary>
    public static bool SameDns(DnsConfig a, DnsConfig b)
    {
        if (a.V4Automatic != b.V4Automatic || !a.V4Automatic && !SameList(a.V4Servers, b.V4Servers)) return false;
        if (!a.HasV6 || !b.HasV6) return true;
        return a.V6Automatic == b.V6Automatic && (a.V6Automatic || SameList(a.V6Servers, b.V6Servers));
    }

    private static bool SameList(IReadOnlyList<string> a, IReadOnlyList<string> b) =>
        a.Select(Norm).SequenceEqual(b.Select(Norm), StringComparer.OrdinalIgnoreCase);

    private static string Norm(string s) => System.Net.IPAddress.TryParse(s.Trim(), out var ip) ? ip.ToString() : s.Trim();

    public static string Sha256Of(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));

    /// <summary>Writes <paramref name="bytes"/> to a temp file beside <paramref name="path"/>, flushed to disk, then puts
    /// it in place in one rename: a reader sees the old file or the new one, never half of one.</summary>
    public static void WriteAtomically(string path, byte[] bytes)
    {
        var dir = Path.GetDirectoryName(path) ?? throw new ArgumentException("No folder.", nameof(path));
        var temp = Path.Combine(dir, "." + Path.GetFileName(path) + "." + Guid.NewGuid().ToString("N")[..8] + ".tmp");
        try
        {
            using (var fs = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096, FileOptions.WriteThrough))
            {
                fs.Write(bytes);
                fs.Flush(true);
            }
            DurableFile.Replace(temp, path);
        }
        finally
        {
            try { if (File.Exists(temp)) File.Delete(temp); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }
}
