using Spruce.Core.Abstractions;
using Spruce.Core.IO;

namespace Spruce.Core.Clutter;

public enum FileKind { Video, Image, Audio, Archive, DiskImage, Installer, Document, Other }

public static class FileKinds
{
    private static readonly Dictionary<string, FileKind> Map = new(StringComparer.OrdinalIgnoreCase)
    {
        [".mp4"] = FileKind.Video, [".mkv"] = FileKind.Video, [".mov"] = FileKind.Video, [".avi"] = FileKind.Video, [".wmv"] = FileKind.Video, [".webm"] = FileKind.Video, [".m4v"] = FileKind.Video,
        [".jpg"] = FileKind.Image, [".jpeg"] = FileKind.Image, [".png"] = FileKind.Image, [".heic"] = FileKind.Image, [".webp"] = FileKind.Image, [".gif"] = FileKind.Image, [".bmp"] = FileKind.Image, [".tif"] = FileKind.Image, [".tiff"] = FileKind.Image, [".raw"] = FileKind.Image, [".cr2"] = FileKind.Image, [".nef"] = FileKind.Image, [".dng"] = FileKind.Image,
        [".mp3"] = FileKind.Audio, [".wav"] = FileKind.Audio, [".flac"] = FileKind.Audio, [".m4a"] = FileKind.Audio, [".aac"] = FileKind.Audio, [".ogg"] = FileKind.Audio, [".wma"] = FileKind.Audio,
        [".zip"] = FileKind.Archive, [".7z"] = FileKind.Archive, [".rar"] = FileKind.Archive, [".tar"] = FileKind.Archive, [".gz"] = FileKind.Archive, [".bz2"] = FileKind.Archive, [".xz"] = FileKind.Archive, [".cab"] = FileKind.Archive,
        [".iso"] = FileKind.DiskImage, [".img"] = FileKind.DiskImage, [".vhd"] = FileKind.DiskImage, [".vhdx"] = FileKind.DiskImage, [".vmdk"] = FileKind.DiskImage, [".dmg"] = FileKind.DiskImage,
        [".exe"] = FileKind.Installer, [".msi"] = FileKind.Installer, [".msix"] = FileKind.Installer, [".msixbundle"] = FileKind.Installer, [".appx"] = FileKind.Installer, [".appxbundle"] = FileKind.Installer,
        [".pdf"] = FileKind.Document, [".doc"] = FileKind.Document, [".docx"] = FileKind.Document, [".xls"] = FileKind.Document, [".xlsx"] = FileKind.Document, [".ppt"] = FileKind.Document, [".pptx"] = FileKind.Document, [".txt"] = FileKind.Document, [".rtf"] = FileKind.Document, [".odt"] = FileKind.Document, [".csv"] = FileKind.Document,
    };

    public static FileKind Of(string path) => Map.TryGetValue(WinPath.Extension(path), out var k) ? k : FileKind.Other;

    public static readonly IReadOnlySet<string> ImageExtensions =
        new HashSet<string>(Map.Where(kv => kv.Value == FileKind.Image && kv.Key is not (".raw" or ".cr2" or ".nef" or ".dng")).Select(kv => kv.Key), StringComparer.OrdinalIgnoreCase);
}

public sealed record LargeOldOptions
{
    public long LargeBytes { get; init; } = 100L * 1024 * 1024;              // "over 100 MB"
    public TimeSpan OldAfter { get; init; } = TimeSpan.FromDays(365);        // "not opened in 1 year"
    /// <summary>Old files smaller than this aren't worth listing.</summary>
    public long OldMinBytes { get; init; } = 10L * 1024 * 1024;
}

[Flags]
public enum LargeOldReason { None = 0, Large = 1, Old = 2 }

public sealed record LargeOldItem(FileEntry File, LargeOldReason Reason, FileKind Kind)
{
    public DateTimeOffset LastUsedUtc => File.LastAccessUtc > File.LastWriteUtc ? File.LastAccessUtc : File.LastWriteUtc;
}

public sealed record LargeOldReport(IReadOnlyList<LargeOldItem> Items)
{
    public long TotalBytes => Items.Sum(i => i.File.SizeBytes);
    public IReadOnlyList<IGrouping<FileKind, LargeOldItem>> ByKind => Items.GroupBy(i => i.Kind).OrderByDescending(g => g.Sum(i => i.File.SizeBytes)).ToList();
}

/// <summary>Large files (≥ LargeBytes) and old files (last used ≥ OldAfter ago and ≥ OldMinBytes). Suggests only.</summary>
public sealed class LargeOldFinder(IFileSystem fs, TimeProvider? clock = null)
{
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;

    public LargeOldReport Find(IEnumerable<string> roots, LargeOldOptions? options = null, IProgress<string>? progress = null, CancellationToken ct = default)
    {
        options ??= new LargeOldOptions();
        var now = _clock.GetUtcNow();
        var items = new List<LargeOldItem>();
        var seen = new HashSet<string>(WinPath.Comparer);
        var tick = 0;
        foreach (var root in roots)
        {
            var r = fs.ExpandEnvironment(root);
            if (!fs.DirectoryExists(r)) continue;
            foreach (var f in fs.EnumerateFiles(r, "*", recursive: true))
            {
                ct.ThrowIfCancellationRequested();
                if (f.IsDirectory || !seen.Add(f.Path)) continue;
                if ((++tick & 255) == 0) progress?.Report(f.Path);
                var reason = LargeOldReason.None;
                if (f.SizeBytes >= options.LargeBytes) reason |= LargeOldReason.Large;
                var lastUsed = f.LastAccessUtc > f.LastWriteUtc ? f.LastAccessUtc : f.LastWriteUtc;
                if (f.SizeBytes >= options.OldMinBytes && now - lastUsed >= options.OldAfter) reason |= LargeOldReason.Old;
                if (reason != LargeOldReason.None) items.Add(new LargeOldItem(f, reason, FileKinds.Of(f.Path)));
            }
        }
        return new LargeOldReport(items.OrderByDescending(i => i.File.SizeBytes).ToList());
    }
}
