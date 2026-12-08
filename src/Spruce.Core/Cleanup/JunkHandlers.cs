using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Spruce.Core.Abstractions;
using Spruce.Core.Catalog;
using Spruce.Core.IO;

namespace Spruce.Core.Cleanup;

/// <summary>BinEntries: what the Recycle Bin held at scan time (RecycleBinHandler only; null = not listed).</summary>
public sealed record HandlerEstimate(JunkStatus Status, long SizeBytes, long ItemCount, string? Note,
    IReadOnlyList<RecycleBinEntry>? BinEntries = null);
public sealed record HandlerCleanResult(bool Ok, long FreedBytes, string? Error);

/// <summary>Strategy for a junk rule whose Handler isn't Files: it knows its own location and how to clean it.</summary>
public interface IJunkHandler
{
    JunkHandler Kind { get; }
    Task<HandlerEstimate> EstimateAsync(JunkRule rule, CancellationToken ct);
    Task<HandlerCleanResult> CleanAsync(JunkRule rule, CancellationToken ct);

    /// <summary>Cleans what the scan found (<paramref name="scanned"/>: its size and item count). A handler whose target
    /// can grow between scan and clean (the Recycle Bin) refuses when it did.</summary>
    Task<HandlerCleanResult> CleanAsync(JunkRule rule, HandlerEstimate scanned, CancellationToken ct) => CleanAsync(rule, ct);
}

public static class JunkHandlers
{
    /// <summary>The four standard handlers wired to real system access.</summary>
    public static IReadOnlyList<IJunkHandler> CreateDefault(SystemAccess sys, IRecycleBin bin, IReparsePointProbe? probe = null) =>
    [
        new RecycleBinHandler(bin),
        new ComponentStoreHandler(sys.Processes, sys.Files),
        new DeliveryOptimizationHandler(sys.Processes, sys.Files),
        new WindowsOldHandler(sys.Processes, sys.Files, probe ?? PhysicalReparsePointProbe.Instance, sys.Registry),
    ];

    internal static (long Size, long Count) Measure(IFileSystem fs, string root)
    {
        long size = 0, count = 0;
        if (!fs.DirectoryExists(root)) return (0, 0);
        foreach (var f in fs.EnumerateFiles(root, "*", recursive: true)) { size += f.SizeBytes; count++; }
        return (size, count);
    }
}

public sealed class RecycleBinHandler(IRecycleBin bin) : IJunkHandler
{
    public JunkHandler Kind => JunkHandler.RecycleBin;

    public const string GrewMessage = "Something was deleted to the Recycle Bin after the scan, so it wasn't emptied. Scan again to include it.";
    public const string UncheckedMessage = "Clean My Windows couldn't check what is in the Recycle Bin now, so it wasn't emptied. Scan again.";

    public Task<HandlerEstimate> EstimateAsync(JunkRule rule, CancellationToken ct)
    {
        // Listed before the totals: an item deleted in between is then counted but not listed, so it reads as new at clean
        // time and the bin is left alone (the safe side).
        var entries = bin.ListEntries();
        var (size, count) = bin.Query();
        return Task.FromResult(new HandlerEstimate(count > 0 || size > 0 ? JunkStatus.Ready : JunkStatus.Empty, size, count, null, entries));
    }

    /// <summary>Emptying is all or nothing (SHEmptyRecycleBin, every drive): only when the bin holds nothing the scan
    /// didn't show. Anything deleted since (files My Clutter just recycled, a document deleted a minute ago) would be
    /// destroyed with it, so then nothing is emptied and the user scans again. Checked twice: the totals (count and size
    /// never grew), and each index entry (name and deletion time) was there at the scan, so an item deleted after the
    /// scan is caught even when the user restored or emptied something else meanwhile and the totals didn't grow.</summary>
    public Task<HandlerCleanResult> CleanAsync(JunkRule rule, HandlerEstimate scanned, CancellationToken ct)
    {
        var (size, count) = bin.Query();
        if (count > scanned.ItemCount || size > scanned.SizeBytes)
            return Task.FromResult(new HandlerCleanResult(false, 0, GrewMessage));
        var now = bin.ListEntries();
        if (scanned.BinEntries is { } before)
        {
            if (now is null) return Task.FromResult(new HandlerCleanResult(false, 0, UncheckedMessage));
            if (HasNewEntries(before, now)) return Task.FromResult(new HandlerCleanResult(false, 0, GrewMessage));
        }
        else if (now is { Count: > 0 })
        {
            // The scan couldn't list the bin but it can be listed now: nothing to compare with, so don't guess.
            return Task.FromResult(new HandlerCleanResult(false, 0, UncheckedMessage));
        }
        return EmptyAsync(size);
    }

    /// <summary>Any entry in <paramref name="now"/> that the scan didn't see (same name and same deletion time).</summary>
    public static bool HasNewEntries(IReadOnlyList<RecycleBinEntry> scanned, IReadOnlyList<RecycleBinEntry> now)
    {
        var seen = new HashSet<(string, long)>(scanned.Select(e => (e.Name.ToUpperInvariant(), e.DeletedUtc.UtcTicks)));
        return now.Any(e => !seen.Contains((e.Name.ToUpperInvariant(), e.DeletedUtc.UtcTicks)));
    }

    /// <summary>Empties without comparing against a scan. Only for callers that showed the user the bin's contents
    /// themselves; the cleaner always goes through the checked overload above.</summary>
    public Task<HandlerCleanResult> CleanAsync(JunkRule rule, CancellationToken ct) => EmptyAsync(bin.Query().SizeBytes);

    private Task<HandlerCleanResult> EmptyAsync(long size)
    {
        var ok = bin.Empty();
        return Task.FromResult(new HandlerCleanResult(ok, ok ? size : 0, ok ? null : "The Recycle Bin couldn't be emptied."));
    }
}

/// <summary>Windows Update leftovers: DISM's component store cleanup (the supported way; never touch WinSxS directly).</summary>
/// <summary>The component store (WinSxS), analysed and cleaned by DISM. An analysis takes minutes, so a successful one
/// is reused for <see cref="AnalysisLifetime"/> by every handler on the same process runner (a scan creates new
/// handlers each time; the runner lives as long as the app or helper). Cleaning forgets it.</summary>
public sealed partial class ComponentStoreHandler(IProcessRunner runner, IFileSystem fs, TimeProvider? clock = null) : IJunkHandler
{
    public JunkHandler Kind => JunkHandler.ComponentStore;
    public static readonly TimeSpan AnalyzeTimeout = TimeSpan.FromMinutes(15);
    public static readonly TimeSpan CleanupTimeout = TimeSpan.FromHours(2);
    public static readonly TimeSpan AnalysisLifetime = TimeSpan.FromMinutes(10);

    private sealed class CachedAnalysis(DateTimeOffset at, HandlerEstimate estimate)
    {
        public DateTimeOffset At { get; } = at;
        public HandlerEstimate Estimate { get; } = estimate;
    }

    /// <summary>Last good analysis per process runner (weak: a runner that is gone takes its entry with it).</summary>
    private static readonly ConditionalWeakTable<IProcessRunner, CachedAnalysis> Analyses = new();

    private readonly TimeProvider _clock = clock ?? TimeProvider.System;

    private string Dism => fs.ExpandEnvironment(@"%WINDIR%\System32\dism.exe");

    public async Task<HandlerEstimate> EstimateAsync(JunkRule rule, CancellationToken ct)
    {
        var now = _clock.GetUtcNow();
        if (Analyses.TryGetValue(runner, out var cached) && now >= cached.At && now - cached.At < AnalysisLifetime)
            return cached.Estimate;

        var res = await runner.RunAsync(Dism, ["/online", "/cleanup-image", "/analyzecomponentstore"], AnalyzeTimeout, ct).ConfigureAwait(false);
        if (res.ExitCode != 0)
            return new HandlerEstimate(JunkStatus.Unavailable, 0, 0, "Needs administrator rights (the Clean My Windows helper).");
        var size = ParseReclaimable(res.StdOut);
        var recommended = RecommendedRegex().Match(res.StdOut) is { Success: true } m
            ? m.Groups[1].Value.StartsWith('Y') || m.Groups[1].Value.StartsWith('y')
            : size > 0;
        var estimate = recommended
            ? new HandlerEstimate(JunkStatus.Ready, size, 1, null)
            : new HandlerEstimate(JunkStatus.Empty, 0, 0, null);
        Analyses.AddOrUpdate(runner, new CachedAnalysis(_clock.GetUtcNow(), estimate));
        return estimate;
    }

    public async Task<HandlerCleanResult> CleanAsync(JunkRule rule, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        // Never killed by Stop or a dropped connection: a DISM servicing run cut off part-way can damage the component
        // store. Stop takes effect once it finishes; only the time limit ends it early.
        Analyses.Remove(runner); // whatever happens, the store is no longer what was analysed
        var res = await runner.RunAsync(Dism, ["/online", "/cleanup-image", "/startcomponentcleanup"], CleanupTimeout, CancellationToken.None).ConfigureAwait(false);
        return res.ExitCode == 0
            ? new HandlerCleanResult(true, 0, null) // DISM doesn't report bytes; callers measure free space before and after
            : new HandlerCleanResult(false, 0, $"DISM exited with code {res.ExitCode}.");
    }

    /// <summary>Sums "Backups and Disabled Features" and "Cache and Temporary Data" from /AnalyzeComponentStore.</summary>
    public static long ParseReclaimable(string output)
    {
        long total = 0;
        foreach (Match m in SizeLineRegex().Matches(output))
            total += ParseSize(m.Groups["num"].Value, m.Groups["unit"].Value);
        return total;
    }

    internal static long ParseSize(string num, string unit)
    {
        var n = num.Replace(',', '.');
        if (!double.TryParse(n, NumberStyles.Float, CultureInfo.InvariantCulture, out var v)) return 0;
        var mult = unit.ToUpperInvariant() switch
        {
            "KB" => 1024d,
            "MB" => 1024d * 1024,
            "GB" => 1024d * 1024 * 1024,
            "TB" => 1024d * 1024 * 1024 * 1024,
            _ => 1d,
        };
        return (long)(v * mult);
    }

    [GeneratedRegex(@"(Backups and Disabled Features|Cache and Temporary Data)\s*:\s*(?<num>[\d.,]+)\s*(?<unit>bytes|KB|MB|GB|TB)", RegexOptions.IgnoreCase)]
    private static partial Regex SizeLineRegex();

    [GeneratedRegex(@"Component Store Cleanup Recommended\s*:\s*(\w+)", RegexOptions.IgnoreCase)]
    private static partial Regex RecommendedRegex();
}

/// <summary>Delivery Optimization cache, emptied through Windows' own cmdlet.</summary>
public sealed class DeliveryOptimizationHandler(IProcessRunner runner, IFileSystem fs) : IJunkHandler
{
    public const string DefaultCache = @"%WINDIR%\ServiceProfiles\NetworkService\AppData\Local\Microsoft\Windows\DeliveryOptimization\Cache";
    public JunkHandler Kind => JunkHandler.DeliveryOptimization;

    private string CacheRoot(JunkRule rule) => fs.ExpandEnvironment(rule.Paths.Count > 0 ? rule.Paths[0] : DefaultCache);

    public Task<HandlerEstimate> EstimateAsync(JunkRule rule, CancellationToken ct)
    {
        var (size, count) = JunkHandlers.Measure(fs, CacheRoot(rule));
        return Task.FromResult(new HandlerEstimate(size > 0 ? JunkStatus.Ready : JunkStatus.Empty, size, count, null));
    }

    public async Task<HandlerCleanResult> CleanAsync(JunkRule rule, CancellationToken ct)
    {
        var (before, _) = JunkHandlers.Measure(fs, CacheRoot(rule));
        var ps = fs.ExpandEnvironment(@"%WINDIR%\System32\WindowsPowerShell\v1.0\powershell.exe");
        var res = await runner.RunAsync(ps, ["-NoProfile", "-NonInteractive", "-Command", "Delete-DeliveryOptimizationCache -Force"],
            TimeSpan.FromMinutes(10), ct).ConfigureAwait(false);
        if (res.ExitCode != 0) return new HandlerCleanResult(false, 0, $"Delivery Optimization cache couldn't be emptied (code {res.ExitCode}).");
        var (after, _) = JunkHandlers.Measure(fs, CacheRoot(rule));
        return new HandlerCleanResult(true, Math.Max(0, before - after), null);
    }
}

/// <summary>
/// The previous Windows install (Windows.old) and upgrade folders ($WINDOWS.~BT, $WINDOWS.~WS). Only these exact
/// folder names directly on a drive root are measured, whatever the rule's Paths say.
///
/// Spruce never deletes these itself: no takeown/icacls, no file-by-file delete. Cleaning hands the job to Windows' own
/// Disk Cleanup handlers ("Previous Installations", "Temporary Setup Files") through cleanmgr /sagerun, which know a real
/// setup folder from a look-alike, keep the tree's links and ACLs to themselves, and are language-independent. It is
/// refused while Windows is waiting for a restart (an upgrade or update in flight may still need $WINDOWS.~BT).
/// </summary>
public sealed class WindowsOldHandler(IProcessRunner runner, IFileSystem fs, IReparsePointProbe probe, IRegistry? registry = null) : IJunkHandler
{
    public static readonly IReadOnlyList<string> AllowedNames = ["Windows.old", "$WINDOWS.~BT", "$WINDOWS.~WS"];
    public JunkHandler Kind => JunkHandler.WindowsOld;

    public const string VolumeCaches = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\VolumeCaches";
    public static readonly IReadOnlyList<string> CleanupHandlers = ["Previous Installations", "Temporary Setup Files"];
    /// <summary>The /sagerun slot Spruce uses (0-9999). Its StateFlags values are removed again after the run.</summary>
    public const int SageSlot = 4211;
    public static string StateFlagsName => $"StateFlags{SageSlot:D4}";

    internal IReadOnlyList<string> Targets(JunkRule rule)
    {
        var raw = rule.Paths.Count > 0 ? rule.Paths : [@"%SystemDrive%\Windows.old"];
        var list = new List<string>();
        foreach (var p in raw)
        {
            var e = fs.ExpandEnvironment(p);
            if (!WinPath.TryNormalize(e, out var n)) continue;
            var parent = WinPath.Parent(n);
            if (parent is null || !WinPath.IsDriveRoot(parent)) continue;
            if (!AllowedNames.Contains(WinPath.FileName(n), StringComparer.OrdinalIgnoreCase)) continue;
            if (probe.IsReparsePoint(n)) continue;
            if (fs.DirectoryExists(n) && !list.Contains(n, WinPath.Comparer)) list.Add(n);
        }
        return list;
    }

    public Task<HandlerEstimate> EstimateAsync(JunkRule rule, CancellationToken ct)
    {
        long size = 0, count = 0;
        foreach (var t in Targets(rule))
        {
            var (s, c) = JunkHandlers.Measure(fs, t);
            size += s; count += c;
        }
        return Task.FromResult(new HandlerEstimate(count > 0 ? JunkStatus.Ready : JunkStatus.Empty, size, count,
            count > 0 ? "After this you can't go back to the previous version of Windows." : null));
    }

    /// <summary>Why Windows is waiting for a restart, or null. Any of these means setup or servicing may still need the folders.</summary>
    public static string? PendingRestartReason(IRegistry reg)
    {
        if (reg.KeyExists(RegHive.HKLM, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Component Based Servicing\RebootPending"))
            return "Windows is finishing an update and needs a restart first.";
        if (reg.KeyExists(RegHive.HKLM, @"SOFTWARE\Microsoft\Windows\CurrentVersion\WindowsUpdate\Auto Update\RebootRequired"))
            return "Windows Update needs a restart first.";
        if (reg.GetValue(RegHive.HKLM, @"SYSTEM\CurrentControlSet\Control\Session Manager", "PendingFileRenameOperations") is not null)
            return "Windows has file changes waiting for a restart.";
        if (reg.KeyExists(RegHive.HKLM, @"SYSTEM\Setup\MoSetup\Volatile") || reg.KeyExists(RegHive.HKLM, @"SYSTEM\Setup\Status\UnattendPasses"))
            return "A Windows upgrade is in progress.";
        return null;
    }

    public async Task<HandlerCleanResult> CleanAsync(JunkRule rule, CancellationToken ct)
    {
        if (registry is null) return new HandlerCleanResult(false, 0, "Not available in this edition.");
        if (PendingRestartReason(registry) is { } why) return new HandlerCleanResult(false, 0, why + " Restart the PC, then clean this again.");

        var targets = Targets(rule);
        long before = 0;
        foreach (var t in targets) before += JunkHandlers.Measure(fs, t).Size;

        var handlers = CleanupHandlers.Where(h => registry.KeyExists(RegHive.HKLM, VolumeCaches + "\\" + h)).ToList();
        if (handlers.Count == 0) return new HandlerCleanResult(false, 0, "Windows' Disk Cleanup isn't available on this PC. Use Settings > System > Storage > Temporary files.");
        var cleanmgr = fs.ExpandEnvironment(@"%WINDIR%\System32\cleanmgr.exe");
        if (!fs.FileExists(cleanmgr)) return new HandlerCleanResult(false, 0, "Windows' Disk Cleanup isn't installed. Use Settings > System > Storage > Temporary files.");

        try
        {
            foreach (var h in handlers)
                registry.SetValue(RegHive.HKLM, VolumeCaches + "\\" + h, StateFlagsName, new RegValue(RegValueKind.DWord, 2u));
            ct.ThrowIfCancellationRequested();
            // Not killed by Stop: Disk Cleanup removing a previous installation is left to finish.
            var res = await runner.RunAsync(cleanmgr, [$"/sagerun:{SageSlot}"], TimeSpan.FromHours(2), CancellationToken.None).ConfigureAwait(false);
            if (res.ExitCode != 0) return new HandlerCleanResult(false, 0, $"Disk Cleanup exited with code {res.ExitCode}.");
        }
        finally
        {
            foreach (var h in handlers)
            {
                try { registry.DeleteValue(RegHive.HKLM, VolumeCaches + "\\" + h, StateFlagsName); }
                catch (Exception e) when (e is UnauthorizedAccessException or IOException or ArgumentException) { }
            }
        }

        long after = 0;
        foreach (var t in targets) after += JunkHandlers.Measure(fs, t).Size;
        var left = Targets(rule);
        return new HandlerCleanResult(left.Count == 0, Math.Max(0, before - after),
            left.Count == 0 ? null : "Windows kept part of the previous installation (in use, or not one it recognises).");
    }
}
