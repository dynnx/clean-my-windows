using Spruce.Core.IO;

namespace Spruce.Core.Cleanup;

/// <summary>
/// Which folders an uninstaller may offer as an app's leftovers. A candidate must be exactly root\Name or
/// root\Publisher\Name under one of the standard roots (Program Files, ProgramData, AppData): an orphaned
/// InstallLocation such as AppData\Roaming\Microsoft\Protect or Google\Chrome\User Data is refused for depth, a
/// shared vendor folder name, or by <see cref="PathGuard"/>. Names Windows would rewrite (only dots and spaces, or a
/// trailing dot or space that Win32 strips so the path lands on its parent) are refused too.
/// </summary>
public static class LeftoverGuard
{
    /// <summary>Why <paramref name="candidate"/> may not be offered as a leftover folder, or null when it may.</summary>
    public static string? Refusal(string candidate, IEnumerable<string> roots, PathGuard guard, Func<string, bool> isSharedName)
    {
        if (string.IsNullOrWhiteSpace(candidate)) return "Empty path";
        var rawSegments = candidate.Replace('/', '\\').Split('\\', StringSplitOptions.RemoveEmptyEntries);
        foreach (var s in rawSegments.Skip(1))
            if (s.Trim().Trim('.').Trim().Length == 0 || s.EndsWith('.') || s.EndsWith(' ') || s.StartsWith(' '))
                return "A folder name Windows would read differently";
        if (!WinPath.TryNormalize(candidate, out var n)) return "Not a plain absolute path";
        if (!WinPath.AreSame(n, candidate.Replace('/', '\\').TrimEnd('\\'))) return "Not a plain absolute path";

        string? under = null;
        foreach (var r in roots)
            if (WinPath.TryNormalize(r, out var nr) && WinPath.IsStrictlyUnder(n, nr) && (under is null || nr.Length > under.Length)) under = nr;
        if (under is null) return "Outside the app folders";
        var rel = WinPath.RelativeSegments(n, under);
        if (rel.Length is < 1 or > 2) return "Too deep inside an app folder";
        if (rel.Any(isSharedName)) return "A folder other apps share";
        // Program Files is itself protected from junk cleanup; an app's own folder in it is still a fair leftover (and
        // needs admin rights to remove). Anything protected more narrowly than its root (keys, personal folders) is not.
        if (guard.ProtectedReason(n) is { } why && guard.ProtectedReason(under) is null) return why;
        if (guard.ProtectedReason(under) is null && !guard.CanRemoveDirectory(n)) return "Too broad";
        return null;
    }
}
