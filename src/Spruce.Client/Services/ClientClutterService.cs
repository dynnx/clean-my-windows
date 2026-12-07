using Spruce.Client.Helper;
using Spruce.Core.Abstractions;
using Spruce.Core.Clutter;
using Spruce.Core.IO;
using Spruce.Presentation.Infrastructure;
using M = Spruce.Presentation.Models;
using Spruce.Presentation.Services;

namespace Spruce.Client.Services;

/// <summary>My Clutter, in-process over the user's own folders: large and old files, duplicates, similar photos and
/// the Downloads folder (Spruce.Core finders). Only exact extra copies of duplicates (outside project folders) and
/// old setup files at the top of Downloads are ticked; similar photos are only suggested, since "similar" is a guess.
/// Removal moves files to the Recycle Bin, after checking each file is still the one the scan listed.</summary>
public sealed class ClientClutterService(ClientRuntime rt) : IClutterService
{
    public const string CardLarge = "large", CardDuplicates = "duplicates", CardPhotos = "photos", CardDownloads = "downloads";

    public Task<IReadOnlyList<M.ReviewCategory>> ScanAsync(M.ClutterTab tab, IProgress<M.ScanProgress>? progress, CancellationToken ct) =>
        Task.Run(() => Scan(tab, progress, ct), ct);

    internal IReadOnlyList<M.ReviewCategory> Scan(M.ClutterTab tab, IProgress<M.ScanProgress>? progress, CancellationToken ct)
    {
        var fs = rt.System.Core.Files;
        var p = Estimator(progress);
        IReadOnlyList<M.ReviewCategory> cats = tab switch
        {
            M.ClutterTab.LargeOld => LargeOld(new LargeOldFinder(fs, rt.Time).Find(Roots(rt.Options.ClutterRoots), null, p, ct)),
            M.ClutterTab.Duplicates => Duplicates(new DuplicateFinder(fs, rt.FileReader).Find(Roots(rt.Options.ClutterRoots), 1024 * 1024, p, ct)),
            M.ClutterTab.SimilarPhotos => Photos(new SimilarImages(fs, rt.System.Images).Find(Roots(rt.Options.PhotoRoots), SimilarImages.DefaultMaxDistance, p, ct)),
            _ => Downloads(new DownloadsAnalyzer(fs, rt.Time).Analyze(ct: ct)),
        };
        progress?.Report(new M.ScanProgress(1, ""));
        return cats;
    }

    private IEnumerable<string> Roots(IReadOnlyList<string> roots) =>
        roots.Select(r => rt.System.Core.Files.ExpandEnvironment(r)).Where(rt.System.Core.Files.DirectoryExists).Distinct(WinPath.Comparer);

    /// <summary>The finders report paths, not fractions: the bar creeps towards 95% as files go by.</summary>
    internal static IProgress<string> Estimator(IProgress<M.ScanProgress>? progress)
    {
        var n = 0;
        return new SyncProgress<string>(path =>
        {
            var k = Interlocked.Increment(ref n);
            progress?.Report(new M.ScanProgress(0.95 * (1 - 1 / (1 + k / 40.0)), Format.MiddleTrim(path)));
        });
    }

    private string Id(FileEntry f) => rt.ClutterListed.Add(f.Path, f.SizeBytes, f.LastWriteUtc);

    private static string Folder(string path) => WinPath.Parent(path) ?? path;

    internal IReadOnlyList<M.ReviewCategory> LargeOld(LargeOldReport r) =>
        r.ByKind.Select(g => new M.ReviewCategory("lo-" + g.Key.ToString().ToLowerInvariant(), KindName(g.Key), CardLarge,
            g.Select(i => new M.ReviewItem(Id(i.File), WinPath.FileName(i.File.Path), Folder(i.File.Path), i.File.SizeBytes, i.LastUsedUtc,
                Selected: false)).ToList(),
            IconKey: g.Key.ToString().ToLowerInvariant())).ToList();

    public static string KindName(FileKind k) => k switch
    {
        FileKind.Video => "Videos",
        FileKind.Image => "Pictures",
        FileKind.Audio => "Music and audio",
        FileKind.Archive => "Archives",
        FileKind.DiskImage => "Disk images",
        FileKind.Installer => "Installers",
        FileKind.Document => "Documents",
        _ => "Other",
    };

    internal IReadOnlyList<M.ReviewCategory> Duplicates(DuplicateReport r) =>
        r.Groups.OrderByDescending(g => g.WastedBytes).Select(g =>
        {
            var name = WinPath.FileName(g.KeepPath);
            return new M.ReviewCategory("du-" + g.Hash.ToString("x16", System.Globalization.CultureInfo.InvariantCulture), $"{name} ({g.Files.Count} copies)", CardDuplicates,
                g.Files.Select(f =>
                {
                    var keep = WinPath.AreSame(f.Path, g.KeepPath);
                    return new M.ReviewItem(Id(f), WinPath.FileName(f.Path), keep ? "Newest copy: suggested to keep" : Folder(f.Path), f.SizeBytes,
                        f.LastWriteUtc, Selected: !keep);
                }).ToList());
        }).ToList();

    internal IReadOnlyList<M.ReviewCategory> Photos(SimilarImagesReport r) =>
        r.Groups.OrderByDescending(g => g.RemovableBytes).Select((g, i) =>
        {
            var first = g.Files.MinBy(f => f.LastWriteUtc)!;
            var when = first.LastWriteUtc.ToLocalTime().ToString("d MMMM", System.Globalization.CultureInfo.InvariantCulture);
            return new M.ReviewCategory($"sp-{i + 1}", $"{when} ({g.Files.Count} shots)", CardPhotos,
                g.Files.Select(f =>
                {
                    var keep = WinPath.AreSame(f.Path, g.KeepPath);
                    return new M.ReviewItem(Id(f), WinPath.FileName(f.Path), keep ? "Largest: suggested to keep" : Folder(f.Path), f.SizeBytes,
                        f.LastWriteUtc, Selected: false, IconKey: "path:" + f.Path);
                }).ToList());
        }).ToList();

    internal IReadOnlyList<M.ReviewCategory> Downloads(DownloadsReport r)
    {
        var cats = new List<M.ReviewCategory>();
        var used = new HashSet<string>(WinPath.Comparer);
        M.ReviewItem Item(FileEntry f, bool selected)
        {
            used.Add(f.Path);
            return new M.ReviewItem(Id(f), WinPath.FileName(f.Path), Folder(f.Path), f.SizeBytes,
                f.LastAccessUtc > f.LastWriteUtc ? f.LastAccessUtc : f.LastWriteUtc, Selected: selected);
        }
        if (r.Installers.Count > 0)
            cats.Add(new M.ReviewCategory("dl-installers", "Installers", CardDownloads, r.Installers.Select(f => Item(f, true)).ToList(),
                "Setup files are rarely needed again once the app is installed."));
        if (r.Archives.Count > 0)
            cats.Add(new M.ReviewCategory("dl-archives", "Archives", CardDownloads, r.Archives.Where(f => !used.Contains(f.Path)).Select(f => Item(f, false)).ToList(),
                "Usually already unpacked somewhere else."));
        var old = r.OldFiles.Where(f => !used.Contains(f.Path)).ToList();
        if (old.Count > 0)
            cats.Add(new M.ReviewCategory("dl-old", "Not opened in 3 months", CardDownloads, old.Select(f => Item(f, false)).ToList()));
        return cats.Where(c => c.Items.Count > 0).ToList();
    }

    public Task<long> MoveToRecycleBinAsync(IReadOnlyCollection<string> itemIds, CancellationToken ct) =>
        Task.Run(() => Recycle(rt, rt.ClutterListed, itemIds, ct), ct);

    /// <summary>Moves listed files to the Recycle Bin. Ids that weren't listed are refused. Returns bytes moved.</summary>
    internal static long Recycle(ClientRuntime rt, ListedPaths listed, IReadOnlyCollection<string> itemIds, CancellationToken ct)
    {
        long bytes = 0;
        int moved = 0, failed = 0;
        foreach (var id in itemIds)
        {
            ct.ThrowIfCancellationRequested();
            if (ListedPaths.PathOf(id) is not { } path || !listed.TryGet(path, out var size, out var writeUtc)) { failed++; continue; }
            if (writeUtc is { } w && rt.System.Core.Files.GetFileEntry(path) is { } now && (now.SizeBytes != size || now.LastWriteUtc != w))
            { failed++; continue; } // changed since the scan: no longer the copy the user was shown
            if (rt.Recycle.TryRecycle(path)) { bytes += size; moved++; listed.Forget(path); }
            else failed++;
        }
        if (moved == 0 && failed > 0)
            throw new InvalidOperationException("Those files couldn't be moved to the Recycle Bin. They may be open in another app.");
        if (moved > 0)
            rt.Record(M.ModuleId.Clutter, $"Moved {Format.Plural(moved, "file")} to the Recycle Bin", Format.Bytes(bytes) +
                (failed > 0 ? $" ({Format.Plural(failed, "file")} stayed)" : ""));
        return bytes;
    }
}
