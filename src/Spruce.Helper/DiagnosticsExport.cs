using System.Globalization;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Text;
using Spruce.Ipc;

namespace Spruce.Helper;

/// <summary>
/// exportDiagnostics (administrators only): a zip of the helper's log and its backups, the audit log and its backups,
/// and a manifest (helper version, protocol, catalog hash, catalog counts, Windows and .NET versions). Only the newest
/// part of each log goes in, so the zip fits one reply frame. The helper never writes the zip anywhere: it is returned
/// to the app, which saves it in the user's Downloads as the user (no SYSTEM writes into a user-controlled folder).
/// </summary>
internal static class DiagnosticsExport
{
    /// <summary>Largest zip returned (base64 in JSON grows it by a third; a frame holds 4 MB).</summary>
    public const int MaxZipBytes = 2_500_000;

    /// <summary>Raw log text read per attempt (logs compress about tenfold); halved until the zip fits.</summary>
    private const int FirstBudget = 16 * 1024 * 1024;

    public static byte[] Build(HelperState state, string? helperLog, string auditLog, DateTimeOffset now)
    {
        var logs = new List<(string Entry, string Path)>();
        if (helperLog is not null)
            foreach (var f in RollingFiles.Existing(helperLog)) logs.Add(("helper/" + Path.GetFileName(f), f));
        foreach (var f in RollingFiles.Existing(auditLog)) logs.Add(("audit/" + Path.GetFileName(f), f));

        for (long budget = FirstBudget; ; budget /= 2)
        {
            var zip = Zip(Manifest(state, now), logs, budget);
            if (zip.Length <= MaxZipBytes || budget < 64 * 1024) return zip;
        }
    }

    internal static string Manifest(HelperState state, DateTimeOffset now)
    {
        var sb = new StringBuilder();
        void Line(string k, object? v) => sb.Append(k).Append(": ").Append(Convert.ToString(v, CultureInfo.InvariantCulture)).Append('\n');
        Line("Exported (UTC)", now.UtcDateTime.ToString("O", CultureInfo.InvariantCulture));
        Line("Helper version", state.Version);
        Line("Protocol", IpcConstants.ProtocolVersion);
        Line("Catalog hash", state.CatalogHash ?? "(none)");
        Line("Catalog tweaks", state.Tweaks.Count);
        Line("Catalog junk rules", state.JunkRules.Count);
        Line("Windows", Environment.OSVersion.VersionString);
        Line("Architecture", RuntimeInformation.OSArchitecture);
        Line(".NET", RuntimeInformation.FrameworkDescription);
        return sb.ToString();
    }

    private static byte[] Zip(string manifest, List<(string Entry, string Path)> logs, long budget)
    {
        using var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            Add(zip, "manifest.txt", Encoding.UTF8.GetBytes(manifest));
            var left = budget;
            foreach (var (entry, path) in logs)
            {
                if (left <= 0) break;
                var bytes = Tail(path, left);
                if (bytes is null) continue;
                left -= bytes.Length;
                Add(zip, entry, bytes);
            }
        }
        return ms.ToArray();
    }

    private static void Add(ZipArchive zip, string name, byte[] bytes)
    {
        var e = zip.CreateEntry(name, CompressionLevel.Optimal);
        using var s = e.Open();
        s.Write(bytes);
    }

    /// <summary>The last <paramref name="max"/> bytes of a log the helper may still be writing (null when unreadable).
    /// A cut start is moved to the next line break.</summary>
    internal static byte[]? Tail(string path, long max)
    {
        try
        {
            using var f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var len = f.Length;
            var take = (int)Math.Min(len, max);
            f.Seek(len - take, SeekOrigin.Begin);
            var buf = new byte[take];
            f.ReadExactly(buf);
            if (take < len)
            {
                var nl = Array.IndexOf(buf, (byte)'\n');
                if (nl >= 0 && nl < buf.Length - 1) buf = buf[(nl + 1)..];
            }
            return buf;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}
