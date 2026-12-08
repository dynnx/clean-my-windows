using System.IO.Enumeration;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;
using Spruce.Core.Abstractions;
using Spruce.Core.IO;
using Spruce.Core.SpaceLens;

namespace Spruce.Windows;

/// <summary>
/// File walking and deletion. Enumeration never follows reparse points (junctions, symlinks, OneDrive placeholders),
/// includes hidden and system files (temp folders are full of them), and silently skips anything it cannot read.
/// Also Space Lens' source (allocated sizes and file ids from the directory listing; WinDirectoryReader) and file
/// identities for collapsing hard links in Duplicates.
/// </summary>
[SupportedOSPlatform("windows10.0.19041.0")]
public sealed class WinFileSystem : IFileSystem, ISpaceLensSource, IFileIdProbe
{
    public IEnumerable<LensFile> Walk(string root, CancellationToken ct) => WinDirectoryReader.Walk(Path.GetFullPath(ExpandEnvironment(root)), ct);

    public FileIdentity? IdentityOf(string path)
    {
        try { return WinDirectoryReader.IdentityOf(Path.GetFullPath(Literal(path))); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { return null; }
    }

    public string ExpandEnvironment(string path) => Environment.ExpandEnvironmentVariables(path ?? "");

    /// <summary>Paths of files that were found on disk (scan results) are used exactly as they are: never expanded. A user
    /// can name a file "x\%USERNAME%\f" in Windows\Temp; expanding it would make the cleaner act on a different path
    /// (possibly a junction) from the one every check looked at. Only catalogue roots are expanded, once, at scan time.</summary>
    private static string Literal(string path) => path ?? "";

    /// <summary>Profile folders of real accounts (SIDs S-1-5-21-…) from HKLM\SOFTWARE\Microsoft\Windows NT\CurrentVersion\ProfileList.
    /// Service profiles (systemprofile, LocalService, NetworkService) are left out: they live under %WINDIR%, which has its own rules.</summary>
    public IReadOnlyList<string> ProfileFolders()
    {
        var list = new List<string>();
        try
        {
            using var key = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion\ProfileList");
            if (key is null) return list;
            foreach (var sid in key.GetSubKeyNames())
            {
                if (!sid.StartsWith("S-1-5-21-", StringComparison.OrdinalIgnoreCase)) continue;
                using var sub = key.OpenSubKey(sid);
                if (sub?.GetValue("ProfileImagePath") is string path && !string.IsNullOrWhiteSpace(path))
                    list.Add(Environment.ExpandEnvironmentVariables(path));
            }
        }
        catch (Exception e) when (e is System.Security.SecurityException or UnauthorizedAccessException or IOException) { }
        return list;
    }

    public bool DirectoryExists(string path) => Directory.Exists(ExpandEnvironment(path));

    public bool FileExists(string path) => File.Exists(ExpandEnvironment(path));

    public IEnumerable<FileEntry> EnumerateFiles(string root, string pattern, bool recursive)
    {
        root = ExpandEnvironment(root);
        if (!Directory.Exists(root)) return [];
        var expr = FileSystemName.TranslateWin32Expression(string.IsNullOrEmpty(pattern) ? "*" : pattern);
        var options = Options(recursive);
        return Safe(() => new FileSystemEnumerable<FileEntry>(root,
            (ref FileSystemEntry e) => new FileEntry(e.ToFullPath(), e.Length, e.LastWriteTimeUtc, e.LastAccessTimeUtc, false, e.CreationTimeUtc),
            options)
        {
            ShouldIncludePredicate = (ref FileSystemEntry e) => !e.IsDirectory && FileSystemName.MatchesWin32Expression(expr, e.FileName, ignoreCase: true),
            ShouldRecursePredicate = (ref FileSystemEntry e) => (e.Attributes & FileAttributes.ReparsePoint) == 0,
        });
    }

    public IEnumerable<string> ExpandDirectoryGlob(string pathWithWildcards)
    {
        var path = ExpandEnvironment(pathWithWildcards).Replace('/', '\\');
        if (!Path.IsPathFullyQualified(path)) return [];
        var root = Path.GetPathRoot(path);
        if (string.IsNullOrEmpty(root)) return [];
        var segments = path[root.Length..].Split('\\', StringSplitOptions.RemoveEmptyEntries);
        if (segments.Any(s => s is "." or "..")) return []; // no walking up out of a catalog path

        IEnumerable<string> current = Directory.Exists(root) ? [root] : [];
        foreach (var seg in segments)
        {
            var s = seg;
            if (s.IndexOfAny(['*', '?']) >= 0)
            {
                var expr = FileSystemName.TranslateWin32Expression(s);
                current = current.SelectMany(dir => Safe(() => new FileSystemEnumerable<string>(dir,
                    (ref FileSystemEntry e) => e.ToFullPath(), Options(recursive: false))
                {
                    ShouldIncludePredicate = (ref FileSystemEntry e) => e.IsDirectory && FileSystemName.MatchesWin32Expression(expr, e.FileName, ignoreCase: true),
                })).ToList();
            }
            else
            {
                current = current.Select(dir => Path.Combine(dir, s)).Where(Directory.Exists).ToList();
            }
        }
        return current.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    public FileEntry? GetFileEntry(string path)
    {
        try
        {
            var info = new FileInfo(Path.GetFullPath(Literal(path)));
            if (!info.Exists || (info.Attributes & (FileAttributes.ReparsePoint | FileAttributes.Directory)) != 0) return null;
            return new FileEntry(info.FullName, info.Length, new DateTimeOffset(info.LastWriteTimeUtc), new DateTimeOffset(info.LastAccessTimeUtc),
                false, new DateTimeOffset(info.CreationTimeUtc));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException
                                       or System.Security.SecurityException)
        {
            return null;
        }
    }

    /// <summary>Deletes by handle after verifying the opened object's final path is this path (see SafeFileOps).</summary>
    public bool TryDeleteFile(string path)
    {
        try { return SafeFileOps.TryDeleteFile(Path.GetFullPath(Literal(path))); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException
                                       or System.Security.SecurityException)
        {
            return false;
        }
    }

    public bool TryDeleteEmptyDirectory(string path)
    {
        try { return SafeFileOps.TryDeleteEmptyDirectory(Path.GetFullPath(Literal(path))); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return false;
        }
    }

    /// <summary>
    /// Moves a file to holdingRoot, keeping its full path underneath:
    /// C:\Users\a\x.tmp → &lt;holdingRoot&gt;\C\Users\a\x.tmp; \\srv\share\x → &lt;holdingRoot&gt;\UNC\srv\share\x.
    /// The caller passes the run's folder, e.g. %ProgramData%\Clean My Windows\Holding\&lt;runId&gt;. The holding tree is created
    /// readable only by SYSTEM, Administrators and the current account, so one user's held files are not readable by
    /// other users of the PC (ProgramData's default ACL lets every user read).
    /// Files only: a folder (or a junction, which is a folder) is refused. The cleaner holds files one by one, each
    /// verified by handle; a folder moved as a whole would skip those checks for everything inside it.
    /// </summary>
    public bool TryMoveToHolding(string path, string holdingRoot, out string? heldPath)
    {
        heldPath = null;
        try
        {
            var full = Path.GetFullPath(Literal(path));
            var hold = Path.GetFullPath(ExpandEnvironment(holdingRoot));
            if (Directory.Exists(full) || !File.Exists(full)) return false;
            // Never move the holding area into itself, or a parent of it into it.
            if (IsSameOrUnder(full, hold) || IsSameOrUnder(hold, full)) return false;

            var dest = Path.Combine(hold, RelativeForHolding(full));
            dest = Unique(dest);
            EnsureHoldingRoot(hold);
            Directory.CreateDirectory(Path.GetDirectoryName(dest)!);

            if (!SafeFileOps.TryMoveFile(full, dest))
            {
                // Verified by handle, then renamed (or copied and deleted) through that handle: a folder swapped for a
                // junction after the cleaner's checks is refused here.
                return false;
            }
            heldPath = dest;
            return true;
        }
        catch (IOException) { return false; }
        catch (UnauthorizedAccessException) { return false; }
        catch (ArgumentException) { return false; }
        catch (NotSupportedException) { return false; }
    }

    // ---------- helpers ----------

    internal static string RelativeForHolding(string fullPath)
    {
        var root = Path.GetPathRoot(fullPath) ?? throw new ArgumentException("Path has no root.", nameof(fullPath));
        string prefix;
        if (root.StartsWith(@"\\", StringComparison.Ordinal))
        {
            // \\?\C:\... or \\server\share\
            var r = root.TrimStart('\\').TrimEnd('\\');
            if (r.StartsWith(@"?\", StringComparison.Ordinal) || r.StartsWith(@".\", StringComparison.Ordinal)) r = r[2..];
            prefix = r.Length >= 2 && r[1] == ':' ? r[..1] : Path.Combine("UNC", r.Replace(@"UNC\", "", StringComparison.OrdinalIgnoreCase));
        }
        else
        {
            prefix = root.TrimEnd('\\').TrimEnd(':');
        }
        return Path.Combine(prefix, fullPath[root.Length..].TrimStart('\\'));
    }

    private static string Unique(string dest)
    {
        if (!File.Exists(dest) && !Directory.Exists(dest)) return dest;
        var dir = Path.GetDirectoryName(dest)!;
        var name = Path.GetFileNameWithoutExtension(dest);
        var ext = Path.GetExtension(dest);
        for (var i = 2; i < 10_000; i++)
        {
            var candidate = Path.Combine(dir, $"{name} ({i}){ext}");
            if (!File.Exists(candidate) && !Directory.Exists(candidate)) return candidate;
        }
        throw new IOException("No free name in the holding folder.");
    }

    private static void EnsureHoldingRoot(string hold)
    {
        if (Directory.Exists(hold)) return;
        var parent = Path.GetDirectoryName(hold);
        // Parents (%ProgramData%\Clean My Windows\Holding) keep normal inheritance; only the run folder itself is locked down.
        if (!string.IsNullOrEmpty(parent)) Directory.CreateDirectory(parent);
        var security = new DirectorySecurity();
        security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        const InheritanceFlags inherit = InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit;
        foreach (var sid in new[]
                 {
                     new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null),
                     new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null),
                     WindowsIdentity.GetCurrent().User,
                 })
        {
            if (sid is null) continue;
            security.AddAccessRule(new FileSystemAccessRule(sid, FileSystemRights.FullControl, inherit, PropagationFlags.None, AccessControlType.Allow));
        }
        try { new DirectoryInfo(hold).Create(security); }
        catch (UnauthorizedAccessException) { Directory.CreateDirectory(hold); } // cannot set ACL here: plain folder
    }

    private static bool IsSameOrUnder(string path, string root)
    {
        var p = path.TrimEnd('\\') + "\\";
        var r = root.TrimEnd('\\') + "\\";
        return p.StartsWith(r, StringComparison.OrdinalIgnoreCase);
    }

    private static EnumerationOptions Options(bool recursive) => new()
    {
        IgnoreInaccessible = true,
        AttributesToSkip = FileAttributes.ReparsePoint, // include Hidden and System (temp files often are)
        RecurseSubdirectories = recursive,
        ReturnSpecialDirectories = false,
        MatchType = MatchType.Win32,
    };

    /// <summary>Iterates without ever throwing: a folder that vanishes or turns unreadable mid-walk ends that walk.</summary>
    private static IEnumerable<T> Safe<T>(Func<IEnumerable<T>> create)
    {
        IEnumerator<T> e;
        try { e = create().GetEnumerator(); }
        catch (IOException) { yield break; }
        catch (UnauthorizedAccessException) { yield break; }
        catch (System.Security.SecurityException) { yield break; }
        using (e)
        {
            while (true)
            {
                T current;
                try
                {
                    if (!e.MoveNext()) yield break;
                    current = e.Current;
                }
                catch (IOException) { yield break; }
                catch (UnauthorizedAccessException) { yield break; }
                catch (System.Security.SecurityException) { yield break; }
                yield return current;
            }
        }
    }
}
