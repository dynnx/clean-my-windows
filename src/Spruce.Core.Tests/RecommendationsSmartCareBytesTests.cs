using Spruce.Core.Abstractions;
using Spruce.Core.Catalog;
using Spruce.Core.Formatting;
using Spruce.Core.Recommendations;
using Spruce.Core.SmartCare;
using Spruce.Core.Tests.Fakes;
using static Spruce.Core.Tests.TestCatalog;

namespace Spruce.Core.Tests;

public sealed class RecommendationsTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 7, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Healthy_pc_gets_no_tips()
    {
        var tips = new RecommendationEngine().Evaluate(new SystemSnapshot
        {
            NowUtc = Now, DownloadsBytes = 1L << 30, StartupEnabledCount = 6, DefenderAvailable = true, DefenderRealTimeOn = true,
            DefenderSignaturesUpdatedUtc = Now.AddHours(-5), SystemDriveFreeBytes = 400L << 30, SystemDriveTotalBytes = 1000L << 30,
            RestartPending = false, RecycleBinBytes = 100L << 20,
        });
        Assert.Empty(tips);
    }

    [Fact]
    public void Every_rule_fires_and_at_most_five_come_back_most_important_first()
    {
        var tips = new RecommendationEngine().Evaluate(new SystemSnapshot
        {
            NowUtc = Now, DownloadsBytes = 38L << 30, DownloadsCount = 1204, StartupEnabledCount = 12, DefenderAvailable = true,
            DefenderRealTimeOn = false, DefenderSignaturesUpdatedUtc = Now.AddDays(-9), SystemDriveFreeBytes = 30L << 30,
            SystemDriveTotalBytes = 1000L << 30, RestartPending = true, RecycleBinBytes = 6L << 30,
        });
        Assert.Equal(RecommendationEngine.MaxTips, tips.Count);
        Assert.Equal(["restart-pending", "defender-realtime-off", "disk-low", "defender-signatures", "downloads-large"], tips.Select(t => t.Id));
        Assert.Equal("Your Downloads folder is 38 GB", tips[4].Title);
        Assert.Equal(Module.Clutter, tips[4].Target);
        Assert.Equal("Microsoft Defender last updated them 9 days ago.", tips[3].Detail);
        Assert.Equal(RecommendationKind.Banner, tips[0].Kind);
    }

    [Theory]
    [InlineData(11, true)]
    [InlineData(10, false)]
    public void Startup_threshold(int count, bool fires)
    {
        var tips = new RecommendationEngine().Evaluate(new SystemSnapshot { NowUtc = Now, StartupEnabledCount = count });
        Assert.Equal(fires, tips.Any(t => t.Id == "startup-many" && t.Title == $"{count} apps start with Windows"));
    }

    [Fact]
    public void Unknown_facts_stay_quiet_and_recycle_bin_rule_fires()
    {
        var tips = new RecommendationEngine().Evaluate(new SystemSnapshot { NowUtc = Now, RecycleBinBytes = 6L << 30, DefenderSignaturesUpdatedUtc = Now.AddDays(-30) });
        var t = Assert.Single(tips); // defender availability unknown → no signature tip
        Assert.Equal("The Recycle Bin holds 6 GB", t.Title);
    }

    [Fact]
    public async Task Snapshot_is_collected_from_services()
    {
        var sys = new FakeSystem();
        sys.Files.AddFile(@"C:\Users\bob\Downloads\x.iso", 12L << 30);
        sys.Startup.AddMany(11).AddMany(3, enabled: false);
        sys.Machine.Pending = true;
        sys.RecycleBin.SizeBytes = 42;
        var snap = await RecommendationEngine.CollectAsync(sys.AllServices, sys.Clock);
        Assert.Equal(12L << 30, snap.DownloadsBytes);
        Assert.Equal(11, snap.StartupEnabledCount);
        Assert.True(snap.RestartPending);
        Assert.Equal(42, snap.RecycleBinBytes);
        Assert.Equal(400_000_000_000, snap.SystemDriveFreeBytes);
        Assert.Equal(sys.Clock.Now, snap.NowUtc);
    }
}

public sealed class SmartCareTests
{
    private sealed class SlowScanner(Module m, int steps, Exception? fail = null) : ISmartCareScanner
    {
        public Module Module => m;
        public double Weight => 1;
        public async Task<SmartCareCard> ScanAsync(IProgress<SmartCareTick> progress, CancellationToken ct)
        {
            for (var i = 1; i <= steps; i++)
            {
                await Task.Delay(5, ct);
                progress.Report(new SmartCareTick(i / (double)steps, $"{m} {i}"));
                if (fail is not null && i == steps / 2) throw fail;
            }
            return new SmartCareCard(m, m.ToString(), "1", null, "done", null);
        }
    }

    [Fact]
    public async Task Default_orchestrator_runs_every_module_in_parallel_and_reports_monotonic_progress()
    {
        var sys = new FakeSystem();
        var old = sys.Clock.Now.AddDays(-3);
        sys.Files.AddFile(@"C:\Users\bob\AppData\Local\Temp\a.tmp", 4_520_328_069, old);
        sys.Files.AddFile(@"C:\Users\bob\Videos\movie.mkv", 2L << 30, old);
        sys.Defender.Threats.Add(new DefenderThreat(1, "Trojan:Win32/Test", "Severe", [@"C:\x.exe"], true));
        sys.Startup.AddMany(12);
        sys.Winget.Upgrades.Add(new WingetPackage("Mozilla.Firefox", "Firefox", "132.0", "133.0", "winget"));
        sys.Machine.Pending = true;
        var catalog = new CatalogBundle([], [Junk("temp", "%TEMP%", minAgeHours: 24)]);

        var seen = new List<double>();
        var result = await SmartCareOrchestrator.CreateDefault(sys.AllServices, catalog, sys.Clock, sys.Files)
            .RunAsync(new SyncProgress<SmartCareProgress>(p => { lock (seen) seen.Add(p.Fraction); }));

        Assert.False(result.Cancelled);
        Assert.All(result.Modules, m => Assert.Null(m.Error));
        var cards = result.Cards.ToDictionary(c => c.Module);
        Assert.Equal(("4.21", "GB"), (cards[Module.Cleanup].Value, cards[Module.Cleanup].Unit));
        Assert.Equal("1", cards[Module.Protection].Value);
        Assert.Equal("threat", cards[Module.Protection].Unit);
        Assert.Equal("2", cards[Module.Performance].Value); // more than 10 startup items + restart pending
        Assert.Equal("1", cards[Module.Applications].Value);
        Assert.Equal("in 2 large and old files", cards[Module.Clutter].Sub); // the temp file is over 100 MB too
        Assert.Contains(result.Recommendations, r => r.Id == "restart-pending");
        Assert.Equal(1.0, seen.Max(), 3);
        for (var i = 1; i < seen.Count; i++) Assert.True(seen[i] >= seen[i - 1], "progress went backwards");
    }

    [Fact]
    public async Task One_failing_scanner_does_not_stop_the_others()
    {
        var result = await new SmartCareOrchestrator([
            new SlowScanner(Module.Cleanup, 6),
            new SlowScanner(Module.Protection, 6, new InvalidOperationException("WMI is broken")),
            new SlowScanner(Module.Applications, 6),
        ]).RunAsync();
        Assert.Equal(2, result.Cards.Count());
        Assert.Equal("WMI is broken", result.Modules.Single(m => m.Module == Module.Protection).Error);
    }

    [Fact]
    public async Task Cancel_stops_every_scanner()
    {
        using var cts = new CancellationTokenSource();
        var orchestrator = new SmartCareOrchestrator([new SlowScanner(Module.Cleanup, 1000), new SlowScanner(Module.Clutter, 1000)]);
        var run = orchestrator.RunAsync(null, cts.Token);
        cts.CancelAfter(50);
        var result = await run;
        Assert.True(result.Cancelled);
        Assert.All(result.Modules, m => Assert.True(m.Cancelled));
    }
}

public sealed class BytesTests
{
    [Theory]
    [InlineData(0L, "0 B")]
    [InlineData(999L, "999 B")]
    [InlineData(1000L, "0.98 KB")]
    [InlineData(1536L, "1.5 KB")]
    [InlineData(12L * 1024, "12 KB")]
    [InlineData(640L * 1024 * 1024, "640 MB")]
    [InlineData(4_520_328_069L, "4.21 GB")]
    [InlineData(19_756_849_561L, "18.4 GB")]
    [InlineData(412L * 1024 * 1024 * 1024, "412 GB")]
    [InlineData(1_048_064L, "1 MB")]             // 1023.5 KB never shows four digits
    [InlineData(1L << 40, "1 TB")]
    [InlineData(-2048L, "-2 KB")]
    [InlineData(long.MaxValue, "8 EB")]
    public void Formats_like_the_prototype(long bytes, string expected) => Assert.Equal(expected, Bytes.Format(bytes));

    [Fact]
    public void Splits_number_and_unit() => Assert.Equal(("4.21", "GB"), Bytes.Split(4_520_328_069L));
}
