using Spruce.Core.Abstractions;
using Spruce.Core.Catalog;
using Spruce.Core.IO;

namespace Spruce.Core.Cleanup;

/// <summary>
/// Deletes what a JunkScanner found, and nothing else. For every file it re-checks, at delete time:
///  1. the path was returned by the scanner for this rule (JunkFinding.ScannedPaths);
///  2. it normalizes cleanly (no "..", device paths, streams or wildcards) and sits strictly inside one of the
///     rule's roots, re-expanded now from the rule itself;
///  3. neither the root nor the file passes the PathGuard denylist;
///  4. neither the file nor any folder above it is a reparse point (no symlink or junction is ever followed). The file
///     is asked every time; the folders above it once per rule (polish plan phase 5): a folder swapped for a junction
///     after that is caught by the delete itself, which verifies the opened file's final path (see below);
///  5. the file is the one the scan saw: same size, write and creation time (an installer that rewrote or recreated
///     it since keeps its file);
///  6. the rule's app isn't running.
/// The checks above are best effort against a racing user: IFileSystem.TryDeleteFile must itself delete by handle at
/// the verified path (WinFileSystem does), which is what closes the gap between check and delete.
/// Emptied folders are removed bottom-up, never the rule root itself, anything the guard protects, or a folder whose
/// name says Windows made it with a special label (Temp\Low).
/// </summary>
public sealed class JunkCleaner
{
    private readonly IFileSystem _fs;
    private readonly IReparsePointProbe _probe;
    private readonly IRunningApps? _apps;
    private readonly CleanOptions _options;
    private readonly PathGuard _guard;
    private readonly Dictionary<JunkHandler, IJunkHandler> _handlers = [];

    public JunkCleaner(IFileSystem fs, IReparsePointProbe probe, IEnumerable<IJunkHandler>? handlers = null,
        IRunningApps? apps = null, CleanOptions? options = null)
    {
        _fs = fs;
        _probe = probe;
        _apps = apps;
        _options = options ?? new CleanOptions();
        _guard = new PathGuard(fs, _options.HoldingRoot);
        foreach (var h in handlers ?? []) _handlers[h.Kind] = h;
    }

    public async Task<JunkCleanResult> CleanAsync(IEnumerable<JunkFinding> selected, IProgress<JunkCleanProgress>? progress = null, CancellationToken ct = default)
    {
        var list = selected.Where(f => f.Status == JunkStatus.Ready).ToList();
        var results = new List<RuleCleanResult>();
        var held = new List<string>();
        var heldItems = new List<HeldItem>();
        long freedSoFar = 0;
        for (var i = 0; i < list.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            var finding = list[i];
            progress?.Report(new JunkCleanProgress(finding.Rule.Name, null, freedSoFar, i / (double)list.Count));
            RuleCleanResult r;
            try
            {
                r = finding.Rule.Handler == JunkHandler.Files
                    ? CleanFiles(finding, held, heldItems, progress, freedSoFar, i / (double)list.Count, ct)
                    : await CleanHandlerAsync(finding, ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception e)
            {
                r = new RuleCleanResult(finding.Rule.Id, 0, 0, 0, [], e.Message);
            }
            freedSoFar += r.FreedBytes;
            results.Add(r);
        }
        progress?.Report(new JunkCleanProgress("", null, freedSoFar, 1));
        return new JunkCleanResult(results, held, heldItems);
    }

    private async Task<RuleCleanResult> CleanHandlerAsync(JunkFinding finding, CancellationToken ct)
    {
        var rule = finding.Rule;
        if (!_handlers.TryGetValue(rule.Handler, out var h))
            return new RuleCleanResult(rule.Id, 0, 0, 0, [], "Not available in this edition.");
        var res = await h.CleanAsync(rule, new HandlerEstimate(finding.Status, finding.SizeBytes, finding.ItemCount, finding.Note, finding.BinEntries), ct).ConfigureAwait(false);
        return new RuleCleanResult(rule.Id, res.FreedBytes, 0, 0, [], res.Ok ? null : res.Error);
    }

    private RuleCleanResult CleanFiles(JunkFinding finding, List<string> held, List<HeldItem> heldItems, IProgress<JunkCleanProgress>? progress,
        long freedBefore, double fraction, CancellationToken ct)
    {
        var rule = finding.Rule;
        var skipped = new List<SkippedFile>();

        if (rule.WaitsForRestart && _options.PendingRestart?.Invoke() is { } waiting)
            return new RuleCleanResult(rule.Id, 0, 0, 0, [], waiting + " Restart the PC, then clean this.");

        if (_apps is not null && !string.IsNullOrWhiteSpace(rule.AppProcess) && _apps.IsRunning(rule.AppProcess))
            return new RuleCleanResult(rule.Id, 0, 0, 0, [], $"Close {JunkScanner.AppDisplayName(rule.AppProcess)} to clean this.");

        var roots = JunkRoots.Expand(_fs, rule)
            .Where(r => _guard.RootRefusal(r, rule.Recursive, rule.Pattern) is null && !JunkRoots.CrossesReparsePoint(_probe, r))
            .ToList();

        long freed = 0;
        var removed = 0;
        var touchedDirs = new Dictionary<string, string>(WinPath.Comparer); // dir → its root
        var linkCache = new Dictionary<string, bool>(WinPath.Comparer);     // folder → is a link, for this pass only
        var tick = 0;
        foreach (var f in finding.Files)
        {
            ct.ThrowIfCancellationRequested();
            if (!WinPath.TryNormalize(f.Path, out var path)) { skipped.Add(new(f.Path, "Not a plain absolute path")); continue; }
            if (!finding.ScannedPaths.Contains(path)) { skipped.Add(new(path, "Not part of the scan")); continue; }
            var root = roots.FirstOrDefault(r => WinPath.IsStrictlyUnder(path, r));
            if (root is null) { skipped.Add(new(path, "Outside the rule's folders")); continue; }
            if (_guard.FileRefusal(path) is { } why) { skipped.Add(new(path, why)); continue; }
            if (JunkRoots.CrossesReparsePoint(_probe, path, linkCache)) { skipped.Add(new(path, "Is or sits under a link")); continue; }
            var now = _fs.GetFileEntry(path);
            if (now is null) { skipped.Add(new(path, "Already gone")); continue; }
            if (now.SizeBytes != f.SizeBytes || now.LastWriteUtc != f.LastWriteUtc || now.CreationUtc != f.CreationUtc)
            { skipped.Add(new(path, "Changed since the scan")); continue; }

            bool ok;
            if (_options.HoldingRoot is { } hold)
            {
                ok = _fs.TryMoveToHolding(path, hold, out var heldPath);
                if (ok && heldPath is not null)
                {
                    held.Add(heldPath);
                    heldItems.Add(new HeldItem(path, heldPath));
                }
            }
            else ok = _fs.TryDeleteFile(path);

            if (!ok)
            {
                // Refused by the handle check: say "link" when a folder above became one since it was cached (asked fresh).
                skipped.Add(new(path, JunkRoots.CrossesReparsePoint(_probe, path) ? "Is or sits under a link" : "In use or access denied"));
                continue;
            }
            freed += f.SizeBytes;
            removed++;
            for (var d = WinPath.Parent(path); d is not null && WinPath.IsStrictlyUnder(d, root); d = WinPath.Parent(d))
                touchedDirs.TryAdd(d, root);
            if ((++tick & 63) == 0) progress?.Report(new JunkCleanProgress(rule.Name, path, freedBefore + freed, fraction));
        }

        // Bottom-up: deepest folders first, so a parent empties after its children go.
        var removedDirs = 0;
        foreach (var (dir, _) in touchedDirs.OrderByDescending(kv => WinPath.Segments(kv.Key).Length))
        {
            if (!_guard.CanRemoveDirectory(dir)) continue;
            if (PathGuard.KeepFolderNames.Contains(WinPath.FileName(dir), StringComparer.OrdinalIgnoreCase)) continue;
            if (JunkRoots.CrossesReparsePoint(_probe, dir)) continue;
            if (_fs.TryDeleteEmptyDirectory(dir)) removedDirs++;
        }

        return new RuleCleanResult(rule.Id, freed, removed, removedDirs, skipped, null, HeldBytes: _options.HoldingRoot is null ? 0 : freed);
    }
}
