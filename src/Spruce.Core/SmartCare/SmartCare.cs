using Spruce.Core.Abstractions;
using Spruce.Core.Catalog;
using Spruce.Core.Cleanup;
using Spruce.Core.Clutter;
using Spruce.Core.Formatting;
using Spruce.Core.IO;
using Spruce.Core.Recommendations;

namespace Spruce.Core.SmartCare;

/// <summary>A result card: big number + unit ("4.21" "GB") or a word ("Safe"), a label and a sub line.</summary>
public sealed record SmartCareCard(Module Module, string Label, string Value, string? Unit, string Sub, object? Payload)
{
    /// <summary>True when the card has something to act on (drives the Run button).</summary>
    public bool HasWork { get; init; }
}

public sealed record SmartCareTick(double Fraction, string? Ticker);

public interface ISmartCareScanner
{
    Module Module { get; }
    /// <summary>Share of the combined progress bar (relative to the other scanners).</summary>
    double Weight { get; }
    Task<SmartCareCard> ScanAsync(IProgress<SmartCareTick> progress, CancellationToken ct);
}

public sealed record SmartCareProgress(double Fraction, Module Module, string? Ticker);

public sealed record ModuleOutcome(Module Module, SmartCareCard? Card, string? Error, bool Cancelled, TimeSpan Elapsed);

public sealed record SmartCareResult(IReadOnlyList<ModuleOutcome> Modules, IReadOnlyList<Recommendation> Recommendations, bool Cancelled)
{
    public IEnumerable<SmartCareCard> Cards => Modules.Where(m => m.Card is not null).Select(m => m.Card!);
}

/// <summary>
/// Runs every scanner at once on the thread pool and folds their progress into one 0..1 value (weighted), with the
/// latest ticker line for the path ticker. One scanner failing doesn't stop the others; cancelling stops all.
/// </summary>
public sealed class SmartCareOrchestrator(IEnumerable<ISmartCareScanner> scanners, Func<CancellationToken, Task<IReadOnlyList<Recommendation>>>? recommendations = null)
{
    private readonly IReadOnlyList<ISmartCareScanner> _scanners = scanners.ToList();

    public async Task<SmartCareResult> RunAsync(IProgress<SmartCareProgress>? progress = null, CancellationToken ct = default)
    {
        var gate = new Lock();
        var fractions = new double[_scanners.Count];
        var totalWeight = _scanners.Sum(s => Math.Max(0.0001, s.Weight));
        var lastReported = -1.0;

        void Report(int i, SmartCareTick t)
        {
            // Reported inside the lock so callbacks arrive in order and the value never goes backwards.
            // (A UI Progress<T> only posts, so this doesn't block on the UI thread.)
            lock (gate)
            {
                fractions[i] = Math.Clamp(Math.Max(fractions[i], t.Fraction), 0, 1);
                var combined = 0.0;
                for (var k = 0; k < fractions.Length; k++) combined += fractions[k] * Math.Max(0.0001, _scanners[k].Weight);
                combined = Math.Max(lastReported, combined / totalWeight);
                lastReported = combined;
                progress?.Report(new SmartCareProgress(combined, _scanners[i].Module, t.Ticker));
            }
        }

        var tasks = _scanners.Select((s, i) => Task.Run(async () =>
        {
            var started = DateTimeOffset.UtcNow;
            try
            {
                var card = await s.ScanAsync(new SyncProgress<SmartCareTick>(t => Report(i, t)), ct).ConfigureAwait(false);
                Report(i, new SmartCareTick(1, null));
                return new ModuleOutcome(s.Module, card, null, false, DateTimeOffset.UtcNow - started);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                return new ModuleOutcome(s.Module, null, null, true, DateTimeOffset.UtcNow - started);
            }
            catch (Exception e)
            {
                Report(i, new SmartCareTick(1, null));
                return new ModuleOutcome(s.Module, null, e.Message, false, DateTimeOffset.UtcNow - started);
            }
        }, CancellationToken.None)).ToList();

        var outcomes = await Task.WhenAll(tasks).ConfigureAwait(false);
        IReadOnlyList<Recommendation> recs = [];
        if (recommendations is not null && !ct.IsCancellationRequested)
        {
            try { recs = await recommendations(ct).ConfigureAwait(false); }
            catch (Exception e) when (e is not OperationCanceledException) { }
            catch (OperationCanceledException) { }
        }
        return new SmartCareResult(outcomes, recs, ct.IsCancellationRequested);
    }

    /// <summary>The standard five scanners (Cleanup, Protection, Performance, Applications, Clutter) plus recommendations.</summary>
    public static SmartCareOrchestrator CreateDefault(SystemServices sys, CatalogBundle catalog, TimeProvider? clock = null,
        IReparsePointProbe? probe = null, IReadOnlyList<string>? clutterRoots = null)
    {
        clock ??= TimeProvider.System;
        var scanners = new ISmartCareScanner[]
        {
            new CleanupScanner(new JunkScanner(sys.Core.Files, sys.RunningApps, sys.RecycleBin, clock,
                JunkHandlers.CreateDefault(sys.Core, sys.RecycleBin, probe), probe), catalog.Junk.Where(r => r.Risk != Risk.Expert).ToList()),
            new ProtectionScanner(sys.Defender),
            new PerformanceScanner(sys.Startup, sys.Machine),
            new ApplicationsScanner(sys.Winget),
            new ClutterScanner(sys.Core.Files, clock, clutterRoots ?? [@"%USERPROFILE%"]),
        };
        var engine = new RecommendationEngine();
        return new SmartCareOrchestrator(scanners, async ct => engine.Evaluate(await RecommendationEngine.CollectAsync(sys, clock, ct).ConfigureAwait(false)));
    }
}

/// <summary>IProgress that calls back on the reporting thread (Progress&lt;T&gt; would post to a sync context).</summary>
public sealed class SyncProgress<T>(Action<T> report) : IProgress<T>
{
    public void Report(T value) => report(value);
}

// ── standard scanners ──

/// <summary>Smart Care's junk part. <see cref="SmartCareOrchestrator.CreateDefault"/> leaves Expert rules (Prefetch) out:
/// Smart Care never cleans them.</summary>
public sealed class CleanupScanner(JunkScanner scanner, IReadOnlyList<JunkRule> rules) : ISmartCareScanner
{
    public Module Module => Module.Cleanup;
    public double Weight => 3;

    public async Task<SmartCareCard> ScanAsync(IProgress<SmartCareTick> progress, CancellationToken ct)
    {
        var report = await scanner.ScanAsync(rules, new SyncProgress<JunkScanProgress>(p => progress.Report(new SmartCareTick(p.Fraction, p.CurrentPath ?? p.RuleName))), ct).ConfigureAwait(false);
        var (num, unit) = Bytes.Split(report.SelectedBytes);
        var close = report.AppsToClose.Count();
        return new SmartCareCard(Module.Cleanup, "Cleanup", num, unit, close > 0 ? $"junk to remove · close {close} app{(close == 1 ? "" : "s")} for more" : "junk to remove", report)
        { HasWork = report.SelectedBytes > 0 };
    }
}

public sealed class ProtectionScanner(IDefender defender) : ISmartCareScanner
{
    public Module Module => Module.Protection;
    public double Weight => 1;

    public async Task<SmartCareCard> ScanAsync(IProgress<SmartCareTick> progress, CancellationToken ct)
    {
        progress.Report(new SmartCareTick(0.1, "Microsoft Defender"));
        var status = await defender.GetStatusAsync(ct).ConfigureAwait(false);
        if (!status.Available)
            return new SmartCareCard(Module.Protection, "Protection", "Unavailable", null, "Microsoft Defender isn't running", status);
        progress.Report(new SmartCareTick(0.6, "Threat history"));
        var threats = (await defender.GetThreatsAsync(ct).ConfigureAwait(false)).Where(t => t.Active).ToList();
        return threats.Count == 0
            ? new SmartCareCard(Module.Protection, "Protection", "Safe", null, "No threats found", status)
            : new SmartCareCard(Module.Protection, "Protection", threats.Count.ToString(System.Globalization.CultureInfo.InvariantCulture),
                threats.Count == 1 ? "threat" : "threats", "found by Microsoft Defender", threats) { HasWork = true };
    }
}

public sealed class PerformanceScanner(IStartupItems startup, IMachineState machine) : ISmartCareScanner
{
    public Module Module => Module.Performance;
    public double Weight => 1;
    public const int StartupThreshold = 10;

    public Task<SmartCareCard> ScanAsync(IProgress<SmartCareTick> progress, CancellationToken ct)
    {
        progress.Report(new SmartCareTick(0.2, "Startup items"));
        var enabled = startup.List().Where(i => i.Enabled).ToList();
        ct.ThrowIfCancellationRequested();
        var tasks = 0;
        if (enabled.Count > StartupThreshold) tasks++;
        if (enabled.Any(i => string.Equals(i.Impact, "High", StringComparison.OrdinalIgnoreCase))) tasks++;
        progress.Report(new SmartCareTick(0.7, "Pending restart"));
        if (machine.RestartPending()) tasks++;
        return Task.FromResult(new SmartCareCard(Module.Performance, "Performance", tasks.ToString(System.Globalization.CultureInfo.InvariantCulture),
            tasks == 1 ? "task" : "tasks", "to speed things up", enabled) { HasWork = tasks > 0 });
    }
}

public sealed class ApplicationsScanner(IWinget winget) : ISmartCareScanner
{
    public Module Module => Module.Applications;
    public double Weight => 2;

    public async Task<SmartCareCard> ScanAsync(IProgress<SmartCareTick> progress, CancellationToken ct)
    {
        if (!winget.IsAvailable)
            return new SmartCareCard(Module.Applications, "Applications", "0", "updates", "App Installer isn't available", null);
        progress.Report(new SmartCareTick(0.2, "Checking for app updates"));
        var ups = await winget.ListUpgradesAsync(ct).ConfigureAwait(false);
        return new SmartCareCard(Module.Applications, "Applications", ups.Count.ToString(System.Globalization.CultureInfo.InvariantCulture),
            ups.Count == 1 ? "update" : "updates", "ready to install", ups) { HasWork = ups.Count > 0 };
    }
}

public sealed record ClutterSummary(LargeOldReport LargeOld, DownloadsReport Downloads);

public sealed class ClutterScanner(IFileSystem fs, TimeProvider clock, IReadOnlyList<string> roots) : ISmartCareScanner
{
    public Module Module => Module.Clutter;
    public double Weight => 2;

    public Task<SmartCareCard> ScanAsync(IProgress<SmartCareTick> progress, CancellationToken ct)
    {
        progress.Report(new SmartCareTick(0.05, "Downloads"));
        var downloads = new DownloadsAnalyzer(fs, clock).Analyze(ct: ct);
        progress.Report(new SmartCareTick(0.3, null));
        var large = new LargeOldFinder(fs, clock).Find(roots, null, new SyncProgress<string>(p => progress.Report(new SmartCareTick(0.5, p))), ct);
        var (num, unit) = Bytes.Split(large.TotalBytes);
        return Task.FromResult(new SmartCareCard(Module.Clutter, "My Clutter", num, unit,
            $"in {large.Items.Count:N0} large and old files", new ClutterSummary(large, downloads)) { HasWork = large.Items.Count > 0 });
    }
}
