using Spruce.Core.Abstractions;

namespace Spruce.Core.Clutter;

public sealed record DownloadsCategory(FileKind Kind, int Count, long SizeBytes);

public sealed record DownloadsReport(
    string Folder,
    long TotalBytes,
    int FileCount,
    IReadOnlyList<DownloadsCategory> Categories,  // biggest first
    IReadOnlyList<FileEntry> OldFiles,            // not touched in OldAfter (90 days)
    IReadOnlyList<FileEntry> Installers,          // .exe/.msi/... at the top of Downloads, InstallerMinAge old, not a portable app
    IReadOnlyList<FileEntry> Archives)            // .zip/.7z/... : usually already extracted
{
    public long OldBytes => OldFiles.Sum(f => f.SizeBytes);
}

/// <summary>The Downloads folder at a glance. Suggests only; My Clutter moves picks to the Recycle Bin.</summary>
public sealed class DownloadsAnalyzer(IFileSystem fs, TimeProvider? clock = null)
{
    public const string DefaultFolder = @"%USERPROFILE%\Downloads";

    /// <summary>Setup files newer than this may not have been run yet.</summary>
    public static readonly TimeSpan InstallerMinAge = TimeSpan.FromDays(14);

    /// <summary>
    /// Setup files worth suggesting: directly in Downloads (files in subfolders are usually unpacked or portable apps),
    /// at least <see cref="InstallerMinAge"/> old, and not an .exe sitting beside a .dll (a portable app's program).
    /// </summary>
    private static List<FileEntry> PickInstallers(string dir, List<FileEntry> files, DateTimeOffset now)
    {
        if (!Spruce.Core.IO.WinPath.TryNormalize(dir, out var root)) return [];
        var withDll = files.Where(f => Spruce.Core.IO.WinPath.Extension(f.Path).Equals(".dll", StringComparison.OrdinalIgnoreCase))
            .Select(f => Spruce.Core.IO.WinPath.Normalize(f.Path) is { } n ? Spruce.Core.IO.WinPath.Parent(n) : null)
            .Where(p => p is not null).ToHashSet(Spruce.Core.IO.WinPath.Comparer);
        return files.Where(f =>
        {
            if (FileKinds.Of(f.Path) != FileKind.Installer) return false;
            if (Spruce.Core.IO.WinPath.Normalize(f.Path) is not { } n || Spruce.Core.IO.WinPath.Parent(n) is not { } parent) return false;
            if (!Spruce.Core.IO.WinPath.AreSame(parent, root)) return false;
            if (withDll.Contains(parent)) return false;
            var newest = f.NewestUtc;
            return now - newest >= InstallerMinAge;
        }).OrderByDescending(f => f.SizeBytes).ToList();
    }
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;

    public DownloadsReport Analyze(string folder = DefaultFolder, TimeSpan? oldAfter = null, CancellationToken ct = default)
    {
        var dir = fs.ExpandEnvironment(folder);
        var age = oldAfter ?? TimeSpan.FromDays(90);
        var now = _clock.GetUtcNow();
        var files = new List<FileEntry>();
        if (fs.DirectoryExists(dir))
            foreach (var f in fs.EnumerateFiles(dir, "*", recursive: true))
            {
                ct.ThrowIfCancellationRequested();
                if (!f.IsDirectory) files.Add(f);
            }

        DateTimeOffset LastUsed(FileEntry f) => f.LastAccessUtc > f.LastWriteUtc ? f.LastAccessUtc : f.LastWriteUtc;
        var cats = files.GroupBy(f => FileKinds.Of(f.Path))
            .Select(g => new DownloadsCategory(g.Key, g.Count(), g.Sum(f => f.SizeBytes)))
            .OrderByDescending(c => c.SizeBytes).ToList();
        return new DownloadsReport(dir, files.Sum(f => f.SizeBytes), files.Count, cats,
            files.Where(f => now - LastUsed(f) >= age).OrderByDescending(f => f.SizeBytes).ToList(),
            PickInstallers(dir, files, now),
            files.Where(f => FileKinds.Of(f.Path) == FileKind.Archive).OrderByDescending(f => f.SizeBytes).ToList());
    }
}
