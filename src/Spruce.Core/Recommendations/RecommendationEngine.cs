using Spruce.Core.Abstractions;
using Spruce.Core.Catalog;
using Spruce.Core.Clutter;
using Spruce.Core.Formatting;

namespace Spruce.Core.Recommendations;

/// <summary>The facts the rules look at. Null = unknown (the rule stays quiet).</summary>
public sealed record SystemSnapshot
{
    public DateTimeOffset NowUtc { get; init; }
    public long? DownloadsBytes { get; init; }
    public int? DownloadsCount { get; init; }
    public int? StartupEnabledCount { get; init; }
    public bool? DefenderAvailable { get; init; }
    public bool? DefenderRealTimeOn { get; init; }
    public DateTimeOffset? DefenderSignaturesUpdatedUtc { get; init; }
    public long? SystemDriveFreeBytes { get; init; }
    public long? SystemDriveTotalBytes { get; init; }
    public bool? RestartPending { get; init; }
    public long? RecycleBinBytes { get; init; }
    public long? RecycleBinItems { get; init; }
}

public enum RecommendationKind { Tip, Banner }

public sealed record Recommendation(string Id, int Priority, RecommendationKind Kind, string Title, string Detail, Module Target, string ActionLabel);

public sealed record RecommendationThresholds
{
    public long DownloadsBytes { get; init; } = 10L * 1024 * 1024 * 1024;   // FEATURES.md §10
    public int StartupItems { get; init; } = 10;
    public TimeSpan DefenderSignatureAge { get; init; } = TimeSpan.FromDays(3);
    public double DiskFreeFraction { get; init; } = 0.10;
    public long RecycleBinBytes { get; init; } = 5L * 1024 * 1024 * 1024;   // the tray's notice level
}

/// <summary>Fixed rules → at most five tips, most important first. No guessing, no "smart" wording.</summary>
public sealed class RecommendationEngine(RecommendationThresholds? thresholds = null)
{
    public const int MaxTips = 5;
    private readonly RecommendationThresholds _t = thresholds ?? new RecommendationThresholds();

    public IReadOnlyList<Recommendation> Evaluate(SystemSnapshot s)
    {
        var list = new List<Recommendation>();

        if (s.RestartPending == true)
            list.Add(new("restart-pending", 100, RecommendationKind.Banner, "Restart to finish installing updates",
                "Windows has updates waiting for a restart.", Module.SmartCare, "Restart"));

        if (s.DefenderAvailable == true && s.DefenderRealTimeOn == false)
            list.Add(new("defender-realtime-off", 95, RecommendationKind.Tip, "Real-time protection is off",
                "Microsoft Defender isn't checking files as they open.", Module.Protection, "Review"));

        if (s.DefenderAvailable == true && s.DefenderSignaturesUpdatedUtc is { } sig && s.NowUtc - sig > _t.DefenderSignatureAge)
        {
            var days = (int)Math.Floor((s.NowUtc - sig).TotalDays);
            list.Add(new("defender-signatures", 90, RecommendationKind.Tip, "Malware definitions are out of date",
                $"Microsoft Defender last updated them {days} days ago.", Module.Protection, "Update"));
        }

        if (s.SystemDriveFreeBytes is { } free && s.SystemDriveTotalBytes is { } total && total > 0)
        {
            var frac = free / (double)total;
            if (frac < _t.DiskFreeFraction)
                list.Add(new("disk-low", frac < 0.05 ? 92 : 80, RecommendationKind.Tip, "Your system drive is almost full",
                    $"Only {Bytes.Format(free)} of {Bytes.Format(total)} is free.", Module.SpaceLens, "Find what's using it"));
        }

        if (s.DownloadsBytes is { } dl && dl > _t.DownloadsBytes)
            list.Add(new("downloads-large", 60, RecommendationKind.Tip, $"Your Downloads folder is {Bytes.Format(dl)}",
                s.DownloadsCount is { } n ? $"{n:N0} items, many of them installers and archives you may not need." : "Old installers and archives add up.",
                Module.Clutter, "Review"));

        if (s.RecycleBinBytes is { } rb && rb > _t.RecycleBinBytes)
            list.Add(new("recycle-bin-large", 55, RecommendationKind.Tip, $"The Recycle Bin holds {Bytes.Format(rb)}",
                "Emptying it gives that space back.", Module.Cleanup, "Empty"));

        if (s.StartupEnabledCount is { } st && st > _t.StartupItems)
            list.Add(new("startup-many", 50, RecommendationKind.Tip, $"{st} apps start with Windows",
                "Turning some off makes sign-in faster.", Module.Performance, "Review"));

        return list.OrderByDescending(r => r.Priority).Take(MaxTips).ToList();
    }

    /// <summary>Gathers a snapshot from the live system. Each fact that throws stays null.</summary>
    public static async Task<SystemSnapshot> CollectAsync(SystemServices sys, TimeProvider? clock = null, CancellationToken ct = default)
    {
        clock ??= TimeProvider.System;
        T? Try<T>(Func<T> f) where T : struct { try { return f(); } catch (Exception e) when (e is not OperationCanceledException) { return null; } }

        var dl = Try(() => { var r = new DownloadsAnalyzer(sys.Core.Files, clock).Analyze(ct: ct); return (r.TotalBytes, r.FileCount); });
        DriveInfoLite? drive = null;
        try { drive = sys.Machine.Drives().FirstOrDefault(x => x.IsSystem); } catch (Exception e) when (e is not OperationCanceledException) { }
        var sysDrive = drive is null ? ((long, long)?)null : (drive.FreeBytes, drive.TotalBytes);
        DefenderStatus? def = null;
        try { def = await sys.Defender.GetStatusAsync(ct).ConfigureAwait(false); } catch (Exception e) when (e is not OperationCanceledException) { }
        var bin = Try(() => sys.RecycleBin.Query());

        return new SystemSnapshot
        {
            NowUtc = clock.GetUtcNow(),
            DownloadsBytes = dl?.TotalBytes,
            DownloadsCount = dl?.FileCount,
            StartupEnabledCount = Try(() => sys.Startup.List().Count(i => i.Enabled)),
            DefenderAvailable = def?.Available,
            DefenderRealTimeOn = def?.RealTimeOn,
            DefenderSignaturesUpdatedUtc = def?.SignaturesUpdatedUtc,
            SystemDriveFreeBytes = sysDrive?.Item1,
            SystemDriveTotalBytes = sysDrive?.Item2,
            RestartPending = Try(() => sys.Machine.RestartPending()),
            RecycleBinBytes = bin?.SizeBytes,
            RecycleBinItems = bin?.ItemCount,
        };
    }
}
