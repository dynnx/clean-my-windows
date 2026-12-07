using Spruce.Client.Helper;
using Spruce.Core.Abstractions;
using Spruce.Core.IO;
using Spruce.Core.SpaceLens;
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

    public Task<M.SpaceNode> ScanAsync(string root, IProgress<M.ScanProgress>? progress, CancellationToken ct) => Task.Run(() =>
    {
        var norm = WinPath.Normalize(rt.System.Core.Files.ExpandEnvironment(root)) ?? throw new InvalidOperationException("That isn't a folder Clean My Windows can map.");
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
        return ToSpaceNode(tree, rt.LensListed);
    }, ct);

    internal static M.SpaceNode ToSpaceNode(DirectoryNode n, ListedPaths? listed)
    {
        if (n.IsOther)
            return new M.SpaceNode(n.Name, WinPath.Combine(n.Path, OtherMarker), n.SizeBytes, true, []);
        listed?.Add(n.Path, n.SizeBytes);
        if (!n.IsDirectory) return M.SpaceNode.File(n.Name, n.Path, n.SizeBytes);
        return new M.SpaceNode(n.Name, n.Path, n.SizeBytes, true,
            n.Children.OrderByDescending(c => c.SizeBytes).Select(c => ToSpaceNode(c, listed)).ToList());
    }

    public Task<long> RemoveAsync(IReadOnlyCollection<string> paths, CancellationToken ct) => Task.Run(() =>
    {
        var fs = rt.System.Core.Files;
        var refused = new List<string>();
        var ids = new List<string>();
        foreach (var p in paths)
        {
            var n = WinPath.Normalize(p);
            var why = n is null ? "it isn't a plain path" : Refusal(fs, n);
            if (why is not null) { refused.Add(why); continue; }
            ids.Add(ListedPaths.Prefix + n);
        }
        if (ids.Count == 0)
            throw new InvalidOperationException(refused.Count > 0 ? $"Clean My Windows won't remove that: {refused[0]}." : "Nothing to remove.");
        return ClientClutterService.Recycle(rt, rt.LensListed, ids, ct);
    }, ct);

    /// <summary>Why a path must not be removed from Space Lens, or null when it may go to the Recycle Bin.
    /// Drive roots, Windows, Program Files, ProgramData, the Users folder and each profile folder itself, AppData itself,
    /// and Spruce's own data are refused. Files inside a profile are the user's choice.</summary>
    public static string? Refusal(IFileSystem fs, string normalized)
    {
        if (normalized.Contains('*') || normalized.Contains('?')) return "it is a group of items, not one";
        if (WinPath.IsRoot(normalized)) return "it is a whole drive";
        string? E(string v) => WinPath.Normalize(fs.ExpandEnvironment(v)) is { } x && !x.Contains('%') ? x : null;
        foreach (var sys in new[] { "%WINDIR%", "%ProgramFiles%", "%ProgramFiles(x86)%", "%ProgramW6432%", "%ProgramData%" }.Select(E).OfType<string>())
            if (WinPath.IsSameOrUnder(normalized, sys)) return "it belongs to Windows or installed programs";
        if (E("%USERPROFILE%") is { } profile && WinPath.Parent(profile) is { } users)
        {
            if (WinPath.IsSameOrUnder(users, normalized)) return "it holds every account's files";
            if (WinPath.Parent(normalized) is { } parent && WinPath.AreSame(parent, users)) return "it is an account's home folder";
        }
        foreach (var keep in new[] { "%APPDATA%", "%LOCALAPPDATA%" }.Select(E).OfType<string>())
            if (WinPath.AreSame(normalized, keep) || WinPath.IsStrictlyUnder(keep, normalized)) return "apps keep their settings there";
        if (E(@"%LOCALAPPDATA%\Spruce") is { } own && WinPath.IsSameOrUnder(normalized, own)) return "Clean My Windows keeps its own data there";
        return null;
    }
}

/// <summary>Passes every call through and reports files as the tree builder enumerates them (every 256th, with the
/// running byte total), so Space Lens can show a ticker and a progress estimate.</summary>
internal sealed class ObservingFileSystem(IFileSystem inner, Action<string, long, long> onFiles) : IFileSystem
{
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
