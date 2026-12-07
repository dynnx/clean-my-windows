using System.Collections.Concurrent;
using Spruce.Core.IO;

namespace Spruce.Client;

/// <summary>Every file My Clutter or Space Lens listed this session, with its size. Removal only acts on paths in
/// here, so an id can't name a file Spruce never showed (PLAN.md §5 rule 1).</summary>
internal sealed class ListedPaths
{
    private readonly ConcurrentDictionary<string, (long Size, DateTimeOffset? WriteUtc)> _paths = new(WinPath.Comparer);

    public const string Prefix = "f:";

    /// <summary>Lists a path. <paramref name="writeUtc"/> is the file's write time at scan, when known: removal then
    /// refuses a file whose size or write time changed since (it may no longer be the copy the user saw).</summary>
    public string Add(string path, long size, DateTimeOffset? writeUtc = null)
    {
        _paths[path] = (size, writeUtc);
        return Prefix + path;
    }

    public static string? PathOf(string id) => id.StartsWith(Prefix, StringComparison.Ordinal) ? id[Prefix.Length..] : null;

    public bool TryGet(string path, out long size)
    {
        var ok = _paths.TryGetValue(path, out var e);
        size = e.Size;
        return ok;
    }

    public bool TryGet(string path, out long size, out DateTimeOffset? writeUtc)
    {
        var ok = _paths.TryGetValue(path, out var e);
        size = e.Size;
        writeUtc = e.WriteUtc;
        return ok;
    }

    public void Forget(string path) => _paths.TryRemove(path, out _);
}
