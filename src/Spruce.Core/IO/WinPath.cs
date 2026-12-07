namespace Spruce.Core.IO;

/// <summary>
/// Windows path handling done as pure string work, so it behaves the same on every OS the tests run on.
/// Normalized form: "C:\Users\bob\AppData" (upper-case drive letter, backslashes, no trailing slash except on a
/// drive root "C:\"), or UNC "\\server\share\dir". Comparisons are case-insensitive, like NTFS.
/// </summary>
public static class WinPath
{
    public static readonly StringComparer Comparer = StringComparer.OrdinalIgnoreCase;
    public const StringComparison Comparison = StringComparison.OrdinalIgnoreCase;

    private static readonly char[] BadChars = ['<', '>', '"', '|', '?', '*'];

    /// <summary>
    /// Normalizes an absolute path. Resolves "." and "..", strips the trailing dots and spaces Windows ignores,
    /// and refuses anything that can't be trusted: relative or drive-relative paths, device paths (\\?\, \\.\),
    /// alternate data streams, wildcards, control characters, and ".." that climbs above the root.
    /// </summary>
    public static bool TryNormalize(string? path, out string normalized)
    {
        normalized = "";
        if (string.IsNullOrWhiteSpace(path)) return false;
        var p = path.Replace('/', '\\');

        string root;
        string rest;
        if (p.StartsWith(@"\\", StringComparison.Ordinal))
        {
            if (p.StartsWith(@"\\?\", StringComparison.Ordinal) || p.StartsWith(@"\\.\", StringComparison.Ordinal)) return false;
            var parts = p[2..].Split('\\');
            if (parts.Length < 2 || parts[0].Length == 0 || parts[1].Length == 0) return false;
            if (!ValidSegment(parts[0], out var server) || !ValidSegment(parts[1], out var share)) return false;
            root = @"\\" + server + @"\" + share;
            rest = string.Join('\\', parts.Skip(2));
        }
        else if (p.Length >= 3 && char.IsAsciiLetter(p[0]) && p[1] == ':' && p[2] == '\\')
        {
            root = char.ToUpperInvariant(p[0]) + @":\";
            rest = p[3..];
        }
        else if (p.Length == 2 && char.IsAsciiLetter(p[0]) && p[1] == ':')
        {
            return false; // "C:" is drive-relative (current dir on C:), not the root
        }
        else
        {
            return false;
        }

        var stack = new List<string>();
        foreach (var raw in rest.Split('\\'))
        {
            if (raw.Length == 0 || raw == ".") continue;
            if (raw == "..")
            {
                if (stack.Count == 0) return false; // climbs above the root
                stack.RemoveAt(stack.Count - 1);
                continue;
            }
            if (!ValidSegment(raw, out var seg)) return false;
            stack.Add(seg);
        }

        if (stack.Count == 0)
        {
            normalized = root;
            return true;
        }
        normalized = root.EndsWith('\\') ? root + string.Join('\\', stack) : root + "\\" + string.Join('\\', stack);
        return true;
    }

    private static bool ValidSegment(string raw, out string seg)
    {
        seg = raw.TrimEnd(' ', '.');
        if (seg.Length == 0) return false;               // "...", " " and friends
        if (seg.Contains(':')) return false;             // alternate data streams, stray drive letters
        if (seg.IndexOfAny(BadChars) >= 0) return false;
        foreach (var c in seg) if (c < 0x20) return false;
        return true;
    }

    public static string? Normalize(string? path) => TryNormalize(path, out var n) ? n : null;

    public static bool IsDriveRoot(string normalized) => normalized.Length == 3 && normalized[1] == ':' && normalized[2] == '\\';

    public static bool IsRoot(string normalized) =>
        IsDriveRoot(normalized) || (normalized.StartsWith(@"\\", StringComparison.Ordinal) && normalized[2..].Count(c => c == '\\') == 1);

    /// <summary>Parent of a normalized path, or null for a root.</summary>
    public static string? Parent(string normalized)
    {
        if (IsRoot(normalized)) return null;
        var i = normalized.LastIndexOf('\\');
        if (i < 0) return null;
        var parent = normalized[..i];
        if (parent.Length == 2 && parent[1] == ':') return parent + "\\";
        return parent;
    }

    public static string FileName(string normalized)
    {
        var i = normalized.LastIndexOf('\\');
        return i < 0 ? normalized : normalized[(i + 1)..];
    }

    public static string Extension(string path)
    {
        var name = FileName(path);
        var i = name.LastIndexOf('.');
        return i <= 0 ? "" : name[i..].ToLowerInvariant();
    }

    public static string Combine(string normalizedDir, string child) =>
        normalizedDir.EndsWith('\\') ? normalizedDir + child : normalizedDir + "\\" + child;

    /// <summary>True when child is strictly inside parent (both normalized).</summary>
    public static bool IsStrictlyUnder(string child, string parent)
    {
        var prefix = parent.EndsWith('\\') ? parent : parent + "\\";
        return child.Length > prefix.Length && child.StartsWith(prefix, Comparison);
    }

    public static bool IsSameOrUnder(string child, string parent) =>
        string.Equals(child, parent, Comparison) || IsStrictlyUnder(child, parent);

    public static bool AreSame(string a, string b) => string.Equals(a, b, Comparison);

    /// <summary>Segments after the root: "C:\a\b" → ["a","b"].</summary>
    public static string[] Segments(string normalized)
    {
        string rest;
        if (IsDriveRoot(normalized)) return [];
        if (normalized.Length > 3 && normalized[1] == ':') rest = normalized[3..];
        else
        {
            var parts = normalized[2..].Split('\\');
            return parts.Skip(2).ToArray();
        }
        return rest.Split('\\', StringSplitOptions.RemoveEmptyEntries);
    }

    /// <summary>Path relative to an ancestor, as segments. Empty when equal.</summary>
    public static string[] RelativeSegments(string normalizedChild, string normalizedAncestor)
    {
        if (AreSame(normalizedChild, normalizedAncestor)) return [];
        var prefix = normalizedAncestor.EndsWith('\\') ? normalizedAncestor : normalizedAncestor + "\\";
        return normalizedChild[prefix.Length..].Split('\\', StringSplitOptions.RemoveEmptyEntries);
    }

    /// <summary>Every ancestor from the path's parent up to and including stopAt (when stopAt is an ancestor).</summary>
    public static IEnumerable<string> AncestorsUpTo(string normalized, string stopAt)
    {
        var cur = Parent(normalized);
        while (cur is not null)
        {
            yield return cur;
            if (AreSame(cur, stopAt)) yield break;
            cur = Parent(cur);
        }
    }

    /// <summary>Looks like an 8.3 short name alias ("PROGRA~1"), which could hide a protected folder's real name.</summary>
    public static bool LooksLikeShortName(string segment)
    {
        var tilde = segment.IndexOf('~');
        if (tilde < 1 || tilde > 6) return false;
        var i = tilde + 1;
        var digits = 0;
        while (i < segment.Length && char.IsAsciiDigit(segment[i])) { i++; digits++; }
        if (digits == 0) return false;
        return i == segment.Length || segment[i] == '.';
    }
}
