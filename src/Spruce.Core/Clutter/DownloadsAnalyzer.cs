using Spruce.Core.Abstractions;

namespace Spruce.Core.Clutter;

public sealed record DownloadsCategory(FileKind Kind, int Count, long SizeBytes);

public sealed record DownloadsReport(
    string Folder,
    long TotalBytes,
    int FileCount,
    IReadOnlyList<DownloadsCategory> Categories,  // biggest first
    IReadOnlyList<FileEntry> OldFiles,            // not touched in OldAfter (90 days)
    IReadOnlyList<FileEntry> Installers,          // .exe/.msi/... : usually already installed
    IReadOnlyList<FileEntry> Archives)            // .zip/.7z/... : usually already extracted
{
    public long OldBytes => OldFiles.Sum(f => f.SizeBytes);
}

/// <summary>The Downloads folder at a glance. Suggests only; My Clutter moves picks to the Recycle Bin.</summary>
public sealed class DownloadsAnalyzer(IFileSystem fs, TimeProvider? clock = null)
{
    public const string DefaultFolder = @"%USERPROFILE%\Downloads";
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
            files.Where(f => FileKinds.Of(f.Path) == FileKind.Installer).OrderByDescending(f => f.SizeBytes).ToList(),
            files.Where(f => FileKinds.Of(f.Path) == FileKind.Archive).OrderByDescending(f => f.SizeBytes).ToList());
    }
}
