using Spruce.Presentation.Demo;
using Spruce.Presentation.Infrastructure;
using Spruce.Presentation.Models;
using Spruce.Presentation.Services;
using Spruce.Presentation.ViewModels;

namespace Spruce.Presentation.Tests;

public sealed class FakeClock(DateTimeOffset now) : IClock
{
    public DateTimeOffset Now { get; set; } = now;
    public DateOnly Today => DateOnly.FromDateTime(Now.DateTime);
    public static FakeClock On(int year, int month, int day) => new(new DateTimeOffset(year, month, day, 10, 0, 0, TimeSpan.Zero));
}

public sealed class RecordingSound : ISoundService
{
    public List<SoundEvent> Played { get; } = [];
    public bool IsEnabled { get; set; } = true;
    public bool HolidayLayer { get; set; }
    public void Play(SoundEvent sound) { if (IsEnabled) Played.Add(sound); }
    /// <summary>Played events without the throttled scan ticks.</summary>
    public List<SoundEvent> Meaningful => Played.Where(s => s != SoundEvent.Tick).ToList();
}

/// <summary>A scan service whose scan and run the test controls step by step.</summary>
public sealed class ScriptedScanService : IScanService
{
    public TaskCompletionSource<ModuleScanResult> Scan { get; private set; } = New<ModuleScanResult>();
    public TaskCompletionSource<RunSummary> Run { get; private set; } = New<RunSummary>();
    public IProgress<ScanProgress>? ScanProgress { get; private set; }
    public IProgress<RunProgress>? RunProgress { get; private set; }
    public CancellationToken ScanToken { get; private set; }
    public CancellationToken RunToken { get; private set; }
    public IReadOnlyCollection<string>? RunIds { get; private set; }
    public int ScanCalls { get; private set; }

    private static TaskCompletionSource<T> New<T>() => new();

    public async Task<ModuleScanResult> ScanAsync(ModuleId module, IProgress<ScanProgress> progress, CancellationToken ct)
    {
        ScanCalls++;
        if (Scan.Task.IsCompleted) Scan = New<ModuleScanResult>();
        ScanProgress = progress;
        ScanToken = ct;
        var tcs = Scan;
        using (ct.Register(() => tcs.TrySetCanceled(ct)))
        {
            return await tcs.Task;
        }
    }

    public async Task<RunSummary> RunAsync(ModuleId module, IReadOnlyCollection<string> selectedItemIds, IProgress<RunProgress> progress, CancellationToken ct)
    {
        if (Run.Task.IsCompleted) Run = New<RunSummary>();
        RunIds = selectedItemIds;
        RunProgress = progress;
        RunToken = ct;
        var tcs = Run;
        using (ct.Register(() => tcs.TrySetCanceled(ct)))
        {
            return await tcs.Task;
        }
    }

    public Task<IReadOnlyList<Recommendation>> GetRecommendationsAsync(CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<Recommendation>>([new("r1", "Tip", "Detail", ModuleId.Clutter)]);

    public static ModuleScanResult SampleResult() => new(
        ModuleId.Cleanup, "6 GB of junk", "Review or clean.",
        [
            new ResultCard("junk", "System junk", 5_000_000_000, "bytes", null, "temp"),
            new ResultCard("browsers", "Browser caches", 1_000_000_000, "bytes", null, "caches"),
        ],
        [
            new ReviewCategory("temp", "Temp", "junk",
            [
                new ReviewItem("t1", "a.tmp", SizeBytes: 3_000_000_000),
                new ReviewItem("t2", "b.tmp", SizeBytes: 2_000_000_000),
            ]),
            new ReviewCategory("edge", "Edge", "browsers",
            [
                new ReviewItem("e1", "Edge cache", SizeBytes: 1_000_000_000),
                new ReviewItem("e2", "Windows.old", SizeBytes: 9_000_000_000, Risk: Risk.Moderate, Selected: false),
            ]),
        ]);
}

public static class TestEnv
{
    /// <summary>xunit installs its own SynchronizationContext; drop it so view-model progress runs inline.</summary>
    public static void NoSyncContext() => SynchronizationContext.SetSynchronizationContext(null);

    public static ModuleFlowViewModel Flow(IScanService scan, RecordingSound sound, Func<bool>? holiday = null) =>
        new(ModuleCatalog.Get(ModuleId.Cleanup), scan, sound, FakeClock.On(2026, 11, 20), holiday ?? (() => false), millis: () => 0);

    public static (ShellViewModel Shell, RecordingSound Sound, InMemorySettingsStore Store, FakeClock Clock) Shell(FakeClock clock, AppSettings? settings = null)
    {
        NoSyncContext();
        var sound = new RecordingSound();
        var store = new InMemorySettingsStore(settings ?? new AppSettings(OnboardingSeen: true));
        var services = DemoServices.Create(new DemoTiming(0), clock, store, sound);
        return (new ShellViewModel(services, isDemo: true), sound, store, clock);
    }
}
