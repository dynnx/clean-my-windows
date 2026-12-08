using System.Diagnostics;
using Spruce.Client.Helper;
using Spruce.Client.State;
using Spruce.Core.Abstractions;
using Spruce.Core.Tools;
using Spruce.Ipc;
using Spruce.Presentation.Infrastructure;
using Spruce.Presentation.Services;
using M = Spruce.Presentation.Models;

namespace Spruce.Client.Services;

/// <summary>
/// My Tools on this PC (docs/CLIENT.md "My Tools"). Reads run here, as the signed-in user: DNS servers per adapter, core
/// parking (WMI's Processor Information counters, powercfg /qh), the hosts file, the timer resolution (ntdll), which
/// third-party tools are installed (fixed folders only). Changes go to the helper, which takes only fixed choices
/// (a DNS provider, a percentage, a validated hosts entry list, ids from its own registry scan): setDns, setCoreParking,
/// writeHosts, fixRegistry, deleteOldShadowCopies, runMaintenance with live output, createRestorePoint. Every undoable
/// change gets a history entry that undoes its helper journal run; shadow copy deletion is recorded as not undoable.
/// Third-party tools open with the shell as the user, never through the helper.
/// </summary>
public sealed class ClientToolsService : ISystemToolsService
{
    private readonly ClientRuntime _rt;
    private readonly ToolsPlatform _platform;
    private readonly Lock _gate = new();
    private string? _registryToken;
    private Dictionary<string, RegistryIssueData> _registryIssues = new(StringComparer.Ordinal);

    public ClientToolsService(ClientRuntime rt) : this(rt, ToolsPlatform.Windows()) { }

    internal ClientToolsService(ClientRuntime rt, ToolsPlatform platform)
    {
        _rt = rt;
        _platform = platform;
    }

    internal ClientRuntime Runtime => _rt;

    /// <summary>Hello capabilities the My Tools changes need (an older helper answers them with unknownOp).</summary>
    internal const string CapDns = "dns", CapCoreParking = "coreParking", CapHosts = "hosts", CapRegistry = "registryCleaner",
        CapShadowCopies = "shadowCopies", CapMaintenanceOutput = "maintenanceOutput", CapDriveTools = "driveTools";

    /// <summary>The catalogue toggle whose detect says whether useplatformclock is set (ON = not forced).</summary>
    internal const string PlatformClockTweak = "gaming.platform-clock-default";

    // ---- DNS ----

    public Task<IReadOnlyList<AdapterDns>> GetDnsAsync(CancellationToken ct) => Task.Run<IReadOnlyList<AdapterDns>>(() =>
    {
        if (_rt.System.Core.Dns is not { } dns) return [];
        return dns.ActiveAdapters().Select(ToAdapter).ToList();
    }, ct);

    internal static AdapterDns ToAdapter(DnsConfig c)
    {
        var servers = c.V4Servers.Concat(c.HasV6 ? c.V6Servers : []).ToList();
        DnsProvider? provider = c.V4Automatic
            ? DnsProvider.Automatic
            : DnsProviders.Identify(c.V4Servers, c.HasV6 && !c.V6Automatic ? c.V6Servers : []) switch
            {
                DnsProviders.Cloudflare => DnsProvider.Cloudflare,
                DnsProviders.Google => DnsProvider.Google,
                DnsProviders.Quad9 => DnsProvider.Quad9,
                _ => null,
            };
        return new AdapterDns(c.AdapterId, c.Name, servers, c.V4Automatic, provider);
    }

    public async Task<M.OperationResult> SetDnsAsync(DnsProvider provider, CancellationToken ct)
    {
        await RequireAsync(CapDns, ct).ConfigureAwait(false);
        var choice = provider switch
        {
            DnsProvider.Cloudflare => DnsChoice.Cloudflare,
            DnsProvider.Google => DnsChoice.Google,
            DnsProvider.Quad9 => DnsChoice.Quad9,
            _ => DnsChoice.Automatic,
        };
        var r = await _rt.Helper.CallAsync((c, t) => c.SetDnsAsync(choice, null, t), ct).ConfigureAwait(false);
        string? hid = null;
        if (r.RunId.Length > 0 && r.Changed > 0)
            hid = _rt.Record(M.ModuleId.Tools, L.T("ToolSvcHistoryDns", ProviderName(provider)), L.Plural("ToolSvcHistoryDnsDetail", r.Changed),
                UndoKind.JournalRun, r.RunId).Id;
        return new M.OperationResult(r.Changed, r.Failed, false, hid, r.Detail);
    }

    internal static string ProviderName(DnsProvider p) => p switch
    {
        DnsProvider.Cloudflare => L.T("ToolSvcDnsCloudflare"),
        DnsProvider.Google => L.T("ToolSvcDnsGoogle"),
        DnsProvider.Quad9 => L.T("ToolSvcDnsQuad9"),
        _ => L.T("ToolSvcDnsAutomatic"),
    };

    // ---- core parking ----

    public Task<CoreParkingSnapshot> GetCoreParkingAsync(CancellationToken ct) => Task.Run(() =>
    {
        var power = _rt.System.Core.Power;
        var min = power?.Query("SCHEME_CURRENT", PowercfgSettings.SubProcessor, PowercfgSettings.CpMinCores);
        var max = power?.Query("SCHEME_CURRENT", PowercfgSettings.SubProcessor, PowercfgSettings.CpMaxCores);
        var samples = _platform.SampleCores();
        string? note = null;
        IReadOnlyList<CoreState> cores;
        if (samples is { Count: > 0 })
            cores = samples.Select(s => new CoreState(s.Index, s.Parked, s.LoadPercent)).ToList();
        else
        {
            cores = Enumerable.Range(0, Math.Max(1, _platform.ProcessorCount())).Select(i => new CoreState(i, null, 0)).ToList();
            note = L.T("ToolSvcCoreCountersUnavailable");
        }
        if (min is null) note = L.T("ToolSvcCoreParkingUnsupported");
        return new CoreParkingSnapshot(cores, (int)Math.Min(min?.Ac ?? 100, 100), (int)Math.Min(max?.Ac ?? 100, 100), min is not null, note,
            min is null ? null : (int)Math.Min(min.Dc, 100));
    }, ct);

    public async Task<M.OperationResult> SetCoreParkingAsync(int minCoresPercent, CancellationToken ct)
    {
        if (minCoresPercent is < 0 or > 100) throw new InvalidOperationException(L.T("ToolSvcCoreParkingRange"));
        await RequireAsync(CapCoreParking, ct).ConfigureAwait(false);
        var r = await _rt.Helper.CallAsync((c, t) => c.SetCoreParkingAsync(minCoresPercent, t), ct).ConfigureAwait(false);
        string? hid = null;
        if (r.RunId.Length > 0)
            hid = _rt.Record(M.ModuleId.Tools, L.T("ToolSvcHistoryCoreParking", minCoresPercent), L.T("ToolSvcHistoryCoreParkingDetail"),
                UndoKind.JournalRun, r.RunId).Id;
        return new M.OperationResult(r.Changed, r.Failed, false, hid, r.Detail);
    }

    // ---- System Repair ----

    internal static string MaintenanceId(RepairKind kind) => kind switch
    {
        RepairKind.SystemFileCheck => "maint.sfc",
        RepairKind.DismRestoreHealth => "maint.dism-restore-health",
        RepairKind.DismComponentCleanup => "maint.component-cleanup",
        RepairKind.FlushDns => "maint.flush-dns",
        RepairKind.ResetNetwork => "maint.reset-network",
        _ => throw new ArgumentOutOfRangeException(nameof(kind)),
    };

    internal static string RepairName(RepairKind kind) => kind switch
    {
        RepairKind.SystemFileCheck => L.T("ToolSvcRepairSfc"),
        RepairKind.DismRestoreHealth => L.T("ToolSvcRepairDism"),
        RepairKind.DismComponentCleanup => L.T("ToolSvcRepairComponentCleanup"),
        RepairKind.FlushDns => L.T("ToolSvcRepairFlushDns"),
        _ => L.T("ToolSvcRepairResetNetwork"),
    };

    public async Task<M.OperationResult> RunRepairAsync(RepairKind kind, IProgress<ConsoleLine> output, CancellationToken ct)
    {
        var id = MaintenanceId(kind);
        var hello = await _rt.Helper.HelloAsync(ct).ConfigureAwait(false);
        var stream = hello.Capabilities.Contains(CapMaintenanceOutput, StringComparer.Ordinal);
        var (sink, lines) = ConsoleSink(output);
        var r = await _rt.Helper.CallAsync((c, t) => c.RunMaintenanceAsync(id, sink, t, streamOutput: stream), ct).ConfigureAwait(false);
        // An older helper sends no lines: show its one-line summary instead, so the console isn't empty.
        if (lines() == 0 && !string.IsNullOrWhiteSpace(r.Summary)) output.Report(new ConsoleLine(r.Summary, !r.Ok));
        string? hid = null;
        if (r.Ok)
        {
            _rt.MaintenanceDates.Set(id, _rt.Now);
            hid = _rt.Record(M.ModuleId.Tools, L.T("ToolSvcHistoryRepair", RepairName(kind)), r.Summary ?? "").Id;
        }
        return new M.OperationResult(r.Ok ? 1 : 0, r.Ok ? 0 : 1, Mapping.NeedsRestart(r.Restart), hid,
            r.Ok ? null : r.Summary ?? L.T("ToolSvcRepairDidntFinish", RepairName(kind)));
    }

    /// <summary>A progress sink that turns the helper's output events into console lines, and the count of lines so far.</summary>
    private static (IProgress<ProgressMessage> Sink, Func<int> Lines) ConsoleSink(IProgress<ConsoleLine> output)
    {
        var lines = 0;
        var sink = new SyncProgress<ProgressMessage>(p =>
        {
            if (!ProgressStages.IsOutput(p.Stage) || p.Detail is null) return;
            var isError = p.Stage == ProgressStages.OutputError;
            foreach (var l in p.Detail.Split('\n'))
            {
                output.Report(new ConsoleLine(l.TrimEnd('\r'), isError));
                Interlocked.Increment(ref lines);
            }
        });
        return (sink, () => Volatile.Read(ref lines));
    }

    // ---- drives (Optimise / check a drive) ----

    /// <summary>Local fixed drives, read here as the signed-in user (DriveInfo, Storage WMI MediaType and, where that says
    /// "unspecified", the volume's seek penalty). System drive first.</summary>
    public Task<IReadOnlyList<ToolDrive>> GetDrivesAsync(CancellationToken ct) => Task.Run<IReadOnlyList<ToolDrive>>(() =>
        _rt.System.Machine.Drives()
            .Where(d => d.Name.Length > 0 && char.IsAsciiLetter(d.Name[0]))
            .OrderByDescending(d => d.IsSystem).ThenBy(d => d.Name, StringComparer.OrdinalIgnoreCase)
            .Select(ToToolDrive).ToList(), ct);

    internal static ToolDrive ToToolDrive(DriveInfoLite d) => new(char.ToUpperInvariant(d.Name[0]),
        string.IsNullOrWhiteSpace(d.Label) ? (d.IsSystem ? L.T("LensDriveWindows") : L.T("LensDriveLocalDisk")) : d.Label,
        d.TotalBytes, d.FreeBytes, d.Ssd ?? (d.IsSsd ? true : null));

    private static string DriveArg(char drive) =>
        char.IsAsciiLetter(drive) ? char.ToUpperInvariant(drive).ToString() : throw new InvalidOperationException(L.T("ToolSvcDriveInvalid"));

    /// <summary>The helper's optimizeDrive (defrag.exe X: /O /U /V) with its console output streamed. Recorded in the history as
    /// not undoable (nothing to undo: TRIM and defragmenting don't change what's on the drive).</summary>
    public async Task<M.OperationResult> OptimizeDriveAsync(char drive, IProgress<ConsoleLine> output, CancellationToken ct)
    {
        var letter = DriveArg(drive);
        await RequireAsync(CapDriveTools, ct).ConfigureAwait(false);
        var (sink, lines) = ConsoleSink(output);
        var r = await _rt.Helper.CallAsync((c, t) => c.OptimizeDriveAsync(letter, sink, t, streamOutput: true), ct).ConfigureAwait(false);
        if (lines() == 0 && !string.IsNullOrWhiteSpace(r.Summary)) output.Report(new ConsoleLine(r.Summary, !r.Ok));
        string? hid = null;
        if (r.Ok)
            hid = _rt.Record(M.ModuleId.Tools, L.T("ToolSvcHistoryOptimizeDrive", letter), L.T("ToolSvcHistoryNotUndoable")).Id;
        return new M.OperationResult(r.Ok ? 1 : 0, r.Ok ? 0 : 1, false, hid,
            r.Ok ? null : r.Summary ?? L.T("ToolSvcOptimizeDriveFailed", letter));
    }

    /// <summary>The helper's scheduleCheckDisk (fsutil dirty set X:): Windows checks the drive at the next restart. Recorded
    /// as not undoable (Windows clears the mark itself after the check).</summary>
    public async Task<M.OperationResult> ScheduleCheckDiskAsync(char drive, CancellationToken ct)
    {
        var letter = DriveArg(drive);
        await RequireAsync(CapDriveTools, ct).ConfigureAwait(false);
        var r = await _rt.Helper.CallAsync((c, t) => c.ScheduleCheckDiskAsync(letter, t), ct).ConfigureAwait(false);
        string? hid = null;
        if (r.Ok)
            hid = _rt.Record(M.ModuleId.Tools, L.T("ToolSvcHistoryCheckDisk", letter), L.T("ToolSvcHistoryNotUndoable")).Id;
        return new M.OperationResult(r.Ok ? 1 : 0, r.Ok ? 0 : 1, r.Ok, hid,
            r.Ok ? L.T("ToolSvcCheckDiskScheduled", letter) : r.Summary ?? L.T("ToolSvcCheckDiskFailed", letter));
    }

    // ---- restore point ----

    public async Task<ToolRestorePointResult> CreateRestorePointAsync(CancellationToken ct)
    {
        try
        {
            var r = await _rt.Helper.CallAsync((c, t) => c.CreateRestorePointAsync(null, t), ct).ConfigureAwait(false);
            return new ToolRestorePointResult(r.Created, r.ReusedRecent, r.LastCreatedUtc);
        }
        catch (RestorePointFailedException)
        {
            return new ToolRestorePointResult(false, false, null, L.T("ToolSvcRestorePointFailed"));
        }
    }

    // ---- hosts ----

    public Task<IReadOnlyList<HostsEntry>> GetHostsAsync(CancellationToken ct) => Task.Run<IReadOnlyList<HostsEntry>>(() =>
    {
        var text = _platform.ReadHosts() ?? throw new InvalidOperationException(L.T("ToolSvcHostsUnreadable"));
        return HostsFile.Parse(text).Select(r => new HostsEntry(r.Address, r.Host, r.Enabled, r.Comment)).ToList();
    }, ct);

    public async Task<M.OperationResult> SaveHostsAsync(IReadOnlyList<HostsEntry> entries, CancellationToken ct)
    {
        var records = entries.Select(e => new HostsRecord(e.Address.Trim(), e.Host.Trim(), e.Enabled,
            string.IsNullOrWhiteSpace(e.Comment) ? null : e.Comment.Trim())).ToList();
        if (records.Count > HostsFile.MaxEntries) throw new InvalidOperationException(L.T("ToolSvcHostsTooMany"));
        if (HostsFile.Validate(records) is not null) throw new InvalidOperationException(L.T("ToolSvcHostsInvalid"));
        await RequireAsync(CapHosts, ct).ConfigureAwait(false);
        var data = records.Select(r => new HostsEntryData(r.Address, r.Host, r.Enabled, r.Comment)).ToList();
        var r = await _rt.Helper.CallAsync((c, t) => c.WriteHostsAsync(data, t), ct).ConfigureAwait(false);
        string? hid = null;
        if (r.RunId.Length > 0)
            hid = _rt.Record(M.ModuleId.Tools, L.T("ToolSvcHistoryHosts"), L.Plural("ToolSvcHistoryHostsDetail", records.Count),
                UndoKind.JournalRun, r.RunId).Id;
        return new M.OperationResult(r.Changed, r.Failed, false, hid, r.Detail);
    }

    // ---- registry cleaner ----

    public async Task<IReadOnlyList<RegistryIssue>> ScanRegistryAsync(IProgress<M.ScanProgress>? progress, CancellationToken ct)
    {
        await RequireAsync(CapRegistry, ct).ConfigureAwait(false);
        var p = Progresses.Fraction((f, detail) => progress?.Report(new M.ScanProgress(f, detail ?? "")));
        var r = await _rt.Helper.CallAsync((c, t) => c.ScanRegistryAsync(p, t), ct).ConfigureAwait(false);
        lock (_gate)
        {
            _registryToken = r.ScanToken;
            _registryIssues = r.Issues.ToDictionary(i => i.ItemId, StringComparer.Ordinal);
        }
        return r.Issues.Select(i => new RegistryIssue(i.ItemId,
            i.Kind == RegistryIssueType.BrokenAppPath ? RegistryIssueKind.BrokenAppPath : RegistryIssueKind.OrphanedUninstallEntry,
            i.Title, i.Detail)).ToList();
    }

    public async Task<RegistryFixResult> FixRegistryAsync(IReadOnlyCollection<string> issueIds, CancellationToken ct)
    {
        if (!_rt.ExpertMode) throw new InvalidOperationException(L.T("ToolSvcExpertOff"));
        string token;
        List<string> ids;
        lock (_gate)
        {
            if (_registryToken is null) throw new InvalidOperationException(L.T("ToolSvcRegistryScanFirst"));
            token = _registryToken;
            ids = issueIds.Where(_registryIssues.ContainsKey).Distinct(StringComparer.Ordinal).ToList();
        }
        if (ids.Count == 0) return new RegistryFixResult(0, 0, null);
        RegistryFixResultData r;
        try
        {
            r = await _rt.Helper.CallAsync((c, t) => c.FixRegistryAsync(token, ids, expertMode: true, null, t), ct).ConfigureAwait(false);
        }
        catch (HelperException e) when (e.Code != IpcErrorCode.RestorePointFailed)
        {
            // Used up, expired or unknown to the helper (or the fix failed part-way): the next fix needs a new scan. A
            // failed restore point leaves the scan unused, so that one is kept for a retry.
            ForgetRegistryScan(token);
            throw;
        }
        // The token works once: a second fix needs a new scan.
        ForgetRegistryScan(token);
        string? hid = null;
        if (r.Fixed > 0)
            hid = _rt.Record(M.ModuleId.Tools, L.Plural("ToolSvcHistoryRegistry", r.Fixed), L.T("ToolSvcHistoryRegistryDetail"),
                UndoKind.JournalRun, r.RunId).Id;
        return new RegistryFixResult(r.Fixed, r.Failed, r.BackupFolder, hid);
    }

    private void ForgetRegistryScan(string token)
    {
        lock (_gate)
        {
            if (!string.Equals(_registryToken, token, StringComparison.Ordinal)) return; // a newer scan came in meanwhile
            _registryToken = null;
            _registryIssues = new(StringComparer.Ordinal);
        }
    }

    // ---- shadow copies ----

    public async Task<IReadOnlyList<ShadowCopyInfo>> GetShadowCopiesAsync(CancellationToken ct)
    {
        await RequireAsync(CapShadowCopies, ct).ConfigureAwait(false);
        var r = await _rt.Helper.CallAsync((c, t) => c.ListShadowCopiesAsync(t), ct).ConfigureAwait(false);
        return r.Copies.Select(s => new ShadowCopyInfo(s.Id, s.Volume, s.CreatedUtc, s.IsNewest)).ToList();
    }

    public async Task<M.OperationResult> DeleteOlderShadowCopiesAsync(CancellationToken ct)
    {
        if (!_rt.ExpertMode) throw new InvalidOperationException(L.T("ToolSvcExpertOff"));
        await RequireAsync(CapShadowCopies, ct).ConfigureAwait(false);
        var r = await _rt.Helper.CallAsync((c, t) => c.DeleteOldShadowCopiesAsync(expertMode: true, null, t), ct).ConfigureAwait(false);
        string? hid = null;
        if (r.Deleted > 0)
            hid = _rt.Record(M.ModuleId.Tools, L.Plural("ToolSvcHistoryShadow", r.Deleted), L.T("ToolSvcHistoryNotUndoable")).Id;
        return new M.OperationResult(r.Deleted, r.Failed, false, hid);
    }

    // ---- timer ----

    public async Task<TimerStatus> GetTimerStatusAsync(CancellationToken ct)
    {
        var t = _platform.Timer();
        return new TimerStatus(t?.CurrentMs ?? 0, t?.FinestMs ?? 0, t?.CoarsestMs ?? 0, await PlatformClockForcedAsync(ct).ConfigureAwait(false));
    }

    /// <summary>useplatformclock is only readable by an administrator (bcdedit), so it comes from the helper's detect of
    /// the catalogue toggle: ON = not forced. Null when the catalogue lacks the toggle, the helper is away, or it can't tell.</summary>
    private async Task<bool?> PlatformClockForcedAsync(CancellationToken ct)
    {
        if (_rt.Catalog.Tweak(PlatformClockTweak) is null || !await _rt.HelperReachableAsync(ct).ConfigureAwait(false)) return null;
        try
        {
            var r = await _rt.Helper.CallAsync((c, t) => c.DetectTweaksAsync([PlatformClockTweak], null, t), ct).ConfigureAwait(false);
            return r.States.FirstOrDefault(s => s.Id == PlatformClockTweak)?.Status switch
            {
                TweakStatus.On => false,
                TweakStatus.Off => true,
                _ => null,
            };
        }
        catch (InvalidOperationException) { return null; }
    }

    // ---- catalog tweaks from other modules ----

    /// <summary>Reads exactly these catalogue tweaks (detectTweaks through the same gateway as the Tweaks page), so
    /// Protection and Performance items work here too; the Tweaks service lists only the Tweaks module's toggles.</summary>
    public async Task<IReadOnlyList<M.TweakInfo>?> GetTweaksByIdAsync(IReadOnlyCollection<string> ids, CancellationToken ct)
    {
        var defs = ids.Distinct(StringComparer.Ordinal).Select(_rt.Catalog.Tweak).OfType<Spruce.Core.Catalog.TweakDefinition>().ToList();
        if (defs.Count == 0) return [];
        var states = await _rt.Tweaks.DetectAsync(defs.Select(d => d.Id).ToList(), ct).ConfigureAwait(false);
        return ClientTweakService.ToInfos(defs, states);
    }

    /// <summary>The Ultimate Performance plan's GUID as the catalogue action creates it, and the built-in one some
    /// editions already have.</summary>
    internal static readonly string[] UltimateSchemes = ["8f789680-58e8-4add-b9d5-e71d849e4131", "e9a42b02-d5df-448d-aa00-03f14749eb61"];
    internal const string UltimateTweak = "power.ultimate-performance", BitsumTweak = "power.bitsum-highest-performance";
    /// <summary>The plan ParkControl adds; the catalogue action finds it by this name too.</summary>
    internal const string BitsumSchemeName = "Bitsum Highest Performance";

    /// <summary>Power plans are catalogue actions (no on/off state): available when the catalogue has the action (and,
    /// for Bitsum, when ParkControl's plan exists here); in use when it is the active scheme.</summary>
    public Task<IReadOnlyList<PowerPlanState>?> GetPowerPlansAsync(IReadOnlyCollection<string> tweakIds, CancellationToken ct) =>
        Task.Run<IReadOnlyList<PowerPlanState>?>(() =>
        {
            var power = _rt.System.Core.Power;
            var active = power?.ActiveScheme();
            var schemes = power?.Schemes() ?? [];
            var bitsum = schemes.FirstOrDefault(x => string.Equals(x.Name, BitsumSchemeName, StringComparison.OrdinalIgnoreCase));
            return tweakIds.Select(id =>
            {
                if (_rt.Catalog.Tweak(id) is null) return new PowerPlanState(id, false, null);
                return id switch
                {
                    UltimateTweak => new PowerPlanState(id, true, active is null ? null : UltimateSchemes.Contains(active, StringComparer.OrdinalIgnoreCase)),
                    BitsumTweak => new PowerPlanState(id, bitsum is not null,
                        active is null ? null : bitsum is not null && string.Equals(bitsum.Guid, active, StringComparison.OrdinalIgnoreCase)),
                    _ => new PowerPlanState(id, false, null),
                };
            }).ToList();
        }, ct);

    // ---- third-party tools ----

    /// <summary>The tools My Tools offers: card id, name key, App Installer catalogue id, and where their installers put
    /// them (winget's Links folders, its portable package folders by package id prefix, Program Files).</summary>
    internal sealed record ToolDef(string Id, string NameKey, string CatalogId, string[] Exes, string[] PackagePrefixes, string[] ProgramFilesPaths);

    internal static readonly IReadOnlyList<ToolDef> Tools =
    [
        new("autoruns", "ToolSvcExtAutoruns", "c-autoruns", ["Autoruns64.exe", "Autoruns.exe"], ["Microsoft.Sysinternals.Autoruns_"],
            [@"Sysinternals\Autoruns64.exe", @"Autoruns\Autoruns64.exe"]),
        new("revo", "ToolSvcExtRevo", "c-revo", ["RevoUnin.exe", "RevoUninPro.exe"], ["RevoUninstaller.RevoUninstaller_"],
            [@"VS Revo Group\Revo Uninstaller\RevoUnin.exe", @"VS Revo Group\Revo Uninstaller Pro\RevoUninPro.exe"]),
        new("nvidia-profile-inspector", "ToolSvcExtProfileInspector", "c-nvidia-profile-inspector", ["nvidiaProfileInspector.exe"],
            ["Orbmu2k.nvidiaProfileInspector_", "Orbmu2k.NvidiaProfileInspector_"], [@"NVIDIA Profile Inspector\nvidiaProfileInspector.exe"]),
        new("parkcontrol", "ToolSvcExtParkControl", "c-parkcontrol", ["ParkControl.exe"], ["BitSum.ParkControl_"],
            [@"Bitsum\ParkControl\ParkControl.exe", @"ParkControl\ParkControl.exe"]),
    ];

    public Task<IReadOnlyList<ExternalTool>> GetExternalToolsAsync(CancellationToken ct) => Task.Run<IReadOnlyList<ExternalTool>>(() =>
        Tools.Select(t => new ExternalTool(t.Id, L.T(t.NameKey), t.CatalogId, Locate(t) is not null)).ToList(), ct);

    public Task<M.OperationResult> LaunchExternalToolAsync(string toolId, CancellationToken ct) => Task.Run(() =>
    {
        var def = Tools.FirstOrDefault(t => string.Equals(t.Id, toolId, StringComparison.OrdinalIgnoreCase))
            ?? throw new InvalidOperationException(L.T("ToolSvcExtUnknown"));
        // Found again now, from the fixed places only: the id names the tool, never a path.
        var exe = Locate(def) ?? throw new InvalidOperationException(L.T("ToolSvcExtNotInstalled", L.T(def.NameKey)));
        if (!_platform.Launch(exe)) throw new InvalidOperationException(L.T("ToolSvcExtLaunchFailed", L.T(def.NameKey)));
        return new M.OperationResult(1, 0);
    }, ct);

    /// <summary>The tool's program in one of its fixed places, or null.</summary>
    internal string? Locate(ToolDef t)
    {
        foreach (var links in _platform.WingetLinkFolders())
            foreach (var exe in t.Exes)
                if (_platform.FileExists(Path.Combine(links, exe))) return Path.Combine(links, exe);
        foreach (var packages in _platform.WingetPackageFolders())
            foreach (var dir in _platform.SubFolders(packages).Where(d => t.PackagePrefixes.Any(p => Path.GetFileName(d).StartsWith(p, StringComparison.OrdinalIgnoreCase))))
                foreach (var exe in t.Exes)
                {
                    if (_platform.FileExists(Path.Combine(dir, exe))) return Path.Combine(dir, exe);
                    foreach (var sub in _platform.SubFolders(dir))
                        if (_platform.FileExists(Path.Combine(sub, exe))) return Path.Combine(sub, exe);
                }
        foreach (var pf in _platform.ProgramFilesFolders())
            foreach (var rel in t.ProgramFilesPaths)
                if (_platform.FileExists(Path.Combine(pf, rel))) return Path.Combine(pf, rel);
        return null;
    }

    // ---- shared ----

    /// <summary>The helper must list <paramref name="capability"/>; an older one gets a plain "update the helper" message.
    /// No helper at all: HelperNeededException (the helper sheet opens).</summary>
    private async Task RequireAsync(string capability, CancellationToken ct)
    {
        var hello = await _rt.Helper.HelloAsync(ct).ConfigureAwait(false);
        if (!hello.Capabilities.Contains(capability, StringComparer.Ordinal)) throw new InvalidOperationException(L.T("ToolSvcHelperTooOld"));
    }
}

/// <summary>What My Tools reads from this PC besides SystemAccess. Windows() is the real one; tests replace members.</summary>
internal sealed class ToolsPlatform
{
    public Func<IReadOnlyList<Spruce.Windows.CoreSample>?> SampleCores { get; init; } = () => null;
    public Func<int> ProcessorCount { get; init; } = () => Environment.ProcessorCount;
    public Func<Spruce.Windows.TimerResolution?> Timer { get; init; } = () => null;
    public Func<string?> ReadHosts { get; init; } = () => null;
    public Func<string, bool> FileExists { get; init; } = _ => false;
    public Func<string, IEnumerable<string>> SubFolders { get; init; } = _ => [];
    public Func<IEnumerable<string>> WingetLinkFolders { get; init; } = () => [];
    public Func<IEnumerable<string>> WingetPackageFolders { get; init; } = () => [];
    public Func<IEnumerable<string>> ProgramFilesFolders { get; init; } = () => [];
    public Func<string, bool> Launch { get; init; } = _ => false;

    public static ToolsPlatform Windows()
    {
        static string Folder(Environment.SpecialFolder f) => Environment.GetFolderPath(f);
        var local = Folder(Environment.SpecialFolder.LocalApplicationData);
        var pf = Folder(Environment.SpecialFolder.ProgramFiles);
        var pf86 = Folder(Environment.SpecialFolder.ProgramFilesX86);
        return new ToolsPlatform
        {
            SampleCores = Spruce.Windows.WinCoreParking.Sample,
            Timer = Spruce.Windows.WinTimer.Query,
            ReadHosts = () =>
            {
                try { return HostsText(File.ReadAllBytes(HostsFile.DefaultPath)); }
                catch (FileNotFoundException) { return ""; }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
            },
            FileExists = File.Exists,
            SubFolders = dir =>
            {
                try { return Directory.Exists(dir) ? Directory.GetDirectories(dir) : []; }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return []; }
            },
            WingetLinkFolders = () => [Path.Combine(local, "Microsoft", "WinGet", "Links"), Path.Combine(pf, "WinGet", "Links")],
            WingetPackageFolders = () => [Path.Combine(local, "Microsoft", "WinGet", "Packages"), Path.Combine(pf, "WinGet", "Packages")],
            ProgramFilesFolders = () => new[] { pf, pf86 }.Where(p => p.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase),
            Launch = exe =>
            {
                try
                {
                    using var p = Process.Start(new ProcessStartInfo(exe) { UseShellExecute = true, WorkingDirectory = Path.GetDirectoryName(exe) ?? "" });
                    return true;
                }
                catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException or IOException) { return false; }
            },
        };
    }

    /// <summary>UTF-8 (byte-order mark dropped) when valid, else Latin-1: the hosts file has no fixed encoding.</summary>
    internal static string HostsText(byte[] bytes)
    {
        var span = bytes.AsSpan();
        if (span.StartsWith(new byte[] { 0xEF, 0xBB, 0xBF })) span = span[3..];
        try { return new System.Text.UTF8Encoding(false, throwOnInvalidBytes: true).GetString(span); }
        catch (System.Text.DecoderFallbackException) { return System.Text.Encoding.Latin1.GetString(span); }
    }
}
