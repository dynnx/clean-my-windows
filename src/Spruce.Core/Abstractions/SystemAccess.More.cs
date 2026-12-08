namespace Spruce.Core.Abstractions;

public interface IRunningApps
{
    bool IsRunning(string processName);                       // "chrome" (no .exe)
    IReadOnlyList<RunningApp> TopByUsage(int count);           // Performance "heavy consumers"
    bool TryQuit(int processId);                               // polite close (WM_CLOSE), never kill
}
public sealed record RunningApp(int ProcessId, string Name, string? Title, double CpuPercent, long WorkingSetBytes);

public interface IRecycleBin
{
    (long SizeBytes, long ItemCount) Query();
    bool Empty();
    /// <summary>The bin's index entries on every drive (Windows: each <c>$I*</c> file in <c>X:\$Recycle.Bin\&lt;SID&gt;</c>,
    /// with the deletion time written inside it). Null = can't be listed here. Emptying compares this with what the
    /// scan saw and refuses when anything is new (polish plan 0.5).</summary>
    IReadOnlyList<RecycleBinEntry>? ListEntries() => null;
}

/// <summary>One item in the Recycle Bin: its index file (<c>C:\$IAB12CD.txt</c>: drive and <c>$I</c> name) and when it was
/// deleted. The pair identifies the item: a name Windows reuses later comes with a new deletion time.</summary>
public sealed record RecycleBinEntry(string Name, DateTimeOffset DeletedUtc);

public enum DefenderScanKind { Quick, Full }
public sealed record DefenderStatus(bool Available, bool RealTimeOn, DateTimeOffset? SignaturesUpdatedUtc, string? EngineVersion, DateTimeOffset? LastQuickScanUtc);
public sealed record DefenderThreat(long ThreatId, string Name, string Severity, IReadOnlyList<string> Resources, bool Active);

public interface IDefender
{
    Task<DefenderStatus> GetStatusAsync(CancellationToken ct);
    Task ScanAsync(DefenderScanKind kind, IProgress<double>? progress, CancellationToken ct);
    Task<IReadOnlyList<DefenderThreat>> GetThreatsAsync(CancellationToken ct);
    Task<bool> RemoveThreatsAsync(CancellationToken ct);
    Task<bool> UpdateSignaturesAsync(CancellationToken ct);
}

public enum StartupSource { RunKeyUser, RunKeyMachine, StartupFolderUser, StartupFolderAll, ScheduledTaskLogon, StoreApp }
public sealed record StartupItem(string Id, string Name, string? Publisher, string Command, StartupSource Source, bool Enabled, string? Impact);

public interface IStartupItems
{
    IReadOnlyList<StartupItem> List();
    void SetEnabled(string id, bool enabled);   // uses the same StartupApproved mechanism Task Manager uses
}

public enum InstalledAppKind { Win32, Store }
public sealed record InstalledApp(string Id, string Name, string? Publisher, string? Version, long? SizeBytes, DateTimeOffset? InstallDate,
    DateTimeOffset? LastUsed, InstalledAppKind Kind, string? UninstallCommand, string? QuietUninstallCommand, string? InstallLocation, string? WingetId);
public sealed record Leftover(string Path, LeftoverKind Kind, long SizeBytes);
public enum LeftoverKind { Folder, File, RegistryKey, Shortcut, Service, ScheduledTask }

public interface IInstalledApps
{
    IReadOnlyList<InstalledApp> List();
    Task<bool> UninstallAsync(InstalledApp app, CancellationToken ct);  // runs the app's own uninstaller
    IReadOnlyList<Leftover> FindLeftovers(InstalledApp app);            // only after uninstall, only paths whose name matches the app/publisher
}

public sealed record WingetPackage(string Id, string Name, string? InstalledVersion, string? AvailableVersion, string Source);

public interface IWinget
{
    bool IsAvailable { get; }
    Task<IReadOnlyList<WingetPackage>> ListUpgradesAsync(CancellationToken ct);
    Task<bool> UpgradeAsync(string id, IProgress<double>? progress, CancellationToken ct);
    Task<bool> InstallAsync(string id, IProgress<double>? progress, CancellationToken ct);
}

/// <summary>A local fixed drive. IsSsd: known to be solid state (false also when unknown). Ssd: true/false when Windows said,
/// null when it couldn't tell. FileSystem: "NTFS", "ReFS", "FAT32"… (null: not read).</summary>
public sealed record DriveInfoLite(string Name, string? Label, long TotalBytes, long FreeBytes, bool IsSystem, bool IsSsd,
    string? FileSystem = null, bool? Ssd = null);
public sealed record MetricsSnapshot(double CpuPercent, long MemoryUsedBytes, long MemoryTotalBytes, long NetDownBytesPerSec, long NetUpBytesPerSec,
    int? BatteryPercent, bool? OnBattery);

public interface IMachineState
{
    IReadOnlyList<DriveInfoLite> Drives();
    MetricsSnapshot Sample();          // call about once a second; first call may return zeros for rates
    bool RestartPending();
    bool TryTrimStandbyMemory();       // "Free up RAM": empties the standby list (needs admin)
}

/// <summary>Decodes an image file to an 9x8 grayscale thumbnail for dHash. Null if not an image or unreadable.</summary>
public interface IImageDecoder
{
    byte[]? DecodeGray9x8(string path);
}

/// <summary>Everything beyond the basic SystemAccess bundle. Engine features take what they need.</summary>
public sealed record SystemServices(
    SystemAccess Core,
    IRunningApps RunningApps,
    IRecycleBin RecycleBin,
    IDefender Defender,
    IStartupItems Startup,
    IInstalledApps InstalledApps,
    IWinget Winget,
    IMachineState Machine,
    IImageDecoder Images);
