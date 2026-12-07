using System.IO.Hashing;
using Spruce.Core.Abstractions;
using Spruce.Core.IO;

namespace Spruce.Core.Clutter;

public sealed record DuplicateGroup(ulong Hash, long FileSize, IReadOnlyList<FileEntry> Files, string KeepPath)
{
    /// <summary>Bytes freed by removing every copy except the suggested one.</summary>
    public long WastedBytes => FileSize * (Files.Count - 1);
    public IEnumerable<FileEntry> SuggestedForRemoval => Files.Where(f => !WinPath.AreSame(f.Path, KeepPath));
}

public sealed record DuplicateReport(IReadOnlyList<DuplicateGroup> Groups)
{
    public long WastedBytes => Groups.Sum(g => g.WastedBytes);
    public int ExtraCopies => Groups.Sum(g => g.Files.Count - 1);
}

/// <summary>
/// Exact duplicates in three passes, so most files are never fully read:
/// size → XxHash3 of the first and last 64 KB → XxHash3 of the whole file.
/// Each group suggests keeping the newest copy (latest write time).
/// </summary>
public sealed class DuplicateFinder(IFileSystem fs, IFileReader reader)
{
    public const int EdgeBytes = 64 * 1024;

    public DuplicateReport Find(IEnumerable<string> roots, long minSizeBytes = 1, IProgress<string>? progress = null, CancellationToken ct = default)
    {
        var all = new Dictionary<string, FileEntry>(WinPath.Comparer);
        foreach (var root in roots)
        {
            var r = fs.ExpandEnvironment(root);
            if (!fs.DirectoryExists(r)) continue;
            foreach (var f in fs.EnumerateFiles(r, "*", recursive: true))
            {
                ct.ThrowIfCancellationRequested();
                if (!f.IsDirectory && f.SizeBytes >= Math.Max(1, minSizeBytes)) all.TryAdd(f.Path, f);
            }
        }

        var groups = new List<DuplicateGroup>();
        foreach (var bySize in all.Values.GroupBy(f => f.SizeBytes).Where(g => g.Count() > 1))
        {
            var size = bySize.Key;
            var candidates = bySize.ToList();
            // Files up to 128 KB are fully covered by the edge hash, so it is already the full hash.
            var edgeIsFull = size <= 2L * EdgeBytes;
            foreach (var byEdge in GroupByHash(candidates, EdgeHash, progress, ct))
            {
                var finals = edgeIsFull ? [byEdge] : GroupByHash(byEdge.Files, FullHash, progress, ct);
                foreach (var g in finals)
                {
                    var keep = g.Files.OrderByDescending(f => f.LastWriteUtc).ThenBy(f => f.Path, StringComparer.OrdinalIgnoreCase).First();
                    groups.Add(new DuplicateGroup(g.Hash, size, g.Files.OrderBy(f => f.Path, StringComparer.OrdinalIgnoreCase).ToList(), keep.Path));
                }
            }
        }
        return new DuplicateReport(groups.OrderByDescending(g => g.WastedBytes).ToList());
    }

    private sealed record HashGroup(ulong Hash, List<FileEntry> Files);

    private static List<HashGroup> GroupByHash(IReadOnlyList<FileEntry> files, Func<FileEntry, ulong?> hasher, IProgress<string>? progress, CancellationToken ct)
    {
        var map = new Dictionary<ulong, List<FileEntry>>();
        foreach (var f in files)
        {
            ct.ThrowIfCancellationRequested();
            progress?.Report(f.Path);
            if (hasher(f) is not { } h) continue; // unreadable: leave it out rather than guess
            if (!map.TryGetValue(h, out var list)) map[h] = list = [];
            list.Add(f);
        }
        return map.Where(kv => kv.Value.Count > 1).Select(kv => new HashGroup(kv.Key, kv.Value)).ToList();
    }

    private ulong? EdgeHash(FileEntry f)
    {
        using var s = reader.OpenRead(f.Path);
        if (s is null) return null;
        var h = new XxHash3();
        var buf = new byte[EdgeBytes];
        var n = s.ReadAtLeast(buf, buf.Length, throwOnEndOfStream: false);
        h.Append(buf.AsSpan(0, n));
        if (f.SizeBytes > 2L * EdgeBytes && s.CanSeek)
        {
            s.Seek(-EdgeBytes, SeekOrigin.End);
            n = s.ReadAtLeast(buf, buf.Length, throwOnEndOfStream: false);
            h.Append(buf.AsSpan(0, n));
        }
        else if (f.SizeBytes > EdgeBytes)
        {
            n = s.ReadAtLeast(buf, buf.Length, throwOnEndOfStream: false);
            h.Append(buf.AsSpan(0, n));
        }
        return h.GetCurrentHashAsUInt64();
    }

    private ulong? FullHash(FileEntry f)
    {
        using var s = reader.OpenRead(f.Path);
        if (s is null) return null;
        var h = new XxHash3();
        h.Append(s);
        return h.GetCurrentHashAsUInt64();
    }
}
