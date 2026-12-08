using System.Text;
using Spruce.Client.Catalog;
using Spruce.Client.Services;
using Spruce.Client.State;
using Spruce.Core.Abstractions;
using Spruce.Core.Tools;
using Spruce.Ipc;
using Spruce.Presentation.Services;
using M = Spruce.Presentation.Models;

namespace Spruce.Client.Tests;

/// <summary>My Tools on the client: what goes to the helper, what lands in the undo history, the capability and
/// Expert gates, live repair output, and the reads that run as the user.</summary>
public class ToolsServiceTests
{
    private static readonly string[] AllCaps =
    [
        ClientToolsService.CapDns, ClientToolsService.CapCoreParking, ClientToolsService.CapHosts,
        ClientToolsService.CapRegistry, ClientToolsService.CapShadowCopies, ClientToolsService.CapMaintenanceOutput,
    ];

    private static TestEnv Env(bool caps = true, bool expert = false)
    {
        var env = new TestEnv();
        if (caps) env.Helper.Capabilities.AddRange(AllCaps);
        if (expert) env.Settings.Save(env.Settings.Load() with { ExpertMode = true });
        return env;
    }

    private static ClientToolsService Service(TestEnv env, ToolsPlatform? platform = null) => new(env.Rt, platform ?? new ToolsPlatform());

    // ---- DNS ----

    [Fact]
    public async Task Setting_dns_sends_the_fixed_choice_and_records_an_undoable_entry()
    {
        await using var env = Env();
        env.Helper.Handle = (_, _) => Task.FromResult<HelperResult>(new ToolRunResult("run-dns", 2, 0));

        var r = await Service(env).SetDnsAsync(DnsProvider.Quad9, default);

        Assert.Equal(DnsChoice.Quad9, env.Helper.Single<SetDnsRequest>().Provider);
        Assert.Equal(2, r.Succeeded);
        var h = Assert.Single(env.Rt.History.All());
        Assert.Equal(r.HistoryEntryId, h.Id);
        Assert.Equal(UndoKind.JournalRun, h.UndoKind);
        Assert.Equal("run-dns", h.UndoArg);
        Assert.Equal(M.ModuleId.Tools, h.Module);
    }

    [Fact]
    public async Task Dns_already_set_records_nothing()
    {
        await using var env = Env();
        env.Helper.Handle = (_, _) => Task.FromResult<HelperResult>(new ToolRunResult("", 0, 0));
        var r = await Service(env).SetDnsAsync(DnsProvider.Automatic, default);
        Assert.Equal(DnsChoice.Automatic, env.Helper.Single<SetDnsRequest>().Provider);
        Assert.Null(r.HistoryEntryId);
        Assert.Empty(env.Rt.History.All());
    }

    [Fact]
    public async Task An_older_helper_gets_an_update_message_and_no_request()
    {
        await using var env = Env(caps: false);
        var e = await Assert.ThrowsAsync<InvalidOperationException>(() => Service(env).SetDnsAsync(DnsProvider.Google, default));
        Assert.IsNotType<HelperNeededException>(e);
        Assert.Empty(env.Helper.Requests);
    }

    [Fact]
    public async Task Without_the_helper_a_change_asks_for_it()
    {
        await using var env = Env();
        env.Helper.Down = true;
        var svc = Service(env);
        await Assert.ThrowsAnyAsync<HelperNeededException>(() => svc.SetDnsAsync(DnsProvider.Google, default));
        await Assert.ThrowsAnyAsync<HelperNeededException>(() => svc.SaveHostsAsync([], default));
        await Assert.ThrowsAnyAsync<HelperNeededException>(() => svc.SetCoreParkingAsync(100, default));
    }

    [Fact]
    public void Adapters_are_matched_to_a_known_provider()
    {
        var cf = ClientToolsService.ToAdapter(new DnsConfig("{a}", "Ethernet", false, ["1.1.1.1", "1.0.0.1"], false,
            ["2606:4700:4700::1111", "2606:4700:4700::1001"]));
        Assert.Equal(DnsProvider.Cloudflare, cf.Provider);
        Assert.False(cf.IsAutomatic);
        Assert.Equal(4, cf.Servers.Count);

        Assert.Equal(DnsProvider.Automatic, ClientToolsService.ToAdapter(new DnsConfig("{b}", "Wi-Fi", true, [], true, [])).Provider);
        Assert.Null(ClientToolsService.ToAdapter(new DnsConfig("{c}", "Wi-Fi", false, ["192.168.1.1"], true, [])).Provider);
    }

    [Fact]
    public async Task Dns_reads_come_from_the_pc_not_the_helper()
    {
        await using var env = Env();
        var rt = RuntimeWith(env, dns: new FakeDns([new DnsConfig("{a}", "Ethernet", false, ["8.8.8.8", "8.8.4.4"], true, [])]));
        var list = await new ClientToolsService(rt, new ToolsPlatform()).GetDnsAsync(default);
        Assert.Equal(DnsProvider.Google, Assert.Single(list).Provider);
        Assert.Empty(env.Helper.Requests);
        Assert.Empty(await Service(env).GetDnsAsync(default)); // no DNS reader on this platform: nothing listed
    }

    // ---- core parking ----

    [Fact]
    public async Task Core_parking_reads_the_plan_and_the_counters()
    {
        await using var env = Env();
        var rt = RuntimeWith(env, power: new FakePower(new PowerValue(50, 10), new PowerValue(100, 100)));
        var platform = new ToolsPlatform
        {
            SampleCores = () => [new Spruce.Windows.CoreSample(0, false, 12), new Spruce.Windows.CoreSample(1, true, 0)],
        };
        var s = await new ClientToolsService(rt, platform).GetCoreParkingAsync(default);
        Assert.True(s.Supported);
        Assert.Equal(50, s.MinCoresPercent);
        Assert.Equal(100, s.MaxCoresPercent);
        Assert.Equal([false, true], s.Cores.Select(c => c.Parked));
        Assert.Null(s.Note);
    }

    [Fact]
    public async Task Core_parking_without_counters_or_settings_says_so()
    {
        await using var env = Env();
        var s = await Service(env, new ToolsPlatform { ProcessorCount = () => 4 }).GetCoreParkingAsync(default);
        Assert.False(s.Supported);
        Assert.Equal(4, s.Cores.Count);
        Assert.All(s.Cores, c => Assert.Null(c.Parked));
        Assert.NotNull(s.Note);
    }

    [Fact]
    public async Task Core_parking_change_is_range_checked_and_recorded()
    {
        await using var env = Env();
        env.Helper.Handle = (_, _) => Task.FromResult<HelperResult>(new ToolRunResult("run-cp", 1, 0));
        var svc = Service(env);
        await Assert.ThrowsAsync<InvalidOperationException>(() => svc.SetCoreParkingAsync(101, default));
        Assert.Empty(env.Helper.Requests);

        var r = await svc.SetCoreParkingAsync(100, default);
        Assert.Equal(100, env.Helper.Single<SetCoreParkingRequest>().MinCoresPercent);
        Assert.Equal("run-cp", Assert.Single(env.Rt.History.All(), h => h.Id == r.HistoryEntryId).UndoArg);
    }

    // ---- System Repair ----

    [Fact]
    public async Task Repair_streams_console_lines_when_the_helper_can()
    {
        await using var env = Env();
        env.Helper.Handle = (req, c) =>
        {
            c.Progress.Report(new OperationProgress(null, ProgressStages.Output, "Beginning system scan."));
            c.Progress.Report(new OperationProgress(0.5, "sfc", "50%"));
            c.Progress.Report(new OperationProgress(null, ProgressStages.Output, "Verification 100% complete.\r\nNo violations."));
            c.Progress.Report(new OperationProgress(null, ProgressStages.OutputError, "warning"));
            return Task.FromResult<HelperResult>(new MaintenanceResult("maint.sfc", true, 0, "No integrity violations.", RestartKind.None));
        };
        var lines = new SyncList();

        var r = await Service(env).RunRepairAsync(RepairKind.SystemFileCheck, lines, default);

        var req = env.Helper.Single<RunMaintenanceRequest>();
        Assert.Equal("maint.sfc", req.ActionId);
        Assert.True(req.StreamOutput);
        Assert.Equal(["Beginning system scan.", "Verification 100% complete.", "No violations.", "warning"], lines.Items.Select(l => l.Text));
        Assert.True(lines.Items[^1].IsError);
        Assert.Equal(1, r.Succeeded);
        Assert.NotNull(r.HistoryEntryId);
        Assert.Equal(UndoKind.None, Assert.Single(env.Rt.History.All()).UndoKind);
    }

    [Fact]
    public async Task Repair_with_an_older_helper_shows_its_summary_line()
    {
        await using var env = Env(caps: false);
        env.Helper.Handle = (_, _) => Task.FromResult<HelperResult>(new MaintenanceResult("maint.flush-dns", false, 1, "Couldn't flush.", RestartKind.None));
        var lines = new SyncList();

        var r = await Service(env).RunRepairAsync(RepairKind.FlushDns, lines, default);

        Assert.False(env.Helper.Single<RunMaintenanceRequest>().StreamOutput);
        var only = Assert.Single(lines.Items);
        Assert.Equal("Couldn't flush.", only.Text);
        Assert.True(only.IsError);
        Assert.Equal(1, r.Failed);
        Assert.Empty(env.Rt.History.All());
    }

    // ---- hosts ----

    [Fact]
    public async Task Hosts_are_read_as_the_user_and_saved_through_the_helper()
    {
        await using var env = Env();
        const string text = "# Copyright\r\n127.0.0.1 localhost\r\n# 0.0.0.0 ads.example # off\r\n0.0.0.0\ttrack.example\t# blocked\r\n";
        var platform = new ToolsPlatform { ReadHosts = () => ToolsPlatform.HostsText(Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(text)).ToArray()) };
        var svc = Service(env, platform);

        var entries = await svc.GetHostsAsync(default);
        Assert.Contains(entries, e => e is { Host: "localhost", Enabled: true });
        Assert.Contains(entries, e => e is { Host: "ads.example", Enabled: false });
        Assert.Contains(entries, e => e is { Host: "track.example", Comment: "blocked" });

        env.Helper.Handle = (_, _) => Task.FromResult<HelperResult>(new ToolRunResult("run-h", 1, 0));
        var r = await svc.SaveHostsAsync([new HostsEntry(" 0.0.0.0 ", "ads.example ", true, "  ")], default);
        var sent = Assert.Single(env.Helper.Single<WriteHostsRequest>().Entries);
        Assert.Equal(new HostsEntryData("0.0.0.0", "ads.example", true, null), sent);
        Assert.Equal(UndoKind.JournalRun, Assert.Single(env.Rt.History.All(), h => h.Id == r.HistoryEntryId).UndoKind);
    }

    [Fact]
    public async Task Bad_hosts_entries_never_reach_the_helper()
    {
        await using var env = Env();
        var svc = Service(env);
        await Assert.ThrowsAsync<InvalidOperationException>(() => svc.SaveHostsAsync([new HostsEntry("1.2.3.4", "a b", true)], default));
        await Assert.ThrowsAsync<InvalidOperationException>(() => svc.SaveHostsAsync([new HostsEntry("not-an-ip", "a.example", true)], default));
        Assert.Empty(env.Helper.Requests);
        await Assert.ThrowsAsync<InvalidOperationException>(() => Service(env, new ToolsPlatform { ReadHosts = () => null }).GetHostsAsync(default));
    }

    [Fact]
    public void Hosts_text_falls_back_to_latin1()
    {
        Assert.Equal("caf\u00e9", ToolsPlatform.HostsText([0x63, 0x61, 0x66, 0xE9]));
        Assert.Equal("ok", ToolsPlatform.HostsText([0xEF, 0xBB, 0xBF, 0x6F, 0x6B]));
    }

    // ---- registry cleaner ----

    [Fact]
    public async Task Registry_fix_needs_expert_mode_and_a_scan_and_uses_the_token_once()
    {
        await using var env = Env();
        env.Helper.Handle = (req, _) => Task.FromResult<HelperResult>(req switch
        {
            ScanRegistryRequest => new RegistryScanResult("token-token-token-1", DateTimeOffset.UtcNow.AddMinutes(10),
                [new RegistryIssueData("r0", RegistryIssueType.OrphanedUninstallEntry, "Old app", @"C:\Old\uninst.exe"),
                 new RegistryIssueData("r1", RegistryIssueType.BrokenAppPath, "gone.exe", @"C:\gone.exe")]),
            _ => new RegistryFixResultData("run-reg", 1, 0, @"C:\ProgramData\backups\registry\run-reg"),
        });
        var svc = Service(env);

        var issues = await svc.ScanRegistryAsync(null, default);
        Assert.Equal([RegistryIssueKind.OrphanedUninstallEntry, RegistryIssueKind.BrokenAppPath], issues.Select(i => i.Kind));

        await Assert.ThrowsAsync<InvalidOperationException>(() => svc.FixRegistryAsync(["r0"], default)); // Expert mode off
        Assert.Empty(env.Helper.Requests.OfType<FixRegistryRequest>());

        env.Settings.Save(env.Settings.Load() with { ExpertMode = true });
        var r = await svc.FixRegistryAsync(["r0", "r9", "r0"], default);
        var fix = env.Helper.Single<FixRegistryRequest>();
        Assert.Equal("token-token-token-1", fix.ScanToken);
        Assert.Equal(["r0"], fix.ItemIds);   // ids the scan didn't list are dropped
        Assert.True(fix.ExpertMode);
        Assert.Equal(1, r.Fixed);
        Assert.Equal(@"C:\ProgramData\backups\registry\run-reg", r.BackupPath);
        Assert.Equal("run-reg", Assert.Single(env.Rt.History.All(), h => h.Id == r.HistoryEntryId).UndoArg);

        await Assert.ThrowsAsync<InvalidOperationException>(() => svc.FixRegistryAsync(["r1"], default)); // token spent: scan again
    }

    // ---- shadow copies ----

    [Fact]
    public async Task Shadow_copy_deletion_needs_expert_mode_and_is_recorded_as_not_undoable()
    {
        await using var env = Env();
        env.Helper.Handle = (req, _) => Task.FromResult<HelperResult>(req switch
        {
            ListShadowCopiesRequest => new ShadowCopyListResult([new ShadowCopyData("{1}", "C:", DateTimeOffset.UnixEpoch, false),
                new ShadowCopyData("{2}", "C:", DateTimeOffset.UnixEpoch.AddDays(1), true)]),
            _ => new ShadowCopyDeleteResult(1, 0, 1),
        });
        var svc = Service(env);
        Assert.Equal([false, true], (await svc.GetShadowCopiesAsync(default)).Select(s => s.IsNewest));
        await Assert.ThrowsAsync<InvalidOperationException>(() => svc.DeleteOlderShadowCopiesAsync(default));
        Assert.Empty(env.Helper.Requests.OfType<DeleteOldShadowCopiesRequest>());

        env.Settings.Save(env.Settings.Load() with { ExpertMode = true });
        var r = await svc.DeleteOlderShadowCopiesAsync(default);
        Assert.True(env.Helper.Single<DeleteOldShadowCopiesRequest>().ExpertMode);
        Assert.Equal(1, r.Succeeded);
        var h = Assert.Single(env.Rt.History.All());
        Assert.Equal(UndoKind.None, h.UndoKind);
    }

    [Fact]
    public async Task Core_parking_also_reports_the_battery_minimum()
    {
        await using var env = Env();
        var rt = RuntimeWith(env, power: new FakePower(new PowerValue(50, 10), new PowerValue(100, 100)));
        var s = await new ClientToolsService(rt, new ToolsPlatform()).GetCoreParkingAsync(default);
        Assert.Equal(10, s.MinCoresOnBatteryPercent);
    }

    // ---- catalogue items My Tools uses from other modules ----

    [Fact]
    public async Task Tweaks_by_id_read_every_debloat_preset_item_and_the_timer_toggle_from_the_real_catalog()
    {
        await using var env = Env();
        env.Helper.Handle = (req, _) => Task.FromResult<HelperResult>(req is DetectTweaksRequest d
            ? new TweakStatesResult(d.TweakIds.Select(id => new TweakState(id, TweakStatus.Off, null)).ToList())
            : throw new InvalidOperationException("only detect"));
        var ids = Spruce.Presentation.ViewModels.Tools.DebloatPresets.Create().SelectMany(p => p.TweakIds)
            .Append(ClientToolsService.PlatformClockTweak).Distinct().ToList();

        var list = await Service(env).GetTweaksByIdAsync(ids, default);

        Assert.NotNull(list);
        var found = list!.Select(t => t.Id).ToHashSet();
        Assert.Subset(ids.ToHashSet(), found); // only what was asked; ids that don't apply on this build are left out
        // The Tweaks service lists only the Tweaks module, so it misses Quiet's Protection items and the timer toggle:
        // that is why My Tools reads them by id. Read by id, every one of them is there.
        var tweaksModule = (await new ClientTweakService(env.Rt).GetTweaksAsync(default)).Select(t => t.Id).ToHashSet();
        var elsewhere = Spruce.Presentation.ViewModels.Tools.DebloatPresets.Quiet.Append(ClientToolsService.PlatformClockTweak)
            .Where(id => !tweaksModule.Contains(id)).ToList();
        Assert.Contains(ClientToolsService.PlatformClockTweak, elsewhere);
        Assert.True(elsewhere.Count > 1);
        Assert.All(elsewhere, id => Assert.Contains(id, found));
    }

    [Fact]
    public async Task Tweaks_by_id_leave_out_ids_the_catalog_lacks()
    {
        await using var env = Env();
        Assert.Empty((await Service(env).GetTweaksByIdAsync(["no.such-tweak"], default))!);
        Assert.Empty(env.Helper.Requests);
    }

    [Fact]
    public async Task Power_plans_come_from_the_active_scheme_and_the_plan_list()
    {
        await using var env = Env();
        string[] ids = [ClientToolsService.UltimateTweak, ClientToolsService.BitsumTweak];

        // Balanced active, no Bitsum plan: Ultimate can be added, Bitsum needs ParkControl.
        var balanced = new FakePower(new PowerValue(50, 10), new PowerValue(100, 100))
        {
            Schemes = [new("381b4222-f694-41f0-9685-ff5bb260df2e", "Balanced")],
        };
        var plans = await new ClientToolsService(RuntimeWith(env, power: balanced), new ToolsPlatform()).GetPowerPlansAsync(ids, default);
        Assert.Equal([(true, (bool?)false), (false, (bool?)false)], plans!.Select(p => (p.Available, p.IsActive)));

        // ParkControl's plan exists and is active.
        var bitsum = new FakePower(new PowerValue(100, 100), new PowerValue(100, 100))
        {
            Active = "e6a66b66-d6df-666d-aa66-66f66666eb66",
            Schemes = [new("381b4222-f694-41f0-9685-ff5bb260df2e", "Balanced"), new("e6a66b66-d6df-666d-aa66-66f66666eb66", "Bitsum Highest Performance")],
        };
        plans = await new ClientToolsService(RuntimeWith(env, power: bitsum), new ToolsPlatform()).GetPowerPlansAsync(ids, default);
        Assert.Equal([(true, (bool?)false), (true, (bool?)true)], plans!.Select(p => (p.Available, p.IsActive)));

        // Ultimate active.
        var ultimate = new FakePower(new PowerValue(100, 100), new PowerValue(100, 100)) { Active = ClientToolsService.UltimateSchemes[0] };
        plans = await new ClientToolsService(RuntimeWith(env, power: ultimate), new ToolsPlatform()).GetPowerPlansAsync(ids, default);
        Assert.Equal((bool?)true, plans![0].IsActive);
        Assert.Empty(env.Helper.Requests); // reads only, as the user
    }

    // ---- timer ----

    [Theory]
    [InlineData(TweakStatus.On, false)]
    [InlineData(TweakStatus.Off, true)]
    public async Task Timer_reads_ntdll_and_asks_the_helper_about_the_platform_clock(TweakStatus status, bool forced)
    {
        await using var env = Env();
        env.Helper.Handle = (req, _) => Task.FromResult<HelperResult>(new TweakStatesResult(
            [new TweakState(ClientToolsService.PlatformClockTweak, status, null)]));
        var t = await Service(env, new ToolsPlatform { Timer = () => new Spruce.Windows.TimerResolution(15.625, 0.5, 15.625) }).GetTimerStatusAsync(default);
        Assert.Equal(0.5, t.FinestMs);
        Assert.Equal(forced, t.PlatformClockForced);
        Assert.Equal([ClientToolsService.PlatformClockTweak], env.Helper.Single<DetectTweaksRequest>().TweakIds);
    }

    [Fact]
    public async Task Timer_without_the_helper_leaves_the_platform_clock_unknown()
    {
        await using var env = Env();
        env.Helper.Down = true;
        var t = await Service(env, new ToolsPlatform { Timer = () => new Spruce.Windows.TimerResolution(1, 0.5, 15.625) }).GetTimerStatusAsync(default);
        Assert.Equal(1, t.CurrentMs);
        Assert.Null(t.PlatformClockForced);
    }

    // ---- third-party tools ----

    [Fact]
    public async Task External_tools_are_found_in_fixed_places_and_opened_as_the_user()
    {
        await using var env = Env();
        var pf = Path.Combine("pf");
        var links = Path.Combine("links");
        var packages = Path.Combine("packages");
        var revoPkg = Path.Combine(packages, "RevoUninstaller.RevoUninstaller_Microsoft.Winget.Source_8wekyb3d8bbwe");
        var files = new HashSet<string>
        {
            Path.Combine(links, "Autoruns64.exe"),
            Path.Combine(revoPkg, "RevoUnin.exe"),
            Path.Combine(pf, @"Bitsum\ParkControl\ParkControl.exe"),
        };
        var launched = new List<string>();
        var platform = new ToolsPlatform
        {
            FileExists = files.Contains,
            WingetLinkFolders = () => [links],
            WingetPackageFolders = () => [packages],
            SubFolders = d => d == packages ? [revoPkg, Path.Combine(packages, "Other.App_1")] : [],
            ProgramFilesFolders = () => [pf],
            Launch = exe => { launched.Add(exe); return true; },
        };
        var svc = Service(env, platform);

        var tools = await svc.GetExternalToolsAsync(default);
        Assert.Equal(["c-autoruns", "c-revo", "c-nvidia-profile-inspector", "c-parkcontrol"], tools.Select(t => t.CatalogId));
        Assert.Equal([true, true, false, true], tools.Select(t => t.Installed));

        await svc.LaunchExternalToolAsync("revo", default);
        Assert.Equal([Path.Combine(revoPkg, "RevoUnin.exe")], launched);
        await Assert.ThrowsAsync<InvalidOperationException>(() => svc.LaunchExternalToolAsync("nvidia-profile-inspector", default));
        await Assert.ThrowsAsync<InvalidOperationException>(() => svc.LaunchExternalToolAsync(@"C:\Windows\System32\cmd.exe", default));
        Assert.Single(launched);
        Assert.Empty(env.Helper.Requests);
    }

    // ---- support ----

    private static ClientRuntime RuntimeWith(TestEnv env, IDnsSettings? dns = null, IPowerSettings? power = null) =>
        new(env.Sys.AllServices with { Core = env.Sys.Access with { Dns = dns, Power = power } }, env.Helper.Connection(env.Sys.Clock),
            new ClientCatalog(TestEnv.Catalog), new ClientOptions { DataDirectory = env.DataDir, CatalogDirectory = "unused" },
            env.Settings, env.Recycle, env.Sys.Clock, reparseProbe: env.Sys.Files, fileReader: env.Sys.Files);

    private sealed class SyncList : IProgress<ConsoleLine>
    {
        private readonly Lock _lock = new();
        private readonly List<ConsoleLine> _items = [];
        public List<ConsoleLine> Items { get { lock (_lock) return [.. _items]; } }
        public void Report(ConsoleLine value) { lock (_lock) _items.Add(value); }
    }

    private sealed class FakeDns(IReadOnlyList<DnsConfig> adapters) : IDnsSettings
    {
        public IReadOnlyList<DnsConfig> ActiveAdapters() => adapters;
        public DnsConfig? Read(string adapterId) => adapters.FirstOrDefault(a => a.AdapterId == adapterId);
        public Task SetAsync(DnsConfig target, CancellationToken ct) => throw new InvalidOperationException("reads only");
        public Task FlushCacheAsync(CancellationToken ct) => throw new InvalidOperationException("reads only");
    }

    private sealed class FakePower(PowerValue min, PowerValue max) : IPowerSettings
    {
        public string? Active { get; init; } = "381b4222-f694-41f0-9685-ff5bb260df2e";
        public IReadOnlyList<PowerScheme> Schemes { get; init; } = [];
        public string? ActiveScheme() => Active;
        IReadOnlyList<PowerScheme> IPowerSettings.Schemes() => Schemes;
        public PowerValue? Query(string scheme, string subgroup, string setting) =>
            setting == PowercfgSettings.CpMinCores ? min : setting == PowercfgSettings.CpMaxCores ? max : null;
        public Task SetAcAsync(string scheme, string subgroup, string setting, uint value, CancellationToken ct) =>
            throw new InvalidOperationException("reads only");
    }
}
