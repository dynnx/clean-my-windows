using Spruce.Core.Abstractions;
using Spruce.Core.Catalog;
using Spruce.Core.IO;

namespace Spruce.Core.Cleanup;

public static class JunkRoots
{
    /// <summary>
    /// Expands a rule's Paths (environment variables, then '*' directory segments) into normalized, distinct roots.
    /// Paths with an unset variable or that don't normalize are dropped.
    /// </summary>
    public static IReadOnlyList<string> Expand(IFileSystem fs, JunkRule rule)
    {
        var roots = new List<string>();
        foreach (var raw in rule.Paths)
        {
            var expanded = fs.ExpandEnvironment(raw);
            if (expanded.Contains('%')) continue;
            IEnumerable<string> candidates = expanded.IndexOfAny(['*', '?']) >= 0 ? fs.ExpandDirectoryGlob(expanded) : [expanded];
            foreach (var c in candidates)
                if (WinPath.TryNormalize(c, out var n) && !roots.Contains(n, WinPath.Comparer)) roots.Add(n);
        }
        return roots;
    }

    /// <summary>True when the path or any folder above it (up to the drive root) is a reparse point. Asked fresh every
    /// time: a cached "not a link" would let a folder be swapped for a junction between checks.</summary>
    public static bool CrossesReparsePoint(IReparsePointProbe probe, string normalized)
    {
        for (var cur = normalized; cur is not null && !WinPath.IsRoot(cur); cur = WinPath.Parent(cur))
            if (probe.IsReparsePoint(cur)) return true;
        return false;
    }
}
