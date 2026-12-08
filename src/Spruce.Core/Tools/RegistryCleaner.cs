using System.Text.RegularExpressions;
using Spruce.Core.Abstractions;

namespace Spruce.Core.Tools;

public enum RegistryFindingKind { OrphanedUninstallEntry, BrokenAppPath }

/// <summary>One leftover key. Missing: the path that no longer exists (shown to the person; never acted on).</summary>
public sealed record RegistryFinding(RegistryFindingKind Kind, RegHive Hive, string Path, string Title, string Missing);

/// <summary>
/// The safe registry cleaner: finds only two kinds of leftovers, and is conservative about both.
/// <list type="bullet">
/// <item><b>Orphaned uninstall entries</b> under HKLM, HKLM WOW6432Node and the caller's HKCU
/// <c>...\CurrentVersion\Uninstall</c>: the program its UninstallString runs is gone, and so is its InstallLocation
/// when it names one. Skipped: system components (SystemComponent=1), Windows Installer (MSI) entries
/// (WindowsInstaller=1), updates and patches (ParentKeyName, ReleaseType), entries without an UninstallString, and Burn
/// bundles (Visual C++ and .NET runtimes, WiX bootstrappers: BundleCachePath, BundleUpgradeCode or BundleProviderKey, or
/// an uninstaller in the Package Cache), whose uninstaller lives in a cache that other cleaners empty while the product
/// stays installed.</item>
/// <item><b>Broken App Paths</b> (HKLM and HKCU <c>...\CurrentVersion\App Paths\&lt;name&gt;.exe</c>) whose program no
/// longer exists.</item>
/// </list>
/// A path is only judged missing when it can be judged: fully qualified on a local drive that is present now, and using
/// no environment variable except the machine-wide ones (a per-user variable would expand to the helper's own profile).
/// In the 32-bit (WOW6432Node) uninstall key, %ProgramFiles% and %CommonProgramFiles% mean the (x86) folders, as they do
/// for the 32-bit installer that wrote them; the 64-bit helper expands them that way.
/// An app on an unplugged drive, a network share or a path that can't be read is never reported.
/// </summary>
public static partial class RegistryCleaner
{
    public const string UninstallKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall";
    public const string UninstallKeyWow = @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall";
    public const string AppPathsKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths";

    /// <summary>Environment variables that mean the same to every account (so the helper, as SYSTEM, expands them right).</summary>
    private static readonly HashSet<string> MachineVariables = new(StringComparer.OrdinalIgnoreCase)
    {
        "SystemRoot", "windir", "SystemDrive", "ProgramFiles", "ProgramFiles(x86)", "ProgramW6432", "ProgramData",
        "CommonProgramFiles", "CommonProgramFiles(x86)", "CommonProgramW6432", "ALLUSERSPROFILE", "PUBLIC",
    };

    /// <summary>Values only a Burn bundle's uninstall entry carries.</summary>
    private static readonly string[] BundleValues = ["BundleCachePath", "BundleUpgradeCode", "BundleProviderKey"];

    public static IReadOnlyList<(RegHive Hive, string Path)> UninstallRoots { get; } =
        [(RegHive.HKLM, UninstallKey), (RegHive.HKLM, UninstallKeyWow), (RegHive.HKCU, UninstallKey)];

    public static IReadOnlyList<(RegHive Hive, string Path)> AppPathsRoots { get; } =
        [(RegHive.HKLM, AppPathsKey), (RegHive.HKCU, AppPathsKey)];

    public static IReadOnlyList<RegistryFinding> Scan(IRegistry reg, IFileSystem files, IProgress<(double Fraction, string Detail)>? progress,
        CancellationToken ct)
    {
        var found = new List<RegistryFinding>();
        var roots = UninstallRoots.Select(r => (r.Hive, r.Path, Uninstall: true)).Concat(AppPathsRoots.Select(r => (r.Hive, r.Path, Uninstall: false))).ToList();
        for (var i = 0; i < roots.Count; i++)
        {
            var (hive, root, uninstall) = roots[i];
            progress?.Report((i / (double)roots.Count, $@"{hive}\{root}"));
            foreach (var name in Safe(() => reg.GetSubKeyNames(hive, root)))
            {
                ct.ThrowIfCancellationRequested();
                if (!IsPlainKeyName(name)) continue;
                var path = root + "\\" + name;
                var f = uninstall ? CheckUninstall(reg, files, hive, path, name) : CheckAppPath(reg, files, hive, path, name);
                if (f is not null) found.Add(f);
            }
        }
        progress?.Report((1, ""));
        return found;
    }

    /// <summary>The same check again, at the moment of fixing: still there, still broken, still the same entry.</summary>
    public static bool StillBroken(RegistryFinding f, IRegistry reg, IFileSystem files)
    {
        var name = f.Path[(f.Path.LastIndexOf('\\') + 1)..];
        var again = f.Kind == RegistryFindingKind.OrphanedUninstallEntry
            ? CheckUninstall(reg, files, f.Hive, f.Path, name)
            : CheckAppPath(reg, files, f.Hive, f.Path, name);
        return again is not null && string.Equals(again.Missing, f.Missing, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>The key as undo needs it: existence, (Default) value, and its whole tree with every value and its
    /// permissions (the same capture the tweak engine journals before it deletes a key).</summary>
    public static Journal.RegistryKeyState Capture(IRegistry reg, RegHive hive, string path) => Engine.StepOps.CaptureKey(reg, hive, path);

    private static RegistryFinding? CheckUninstall(IRegistry reg, IFileSystem files, RegHive hive, string path, string name)
    {
        if (Number(reg, hive, path, "SystemComponent") == 1 || Number(reg, hive, path, "WindowsInstaller") == 1) return null;
        if (Text(reg, hive, path, "ParentKeyName") is not null || Text(reg, hive, path, "ReleaseType") is not null) return null;
        var uninstall = Text(reg, hive, path, "UninstallString");
        if (string.IsNullOrWhiteSpace(uninstall)) return null;
        if (uninstall.Contains("msiexec", StringComparison.OrdinalIgnoreCase)) return null;
        if (IsBundle(reg, hive, path)) return null;
        var wow32 = IsWow32(path);
        var exe = ExecutableOf(uninstall);
        if (exe is null || Missing(files, exe, wow32: wow32) != true) return null;
        if (InPackageCache(Expand(files, exe, wow32))) return null;
        if (Text(reg, hive, path, "InstallLocation") is { } loc && loc.Trim().Trim('"') is { Length: > 0 } dir
            && Missing(files, dir, directory: true, wow32: wow32) != true)
            return null;
        var title = Text(reg, hive, path, "DisplayName") is { Length: > 0 } dn ? dn.Trim() : name;
        return new RegistryFinding(RegistryFindingKind.OrphanedUninstallEntry, hive, path, Clip(title), Clip(Expand(files, exe, wow32) ?? exe));
    }

    private static RegistryFinding? CheckAppPath(IRegistry reg, IFileSystem files, RegHive hive, string path, string name)
    {
        var target = Text(reg, hive, path, "");
        if (string.IsNullOrWhiteSpace(target)) return null;
        var exe = target.Trim().Trim('"');
        if (Missing(files, exe) != true) return null;
        return new RegistryFinding(RegistryFindingKind.BrokenAppPath, hive, path, Clip(name), Clip(Expand(files, exe) ?? exe));
    }

    /// <summary>The program a command line runs: the quoted part, or everything up to the first ".exe". Null when it
    /// names no .exe (rundll32-style lines are judged by their program, which exists).</summary>
    public static string? ExecutableOf(string command)
    {
        var c = command.Trim();
        if (c.StartsWith('"'))
        {
            var end = c.IndexOf('"', 1);
            return end > 1 ? c[1..end].Trim() : null;
        }
        var i = c.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
        return i > 0 ? c[..(i + 4)].Trim() : null;
    }

    /// <summary>True: certainly missing. False: present. Null: can't be judged (not a local fully qualified path, a
    /// per-user variable, a drive that isn't there now).</summary>
    internal static bool? Missing(IFileSystem files, string rawPath, bool directory = false, bool wow32 = false)
    {
        var expanded = Expand(files, rawPath, wow32);
        if (expanded is null) return null;
        if (!DrivePath().IsMatch(expanded) || expanded.Contains("..", StringComparison.Ordinal)) return null;
        var root = expanded[..3];
        if (!files.DirectoryExists(root)) return null;
        var present = directory ? files.DirectoryExists(expanded) : files.FileExists(expanded) || files.DirectoryExists(expanded);
        if (present) return false;
        // A folder Windows can't list for this account would look missing: only call it gone when the parent is there.
        var parent = IO.WinPath.Parent(expanded.TrimEnd('\\').Replace('/', '\\'));
        return parent is null || parent.Length < 3 ? null : files.DirectoryExists(parent) ? true : MissingParentChain(files, parent);
    }

    /// <summary>The whole folder is gone (uninstalled): true when the nearest existing ancestor is a plain local folder.</summary>
    private static bool? MissingParentChain(IFileSystem files, string folder)
    {
        for (var cur = IO.WinPath.Parent(folder); cur is { Length: >= 3 }; cur = IO.WinPath.Parent(cur))
            if (files.DirectoryExists(cur)) return true;
        return null;
    }

    /// <summary>The path with machine-wide variables expanded; null when it uses any other. wow32: the value was written
    /// by a 32-bit program (WOW6432Node), for which %ProgramFiles% and %CommonProgramFiles% are the (x86) folders.</summary>
    private static string? Expand(IFileSystem files, string raw, bool wow32 = false)
    {
        foreach (Match m in Variable().Matches(raw))
            if (!MachineVariables.Contains(m.Groups[1].Value)) return null;
        if (wow32)
            raw = Variable().Replace(raw, m => m.Groups[1].Value.ToUpperInvariant() switch
            {
                "PROGRAMFILES" => "%ProgramFiles(x86)%",
                "COMMONPROGRAMFILES" => "%CommonProgramFiles(x86)%",
                _ => m.Value,
            });
        var s = files.ExpandEnvironment(raw).Trim().Trim('"');
        return s.Contains('%') ? null : s;
    }

    /// <summary>The key lives under the 32-bit view (HKLM\SOFTWARE\WOW6432Node).</summary>
    internal static bool IsWow32(string path) =>
        path.StartsWith(@"SOFTWARE\WOW6432Node\", StringComparison.OrdinalIgnoreCase);

    private static bool IsBundle(IRegistry reg, RegHive hive, string path)
    {
        foreach (var v in BundleValues)
        {
            try
            {
                if (reg.GetValue(hive, path, v) is not null) return true;
            }
            catch (Exception e) when (e is UnauthorizedAccessException or IOException or System.Security.SecurityException)
            {
                return true; // can't tell: treated as a bundle, so never reported
            }
        }
        return false;
    }

    /// <summary>An uninstaller kept in a Package Cache folder (Burn's %ProgramData%\Package Cache, or any other installer
    /// cache by that name): the cache may have been emptied while the product is still installed.</summary>
    private static bool InPackageCache(string? expanded) =>
        expanded is not null && expanded.Replace('/', '\\').Contains(@"\Package Cache\", StringComparison.OrdinalIgnoreCase);

    private static bool IsPlainKeyName(string name) =>
        name.Length is > 0 and <= 255 && !name.Contains('\\') && !name.Any(char.IsControl);

    private static string? Text(IRegistry reg, RegHive hive, string path, string name)
    {
        try
        {
            return reg.GetValue(hive, path, name) is { Kind: RegValueKind.String or RegValueKind.ExpandString, Data: string s } ? s : null;
        }
        catch (Exception e) when (e is UnauthorizedAccessException or IOException or System.Security.SecurityException) { return null; }
    }

    private static long? Number(IRegistry reg, RegHive hive, string path, string name)
    {
        try
        {
            return reg.GetValue(hive, path, name) switch
            {
                { Kind: RegValueKind.DWord, Data: uint u } => u,
                { Kind: RegValueKind.QWord, Data: ulong q } => (long)q,
                { Kind: RegValueKind.String, Data: string s } when long.TryParse(s, out var n) => n,
                _ => null,
            };
        }
        catch (Exception e) when (e is UnauthorizedAccessException or IOException or System.Security.SecurityException) { return null; }
    }

    private static IReadOnlyList<string> Safe(Func<IReadOnlyList<string>> read)
    {
        try { return read(); }
        catch (Exception e) when (e is UnauthorizedAccessException or IOException or System.Security.SecurityException) { return []; }
    }

    private static string Clip(string s) => s.Length <= 260 ? s : s[..260];

    [GeneratedRegex(@"%([^%]+)%", RegexOptions.CultureInvariant)]
    private static partial Regex Variable();

    [GeneratedRegex(@"^[A-Za-z]:\\", RegexOptions.CultureInvariant)]
    private static partial Regex DrivePath();
}

/// <summary>The journal ids of My Tools runs (the helper's journal; never catalogue tweak ids).</summary>
public static class ToolIds
{
    public const string Dns = "tool.dns";
    public const string CoreParking = "tool.core-parking";
    public const string Hosts = "tool.hosts";
    public const string Registry = "tool.registry";
}

/// <summary>Which shadow copies "delete all but the newest" removes: on every volume, every copy except the newest one.
/// A volume with a single copy keeps it.</summary>
public static class ShadowCopyPolicy
{
    public static IReadOnlyList<ShadowCopy> Deletable(IReadOnlyList<ShadowCopy> all) =>
        all.GroupBy(s => s.VolumeId, StringComparer.OrdinalIgnoreCase)
            .SelectMany(g => g.OrderByDescending(s => s.CreatedUtc).ThenBy(s => s.Id, StringComparer.Ordinal).Skip(1))
            .ToList();

    public static bool IsNewest(ShadowCopy s, IReadOnlyList<ShadowCopy> all) =>
        !Deletable(all).Any(d => string.Equals(d.Id, s.Id, StringComparison.OrdinalIgnoreCase));
}
