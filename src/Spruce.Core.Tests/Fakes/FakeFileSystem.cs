using System.Text.RegularExpressions;
using Spruce.Core.Abstractions;
using Spruce.Core.IO;

namespace Spruce.Core.Tests.Fakes;

/// <summary>
/// In-memory Windows file system: backslash paths, case-insensitive, environment variables, directory globs,
/// reparse points (links are never descended into, as the IFileSystem contract says), locked files and a holding
/// folder. Also serves file bytes (IFileReader) and answers reparse questions (IReparsePointProbe). Thread-safe.
/// </summary>
public sealed class FakeFileSystem : IFileSystem, IFileReader, IReparsePointProbe, IFileIdProbe
{
    /// <summary>File ids by path (IFileIdProbe): give two paths the same id to make them hard links to one file.
    /// A path with none has no identity (null), as on a file system that can't say.</summary>
    public Dictionary<string, UInt128> FileIds { get; } = new(WinPath.Comparer);

    public FileIdentity? IdentityOf(string path)
    {
        lock (_gate) return WinPath.TryNormalize(path, out var n) && FileIds.TryGetValue(n, out var id) ? new FileIdentity(1, id) : null;
    }

    /// <summary>What ProfileList would say (every account's profile folder).</summary>
    public List<string> Profiles { get; } = [];

    public IReadOnlyList<string> ProfileFolders() => Profiles;

    public sealed class FakeFile
    {
        public required string Path { get; init; }
        public long Size { get; set; }
        public DateTimeOffset Write { get; set; }
        public DateTimeOffset Access { get; set; }
        public DateTimeOffset? Created { get; set; }
        public byte[]? Content { get; set; }
    }

    private readonly Lock _gate = new();
    private readonly Dictionary<string, FakeFile> _files = new(WinPath.Comparer);
    private readonly HashSet<string> _dirs = new(WinPath.Comparer);
    private readonly HashSet<string> _links = new(WinPath.Comparer);
    public Dictionary<string, string> Env { get; } = new(StringComparer.OrdinalIgnoreCase);
    public HashSet<string> Locked { get; } = new(WinPath.Comparer);
    public List<string> Deleted { get; } = [];
    public List<string> DeletedDirectories { get; } = [];
    public DateTimeOffset DefaultTime { get; set; } = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
    /// <summary>Called (outside the lock) after each successful file delete or move: lets a test change the tree mid-clean.</summary>
    public Action<string>? AfterRemove { get; set; }

    public FakeFileSystem()
    {
        Env["WINDIR"] = @"C:\Windows";
        Env["SystemRoot"] = @"C:\Windows";
        Env["SystemDrive"] = "C:";
        Env["USERPROFILE"] = @"C:\Users\bob";
        Env["APPDATA"] = @"C:\Users\bob\AppData\Roaming";
        Env["LOCALAPPDATA"] = @"C:\Users\bob\AppData\Local";
        Env["TEMP"] = @"C:\Users\bob\AppData\Local\Temp";
        Env["TMP"] = @"C:\Users\bob\AppData\Local\Temp";
        Env["ProgramFiles"] = @"C:\Program Files";
        Env["ProgramFiles(x86)"] = @"C:\Program Files (x86)";
        Env["ProgramW6432"] = @"C:\Program Files";
        Env["ProgramData"] = @"C:\ProgramData";
        Env["PUBLIC"] = @"C:\Users\Public";
        Env["OneDrive"] = @"C:\Users\bob\OneDrive";
    }

    private static string N(string path) => WinPath.Normalize(path) ?? throw new ArgumentException($"Bad path {path}");

    private void AddDirLocked(string dir)
    {
        for (var d = dir; d is not null; d = WinPath.Parent(d)) _dirs.Add(d);
    }

    public FakeFile AddFile(string path, long size = 1000, DateTimeOffset? write = null, DateTimeOffset? access = null, byte[]? content = null,
        DateTimeOffset? created = null)
    {
        var n = N(path);
        var f = new FakeFile { Path = n, Size = content?.Length ?? size, Write = write ?? DefaultTime, Access = access ?? write ?? DefaultTime, Content = content, Created = created };
        lock (_gate)
        {
            _files[n] = f;
            AddDirLocked(WinPath.Parent(n)!);
        }
        return f;
    }

    public void AddDirectory(string path) { lock (_gate) AddDirLocked(N(path)); }

    /// <summary>Marks a directory or file as a reparse point (symlink / junction).</summary>
    public void MakeLink(string path)
    {
        var n = N(path);
        lock (_gate)
        {
            _links.Add(n);
            if (!_files.ContainsKey(n)) AddDirLocked(n);
        }
    }

    public IReadOnlyList<string> AllFiles() { lock (_gate) return _files.Keys.OrderBy(k => k, StringComparer.OrdinalIgnoreCase).ToList(); }
    public bool HasDirectory(string path) { lock (_gate) return _dirs.Contains(N(path)); }

    // ── IFileSystem ──

    public string ExpandEnvironment(string path) =>
        Regex.Replace(path, "%([^%]+)%", m => Env.TryGetValue(m.Groups[1].Value, out var v) ? v : m.Value);

    public bool DirectoryExists(string path)
    {
        if (!WinPath.TryNormalize(path, out var n)) return false;
        lock (_gate) return _dirs.Contains(n);
    }

    public bool FileExists(string path)
    {
        if (!WinPath.TryNormalize(path, out var n)) return false;
        lock (_gate) return _files.ContainsKey(n);
    }

    public IEnumerable<FileEntry> EnumerateFiles(string root, string pattern, bool recursive)
    {
        if (!WinPath.TryNormalize(ExpandEnvironment(root), out var r)) return [];
        var rx = GlobRegex(pattern);
        lock (_gate)
        {
            return _files.Values.Where(f =>
                {
                    if (!WinPath.IsStrictlyUnder(f.Path, r)) return false;
                    if (!recursive && !WinPath.AreSame(WinPath.Parent(f.Path)!, r)) return false;
                    if (!rx.IsMatch(WinPath.FileName(f.Path))) return false;
                    if (_links.Contains(f.Path)) return false;
                    // Never descend into a link below the root.
                    for (var d = WinPath.Parent(f.Path); d is not null && !WinPath.AreSame(d, r); d = WinPath.Parent(d))
                        if (_links.Contains(d)) return false;
                    return true;
                })
                .OrderBy(f => f.Path, StringComparer.OrdinalIgnoreCase)
                .Select(f => new FileEntry(f.Path, f.Size, f.Write, f.Access, false, f.Created))
                .ToList();
        }
    }

    public IEnumerable<string> ExpandDirectoryGlob(string pathWithWildcards)
    {
        var p = ExpandEnvironment(pathWithWildcards).Replace('/', '\\');
        var parts = p.Split('\\');
        if (parts.Length == 0 || parts[0].Length != 2 || parts[0][1] != ':') return [];
        var current = new List<string> { parts[0].ToUpperInvariant() + "\\" };
        lock (_gate)
        {
            foreach (var seg in parts.Skip(1).Where(s => s.Length > 0))
            {
                var next = new List<string>();
                if (seg.IndexOfAny(['*', '?']) >= 0)
                {
                    var rx = GlobRegex(seg);
                    foreach (var c in current)
                        next.AddRange(_dirs.Where(d => WinPath.Parent(d) is { } par && WinPath.AreSame(par, c) && rx.IsMatch(WinPath.FileName(d))));
                }
                else
                    foreach (var c in current) next.Add(WinPath.Combine(c, seg));
                current = next;
            }
            return current.Where(_dirs.Contains).OrderBy(x => x, StringComparer.OrdinalIgnoreCase).ToList();
        }
    }

    public FileEntry? GetFileEntry(string path)
    {
        if (!WinPath.TryNormalize(path, out var n)) return null;
        lock (_gate)
            return _files.TryGetValue(n, out var f) ? new FileEntry(f.Path, f.Size, f.Write, f.Access, false, f.Created) : null;
    }

    public bool TryDeleteFile(string path)
    {
        if (!WinPath.TryNormalize(path, out var n)) return false;
        lock (_gate)
        {
            if (Locked.Contains(n) || ThroughLinkLocked(n) || !_files.Remove(n)) return false;
            Deleted.Add(n);
        }
        AfterRemove?.Invoke(n);
        return true;
    }

    public bool TryDeleteEmptyDirectory(string path)
    {
        if (!WinPath.TryNormalize(path, out var n)) return false;
        lock (_gate)
        {
            if (!_dirs.Contains(n)) return false;
            if (_files.Keys.Any(f => WinPath.IsStrictlyUnder(f, n)) || _dirs.Any(d => WinPath.IsStrictlyUnder(d, n))) return false;
            _dirs.Remove(n);
            _links.Remove(n);
            DeletedDirectories.Add(n);
            return true;
        }
    }

    public bool TryMoveToHolding(string path, string holdingRoot, out string? heldPath)
    {
        heldPath = null;
        if (!WinPath.TryNormalize(path, out var n) || !WinPath.TryNormalize(holdingRoot, out var h)) return false;
        lock (_gate)
        {
            if (Locked.Contains(n) || ThroughLinkLocked(n) || !_files.Remove(n, out var f)) return false;
            var dest = WinPath.Combine(WinPath.Combine(h, Guid.NewGuid().ToString("N")[..8]), WinPath.FileName(n));
            _files[dest] = new FakeFile { Path = dest, Size = f.Size, Write = f.Write, Access = f.Access, Content = f.Content, Created = f.Created };
            AddDirLocked(WinPath.Parent(dest)!);
            heldPath = dest;
        }
        AfterRemove?.Invoke(n);
        return true;
    }

    /// <summary>The IFileSystem contract for deletes and moves: never through a link swapped into the path after the
    /// caller's checks. WinFileSystem keeps it by opening the file and checking its final path (SafeFileOps); here the
    /// file or any folder above it being a link refuses the same way.</summary>
    private bool ThroughLinkLocked(string n)
    {
        for (var cur = n; cur is not null && !WinPath.IsRoot(cur); cur = WinPath.Parent(cur))
            if (_links.Contains(cur)) return true;
        return false;
    }

    // ── IFileReader / IReparsePointProbe ──

    public Stream? OpenRead(string path)
    {
        if (!WinPath.TryNormalize(path, out var n)) return null;
        lock (_gate)
        {
            if (!_files.TryGetValue(n, out var f) || Locked.Contains(n)) return null;
            return new MemoryStream(f.Content ?? new byte[f.Size], writable: false);
        }
    }

    public bool IsReparsePoint(string path)
    {
        if (!WinPath.TryNormalize(path, out var n)) return true;
        lock (_gate) return _links.Contains(n);
    }

    private static Regex GlobRegex(string pattern) =>
        new("^" + Regex.Escape(pattern).Replace(@"\*", ".*").Replace(@"\?", ".") + "$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
}
