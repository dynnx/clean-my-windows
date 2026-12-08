using Spruce.Client.Helper;
using Spruce.Core.Abstractions;
using Spruce.Core.Cleanup;
using Spruce.Core.IO;
using Spruce.Core.SpaceLens;
using Spruce.Ipc;
using Spruce.Presentation.Infrastructure;
using M = Spruce.Presentation.Models;
using Spruce.Presentation.Services;

namespace Spruce.Client.Services;

/// <summary>Space Lens, in-process: drives from the machine, the size map from Spruce.Core's DirectoryTreeBuilder over
/// whatever this account can read (folders it can't open are skipped and their size isn't counted). Removing moves
/// to the Recycle Bin, never system folders.</summary>
public sealed class ClientSpaceLensService(ClientRuntime rt) : ISpaceLensService
{
    /// <summary>Path given to an "N other items" bucket: it can't name a real file ('*' is not allowed in names).</summary>
    public const string OtherMarker = "*other";

    public Task<IReadOnlyList<M.DriveSummary>> GetDrivesAsync(CancellationToken ct) =>
        Task.Run<IReadOnlyList<M.DriveSummary>>(() => rt.System.Machine.Drives()
            .OrderByDescending(d => d.IsSystem).ThenBy(d => d.Name, StringComparer.OrdinalIgnoreCase)
            .Select(Map).ToList(), ct);

    public static M.DriveSummary Map(DriveInfoLite d)
    {
        var root = WinPath.Normalize(d.Name.EndsWith(':') ? d.Name + @"\" : d.Name) ?? d.Name;
        var letter = root.TrimEnd('\\');
        var label = string.IsNullOrWhiteSpace(d.Label) ? (d.IsSystem ? "Windows" : "Local Disk") : d.Label;
        return new M.DriveSummary(root, $"{label} ({letter})", d.TotalBytes, d.FreeBytes);
    }

    public async Task<M.SpaceNode> ScanAsync(string root, IProgress<M.ScanProgress>? progress, CancellationToken ct)
    {
        var norm = WinPath.Normalize(rt.System.Core.Files.ExpandEnvironment(root)) ?? throw new InvalidOperationException("That isn't a folder Clean My Windows can map.");
        if (await FromFileTableAsync(norm, progress, ct).ConfigureAwait(false) is { } fast)
        {
            progress?.Report(new M.ScanProgress(1, ""));
            return ToSpaceNode(fast, rt.LensListed, rt.DeleteGuard());
        }
        return await Task.Run(() => Walk(norm, progress, ct), ct).ConfigureAwait(false);
    }

    /// <summary>A whole drive, for an elevated Clean My Windows: the helper reads the drive's NTFS file table (seconds
    /// instead of minutes). Null whenever that isn't possible (a folder rather than a drive, not elevated, no helper or
    /// an older one, not NTFS, any failure), and Space Lens walks the folders as before. Not elevated, the helper
    /// refuses anyway: the table names every account's files, which this account couldn't list itself.</summary>
    internal async Task<DirectoryNode?> FromFileTableAsync(string norm, IProgress<M.ScanProgress>? progress, CancellationToken ct)
    {
        if (!WinPath.IsDriveRoot(norm) || !rt.System.Core.Info.IsElevated) return null;
        try
        {
            var hello = await rt.Helper.HelloAsync(ct).ConfigureAwait(false);
            if (!hello.Capabilities.Contains("lensVolume")) return null;
            var ticker = progress is null ? null : new Spruce.Core.SmartCare.SyncProgress<ProgressMessage>(p =>
                progress.Report(new M.ScanProgress(Math.Clamp(p.Fraction ?? 0, 0, 0.99), "Reading the drive's file table")));
            var result = await rt.Helper.CallAsync((c, t) => c.LensVolumeAsync(norm[..1], ticker, t), ct).ConfigureAwait(false);
            return LensTreeCodec.Decode(result.Tree, norm);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception e) when (e is InvalidOperationException or InvalidDataException or HelperException or IOException
                                      or OperationCanceledException or TimeoutException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private M.SpaceNode Walk(string norm, IProgress<M.ScanProgress>? progress, CancellationToken ct)
    {
        long used = 0;
        try
        {
            var drive = rt.System.Machine.Drives().FirstOrDefault(d => norm.StartsWith(d.Name.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase));
            if (drive is not null && WinPath.IsDriveRoot(norm)) used = drive.TotalBytes - drive.FreeBytes;
        }
        catch (Exception e) when (e is not OperationCanceledException) { }

        var watched = new ObservingFileSystem(rt.System.Core.Files, (path, seen, files) =>
        {
            var f = used > 0 ? Math.Min(0.97, seen / (double)used) : 0.95 * (1 - 1 / (1 + files / 2000.0));
            progress?.Report(new M.ScanProgress(f, Format.MiddleTrim(path)));
        });
        var tree = new DirectoryTreeBuilder(watched).Build(norm, new SpaceLensOptions { TopN = 12, MaxDepth = 8 }, null, ct);
        progress?.Report(new M.ScanProgress(1, ""));
        return ToSpaceNode(tree, rt.LensListed, rt.DeleteGuard());
    }

    /// <summary>The map for the UI. With a <paramref name="guard"/>, nodes it refuses carry the reason (shown as not
    /// removable); "other items" buckets always do, since they aren't one item.</summary>
    internal static M.SpaceNode ToSpaceNode(DirectoryNode n, ListedPaths? listed, UserDeleteGuard? guard = null)
    {
        if (n.IsOther)
            return new M.SpaceNode(n.Name, WinPath.Combine(n.Path, OtherMarker), n.SizeBytes, true, [], GroupReason);
        listed?.Add(n.Path, n.SizeBytes);
        var why = guard?.Refusal(n.Path);
        if (!n.IsDirectory) return M.SpaceNode.File(n.Name, n.Path, n.SizeBytes, why);
        return new M.SpaceNode(n.Name, n.Path, n.SizeBytes, true,
            n.Children.OrderByDescending(c => c.SizeBytes).Select(c => ToSpaceNode(c, listed, guard)).ToList(), why);
    }

    private const string GroupReason = "It is a group of items, not one.";

    public Task<long> RemoveAsync(IReadOnlyCollection<string> paths, CancellationToken ct) => Task.Run(() =>
    {
        var guard = rt.DeleteGuard();
        var refused = new List<string>();
        var ids = new List<string>();
        foreach (var p in paths)
        {
            var n = WinPath.Normalize(p);
            var why = p.Contains('*') || p.Contains('?') ? GroupReason : n is null ? "It isn't a plain path." : guard.Refusal(n);
            if (why is not null) { refused.Add(why); continue; }
            ids.Add(ListedPaths.Prefix + n);
        }
        if (ids.Count == 0)
            throw new InvalidOperationException(refused.Count > 0 ? $"Clean My Windows won't remove that. {refused[0]}" : "Nothing to remove.");
        return ClientClutterService.Recycle(rt, rt.LensListed, ids, ct).Bytes;
    }, ct);

    /// <summary>Why a path must not be removed from Space Lens, or null when it may go to the Recycle Bin. The shared
    /// <see cref="UserDeleteGuard"/> (drives, Windows, programs, Users and profiles, AppData, Known Folder roots, system
    /// files, Clean My Windows' own folders, and anything holding them); files and folders inside a profile's folders
    /// are the user's choice.</summary>
    public static string? Refusal(IFileSystem fs, string normalized) =>
        normalized.Contains('*') || normalized.Contains('?') ? GroupReason : new UserDeleteGuard(fs).Refusal(normalized);
}

/// <summary>Passes every call through and reports files as the tree builder enumerates them (every 256th, with the
/// running byte total), so Space Lens can show a ticker and a progress estimate. As a Space Lens source it walks with
/// the inner file system's own source (Windows: allocated sizes, file ids, top-level folders in parallel).</summary>
internal sealed class ObservingFileSystem(IFileSystem inner, Action<string, long, long> onFiles) : IFileSystem, ISpaceLensSource
{
    public IEnumerable<LensFile> Walk(string root, CancellationToken ct)
    {
        var source = inner as ISpaceLensSource ?? new FileSystemLensSource(inner, inner as IReparsePointProbe);
        long bytes = 0, count = 0;
        foreach (var f in source.Walk(root, ct))
        {
            bytes += f.DiskBytes;
            if ((++count & 255) == 0) onFiles(f.Path, bytes, count);
            yield return f;
        }
    }

    public string ExpandEnvironment(string path) => inner.ExpandEnvironment(path);
    public bool DirectoryExists(string path) => inner.DirectoryExists(path);
    public bool FileExists(string path) => inner.FileExists(path);
    public IEnumerable<string> ExpandDirectoryGlob(string pathWithWildcards) => inner.ExpandDirectoryGlob(pathWithWildcards);
    public FileEntry? GetFileEntry(string path) => inner.GetFileEntry(path);
    public IReadOnlyList<string> ProfileFolders() => inner.ProfileFolders();
    public bool TryDeleteFile(string path) => false;               // Space Lens never deletes through this
    public bool TryDeleteEmptyDirectory(string path) => false;
    public bool TryMoveToHolding(string path, string holdingRoot, out string? heldPath) { heldPath = null; return false; }

    public IEnumerable<FileEntry> EnumerateFiles(string root, string pattern, bool recursive)
    {
        long bytes = 0, count = 0;
        foreach (var f in inner.EnumerateFiles(root, pattern, recursive))
        {
            bytes += f.SizeBytes;
            if ((++count & 255) == 0) onFiles(f.Path, bytes, count);
            yield return f;
        }
    }
}
