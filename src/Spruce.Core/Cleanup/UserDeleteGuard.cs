using Spruce.Core.Abstractions;
using Spruce.Core.IO;

namespace Spruce.Core.Cleanup;

/// <summary>
/// The check before anything the user picked by hand (Space Lens, My Clutter, app leftovers) goes to the Recycle Bin.
/// <see cref="PathGuard"/> guards automatic cleanup and refuses everything under Documents and the other personal
/// folders; this one lets the user remove files and folders inside those, but never a folder Windows, an installed
/// program or the account itself depends on. Built from the machine's environment (through <see cref="IFileSystem"/>),
/// plus Known Folder paths the caller reads from the shell (they can be redirected anywhere).
///
/// Refused:
///  • drive roots, network shares, paths that don't normalize;
///  • %SystemRoot% and everything below it;
///  • Program Files, Program Files (x86) and ProgramData, and everything below them (app folders go through the
///    uninstaller, and their contents belong to the app);
///  • the Users folder, every profile folder, AppData and its Local, LocalLow and Roaming folders;
///  • every Known Folder root (Desktop, Documents, Downloads, Pictures, Music, Videos, OneDrive and the rest of
///    <see cref="PathGuard.ProtectedProfileFolders"/>), in every profile and wherever the shell says they are;
///  • the key, password and mail stores (<see cref="PathGuard.ProtectedProfileSubtrees"/>) and everything below them;
///  • Clean My Windows' own install and data folders and everything below them;
///  • System Volume Information, $Recycle.Bin, pagefile.sys, hiberfil.sys, swapfile.sys and the registry hives
///    (NTUSER.*, UsrClass.*) anywhere;
///  • any folder that contains one of the above.
/// Files and folders inside Documents, Downloads and the like stay allowed.
/// </summary>
public sealed class UserDeleteGuard
{
    /// <summary>Folder names Windows keeps system data in, refused at any depth.</summary>
    public static readonly IReadOnlyList<string> SystemFolderNames = ["System Volume Information", "$Recycle.Bin", "RECYCLER"];

    /// <summary>File names Windows uses for paging, hibernation and swap, refused anywhere.</summary>
    public static readonly IReadOnlyList<string> SystemFileNames = ["pagefile.sys", "hiberfil.sys", "swapfile.sys"];

    private static readonly string[] AppDataRoots = ["AppData", @"AppData\Local", @"AppData\LocalLow", @"AppData\Roaming"];

    private enum Kind { Windows, Programs, UsersRoot, Profile, AppData, KnownFolder, Keys, Own }

    // Refused at and below.
    private readonly List<(string Path, Kind Kind)> _trees = [];
    // Refused exactly (what's inside is the user's).
    private readonly List<(string Path, Kind Kind)> _exact = [];
    private readonly List<string> _profilesRoots = [];

    /// <param name="fs">Environment variables and the machine's profile list.</param>
    /// <param name="knownFolders">Known Folder paths from the shell (Desktop, Documents, Downloads, OneDrive and so
    /// on), which may be redirected away from the profile. Paths that don't normalize are ignored.</param>
    /// <param name="ownFolders">Clean My Windows' install and data folders.</param>
    public UserDeleteGuard(IFileSystem fs, IEnumerable<string>? knownFolders = null, IEnumerable<string>? ownFolders = null)
    {
        string? Env(string name)
        {
            var v = fs.ExpandEnvironment($"%{name}%");
            return string.IsNullOrEmpty(v) || v.Contains('%') ? null : WinPath.Normalize(v);
        }
        void Add(List<(string, Kind)> list, string? p, Kind kind)
        {
            if (p is not null && !WinPath.IsRoot(p) && !list.Any(e => WinPath.AreSame(e.Item1, p))) list.Add((p, kind));
        }

        Add(_trees, Env("WINDIR"), Kind.Windows);
        Add(_trees, Env("SystemRoot"), Kind.Windows);
        foreach (var name in new[] { "ProgramFiles", "ProgramFiles(x86)", "ProgramW6432", "ProgramData" })
            Add(_trees, Env(name), Kind.Programs);

        // The Users folder(s) and every profile, as PathGuard finds them (moved profiles included).
        var pathGuard = new PathGuard(fs);
        foreach (var r in pathGuard.ProfilesRoots)
        {
            _profilesRoots.Add(r);
            Add(_exact, r, Kind.UsersRoot);
        }
        var profiles = new List<string>();
        foreach (var p in fs.ProfileFolders().Append(fs.ExpandEnvironment("%USERPROFILE%")).Append(fs.ExpandEnvironment("%PUBLIC%")))
            if (!p.Contains('%') && WinPath.Normalize(p) is { } n && !WinPath.IsRoot(n) && !profiles.Contains(n, WinPath.Comparer)) profiles.Add(n);
        foreach (var p in profiles)
        {
            Add(_exact, p, Kind.Profile);
            foreach (var a in AppDataRoots) Add(_exact, WinPath.Combine(p, a), Kind.AppData);
            foreach (var k in PathGuard.ProtectedProfileFolders) Add(_exact, WinPath.Combine(p, k), Kind.KnownFolder);
            foreach (var s in PathGuard.ProtectedProfileSubtrees) Add(_trees, WinPath.Combine(p, s), Kind.Keys);
        }
        Add(_exact, Env("APPDATA"), Kind.AppData);
        Add(_exact, Env("LOCALAPPDATA"), Kind.AppData);
        foreach (var name in new[] { "OneDrive", "OneDriveConsumer", "OneDriveCommercial" }) Add(_exact, Env(name), Kind.KnownFolder);
        foreach (var k in knownFolders ?? []) Add(_exact, WinPath.Normalize(k), Kind.KnownFolder);

        if (Env("LOCALAPPDATA") is { } local) Add(_trees, WinPath.Combine(local, ProductNames.DataFolderName), Kind.Own);
        foreach (var o in ownFolders ?? []) Add(_trees, WinPath.Normalize(o), Kind.Own);
    }

    /// <summary>Why the user may not send <paramref name="path"/> to the Recycle Bin, as a plain sentence, or null when
    /// they may.</summary>
    public string? Refusal(string? path)
    {
        if (path is null || !WinPath.TryNormalize(path, out var p)) return "It isn't a plain path on this PC.";
        if (p.StartsWith(@"\\", StringComparison.Ordinal)) return "It is on a network share.";
        if (WinPath.IsRoot(p)) return "It is a whole drive.";

        var segments = WinPath.Segments(p);
        if (segments.Any(s => SystemFolderNames.Contains(s, StringComparer.OrdinalIgnoreCase)))
            return "Windows keeps system data there.";
        if (SystemFileNames.Contains(WinPath.FileName(p), StringComparer.OrdinalIgnoreCase))
            return "Windows uses this file for memory or hibernation.";
        var name = WinPath.FileName(p);
        if (name.StartsWith("NTUSER.", StringComparison.OrdinalIgnoreCase) || name.StartsWith("UsrClass.", StringComparison.OrdinalIgnoreCase))
            return "Windows keeps an account's settings in it.";

        foreach (var (t, kind) in _trees)
            if (WinPath.IsSameOrUnder(p, t)) return Reason(kind, t, WinPath.AreSame(p, t));
        foreach (var (e, kind) in _exact)
            if (WinPath.AreSame(p, e)) return Reason(kind, e, true);

        // Any account under a Users folder, listed in ProfileList or not: the profile, its AppData roots and its
        // Known Folders (OneDrive - Contoso included).
        foreach (var r in _profilesRoots)
        {
            if (!WinPath.IsStrictlyUnder(p, r)) continue;
            var rel = WinPath.RelativeSegments(p, r);
            if (rel.Length == 1) return Reason(Kind.Profile, p, true);
            var inside = string.Join('\\', rel.Skip(1));
            if (AppDataRoots.Contains(inside, StringComparer.OrdinalIgnoreCase)) return Reason(Kind.AppData, p, true);
            if (rel.Length == 2 && (PathGuard.ProtectedProfileFolders.Contains(rel[1], StringComparer.OrdinalIgnoreCase)
                                    || rel[1].StartsWith("OneDrive", StringComparison.OrdinalIgnoreCase)))
                return Reason(Kind.KnownFolder, p, true);
            foreach (var sub in PathGuard.ProtectedProfileSubtrees)
                if (inside.Equals(sub, StringComparison.OrdinalIgnoreCase) || inside.StartsWith(sub + "\\", StringComparison.OrdinalIgnoreCase))
                    return Reason(Kind.Keys, p, true);
        }

        // A folder that holds one of them.
        foreach (var (q, _) in _trees.Concat(_exact))
            if (WinPath.IsStrictlyUnder(q, p)) return $"It contains a folder that has to stay ({q}).";
        return null;
    }

    private static string Reason(Kind kind, string path, bool exact) => kind switch
    {
        Kind.Windows => "Windows needs it.",
        Kind.Programs when exact => "Installed programs live there.",
        Kind.Programs => "It belongs to an installed program. Remove the program from Applications instead.",
        Kind.UsersRoot => "It holds every account's files.",
        Kind.Profile => "It is an account's home folder.",
        Kind.AppData => "Apps keep their settings there.",
        Kind.KnownFolder => $"It is one of your main folders ({WinPath.FileName(path)}). Files inside it can be removed.",
        Kind.Keys => "It holds keys, saved passwords or mail.",
        _ => "Clean My Windows keeps its own files there.",
    };
}
