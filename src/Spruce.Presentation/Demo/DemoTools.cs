using Spruce.Presentation.Infrastructure;
using Spruce.Presentation.Models;
using Spruce.Presentation.Services;

namespace Spruce.Presentation.Demo;

/// <summary>
/// My Tools in --demo mode: a believable PC (two adapters, a 12-thread CPU with some cores parked, a short hosts file,
/// a few registry leftovers, three shadow copies on C:) that changes when the tools are used, without touching the real
/// machine. Changes are recorded in the demo history like the real service does; undoing a core parking or DNS entry
/// there puts the demo value back.
/// </summary>
public sealed class DemoToolsService(DemoTiming t, IHistoryService history) : ISystemToolsService
{
    private readonly DemoTiming _t = t;
    private readonly IHistoryService _history = history;
    private readonly Lock _gate = new();

    private static readonly Dictionary<DnsProvider, (string[] Servers, bool Auto)> DnsSets = new()
    {
        [DnsProvider.Automatic] = (["192.168.1.1", "fe80::1"], true),
        [DnsProvider.Cloudflare] = (["1.1.1.1", "1.0.0.1", "2606:4700:4700::1111", "2606:4700:4700::1001"], false),
        [DnsProvider.Google] = (["8.8.8.8", "8.8.4.4", "2001:4860:4860::8888", "2001:4860:4860::8844"], false),
        [DnsProvider.Quad9] = (["9.9.9.9", "149.112.112.112", "2620:fe::fe", "2620:fe::9"], false),
    };

    private DnsProvider _dns = DnsProvider.Automatic;
    private int _minCores = 50;
    private readonly List<(string EntryId, Action Revert)> _undoable = [];
    private List<HostsEntry> _hosts =
    [
        new("127.0.0.1", "localhost", false, null),
        new("0.0.0.0", "telemetry.example-tracker.com", true, "blocked"),
        new("0.0.0.0", "ads.example-network.net", true, "blocked"),
        new("192.168.1.20", "nas.home", true, "Synology"),
    ];
    private List<RegistryIssue> _registry =
    [
        new("r0", RegistryIssueKind.OrphanedUninstallEntry, "OldPhotoEditor 3.2", @"C:\Program Files\OldPhotoEditor\uninst.exe"),
        new("r1", RegistryIssueKind.OrphanedUninstallEntry, "GameLauncher Beta", @"C:\Program Files (x86)\GameLauncher\Uninstall.exe"),
        new("r2", RegistryIssueKind.BrokenAppPath, "photoedit.exe", @"C:\Program Files\OldPhotoEditor\photoedit.exe"),
        new("r3", RegistryIssueKind.BrokenAppPath, "launcher.exe", @"C:\Program Files (x86)\GameLauncher\launcher.exe"),
    ];
    private List<ShadowCopyInfo> _shadows =
    [
        new("{6f1a2b3c-4d5e-4f60-8a1b-2c3d4e5f6a70}", "C:", DateTimeOffset.UtcNow.AddDays(-1), true),
        new("{7a2b3c4d-5e6f-4071-9b2c-3d4e5f6a7b81}", "C:", DateTimeOffset.UtcNow.AddDays(-9), false),
        new("{8b3c4d5e-6f70-4182-ac3d-4e5f6a7b8c92}", "C:", DateTimeOffset.UtcNow.AddDays(-23), false),
    ];
    private readonly HashSet<string> _installed = new(StringComparer.Ordinal) { "autoruns" };
    private DateTimeOffset? _restorePoint;

    public async Task<IReadOnlyList<AdapterDns>> GetDnsAsync(CancellationToken ct)
    {
        await _t.Delay(250, ct).ConfigureAwait(false);
        await ApplyUndoneAsync(ct).ConfigureAwait(false);
        lock (_gate)
        {
            var (servers, auto) = DnsSets[_dns];
            return
            [
                new("{A1B2C3D4-0001-4000-8000-000000000001}", "Ethernet", servers, auto, _dns),
                new("{A1B2C3D4-0002-4000-8000-000000000002}", "Wi-Fi", servers, auto, _dns),
            ];
        }
    }

    public async Task<OperationResult> SetDnsAsync(DnsProvider provider, CancellationToken ct)
    {
        await _t.Delay(900, ct).ConfigureAwait(false);
        DnsProvider before;
        lock (_gate)
        {
            before = _dns;
            if (before == provider) return new OperationResult(0, 0);
            _dns = provider;
        }
        var e = await _history.RecordAsync(ModuleId.Tools, L.T("ToolSvcHistoryDns", Name(provider)), L.Plural("ToolSvcHistoryDnsDetail", 2), true, ct)
            .ConfigureAwait(false);
        lock (_gate) _undoable.Add((e.Id, () => _dns = before));
        return new OperationResult(2, 0, false, e.Id);
    }

    private static string Name(DnsProvider p) => p switch
    {
        DnsProvider.Cloudflare => L.T("ToolSvcDnsCloudflare"),
        DnsProvider.Google => L.T("ToolSvcDnsGoogle"),
        DnsProvider.Quad9 => L.T("ToolSvcDnsQuad9"),
        _ => L.T("ToolSvcDnsAutomatic"),
    };

    public async Task<CoreParkingSnapshot> GetCoreParkingAsync(CancellationToken ct)
    {
        await _t.Delay(300, ct).ConfigureAwait(false);
        await ApplyUndoneAsync(ct).ConfigureAwait(false);
        int min;
        lock (_gate) min = _minCores;
        const int threads = 12;
        var unparked = Math.Max(1, (int)Math.Ceiling(threads * Math.Max(min, 25) / 100.0));
        var rnd = new Random(DateTime.UtcNow.Second);
        var cores = Enumerable.Range(0, threads)
            .Select(i => i < unparked ? new CoreState(i, false, 4 + rnd.NextDouble() * (i == 0 ? 30 : 14)) : new CoreState(i, true, 0))
            .ToList();
        return new CoreParkingSnapshot(cores, min, 100, true, MinCoresOnBatteryPercent: 10);
    }

    public async Task<OperationResult> SetCoreParkingAsync(int minCoresPercent, CancellationToken ct)
    {
        if (minCoresPercent is < 0 or > 100) throw new InvalidOperationException(L.T("ToolSvcCoreParkingRange"));
        await _t.Delay(700, ct).ConfigureAwait(false);
        int before;
        lock (_gate)
        {
            before = _minCores;
            if (before == minCoresPercent) return new OperationResult(0, 0);
            _minCores = minCoresPercent;
        }
        var e = await _history.RecordAsync(ModuleId.Tools, L.T("ToolSvcHistoryCoreParking", minCoresPercent), L.T("ToolSvcHistoryCoreParkingDetail"), true, ct)
            .ConfigureAwait(false);
        lock (_gate) _undoable.Add((e.Id, () => _minCores = before));
        return new OperationResult(1, 0, false, e.Id);
    }

    /// <summary>Entries the demo history marked undone put their demo value back (newest first).</summary>
    private async Task ApplyUndoneAsync(CancellationToken ct)
    {
        List<(string EntryId, Action Revert)> pending;
        lock (_gate)
        {
            if (_undoable.Count == 0) return;
            pending = _undoable.ToList();
        }
        var undone = (await _history.GetEntriesAsync(ct).ConfigureAwait(false)).Where(h => h.Undone).Select(h => h.Id).ToHashSet(StringComparer.Ordinal);
        lock (_gate)
            foreach (var u in pending.Where(p => undone.Contains(p.EntryId)).Reverse())
            {
                u.Revert();
                _undoable.Remove(u);
            }
    }

    private static readonly Dictionary<RepairKind, string[]> RepairOutput = new()
    {
        [RepairKind.SystemFileCheck] =
        [
            "", "Beginning system scan.  This process will take some time.", "",
            "Beginning verification phase of system scan.",
            "Verification 10% complete.", "Verification 20% complete.", "Verification 30% complete.", "Verification 40% complete.",
            "Verification 50% complete.", "Verification 60% complete.", "Verification 70% complete.", "Verification 80% complete.",
            "Verification 90% complete.", "Verification 100% complete.", "",
            "Windows Resource Protection did not find any integrity violations.",
        ],
        [RepairKind.DismRestoreHealth] =
        [
            "", "Deployment Image Servicing and Management tool", "Version: 10.0.26100.1", "", "Image Version: 10.0.26100.2605", "",
            "[==                         5.0%                           ]", "[=====                      10.0%                          ]",
            "[===========                20.0%                          ]", "[================           30.0%                          ]",
            "[======================     40.0%                          ]", "[===========================50.0%                          ]",
            "[===========================60.0%=====                     ]", "[===========================70.0%==========                ]",
            "[===========================80.0%================          ]", "[===========================90.0%======================    ]",
            "[==========================100.0%==========================]",
            "The restore operation completed successfully.", "The operation completed successfully.",
        ],
        [RepairKind.DismComponentCleanup] =
        [
            "", "Deployment Image Servicing and Management tool", "Version: 10.0.26100.1", "", "Image Version: 10.0.26100.2605", "",
            "[=====                      10.0%                          ]", "[===========================50.0%                          ]",
            "[===========================80.0%================          ]", "[==========================100.0%==========================]",
            "The operation completed successfully.",
        ],
        [RepairKind.FlushDns] = ["", "Windows IP Configuration", "", "Successfully flushed the DNS Resolver Cache."],
        [RepairKind.ResetNetwork] =
        [
            "", "Sucessfully reset the Winsock Catalog.", "You must restart the computer in order to complete the reset.", "",
            "Resetting Compartment Forwarding, OK!", "Resetting Compartment, OK!", "Resetting Control Protocol, OK!",
            "Resetting Echo Sequence Request, OK!", "Resetting Global, OK!", "Resetting Interface, OK!",
            "Resetting Anycast Address, OK!", "Resetting Multicast Address, OK!", "Resetting Unicast Address, OK!",
            "Resetting Neighbor, OK!", "Resetting Path, OK!", "Resetting Potential, OK!", "Resetting Prefix Policy, OK!",
            "Resetting Proxy Neighbor, OK!", "Resetting Route, OK!", "Resetting Site Prefix, OK!", "Resetting Subinterface, OK!",
            "Resetting Wakeup Pattern, OK!", "Resetting Resolve Neighbor, OK!", "Restart the computer to complete this action.",
        ],
    };

    public async Task<OperationResult> RunRepairAsync(RepairKind kind, IProgress<ConsoleLine> output, CancellationToken ct)
    {
        var lines = RepairOutput[kind];
        var step = kind is RepairKind.FlushDns ? 120 : 4500 / lines.Length;
        foreach (var l in lines)
        {
            await _t.Delay(step, ct).ConfigureAwait(false);
            output.Report(new ConsoleLine(l));
        }
        var name = kind switch
        {
            RepairKind.SystemFileCheck => L.T("ToolSvcRepairSfc"),
            RepairKind.DismRestoreHealth => L.T("ToolSvcRepairDism"),
            RepairKind.DismComponentCleanup => L.T("ToolSvcRepairComponentCleanup"),
            RepairKind.FlushDns => L.T("ToolSvcRepairFlushDns"),
            _ => L.T("ToolSvcRepairResetNetwork"),
        };
        var e = await _history.RecordAsync(ModuleId.Tools, L.T("ToolSvcHistoryRepair", name), lines[^1], false, ct).ConfigureAwait(false);
        return new OperationResult(1, 0, kind == RepairKind.ResetNetwork, e.Id);
    }

    // ---- drives ----

    private static readonly ToolDrive[] DemoDrives =
    [
        new('C', "Windows", 1_000_000_000_000, 212_400_000_000, true),
        new('D', "Games", 2_000_000_000_000, 1_140_000_000_000, false),
    ];

    public async Task<IReadOnlyList<ToolDrive>> GetDrivesAsync(CancellationToken ct)
    {
        await _t.Delay(150, ct).ConfigureAwait(false);
        return DemoDrives;
    }

    private static ToolDrive DemoDrive(char drive) =>
        DemoDrives.FirstOrDefault(d => d.Letter == char.ToUpperInvariant(drive))
        ?? throw new InvalidOperationException(L.T("ToolSvcDriveInvalid"));

    /// <summary>What defrag.exe X: /O /U /V prints, shortened: a retrim on the SSD, a defragmentation on the hard disk.</summary>
    private static string[] OptimizeOutput(ToolDrive d) => d.IsSsd == true
        ?
        [
            "Microsoft Drive Optimizer", "Copyright (c) Microsoft Corp.", "",
            $"Invoking retrim on {d.Label} ({d.Letter}:)...", "", "\tRetrim:  25% complete...", "\tRetrim:  60% complete...",
            "\tRetrim: 100% complete.", "", "The operation completed successfully.",
        ]
        :
        [
            "Microsoft Drive Optimizer", "Copyright (c) Microsoft Corp.", "",
            $"Invoking defragmentation on {d.Label} ({d.Letter}:)...", "", "\tAnalysis:  100% complete.",
            "\tDefragmentation:  30% complete...", "\tDefragmentation:  75% complete...", "\tDefragmentation: 100% complete.", "",
            "Post Defragmentation Report:", "\tFragmented space = 0%", "", "The operation completed successfully.",
        ];

    public async Task<OperationResult> OptimizeDriveAsync(char drive, IProgress<ConsoleLine> output, CancellationToken ct)
    {
        var d = DemoDrive(drive);
        var lines = OptimizeOutput(d);
        foreach (var l in lines)
        {
            await _t.Delay(3600 / lines.Length, ct).ConfigureAwait(false);
            output.Report(new ConsoleLine(l));
        }
        var e = await _history.RecordAsync(ModuleId.Tools, L.T("ToolSvcHistoryOptimizeDrive", d.Letter), L.T("ToolSvcHistoryNotUndoable"), false, ct)
            .ConfigureAwait(false);
        return new OperationResult(1, 0, false, e.Id);
    }

    public async Task<OperationResult> ScheduleCheckDiskAsync(char drive, CancellationToken ct)
    {
        var d = DemoDrive(drive);
        await _t.Delay(600, ct).ConfigureAwait(false);
        var e = await _history.RecordAsync(ModuleId.Tools, L.T("ToolSvcHistoryCheckDisk", d.Letter), L.T("ToolSvcHistoryNotUndoable"), false, ct)
            .ConfigureAwait(false);
        return new OperationResult(1, 0, true, e.Id, L.T("ToolSvcCheckDiskScheduled", d.Letter));
    }

    public async Task<ToolRestorePointResult> CreateRestorePointAsync(CancellationToken ct)
    {
        await _t.Delay(1800, ct).ConfigureAwait(false);
        lock (_gate)
        {
            var now = DateTimeOffset.UtcNow;
            if (_restorePoint is { } last && now - last < TimeSpan.FromHours(24)) return new ToolRestorePointResult(false, true, last);
            _restorePoint = now;
            return new ToolRestorePointResult(true, false, now);
        }
    }

    public async Task<IReadOnlyList<HostsEntry>> GetHostsAsync(CancellationToken ct)
    {
        await _t.Delay(150, ct).ConfigureAwait(false);
        lock (_gate) return _hosts.ToList();
    }

    public async Task<OperationResult> SaveHostsAsync(IReadOnlyList<HostsEntry> entries, CancellationToken ct)
    {
        if (entries.Count > 2000) throw new InvalidOperationException(L.T("ToolSvcHostsTooMany"));
        await _t.Delay(500, ct).ConfigureAwait(false);
        List<HostsEntry> before;
        lock (_gate)
        {
            before = _hosts;
            _hosts = entries.ToList();
        }
        var e = await _history.RecordAsync(ModuleId.Tools, L.T("ToolSvcHistoryHosts"), L.Plural("ToolSvcHistoryHostsDetail", entries.Count), true, ct)
            .ConfigureAwait(false);
        lock (_gate) _undoable.Add((e.Id, () => _hosts = before));
        return new OperationResult(1, 0, false, e.Id);
    }

    public async Task<IReadOnlyList<RegistryIssue>> ScanRegistryAsync(IProgress<ScanProgress>? progress, CancellationToken ct)
    {
        string[] keys =
        [
            @"HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall",
            @"HKLM\SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall",
            @"HKCU\Software\Microsoft\Windows\CurrentVersion\Uninstall",
            @"HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths",
            @"HKCU\Software\Microsoft\Windows\CurrentVersion\App Paths",
        ];
        for (var i = 0; i < keys.Length; i++)
        {
            progress?.Report(new ScanProgress(i / (double)keys.Length, keys[i]));
            await _t.Delay(450, ct).ConfigureAwait(false);
        }
        progress?.Report(new ScanProgress(1, ""));
        lock (_gate) return _registry.ToList();
    }

    public async Task<RegistryFixResult> FixRegistryAsync(IReadOnlyCollection<string> issueIds, CancellationToken ct)
    {
        await _t.Delay(900, ct).ConfigureAwait(false);
        int fixedCount;
        List<RegistryIssue> before;
        lock (_gate)
        {
            before = _registry;
            fixedCount = _registry.Count(r => issueIds.Contains(r.Id));
            _registry = _registry.Where(r => !issueIds.Contains(r.Id)).ToList();
        }
        if (fixedCount == 0) return new RegistryFixResult(0, 0, null);
        var e = await _history.RecordAsync(ModuleId.Tools, L.Plural("ToolSvcHistoryRegistry", fixedCount), L.T("ToolSvcHistoryRegistryDetail"), true, ct)
            .ConfigureAwait(false);
        lock (_gate) _undoable.Add((e.Id, () => _registry = before));
        return new RegistryFixResult(fixedCount, 0, @"C:\ProgramData\Clean My Windows\backups\registry\20261208-101500-a1b2c3", e.Id);
    }

    public async Task<IReadOnlyList<ShadowCopyInfo>> GetShadowCopiesAsync(CancellationToken ct)
    {
        await _t.Delay(400, ct).ConfigureAwait(false);
        lock (_gate) return _shadows.ToList();
    }

    public async Task<OperationResult> DeleteOlderShadowCopiesAsync(CancellationToken ct)
    {
        await _t.Delay(1500, ct).ConfigureAwait(false);
        int deleted;
        lock (_gate)
        {
            deleted = _shadows.Count(s => !s.IsNewest);
            _shadows = _shadows.Where(s => s.IsNewest).ToList();
        }
        if (deleted == 0) return new OperationResult(0, 0);
        var e = await _history.RecordAsync(ModuleId.Tools, L.Plural("ToolSvcHistoryShadow", deleted), L.T("ToolSvcHistoryNotUndoable"), false, ct)
            .ConfigureAwait(false);
        return new OperationResult(deleted, 0, false, e.Id);
    }

    public async Task<TimerStatus> GetTimerStatusAsync(CancellationToken ct)
    {
        await _t.Delay(120, ct).ConfigureAwait(false);
        return new TimerStatus(15.625, 0.5, 15.625, true);
    }

    public async Task<IReadOnlyList<ExternalTool>> GetExternalToolsAsync(CancellationToken ct)
    {
        await _t.Delay(150, ct).ConfigureAwait(false);
        (string Id, string NameKey, string CatalogId)[] tools =
        [
            ("autoruns", "ToolSvcExtAutoruns", "c-autoruns"),
            ("revo", "ToolSvcExtRevo", "c-revo"),
            ("nvidia-profile-inspector", "ToolSvcExtProfileInspector", "c-nvidia-profile-inspector"),
            ("parkcontrol", "ToolSvcExtParkControl", "c-parkcontrol"),
        ];
        lock (_gate) return tools.Select(x => new ExternalTool(x.Id, L.T(x.NameKey), x.CatalogId, _installed.Contains(x.Id))).ToList();
    }

    public async Task<OperationResult> LaunchExternalToolAsync(string toolId, CancellationToken ct)
    {
        await _t.Delay(300, ct).ConfigureAwait(false);
        lock (_gate)
            if (!_installed.Contains(toolId)) throw new InvalidOperationException(L.T("ToolSvcExtNotInstalled", toolId));
        return new OperationResult(1, 0);
    }

    /// <summary>The demo App Installer can mark a tool installed (its catalog id), so the card turns to Launch.</summary>
    public void MarkInstalled(string catalogId)
    {
        var id = catalogId.StartsWith("c-", StringComparison.Ordinal) ? catalogId[2..] : catalogId;
        lock (_gate) _installed.Add(id);
    }
}
