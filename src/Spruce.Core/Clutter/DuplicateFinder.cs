using System.IO.Hashing;
using Spruce.Core.Abstractions;
using Spruce.Core.IO;

namespace Spruce.Core.Clutter;

public sealed record DuplicateGroup(ulong Hash, long FileSize, IReadOnlyList<FileEntry> Files, string KeepPath)
{
    /// <summary>Bytes freed by removing every copy except the suggested one.</summary>
    public long WastedBytes => FileSize * (Files.Count - 1);
    public IEnumerable<FileEntry> SuggestedForRemoval => Files.Where(f => !WinPath.AreSame(f.Path, KeepPath));
}

public sealed record DuplicateReport(IReadOnlyList<DuplicateGroup> Groups)
{
    public long WastedBytes => Groups.Sum(g => g.WastedBytes);
    public int ExtraCopies => Groups.Sum(g => g.Files.Count - 1);
}

/// <summary>
/// Exact duplicates in four passes, so most files are never fully read:
/// size → XxHash3 of the first and last 64 KB → XxHash3 of the whole file → a byte-by-byte compare, so a hash
/// collision can never offer a different file for removal. Hard links (several names for one file, same file
/// identity) are collapsed to one entry before any of that: removing a name frees nothing, so they aren't duplicates.
/// File identities come from the file system or the reader when either is an <see cref="IFileIdProbe"/>.
/// Each group suggests keeping a copy outside Downloads and Temp folders, newest first (latest write time).
/// Files inside project folders (a source checkout with .git, node_modules, build output, virtual environments) are
/// left out: identical files there are on purpose, and removing one breaks the project.
/// </summary>
public sealed class DuplicateFinder(IFileSystem fs, IFileReader reader)
{
    public const int EdgeBytes = 64 * 1024;

    /// <summary>Folder names whose contents are never offered as duplicates.</summary>
    public static readonly IReadOnlySet<string> ProjectFolderNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        ".git", ".svn", ".hg", "node_modules", "bower_components", ".venv", "venv", "site-packages", "__pycache__",
        ".gradle", ".idea", ".vs", "packages", "vendor", "target", "bin", "obj", "build", "dist",
    };

    /// <summary>Markers that make a folder (and everything under it) a project.</summary>
    public static readonly IReadOnlyList<string> ProjectMarkers = [".git", ".svn", ".hg"];

    /// <summary>True when the copy sits in Downloads or a Temp folder: the one to remove when another copy exists.</summary>
    public static bool IsTransientCopy(string path) =>
        path.Split('\\').Any(s => s.Equals("Downloads", StringComparison.OrdinalIgnoreCase)
                                  || s.Equals("Temp", StringComparison.OrdinalIgnoreCase) || s.Equals("Tmp", StringComparison.OrdinalIgnoreCase));

    private readonly Dictionary<string, bool> _projectDirs = new(WinPath.Comparer);

    private bool InProject(string file, string root)
    {
        if (!WinPath.TryNormalize(file, out var n) || !WinPath.TryNormalize(root, out var r)) return false;
        for (var d = WinPath.Parent(n); d is not null && WinPath.IsSameOrUnder(d, r); d = WinPath.Parent(d))
        {
            if (ProjectFolderNames.Contains(WinPath.FileName(d))) return true;
            if (!_projectDirs.TryGetValue(d, out var isProject))
                _projectDirs[d] = isProject = ProjectMarkers.Any(m => fs.DirectoryExists(WinPath.Combine(d, m)) || fs.FileExists(WinPath.Combine(d, m)));
            if (isProject) return true;
        }
        return false;
    }

    public DuplicateReport Find(IEnumerable<string> roots, long minSizeBytes = 1, IProgress<string>? progress = null, CancellationToken ct = default)
    {
        var all = new Dictionary<string, FileEntry>(WinPath.Comparer);
        foreach (var root in roots)
        {
            var r = fs.ExpandEnvironment(root);
            if (!fs.DirectoryExists(r)) continue;
            foreach (var f in fs.EnumerateFiles(r, "*", recursive: true))
            {
                ct.ThrowIfCancellationRequested();
                if (!f.IsDirectory && f.SizeBytes >= Math.Max(1, minSizeBytes) && !InProject(f.Path, r)) all.TryAdd(f.Path, f);
            }
        }

        var ids = fs as IFileIdProbe ?? reader as IFileIdProbe;
        var groups = new List<DuplicateGroup>();
        foreach (var bySize in all.Values.GroupBy(f => f.SizeBytes).Where(g => g.Count() > 1))
        {
            var size = bySize.Key;
            var candidates = CollapseHardLinks(bySize.OrderBy(f => f.Path, StringComparer.OrdinalIgnoreCase), ids, ct);
            if (candidates.Count < 2) continue;
            // Files up to 128 KB are fully covered by the edge hash, so it is already the full hash.
            var edgeIsFull = size <= 2L * EdgeBytes;
            foreach (var byEdge in GroupByHash(candidates, EdgeHash, progress, ct))
            {
                var hashed = edgeIsFull ? [byEdge] : GroupByHash(byEdge.Files, FullHash, progress, ct);
                foreach (var g in hashed.SelectMany(h => ConfirmBytes(h, ct)))
                {
                    var keep = g.Files.OrderBy(f => IsTransientCopy(f.Path) ? 1 : 0).ThenByDescending(f => f.LastWriteUtc)
                        .ThenBy(f => f.Path, StringComparer.OrdinalIgnoreCase).First();
                    groups.Add(new DuplicateGroup(g.Hash, size, g.Files.OrderBy(f => f.Path, StringComparer.OrdinalIgnoreCase).ToList(), keep.Path));
                }
            }
        }
        return new DuplicateReport(groups.OrderByDescending(g => g.WastedBytes).ToList());
    }

    private sealed record HashGroup(ulong Hash, List<FileEntry> Files);

    /// <summary>One entry per file: names that share a file identity are hard links to one file. The first name (by
    /// path) stands for it. Without an identity probe every name is its own file.</summary>
    private static List<FileEntry> CollapseHardLinks(IEnumerable<FileEntry> files, IFileIdProbe? ids, CancellationToken ct)
    {
        if (ids is null) return files.ToList();
        var seen = new HashSet<FileIdentity>();
        var kept = new List<FileEntry>();
        foreach (var f in files)
        {
            ct.ThrowIfCancellationRequested();
            if (ids.IdentityOf(f.Path) is { } id && !seen.Add(id)) continue;
            kept.Add(f);
        }
        return kept;
    }

    /// <summary>Splits a same-hash group into sets of files whose bytes really are equal (each compared with its set's
    /// first file), keeping only sets of two or more. A file that can't be read now is left out.</summary>
    private IEnumerable<HashGroup> ConfirmBytes(HashGroup group, CancellationToken ct)
    {
        var sets = new List<List<FileEntry>>();
        foreach (var f in group.Files)
        {
            ct.ThrowIfCancellationRequested();
            var placed = false;
            foreach (var set in sets)
            {
                var same = SameBytes(set[0].Path, f.Path, ct);
                if (same is null) { placed = true; break; } // unreadable: leave it out
                if (same == true) { set.Add(f); placed = true; break; }
            }
            if (!placed) sets.Add([f]);
        }
        return sets.Where(s => s.Count > 1).Select(s => new HashGroup(group.Hash, s));
    }

    /// <summary>True when both files hold exactly the same bytes; null when either can't be read.</summary>
    private bool? SameBytes(string a, string b, CancellationToken ct)
    {
        using var sa = reader.OpenRead(a);
        using var sb = reader.OpenRead(b);
        if (sa is null || sb is null) return null;
        var ba = new byte[CompareBuffer];
        var bb = new byte[CompareBuffer];
        while (true)
        {
            ct.ThrowIfCancellationRequested();
            var na = sa.ReadAtLeast(ba, ba.Length, throwOnEndOfStream: false);
            var nb = sb.ReadAtLeast(bb, bb.Length, throwOnEndOfStream: false);
            if (na != nb || !ba.AsSpan(0, na).SequenceEqual(bb.AsSpan(0, nb))) return false;
            if (na < ba.Length) return true;
        }
    }

    private const int CompareBuffer = 256 * 1024;

    private static List<HashGroup> GroupByHash(IReadOnlyList<FileEntry> files, Func<FileEntry, ulong?> hasher, IProgress<string>? progress, CancellationToken ct)
    {
        var map = new Dictionary<ulong, List<FileEntry>>();
        foreach (var f in files)
        {
            ct.ThrowIfCancellationRequested();
            progress?.Report(f.Path);
            if (hasher(f) is not { } h) continue; // unreadable: leave it out rather than guess
            if (!map.TryGetValue(h, out var list)) map[h] = list = [];
            list.Add(f);
        }
        return map.Where(kv => kv.Value.Count > 1).Select(kv => new HashGroup(kv.Key, kv.Value)).ToList();
    }

    private ulong? EdgeHash(FileEntry f)
    {
        using var s = reader.OpenRead(f.Path);
        if (s is null) return null;
        var h = new XxHash3();
        var buf = new byte[EdgeBytes];
        var n = s.ReadAtLeast(buf, buf.Length, throwOnEndOfStream: false);
        h.Append(buf.AsSpan(0, n));
        if (f.SizeBytes > 2L * EdgeBytes && s.CanSeek)
        {
            s.Seek(-EdgeBytes, SeekOrigin.End);
            n = s.ReadAtLeast(buf, buf.Length, throwOnEndOfStream: false);
            h.Append(buf.AsSpan(0, n));
        }
        else if (f.SizeBytes > EdgeBytes)
        {
            n = s.ReadAtLeast(buf, buf.Length, throwOnEndOfStream: false);
            h.Append(buf.AsSpan(0, n));
        }
        return h.GetCurrentHashAsUInt64();
    }

    private ulong? FullHash(FileEntry f)
    {
        using var s = reader.OpenRead(f.Path);
        if (s is null) return null;
        var h = new XxHash3();
        h.Append(s);
        return h.GetCurrentHashAsUInt64();
    }
}
