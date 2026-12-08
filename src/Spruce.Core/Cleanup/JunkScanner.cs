using Spruce.Core.Abstractions;
using Spruce.Core.Catalog;
using Spruce.Core.IO;

namespace Spruce.Core.Cleanup;

/// <summary>
/// Finds junk per JunkRule. Files rules: expand roots, refuse any root on the denylist or behind a reparse point,
/// enumerate, drop files newer than MinAgeHours, and skip the rule while its AppProcess runs. Other handlers estimate
/// through their strategy, in the background alongside the file rules (<see cref="MaxHandlerConcurrency"/>). A file
/// matched by two rules is counted once (first rule wins). Findings come back in rule order. Reads only; deletes nothing.
/// </summary>
public sealed class JunkScanner
{
    private readonly IFileSystem _fs;
    private readonly IRunningApps _apps;
    private readonly TimeProvider _clock;
    private readonly IReparsePointProbe? _probe;
    private readonly PathGuard _guard;
    private readonly Dictionary<JunkHandler, IJunkHandler> _handlers = [];

    public JunkScanner(IFileSystem fs, IRunningApps apps, IRecycleBin bin, TimeProvider? clock = null,
        IEnumerable<IJunkHandler>? handlers = null, IReparsePointProbe? probe = null, string? holdingRoot = null)
    {
        _fs = fs;
        _apps = apps;
        _clock = clock ?? TimeProvider.System;
        _probe = probe;
        _guard = new PathGuard(fs, holdingRoot);
        _handlers[JunkHandler.RecycleBin] = new RecycleBinHandler(bin);
        foreach (var h in handlers ?? []) _handlers[h.Kind] = h;
    }

    public PathGuard Guard => _guard;

    /// <summary>Files kept per rule. A folder an ordinary user filled with millions of empty files would otherwise hold
    /// millions of entries in memory (in the helper, as SYSTEM, for up to 30 minutes per scan). Past this the rule stops
    /// and says it was only partly scanned; cleaning it again picks up the rest.</summary>
    public int MaxFilesPerRule { get; init; } = 100_000;

    /// <summary>Why Windows is waiting for a restart, or null. Rules marked WaitsForRestart are not scanned while it says so.</summary>
    public Func<string?>? PendingRestart { get; init; }

    /// <summary>How many handler estimates (DISM analyse, Windows.old, Delivery Optimization, the Recycle Bin) run at
    /// once, alongside the file rules. DISM's analyse can take up to 15 minutes; it no longer holds up everything after it.</summary>
    public int MaxHandlerConcurrency { get; init; } = 2;

    public async Task<JunkScanReport> ScanAsync(IReadOnlyList<JunkRule> rules, IProgress<JunkScanProgress>? progress = null, CancellationToken ct = default)
    {
        var findings = new JunkFinding?[rules.Count];
        var seen = new HashSet<string>(WinPath.Comparer);
        long found = 0;

        // Handler rules start first and run in the background (a few at a time); file rules run here, in order, so
        // "first rule wins" for a file matched twice is unchanged. Handlers never touch `seen`.
        var gate = new SemaphoreSlim(Math.Max(1, MaxHandlerConcurrency)); // not disposed: estimates may outlive a stopped scan
        var pending = new List<(int Index, Task<JunkFinding> Task)>();
        for (var i = 0; i < rules.Count; i++)
            if (rules[i].Handler != JunkHandler.Files)
                pending.Add((i, RunHandlerAsync(rules[i], gate, ct)));

        try
        {
            for (var i = 0; i < rules.Count; i++)
            {
                var rule = rules[i];
                if (rule.Handler != JunkHandler.Files) continue;
                ct.ThrowIfCancellationRequested();
                progress?.Report(new JunkScanProgress(i, rules.Count, rule.Name, null, found));
                try
                {
                    findings[i] = ScanFiles(rule, seen, i, rules.Count, progress, ref found, ct);
                }
                catch (OperationCanceledException) { throw; }
                catch (Exception e)
                {
                    findings[i] = new JunkFinding { Rule = rule, Status = JunkStatus.Failed, Note = e.Message };
                }
            }
            foreach (var (i, task) in pending)
            {
                progress?.Report(new JunkScanProgress(i, rules.Count, rules[i].Name, null, found));
                var finding = await task.ConfigureAwait(false);
                if (finding.Status == JunkStatus.Ready) found += finding.SizeBytes;
                findings[i] = finding;
            }
        }
        catch
        {
            // Stopped: let the handler estimates still running see the cancellation and finish, unobserved.
            foreach (var (_, task) in pending) _ = task.ContinueWith(static t => _ = t.Exception, TaskScheduler.Default);
            throw;
        }
        progress?.Report(new JunkScanProgress(rules.Count, rules.Count, "", null, found));
        return new JunkScanReport(findings.Select(f => f!).ToList());
    }

    private async Task<JunkFinding> RunHandlerAsync(JunkRule rule, SemaphoreSlim gate, CancellationToken ct)
    {
        await gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            // Off the caller's thread: some estimates (folder measures) are synchronous work.
            return await Task.Run(() => ScanHandlerAsync(rule, ct), ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception e)
        {
            return new JunkFinding { Rule = rule, Status = JunkStatus.Failed, Note = e.Message };
        }
        finally
        {
            gate.Release();
        }
    }

    private async Task<JunkFinding> ScanHandlerAsync(JunkRule rule, CancellationToken ct)
    {
        if (!_handlers.TryGetValue(rule.Handler, out var h))
            return new JunkFinding { Rule = rule, Status = JunkStatus.Unavailable, Note = "Not available in this edition." };
        var est = await h.EstimateAsync(rule, ct).ConfigureAwait(false);
        return new JunkFinding { Rule = rule, Status = est.Status, SizeBytes = est.SizeBytes, ItemCount = est.ItemCount, Note = est.Note, BinEntries = est.BinEntries };
    }

    private JunkFinding ScanFiles(JunkRule rule, HashSet<string> seen, int index, int count, IProgress<JunkScanProgress>? progress,
        ref long found, CancellationToken ct)
    {
        var refusals = new List<string>();
        var roots = JunkRoots.Expand(_fs, rule, refusals);

        if (rule.WaitsForRestart && PendingRestart?.Invoke() is { } waiting)
            return new JunkFinding { Rule = rule, Status = JunkStatus.Unavailable, Roots = roots, Note = waiting + " Restart the PC, then clean this." };

        if (!string.IsNullOrWhiteSpace(rule.AppProcess) && _apps.IsRunning(rule.AppProcess))
            return new JunkFinding
            {
                Rule = rule, Status = JunkStatus.AppRunning, Roots = roots,
                Note = $"Close {AppDisplayName(rule.AppProcess)} to clean this.",
            };

        var usable = new List<string>();
        foreach (var r in roots)
        {
            if (_guard.RootRefusal(r, rule.Recursive, rule.Pattern) is { } why) { refusals.Add($"{r}: {why}"); continue; }
            if (_probe is not null && JunkRoots.CrossesReparsePoint(_probe, r)) { refusals.Add($"{r}: is or sits under a link"); continue; }
            usable.Add(r);
        }
        if (usable.Count == 0 && refusals.Count > 0)
            return new JunkFinding { Rule = rule, Status = JunkStatus.Refused, Roots = roots, Note = string.Join("; ", refusals) };

        var cutoff = _clock.GetUtcNow() - TimeSpan.FromHours(Math.Max(0, rule.MinAgeHours));
        var files = new List<FileEntry>();
        var scanned = new HashSet<string>(WinPath.Comparer);
        long size = 0;
        var tick = 0;
        var capped = false;
        foreach (var root in usable)
        {
            if (capped) break;
            if (!_fs.DirectoryExists(root)) continue;
            foreach (var f in _fs.EnumerateFiles(root, rule.Pattern, rule.Recursive))
            {
                ct.ThrowIfCancellationRequested();
                if (files.Count >= MaxFilesPerRule) { capped = true; break; }
                if (f.IsDirectory) continue;
                if (!WinPath.TryNormalize(f.Path, out var n) || !WinPath.IsStrictlyUnder(n, root)) continue;
                if (rule.MinAgeHours > 0 && f.NewestUtc > cutoff) continue; // newer of creation and write: unzipped files keep old write times
                if (_guard.FileRefusal(n) is not null) continue;
                if (!seen.Add(n)) continue;
                scanned.Add(n);
                files.Add(f with { Path = n });
                size += f.SizeBytes;
                found += f.SizeBytes;
                if ((++tick & 63) == 0) progress?.Report(new JunkScanProgress(index, count, rule.Name, n, found));
            }
        }
        return new JunkFinding
        {
            Rule = rule,
            Status = files.Count > 0 ? JunkStatus.Ready : JunkStatus.Empty,
            Files = files,
            SizeBytes = size,
            ItemCount = files.Count,
            Roots = usable,
            Note = string.Join(" ", new[]
            {
                refusals.Count > 0 ? "Some locations were skipped: " + string.Join("; ", refusals) : null,
                capped ? $"Only the first {MaxFilesPerRule:N0} files were scanned; clean, then scan again for the rest." : null,
            }.Where(n => n is not null)) is { Length: > 0 } note ? note : null,
            ScannedPaths = scanned,
        };
    }

    internal static string AppDisplayName(string process) => process.ToLowerInvariant() switch
    {
        "chrome" => "Chrome",
        "msedge" => "Edge",
        "firefox" => "Firefox",
        "brave" => "Brave",
        "opera" => "Opera",
        "teams" or "ms-teams" => "Teams",
        "discord" => "Discord",
        "spotify" => "Spotify",
        "steam" => "Steam",
        _ => process,
    };
}
