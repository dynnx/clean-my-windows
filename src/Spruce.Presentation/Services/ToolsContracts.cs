using Spruce.Presentation.Models;

namespace Spruce.Presentation.Services;

// ---------- My Tools (the tool grid page) ----------
// The contract between the My Tools page (ToolsViewModel) and the PC (ClientToolsService, DemoToolsService).
// Rules every implementation keeps (PLAN.md §5, HELPER.md):
//  - Reads run as the signed-in user wherever Windows allows it; only changes go to the helper.
//  - The helper only takes fixed choices (a provider id, a validated hosts entry list, ids from its own scan),
//    never a path, a command line or a script.
//  - Every change is recorded so it can be undone (Settings › Undo history), and a restore point is made first
//    where the change touches system settings.

/// <summary>A public DNS service the DNS tool can switch to. Automatic = back to what the network hands out (DHCP).
/// The server addresses are fixed in the helper; the app never sends addresses.</summary>
public enum DnsProvider { Automatic, Cloudflare, Google, Quad9 }

/// <summary>One active network adapter's DNS setup, as Windows reports it.</summary>
public sealed record AdapterDns(string AdapterId, string Name, IReadOnlyList<string> Servers, bool IsAutomatic, DnsProvider? Provider);

/// <summary>One logical processor's parking state. <paramref name="Parked"/> null: Windows didn't report it.</summary>
public sealed record CoreState(int Index, bool? Parked, double LoadPercent);

/// <summary>Core parking on the active power plan. MinCoresPercent is CPMINCORES while plugged in (100 = every core
/// stays unparked); MaxCoresPercent is CPMAXCORES (plugged in). MinCoresOnBatteryPercent is CPMINCORES on battery (null:
/// not read); CPU Parker only changes the plugged-in value. Supported false: this PC's plan has no core parking settings.</summary>
public sealed record CoreParkingSnapshot(IReadOnlyList<CoreState> Cores, int MinCoresPercent, int MaxCoresPercent, bool Supported, string? Note = null,
    int? MinCoresOnBatteryPercent = null);

/// <summary>One of CPU Parker's power plans (a catalog tweak id). Available: the catalog has it and this PC can use it
/// (the Bitsum plan exists only where ParkControl added it). IsActive: it is the plan in use (null: couldn't tell).</summary>
public sealed record PowerPlanState(string TweakId, bool Available, bool? IsActive);

/// <summary>The repair jobs the System Repair tool runs with live output.</summary>
public enum RepairKind { SystemFileCheck, DismRestoreHealth, DismComponentCleanup, FlushDns, ResetNetwork }

/// <summary>One line of a repair job's console output.</summary>
public sealed record ConsoleLine(string Text, bool IsError = false);

public sealed record ToolRestorePointResult(bool Created, bool ReusedRecent, DateTimeOffset? LastCreated, string? Message = null);

/// <summary>One line of the hosts file. Comment-only and blank lines are kept by the service as they are;
/// <paramref name="Enabled"/> false = the entry is commented out.</summary>
public sealed record HostsEntry(string Address, string Host, bool Enabled, string? Comment = null);

/// <summary>What the safe registry cleaner looks for. Only these; nothing else in the registry is touched.</summary>
public enum RegistryIssueKind { OrphanedUninstallEntry, BrokenAppPath }

/// <summary>One finding from the registry scan. Id is opaque and only valid with the scan that made it.</summary>
public sealed record RegistryIssue(string Id, RegistryIssueKind Kind, string Title, string Detail, bool DefaultSelected = true);

/// <summary>Result of a registry fix: a .reg backup of every removed key is written first.</summary>
public sealed record RegistryFixResult(int Fixed, int Failed, string? BackupPath, string? HistoryEntryId = null);

/// <summary>One Volume Shadow Copy (restore point storage). The newest per volume is always kept.</summary>
public sealed record ShadowCopyInfo(string Id, string Volume, DateTimeOffset Created, bool IsNewest);

/// <summary>Timer facts. Resolutions in milliseconds (NtQueryTimerResolution). PlatformClockForced: the boot
/// option useplatformclock is set (null = couldn't be read without the helper).</summary>
public sealed record TimerStatus(double CurrentMs, double FinestMs, double CoarsestMs, bool? PlatformClockForced);

/// <summary>A third-party tool My Tools can install (through winget, as an Install catalog id) and open.</summary>
/// <summary>A local fixed drive the drive tools can work on. Letter is the drive letter only ('C'), never a path.</summary>
public sealed record ToolDrive(char Letter, string Label, long TotalBytes, long FreeBytes, bool? IsSsd);

public sealed record ExternalTool(string Id, string Name, string CatalogId, bool Installed, string? Note = null);

/// <summary>Everything the My Tools page does to the PC.</summary>
public interface ISystemToolsService
{
    // DNS & network
    Task<IReadOnlyList<AdapterDns>> GetDnsAsync(CancellationToken ct);
    /// <summary>Sets every active physical adapter to <paramref name="provider"/> (IPv4 and IPv6). Recorded for undo.</summary>
    Task<OperationResult> SetDnsAsync(DnsProvider provider, CancellationToken ct);

    // CPU Parker
    Task<CoreParkingSnapshot> GetCoreParkingAsync(CancellationToken ct);
    /// <summary>Sets CPMINCORES (plugged in) on the active plan; 100 = no parking. Recorded for undo.</summary>
    Task<OperationResult> SetCoreParkingAsync(int minCoresPercent, CancellationToken ct);

    // System Repair (live console)
    Task<OperationResult> RunRepairAsync(RepairKind kind, IProgress<ConsoleLine> output, CancellationToken ct);

    // Restore point
    Task<ToolRestorePointResult> CreateRestorePointAsync(CancellationToken ct);

    // Hosts file
    Task<IReadOnlyList<HostsEntry>> GetHostsAsync(CancellationToken ct);
    /// <summary>Writes the entries back (a copy of the old file is kept and the change can be undone).</summary>
    Task<OperationResult> SaveHostsAsync(IReadOnlyList<HostsEntry> entries, CancellationToken ct);

    // Registry cleaner (safe, Expert)
    Task<IReadOnlyList<RegistryIssue>> ScanRegistryAsync(IProgress<ScanProgress>? progress, CancellationToken ct);
    Task<RegistryFixResult> FixRegistryAsync(IReadOnlyCollection<string> issueIds, CancellationToken ct);

    // Shadow copies (Expert): delete all but the newest on each volume
    Task<IReadOnlyList<ShadowCopyInfo>> GetShadowCopiesAsync(CancellationToken ct);
    Task<OperationResult> DeleteOlderShadowCopiesAsync(CancellationToken ct);

    // Timer
    Task<TimerStatus> GetTimerStatusAsync(CancellationToken ct);

    // Drive check & optimize (the card's drive picker). Default bodies only so the scaffold compiles: both services
    // implement them for real (backend lane, brief 2).
    Task<IReadOnlyList<ToolDrive>> GetDrivesAsync(CancellationToken ct) => Task.FromResult<IReadOnlyList<ToolDrive>>([]);
    /// <summary>Optimises one drive (TRIM on SSDs, defragment on hard disks) with live output. Helper op, drive letter validated.</summary>
    Task<OperationResult> OptimizeDriveAsync(char drive, IProgress<ConsoleLine> output, CancellationToken ct) => Task.FromResult(new OperationResult(0, 1));
    /// <summary>Marks the drive so Windows checks it at the next restart (fsutil dirty set). Helper op.</summary>
    Task<OperationResult> ScheduleCheckDiskAsync(char drive, CancellationToken ct) => Task.FromResult(new OperationResult(0, 1));

    // Catalog tweaks My Tools uses from other modules (CPU Parker's timer fix, the debloat presets' Protection items)
    /// <summary>The named catalog tweaks with their state on this PC, whatever module they belong to (ids the catalog
    /// lacks or that don't apply here are left out). Null: this service doesn't read tweaks; the caller reads the Tweaks
    /// service's list instead (the demo, whose list holds every id).</summary>
    Task<IReadOnlyList<TweakInfo>?> GetTweaksByIdAsync(IReadOnlyCollection<string> ids, CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<TweakInfo>?>(null);

    /// <summary>CPU Parker's power plans (catalog actions have no on/off state, so the active plan says which is in use).
    /// Null: not known here; the caller reads the Tweaks service's list instead.</summary>
    Task<IReadOnlyList<PowerPlanState>?> GetPowerPlansAsync(IReadOnlyCollection<string> tweakIds, CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<PowerPlanState>?>(null);

    // Third-party tools (installed through IAppsService.InstallAsync with ExternalTool.CatalogId)
    Task<IReadOnlyList<ExternalTool>> GetExternalToolsAsync(CancellationToken ct);
    /// <summary>Opens an installed tool as the signed-in user (never through the helper).</summary>
    Task<OperationResult> LaunchExternalToolAsync(string toolId, CancellationToken ct);
}
