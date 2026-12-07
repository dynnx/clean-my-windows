using Spruce.Core.Abstractions;

namespace Spruce.Core.Tests.Fakes;

/// <summary>Every fake wired together, with SystemAccess / SystemServices bundles and a canonical snapshot.</summary>
public sealed class FakeSystem
{
    public FakeClock Clock { get; } = new(new DateTimeOffset(2026, 12, 7, 12, 0, 0, TimeSpan.Zero));
    public FakeRegistry Registry { get; } = new();
    public FakeServiceControl Services { get; } = new();
    public FakeScheduledTasks Tasks { get; } = new();
    public FakeAppxPackages Appx { get; } = new();
    public FakeProcessRunner Processes { get; } = new();
    public FakeFileSystem Files { get; } = new();
    public FakeRestorePoints RestorePoints { get; } = new();
    public FakeSystemInfo Info { get; } = new();
    public FakeRunningApps RunningApps { get; } = new();
    public FakeRecycleBin RecycleBin { get; } = new();
    public FakeDefender Defender { get; } = new();
    public FakeStartupItems Startup { get; } = new();
    public FakeInstalledApps InstalledApps { get; } = new();
    public FakeWinget Winget { get; } = new();
    public FakeMachineState Machine { get; } = new();
    public FakeImageDecoder Images { get; } = new();

    public FakeSystem()
    {
        RestorePoints.Clock = Clock;
        Defender.Status = Defender.Status with { SignaturesUpdatedUtc = Clock.Now, LastQuickScanUtc = Clock.Now };
    }

    public SystemAccess Access => new(Registry, Services, Tasks, Appx, Processes, Files, RestorePoints, Info);

    public SystemServices AllServices => new(Access, RunningApps, RecycleBin, Defender, Startup, InstalledApps, Winget, Machine, Images);

    /// <summary>Registry + services + tasks + Store apps in one canonical string.</summary>
    public string Snapshot() => SnapshotText.Join(Registry.Snapshot(), Services.Snapshot(), Tasks.Snapshot(), Appx.Snapshot());
}
