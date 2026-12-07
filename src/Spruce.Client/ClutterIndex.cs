using System.Collections.Concurrent;
using Spruce.Core.IO;

namespace Spruce.Client;

/// <summary>Every file My Clutter or Space Lens listed this session, with its size. Removal only acts on paths in
/// here, so an id can't name a file Spruce never showed (PLAN.md §5 rule 1).</summary>
internal sealed class ListedPaths
{
    private readonly ConcurrentDictionary<string, long> _paths = new(WinPath.Comparer);

    public const string Prefix = "f:";

    public string Add(string path, long size)
    {
        _paths[path] = size;
        return Prefix + path;
    }

    public static string? PathOf(string id) => id.StartsWith(Prefix, StringComparison.Ordinal) ? id[Prefix.Length..] : null;

    public bool TryGet(string path, out long size) => _paths.TryGetValue(path, out size);

    public void Forget(string path) => _paths.TryRemove(path, out _);
}
