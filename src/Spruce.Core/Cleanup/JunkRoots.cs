using Spruce.Core.Abstractions;
using Spruce.Core.Catalog;
using Spruce.Core.IO;

namespace Spruce.Core.Cleanup;

public static class JunkRoots
{
    /// <summary>
    /// Expands a rule's Paths (environment variables, then '*' directory segments) into normalized, distinct roots.
    /// Paths with an unset variable or that don't normalize are dropped. A path built on %TEMP% or %TMP% is kept only
    /// when the variable points at a real temp folder (<see cref="ResolveTemp"/>): a TEMP redirected to D:\Data or a
    /// source tree would otherwise have that whole folder cleaned. Why a root was dropped goes to
    /// <paramref name="refusals"/>.
    /// </summary>
    public static IReadOnlyList<string> Expand(IFileSystem fs, JunkRule rule, List<string>? refusals = null)
    {
        var roots = new List<string>();
        foreach (var raw in rule.Paths)
        {
            if (ExpandVariables(fs, raw, refusals) is not { } expanded) continue;
            IEnumerable<string> candidates = expanded.IndexOfAny(['*', '?']) >= 0 ? fs.ExpandDirectoryGlob(expanded) : [expanded];
            foreach (var c in candidates)
                if (WinPath.TryNormalize(c, out var n) && !roots.Contains(n, WinPath.Comparer)) roots.Add(n);
        }
        return roots;
    }

    /// <summary>One rule path with its environment variables expanded (wildcards left in), or null when a variable is
    /// unset or %TEMP% isn't a temp folder (the reason goes to <paramref name="refusals"/>).</summary>
    private static string? ExpandVariables(IFileSystem fs, string raw, List<string>? refusals)
    {
        var expanded = fs.ExpandEnvironment(raw);
        if (expanded.Contains('%')) return null;
        if (TempVariable(raw) is { } variable)
        {
            if (ResolveTemp(fs, variable, out var why) is not { } temp) { refusals?.Add(why!); return null; }
            expanded = temp + raw.Trim()[(variable.Length + 2)..];
        }
        return expanded;
    }

    /// <summary>
    /// True when <paramref name="file"/> is a file this rule could clean: it matches the rule's file pattern and sits in
    /// one of the rule's roots (directly in it for a non-recursive rule), a '*' or '?' segment of the rule path matching
    /// one folder name. Worked out from the rule text, not from what is on disk now, so it also answers for folders that
    /// were emptied since. Used before a held file is put back: a hold only ever returns files to folders Spruce cleans,
    /// whatever its manifest says.
    /// </summary>
    public static bool Covers(IFileSystem fs, JunkRule rule, string file)
    {
        if (rule.Handler != JunkHandler.Files || !WinPath.TryNormalize(file, out var f) || WinPath.IsRoot(f)) return false;
        if (!System.IO.Enumeration.FileSystemName.MatchesSimpleExpression(rule.Pattern, WinPath.FileName(f), ignoreCase: true)) return false;
        var fileRoot = f[..(f.IndexOf('\\', 2) + 1)];
        var fileSegs = WinPath.Segments(f);
        foreach (var raw in rule.Paths)
        {
            if (ExpandVariables(fs, raw, null) is not { } expanded) continue;
            var p = expanded.Replace('/', '\\').Trim();
            if (p.Length < 3 || !char.IsAsciiLetter(p[0]) || p[1] != ':' || p[2] != '\\') continue; // local drives only
            if (!string.Equals(p[..3], fileRoot, StringComparison.OrdinalIgnoreCase)) continue;
            var ruleSegs = p[3..].Split('\\', StringSplitOptions.RemoveEmptyEntries).Where(x => x != ".").ToArray();
            if (ruleSegs.Any(x => x == "..")) continue;
            // The file's folder is the root (or, recursive, anywhere below it): file segments = root segments + name.
            var depthOk = rule.Recursive ? fileSegs.Length > ruleSegs.Length : fileSegs.Length == ruleSegs.Length + 1;
            if (!depthOk) continue;
            var match = true;
            for (var i = 0; i < ruleSegs.Length && match; i++)
                match = ruleSegs[i].IndexOfAny(['*', '?']) >= 0
                    ? System.IO.Enumeration.FileSystemName.MatchesSimpleExpression(ruleSegs[i], fileSegs[i], ignoreCase: true)
                    : string.Equals(ruleSegs[i].TrimEnd(' ', '.'), fileSegs[i], StringComparison.OrdinalIgnoreCase);
            if (match) return true;
        }
        return false;
    }

    /// <summary>"TEMP" or "TMP" when the rule path starts with that variable, else null.</summary>
    private static string? TempVariable(string raw)
    {
        var t = raw.Trim();
        foreach (var v in new[] { "TEMP", "TMP" })
            if (t.StartsWith("%" + v + "%", StringComparison.OrdinalIgnoreCase)) return v;
        return null;
    }

    /// <summary>
    /// The normalized folder %TEMP% / %TMP% names, when it is a temp folder: %LOCALAPPDATA%\Temp or a numbered
    /// session folder in it (Temp\2 under Remote Desktop), %SystemRoot%\Temp, or any folder whose own name is Temp or
    /// Tmp (D:\Temp). A TEMP written in 8.3 short form (C:\Users\JOHNSM~1\...) is matched to %LOCALAPPDATA%\Temp
    /// segment by segment. Anything else is refused with the reason.
    /// </summary>
    public static string? ResolveTemp(IFileSystem fs, string variable, out string? refusal)
    {
        refusal = null;
        var raw = fs.ExpandEnvironment($"%{variable}%");
        if (string.IsNullOrEmpty(raw) || raw.Contains('%') || !WinPath.TryNormalize(raw, out var temp))
        {
            refusal = $"Your {variable} folder isn't set";
            return null;
        }
        var local = fs.ExpandEnvironment("%LOCALAPPDATA%");
        var localTemp = !string.IsNullOrEmpty(local) && !local.Contains('%') && WinPath.TryNormalize(local, out var l)
            ? WinPath.Combine(l, "Temp") : null;
        var winRaw = fs.ExpandEnvironment("%SystemRoot%");
        var winTemp = !string.IsNullOrEmpty(winRaw) && !winRaw.Contains('%') && WinPath.TryNormalize(winRaw, out var w)
            ? WinPath.Combine(w, "Temp") : null;

        if (localTemp is not null)
        {
            if (WinPath.AreSame(temp, localTemp) || IsSessionFolder(temp, localTemp)) return temp;
            if (WinPath.Segments(temp).Any(WinPath.LooksLikeShortName) && MatchShortForm(temp, localTemp) is { } longForm) return longForm;
        }
        if (winTemp is not null && WinPath.AreSame(temp, winTemp)) return temp;
        var name = WinPath.FileName(temp);
        if (!WinPath.IsRoot(temp) && (name.Equals("Temp", StringComparison.OrdinalIgnoreCase) || name.Equals("Tmp", StringComparison.OrdinalIgnoreCase)))
            return temp;
        refusal = $"Your {variable} points to {temp}, which isn't a temp folder";
        return null;
    }

    private static bool IsSessionFolder(string temp, string localTemp) =>
        WinPath.Parent(temp) is { } parent && WinPath.AreSame(parent, localTemp)
        && WinPath.FileName(temp) is { Length: > 0 and <= 4 } n && n.All(char.IsAsciiDigit);

    /// <summary>The long form of an 8.3 path when every segment matches %LOCALAPPDATA%\Temp (or a session folder in
    /// it): equal, or a short name whose stem is the start of the long name with spaces and dots removed.</summary>
    private static string? MatchShortForm(string temp, string localTemp)
    {
        if (temp.Length < 3 || localTemp.Length < 3 || !string.Equals(temp[..3], localTemp[..3], StringComparison.OrdinalIgnoreCase)) return null;
        var a = WinPath.Segments(temp);
        var b = WinPath.Segments(localTemp);
        var session = a.Length == b.Length + 1 && a[^1] is { Length: > 0 and <= 4 } last && last.All(char.IsAsciiDigit);
        if (a.Length != b.Length && !session) return null;
        for (var i = 0; i < b.Length; i++)
        {
            if (string.Equals(a[i], b[i], StringComparison.OrdinalIgnoreCase)) continue;
            if (!WinPath.LooksLikeShortName(a[i])) return null;
            var stem = a[i][..a[i].IndexOf('~')];
            var squashed = new string(b[i].Where(c => c != ' ' && c != '.').ToArray());
            if (!squashed.StartsWith(stem, StringComparison.OrdinalIgnoreCase)) return null;
        }
        return session ? WinPath.Combine(localTemp, a[^1]) : localTemp;
    }

    /// <summary>True when the path or any folder above it (up to the drive root) is a reparse point. Asked fresh every
    /// time: a cached "not a link" would let a folder be swapped for a junction between checks.</summary>
    public static bool CrossesReparsePoint(IReparsePointProbe probe, string normalized) =>
        CrossesReparsePoint(probe, normalized, folderCache: null);

    /// <summary>
    /// <see cref="CrossesReparsePoint(IReparsePointProbe, string)"/> with the answers for the folders above the path kept
    /// in <paramref name="folderCache"/> for one clean pass (one rule), so a folder of 10,000 files is probed once, not
    /// 10,000 times. The path itself is always asked fresh. A folder swapped for a junction after it was cached is not
    /// seen here, and doesn't need to be: the delete or move itself opens the file by handle and refuses it unless its
    /// final path is exactly the checked path (IFileSystem.TryDeleteFile / TryMoveToHolding; SafeFileOps on Windows),
    /// which is what closes that race. This check only keeps links out of the plan early.
    /// </summary>
    public static bool CrossesReparsePoint(IReparsePointProbe probe, string normalized, Dictionary<string, bool>? folderCache)
    {
        if (WinPath.IsRoot(normalized)) return false;
        if (probe.IsReparsePoint(normalized)) return true;
        for (var cur = WinPath.Parent(normalized); cur is not null && !WinPath.IsRoot(cur); cur = WinPath.Parent(cur))
        {
            if (folderCache is null) { if (probe.IsReparsePoint(cur)) return true; continue; }
            if (!folderCache.TryGetValue(cur, out var link)) folderCache[cur] = link = probe.IsReparsePoint(cur);
            if (link) return true;
        }
        return false;
    }
}
