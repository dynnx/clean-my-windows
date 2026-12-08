using Spruce.Client.Helper;
using Spruce.Client.Platform;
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
        return MarkRefused(cats, rt.DeleteGuard());
    }

    /// <summary>Items the delete guard refuses stay listed but unticked, with the reason, so the UI can show them as not
    /// removable (removal refuses them again anyway).</summary>
    internal static IReadOnlyList<M.ReviewCategory> MarkRefused(IReadOnlyList<M.ReviewCategory> cats, Spruce.Core.Cleanup.UserDeleteGuard guard) =>
        cats.Select(c => c with
        {
            Items = c.Items.Select(i => ListedPaths.PathOf(i.Id) is { } path && guard.Refusal(path) is { } why
                ? i with { Selected = false, NotRemovableReason = why }
                : i).ToList(),
        }).ToList();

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
        FileKind.Video => L.T("FileKindVideo"),
        FileKind.Image => L.T("FileKindImage"),
        FileKind.Audio => L.T("FileKindAudio"),
        FileKind.Archive => L.T("FileKindArchive"),
        FileKind.DiskImage => L.T("FileKindDiskImage"),
        FileKind.Installer => L.T("FileKindInstaller"),
        FileKind.Document => L.T("FileKindDocument"),
        _ => L.T("FileKindOther"),
    };

    internal IReadOnlyList<M.ReviewCategory> Duplicates(DuplicateReport r) =>
        r.Groups.OrderByDescending(g => g.WastedBytes).Select(g =>
        {
            var name = WinPath.FileName(g.KeepPath);
            return new M.ReviewCategory("du-" + g.Hash.ToString("x16", System.Globalization.CultureInfo.InvariantCulture), L.Plural("ClutterCopies", g.Files.Count, name), CardDuplicates,
                g.Files.Select(f =>
                {
                    var keep = WinPath.AreSame(f.Path, g.KeepPath);
                    return new M.ReviewItem(Id(f), WinPath.FileName(f.Path), keep ? L.T("ClutterKeepNewest") : Folder(f.Path), f.SizeBytes,
                        f.LastWriteUtc, Selected: !keep);
                }).ToList());
        }).ToList();

    internal IReadOnlyList<M.ReviewCategory> Photos(SimilarImagesReport r) =>
        r.Groups.OrderByDescending(g => g.RemovableBytes).Select((g, i) =>
        {
            var first = g.Files.MinBy(f => f.LastWriteUtc)!;
            // The day pattern is a string so a translation can reorder it; month names follow the user's culture.
            var when = first.LastWriteUtc.ToLocalTime().ToString(L.T("ClutterPhotosDayPattern"), System.Globalization.CultureInfo.CurrentCulture);
            return new M.ReviewCategory($"sp-{i + 1}", L.Plural("ClutterShots", g.Files.Count, when), CardPhotos,
                g.Files.Select(f =>
                {
                    var keep = WinPath.AreSame(f.Path, g.KeepPath);
                    return new M.ReviewItem(Id(f), WinPath.FileName(f.Path), keep ? L.T("ClutterKeepLargest") : Folder(f.Path), f.SizeBytes,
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
            cats.Add(new M.ReviewCategory("dl-installers", L.T("FileKindInstaller"), CardDownloads, r.Installers.Select(f => Item(f, true)).ToList(),
                L.T("ClutterInstallersNote")));
        if (r.Archives.Count > 0)
            cats.Add(new M.ReviewCategory("dl-archives", L.T("FileKindArchive"), CardDownloads, r.Archives.Where(f => !used.Contains(f.Path)).Select(f => Item(f, false)).ToList(),
                L.T("ClutterArchivesNote")));
        var old = r.OldFiles.Where(f => !used.Contains(f.Path)).ToList();
        if (old.Count > 0)
            cats.Add(new M.ReviewCategory("dl-old", L.T("ClutterOldDownloads"), CardDownloads, old.Select(f => Item(f, false)).ToList()));
        return cats.Where(c => c.Items.Count > 0).ToList();
    }

    public Task<long> MoveToRecycleBinAsync(IReadOnlyCollection<string> itemIds, CancellationToken ct) =>
        Task.Run(() => Recycle(rt, rt.ClutterListed, itemIds, ct).Bytes, ct);

    /// <summary>What a removal did: bytes and items that really reached the Recycle Bin, and items that stayed.</summary>
    internal readonly record struct RecycleOutcome(long Bytes, int Moved, int Failed);

    /// <summary>The listed paths behind <paramref name="itemIds"/> with their scan sizes (ids that weren't listed are
    /// skipped).</summary>
    internal static List<(string Path, long Bytes)> Sized(ListedPaths listed, IEnumerable<string> itemIds)
    {
        var list = new List<(string, long)>();
        foreach (var id in itemIds)
            if (ListedPaths.PathOf(id) is { } path && listed.TryGet(path, out var size)) list.Add((path, size));
        return list;
    }

    /// <summary>Moves listed files (or Space Lens folders) to the Recycle Bin. Ids that weren't listed, paths the delete
    /// guard refuses and files that changed since the scan stay where they are. Refuses the whole batch, before moving
    /// anything, when it wouldn't fit in a drive's Recycle Bin (Windows would delete older bin items for good). Only
    /// items that really moved are counted.</summary>
    internal static RecycleOutcome Recycle(ClientRuntime rt, ListedPaths listed, IReadOnlyCollection<string> itemIds, CancellationToken ct)
    {
        var guard = rt.DeleteGuard();
        string? firstRefusal = null;
        var todo = new List<(string Path, long Size, DateTimeOffset? WriteUtc)>();
        var failed = 0;
        foreach (var id in itemIds)
        {
            if (ListedPaths.PathOf(id) is not { } path || !listed.TryGet(path, out var size, out var writeUtc)) { failed++; continue; }
            if (guard.Refusal(path) is { } why) { firstRefusal ??= why; failed++; continue; }
            todo.Add((path, size, writeUtc));
        }
        if (todo.Count > 0 && RecycleBatch.Refusal(rt.Recycle, todo.Select(t => (t.Path, t.Size))) is { } full)
            throw new InvalidOperationException(full);

        long bytes = 0;
        var moved = 0;
        foreach (var (path, size, writeUtc) in todo)
        {
            ct.ThrowIfCancellationRequested();
            if (writeUtc is { } w && rt.System.Core.Files.GetFileEntry(path) is { } now && (now.SizeBytes != size || now.LastWriteUtc != w))
            { failed++; continue; } // changed since the scan: no longer the copy the user was shown
            if (rt.Recycle.TryRecycle(path)) { bytes += size; moved++; listed.Forget(path); }
            else failed++;
        }
        if (moved == 0 && failed > 0)
            throw new InvalidOperationException(todo.Count == 0 && firstRefusal is not null
                ? L.T("RefusalWontRemove", firstRefusal)
                : L.T("ClutterNotMoved"));
        if (moved > 0)
            rt.Record(M.ModuleId.Clutter, L.Plural("HistoryClutterMoved", moved), Format.Bytes(bytes) +
                (failed > 0 ? " " + L.Plural("HistoryClutterStayed", failed) : ""));
        return new RecycleOutcome(bytes, moved, failed);
    }
}
