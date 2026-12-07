using System.Numerics;
using Spruce.Core.Abstractions;
using Spruce.Core.IO;

namespace Spruce.Core.Clutter;

public sealed record SimilarImageGroup(IReadOnlyList<FileEntry> Files, string KeepPath)
{
    public long RemovableBytes => Files.Where(f => !WinPath.AreSame(f.Path, KeepPath)).Sum(f => f.SizeBytes);
}

public sealed record SimilarImagesReport(IReadOnlyList<SimilarImageGroup> Groups)
{
    public int PhotoCount => Groups.Sum(g => g.Files.Count);
    public long RemovableBytes => Groups.Sum(g => g.RemovableBytes);
}

/// <summary>
/// Similar photos by difference hash (dHash): a 9×8 grayscale thumbnail, one bit per row-neighbour comparison,
/// 64 bits. Photos whose hashes differ in ≤ MaxDistance bits join one group (single linkage). Exact byte duplicates
/// are DuplicateFinder's job. The suggested keeper is the largest file (most detail).
/// </summary>
public sealed class SimilarImages(IFileSystem fs, IImageDecoder decoder)
{
    public const int DefaultMaxDistance = 10;

    /// <summary>dHash of a 9-wide × 8-high row-major grayscale buffer: bit set when a pixel is brighter than its right neighbour.</summary>
    public static ulong DHash(ReadOnlySpan<byte> gray9x8)
    {
        if (gray9x8.Length != 72) throw new ArgumentException("Expected 72 bytes (9×8).", nameof(gray9x8));
        ulong hash = 0;
        var bit = 0;
        for (var y = 0; y < 8; y++)
            for (var x = 0; x < 8; x++, bit++)
                if (gray9x8[y * 9 + x] > gray9x8[y * 9 + x + 1]) hash |= 1UL << bit;
        return hash;
    }

    public static int Distance(ulong a, ulong b) => BitOperations.PopCount(a ^ b);

    public SimilarImagesReport Find(IEnumerable<string> roots, int maxDistance = DefaultMaxDistance, IProgress<string>? progress = null, CancellationToken ct = default)
    {
        var hashed = new List<(FileEntry File, ulong Hash)>();
        var seen = new HashSet<string>(WinPath.Comparer);
        foreach (var root in roots)
        {
            var r = fs.ExpandEnvironment(root);
            if (!fs.DirectoryExists(r)) continue;
            foreach (var f in fs.EnumerateFiles(r, "*", recursive: true))
            {
                ct.ThrowIfCancellationRequested();
                if (f.IsDirectory || !FileKinds.ImageExtensions.Contains(WinPath.Extension(f.Path)) || !seen.Add(f.Path)) continue;
                progress?.Report(f.Path);
                var px = decoder.DecodeGray9x8(f.Path);
                if (px is null || px.Length != 72) continue;
                hashed.Add((f, DHash(px)));
            }
        }
        return new SimilarImagesReport(Group(hashed, maxDistance, ct));
    }

    /// <summary>Single-linkage grouping by Hamming distance (union-find over all pairs).</summary>
    public static IReadOnlyList<SimilarImageGroup> Group(IReadOnlyList<(FileEntry File, ulong Hash)> items, int maxDistance = DefaultMaxDistance, CancellationToken ct = default)
    {
        var parent = Enumerable.Range(0, items.Count).ToArray();
        int Find(int i) { while (parent[i] != i) i = parent[i] = parent[parent[i]]; return i; }
        for (var i = 0; i < items.Count; i++)
        {
            if ((i & 127) == 0) ct.ThrowIfCancellationRequested();
            for (var j = i + 1; j < items.Count; j++)
                if (Distance(items[i].Hash, items[j].Hash) <= maxDistance)
                {
                    int a = Find(i), b = Find(j);
                    if (a != b) parent[b] = a;
                }
        }
        return Enumerable.Range(0, items.Count).GroupBy(Find).Where(g => g.Count() > 1)
            .Select(g =>
            {
                var files = g.Select(i => items[i].File).OrderBy(f => f.Path, StringComparer.OrdinalIgnoreCase).ToList();
                var keep = files.OrderByDescending(f => f.SizeBytes).ThenByDescending(f => f.LastWriteUtc).First();
                return new SimilarImageGroup(files, keep.Path);
            })
            .OrderByDescending(g => g.RemovableBytes).ToList();
    }
}
