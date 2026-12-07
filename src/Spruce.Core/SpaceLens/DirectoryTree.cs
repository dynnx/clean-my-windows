using Spruce.Core.Abstractions;
using Spruce.Core.IO;

namespace Spruce.Core.SpaceLens;

public sealed class DirectoryNode
{
    public required string Name { get; init; }
    /// <summary>Full path; for an "other" bucket, the parent's path.</summary>
    public required string Path { get; init; }
    public bool IsDirectory { get; init; }
    /// <summary>A bucket that stands for the smaller children folded together ("312 other items").</summary>
    public bool IsOther { get; init; }
    public long SizeBytes { get; internal set; }
    /// <summary>Files at or below this node.</summary>
    public long FileCount { get; internal set; }
    public IReadOnlyList<DirectoryNode> Children { get; internal set; } = [];

    internal Dictionary<string, DirectoryNode>? Building;
}

public sealed record SpaceLensOptions
{
    /// <summary>Children kept per folder; the rest fold into one "other" bucket.</summary>
    public int TopN { get; init; } = 12;
    /// <summary>Levels kept below the root (deeper folders are still counted in their ancestors' sizes).</summary>
    public int MaxDepth { get; init; } = 8;
}

/// <summary>
/// Builds the Space Lens tree from IFileSystem's recursive file listing (which skips reparse points, so no loops and
/// no double counting through junctions). Sizes roll up to every ancestor.
/// </summary>
public sealed class DirectoryTreeBuilder(IFileSystem fs)
{
    public DirectoryNode Build(string root, SpaceLensOptions? options = null, IProgress<long>? filesCounted = null, CancellationToken ct = default)
    {
        options ??= new SpaceLensOptions();
        var expanded = fs.ExpandEnvironment(root);
        var rootPath = WinPath.Normalize(expanded) ?? expanded;
        var top = new DirectoryNode { Name = WinPath.IsRoot(rootPath) ? rootPath : WinPath.FileName(rootPath), Path = rootPath, IsDirectory = true, Building = new(WinPath.Comparer) };
        long count = 0;
        if (fs.DirectoryExists(rootPath))
        {
            foreach (var f in fs.EnumerateFiles(rootPath, "*", recursive: true))
            {
                ct.ThrowIfCancellationRequested();
                if (f.IsDirectory || !WinPath.TryNormalize(f.Path, out var n) || !WinPath.IsStrictlyUnder(n, rootPath)) continue;
                var segs = WinPath.RelativeSegments(n, rootPath);
                var node = top;
                node.SizeBytes += f.SizeBytes;
                node.FileCount++;
                var path = rootPath;
                for (var i = 0; i < segs.Length; i++)
                {
                    if (i >= options.MaxDepth) break; // counted in the deepest kept ancestor
                    path = WinPath.Combine(path, segs[i]);
                    var isFile = i == segs.Length - 1;
                    node.Building ??= new(WinPath.Comparer);
                    if (!node.Building.TryGetValue(segs[i], out var child))
                        node.Building[segs[i]] = child = new DirectoryNode { Name = segs[i], Path = path, IsDirectory = !isFile };
                    child.SizeBytes += f.SizeBytes;
                    child.FileCount++;
                    node = child;
                }
                if ((++count & 1023) == 0) filesCounted?.Report(count);
            }
        }
        filesCounted?.Report(count);
        Finish(top, options.TopN);
        return top;
    }

    private static void Finish(DirectoryNode node, int topN)
    {
        if (node.Building is null) { node.Children = []; return; }
        var sorted = node.Building.Values.OrderByDescending(c => c.SizeBytes).ThenBy(c => c.Name, StringComparer.OrdinalIgnoreCase).ToList();
        node.Building = null;
        foreach (var c in sorted.Take(topN)) Finish(c, topN);
        var kept = sorted.Take(topN).ToList();
        var rest = sorted.Skip(topN).ToList();
        if (rest.Count > 0)
            kept.Add(new DirectoryNode
            {
                Name = $"{rest.Count} other items",
                Path = node.Path,
                IsOther = true,
                SizeBytes = rest.Sum(r => r.SizeBytes),
                FileCount = rest.Sum(r => r.FileCount),
            });
        node.Children = kept;
    }
}
