using Spruce.Core.Abstractions;
using Spruce.Core.IO;

namespace Spruce.Core.Cleanup;

/// <summary>
/// The hard denylist for anything that deletes files. Built from the machine's own environment variables, so it
/// follows redirected Program Files, a Windows folder on another drive, and so on. Every check takes a normalized
/// path (WinPath.TryNormalize).
///
/// Three tiers:
///  • Protected trees: nothing at or below them is ever deleted (System32, SysWOW64, WinSxS, Installer, Fonts,
///    servicing and the other ProtectedWindowsFolders, Program Files, ProgramData's Crypto and Defender, the user
///    folders Documents/Desktop/Pictures/Videos/Music/Downloads/OneDrive*/Dropbox/Google Drive/iCloud in every
///    profile, every profile's key, credential and Outlook stores, the OneDrive roots, and the holding folder itself).
///    Network and admin shares (\\localhost\C$) are refused outright.
///  • Hard roots: drive roots, the Users folder, every profile folder and Public. Never a rule root, never removed,
///    and files sitting directly in them (ntuser.dat, pagefile.sys) are refused.
///  • Broad roots: %WINDIR%, %ProgramData%, and AppData, Roaming, Local, LocalLow of every profile. Never removed, and allowed as a rule
///    root only for a non-recursive rule with a literal file name (e.g. %LOCALAPPDATA% + "IconCache.db").
/// </summary>
public sealed class PathGuard
{
    public static readonly IReadOnlyList<string> ProtectedProfileFolders =
        ["Documents", "Desktop", "Pictures", "Videos", "Music", "Downloads", "Favorites", "Contacts", "Saved Games", "Links",
         "Dropbox", "Google Drive", "My Drive", "iCloudDrive", "iCloud Drive", "Box"];

    /// <summary>Trees inside every profile that hold keys, saved passwords or mail: never deleted.</summary>
    public static readonly IReadOnlyList<string> ProtectedProfileSubtrees =
    [
        @"AppData\Roaming\Microsoft\Protect", @"AppData\Roaming\Microsoft\Credentials", @"AppData\Roaming\Microsoft\Crypto",
        @"AppData\Roaming\Microsoft\SystemCertificates", @"AppData\Local\Microsoft\Credentials", @"AppData\Local\Microsoft\Outlook",
        @"AppData\Local\Microsoft\Vault", @"AppData\Roaming\Microsoft\Vault",
    ];

    /// <summary>Folder trees under %WINDIR% that hold installers, fonts and servicing data: never deleted.</summary>
    public static readonly IReadOnlyList<string> ProtectedWindowsFolders =
        ["System32", "SysWOW64", "WinSxS", "Installer", "Fonts", "servicing", "SystemApps", "Boot", "assembly", "INF", "SystemResources"];

    /// <summary>Folders an emptied-folder sweep never removes: Temp\Low carries a low-integrity label Windows set.</summary>
    public static readonly IReadOnlyList<string> KeepFolderNames = ["Low"];

    private static readonly string[] AppDataBroad = ["AppData", @"AppData\Local", @"AppData\LocalLow", @"AppData\Roaming"];

    private readonly List<string> _protectedTrees = [];
    private readonly List<string> _hardRoots = [];
    private readonly List<string> _profilesRoots = [];
    private readonly List<string> _broadRoots = [];

    public IReadOnlyList<string> ProtectedTrees => _protectedTrees;
    public IReadOnlyList<string> ProfilesRoots => _profilesRoots;

    public PathGuard(IFileSystem fs, string? holdingRoot = null)
    {
        string? Env(string name)
        {
            var v = fs.ExpandEnvironment($"%{name}%");
            return string.IsNullOrEmpty(v) || v.Contains('%') ? null : WinPath.Normalize(v);
        }
        void Add(List<string> list, string? p)
        {
            if (p is not null && !list.Contains(p, WinPath.Comparer)) list.Add(p);
        }

        var windir = Env("WINDIR") ?? Env("SystemRoot");
        if (windir is not null)
        {
            foreach (var name in ProtectedWindowsFolders) Add(_protectedTrees, WinPath.Combine(windir, name));
            Add(_broadRoots, windir);
        }
        Add(_protectedTrees, Env("ProgramFiles"));
        Add(_protectedTrees, Env("ProgramFiles(x86)"));
        Add(_protectedTrees, Env("ProgramW6432"));
        Add(_protectedTrees, Env("OneDrive"));
        Add(_protectedTrees, Env("OneDriveConsumer"));
        Add(_protectedTrees, Env("OneDriveCommercial"));
        Add(_protectedTrees, WinPath.Normalize(holdingRoot));

        var profile = Env("USERPROFILE");
        var systemDrive = SystemDrive(fs);
        if (systemDrive is not null) Add(_profilesRoots, WinPath.Combine(systemDrive, "Users"));
        if (profile is not null && WinPath.Parent(profile) is { } pp && !WinPath.IsRoot(pp)) Add(_profilesRoots, pp);
        if (Env("PUBLIC") is { } pub && WinPath.Parent(pub) is { } pubParent && !WinPath.IsRoot(pubParent)) Add(_profilesRoots, pubParent);

        // Every account's profile, wherever it lives. In the helper %USERPROFILE% is SYSTEM's (system32\config), so
        // profiles moved to D:\Users would otherwise get no protection at all.
        var otherProfiles = new List<string>();
        foreach (var raw in fs.ProfileFolders())
        {
            if (string.IsNullOrWhiteSpace(raw) || WinPath.Normalize(raw) is not { } p || WinPath.IsRoot(p)) continue;
            if (WinPath.Parent(p) is { } parent && !WinPath.IsRoot(parent)) Add(_profilesRoots, parent);
            else otherProfiles.Add(p); // D:\bob: no shared parent to treat as a Users folder
        }

        _hardRoots.AddRange(_profilesRoots);
        Add(_hardRoots, profile);
        foreach (var p in otherProfiles)
        {
            Add(_hardRoots, p);
            foreach (var name in ProtectedProfileFolders) Add(_protectedTrees, WinPath.Combine(p, name));
            foreach (var sub in ProtectedProfileSubtrees) Add(_protectedTrees, WinPath.Combine(p, sub));
        }
        Add(_hardRoots, Env("PUBLIC"));

        Add(_broadRoots, Env("ProgramData"));
        if (Env("ProgramData") is { } pd)
        {
            Add(_protectedTrees, WinPath.Combine(pd, @"Microsoft\Crypto"));
            Add(_protectedTrees, WinPath.Combine(pd, @"Microsoft\Windows Defender"));
        }
        Add(_broadRoots, Env("APPDATA"));
        Add(_broadRoots, Env("LOCALAPPDATA"));
        if (profile is not null)
        {
            Add(_broadRoots, WinPath.Combine(profile, "AppData"));
            Add(_broadRoots, WinPath.Combine(profile, @"AppData\Local"));
            Add(_broadRoots, WinPath.Combine(profile, @"AppData\LocalLow"));
            Add(_broadRoots, WinPath.Combine(profile, @"AppData\Roaming"));
        }
    }

    /// <summary>"C:\" from %SystemDrive% ("C:"), or null when unset.</summary>
    public static string? SystemDrive(IFileSystem fs)
    {
        var raw = fs.ExpandEnvironment("%SystemDrive%");
        if (string.IsNullOrEmpty(raw) || raw.Contains('%')) return null;
        return WinPath.Normalize(raw.Length == 2 && raw[1] == ':' ? raw + "\\" : raw);
    }

    private bool IsHardRoot(string p) =>
        WinPath.IsRoot(p)
        || _hardRoots.Any(h => WinPath.AreSame(h, p))
        || (WinPath.Parent(p) is { } parent && _profilesRoots.Any(r => WinPath.AreSame(r, parent))); // any profile folder

    private bool IsBroadRoot(string p)
    {
        if (_broadRoots.Any(b => WinPath.AreSame(b, p))) return true;
        // Every profile's AppData, Local, LocalLow and Roaming, not only the current user's.
        foreach (var r in _profilesRoots)
        {
            if (!WinPath.IsStrictlyUnder(p, r)) continue;
            var rel = string.Join('\\', WinPath.RelativeSegments(p, r).Skip(1));
            if (AppDataBroad.Contains(rel, StringComparer.OrdinalIgnoreCase)) return true;
        }
        return false;
    }

    /// <summary>A network or admin share (\\server\share, \\localhost\C$): cleanup never works through one.</summary>
    private static bool IsUnc(string p) => p.StartsWith(@"\\", StringComparison.Ordinal);

    /// <summary>Why nothing at or below this path may be deleted, or null.</summary>
    public string? ProtectedReason(string p)
    {
        foreach (var t in _protectedTrees)
            if (WinPath.IsSameOrUnder(p, t)) return $"Protected folder ({t})";
        // <profiles root>\<anyone>\Documents etc.
        foreach (var r in _profilesRoots)
        {
            if (!WinPath.IsStrictlyUnder(p, r)) continue;
            var rel = WinPath.RelativeSegments(p, r);
            if (rel.Length >= 2 && (ProtectedProfileFolders.Contains(rel[1], StringComparer.OrdinalIgnoreCase)
                                    || rel[1].StartsWith("OneDrive", StringComparison.OrdinalIgnoreCase)))
                return $"Personal folder ({rel[1]})";
            if (rel.Length >= 2)
            {
                var inside = string.Join('\\', rel.Skip(1));
                foreach (var sub in ProtectedProfileSubtrees)
                    if (inside.Equals(sub, StringComparison.OrdinalIgnoreCase) || inside.StartsWith(sub + "\\", StringComparison.OrdinalIgnoreCase))
                        return $"Keys, passwords or mail ({sub})";
            }
        }
        return null;
    }

    /// <summary>Why a junk rule may not clean below this root, or null when it may.</summary>
    public string? RootRefusal(string root, bool recursive, string pattern)
    {
        if (IsUnc(root)) return "Network and admin shares aren't cleaned";
        if (ProtectedReason(root) is { } why) return why;
        if (IsHardRoot(root)) return "Too broad: a drive, the Users folder or a profile folder";
        if (WinPath.Segments(root).Any(WinPath.LooksLikeShortName)) return "Short (8.3) folder names aren't allowed in cleanup paths";
        var literal = pattern.IndexOfAny(['*', '?']) < 0;
        if (IsBroadRoot(root) && (recursive || !literal)) return "Too broad for a recursive or wildcard rule";
        return null;
    }

    /// <summary>Why this file may not be deleted, or null when it may.</summary>
    public string? FileRefusal(string file)
    {
        if (IsUnc(file)) return "On a network or admin share";
        if (WinPath.IsRoot(file)) return "A drive root";
        if (ProtectedReason(file) is { } why) return why;
        if (IsHardRoot(file)) return "A profile or system root";
        if (WinPath.Parent(file) is { } parent && IsHardRoot(parent)) return "Sits directly in a drive or profile root";
        return null;
    }

    /// <summary>Whether an emptied folder may be removed.</summary>
    public bool CanRemoveDirectory(string dir) => !IsUnc(dir) && !IsHardRoot(dir) && !IsBroadRoot(dir) && ProtectedReason(dir) is null;
}
