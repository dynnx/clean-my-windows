using System.Text.Json;
using Spruce.Presentation.Demo;
using Spruce.Presentation.Infrastructure;
using Spruce.Presentation.Models;
using Spruce.Presentation.Services;
using Spruce.Presentation.ViewModels;
using Spruce.Presentation.ViewModels.Tools;

namespace Spruce.Presentation.Tests;

public class ToolsViewModelTests
{
    private static (ToolsViewModel Vm, ShellViewModel Shell, RecordingSound Sound, FakeToolsService Tools) Create(bool expert = false, ITweakService? tweaks = null)
    {
        TestEnv.NoSyncContext();
        var sound = new RecordingSound();
        var tools = new FakeToolsService();
        var services = DemoServices.Create(new DemoTiming(0), FakeClock.On(2026, 12, 8), new InMemorySettingsStore(new AppSettings(OnboardingSeen: true, ExpertMode: expert)), sound)
            with { Tools = tools };
        if (tweaks is not null) services = services with { Tweaks = tweaks };
        tools.History = services.History;
        services = services with { Apps = new FakeApps(tools) };
        var shell = new ShellViewModel(services);
        var vm = (ToolsViewModel)shell.GetModule(ModuleId.Tools);
        // The live CPU view never ticks in tests.
        vm.Delay = (_, ct) => Task.Delay(Timeout.Infinite, ct);
        return (vm, shell, sound, tools);
    }

    // ---------- grid and search ----------

    [Fact]
    public void Grid_lists_every_tool_and_search_filters_live()
    {
        var (vm, _, _, _) = Create();
        Assert.Equal(vm.AllCards.Count, vm.Cards.Count);
        Assert.Contains(vm.Cards, c => c.Id == ToolIds.CpuParker);
        Assert.All(vm.AllCards, c => Assert.False(string.IsNullOrWhiteSpace(c.Title)));
        Assert.Equal(vm.AllCards.Count, vm.AllCards.Select(c => c.Hue).Distinct().Count());

        vm.SearchText = "dns";
        Assert.Equal([ToolIds.Dns], vm.Cards.Select(c => c.Id));
        Assert.False(vm.HasNoResults);

        vm.SearchText = "HOSTS file";
        Assert.Equal([ToolIds.Hosts], vm.Cards.Select(c => c.Id));

        vm.SearchText = "zzz-nothing";
        Assert.Empty(vm.Cards);
        Assert.True(vm.HasNoResults);

        vm.SearchText = "  ";
        Assert.Equal(vm.AllCards.Count, vm.Cards.Count);
    }

    [Fact]
    public void Search_also_matches_descriptions()
    {
        var (vm, _, _, _) = Create();
        vm.SearchText = "Cloudflare";
        Assert.Contains(vm.Cards, c => c.Id == ToolIds.Dns);
    }

    // ---------- Expert gating ----------

    [Fact]
    public async Task Expert_tools_are_locked_until_Expert_mode_is_turned_on()
    {
        var (vm, shell, _, _) = Create();
        var registry = vm.Card(ToolIds.Registry)!;
        var shadow = vm.Card(ToolIds.ShadowCopies)!;
        Assert.True(registry.IsLocked);
        Assert.True(shadow.IsLocked);
        Assert.False(vm.Card(ToolIds.Dns)!.IsLocked);
        Assert.Equal(L.T("ToolsUnlock"), registry.ActionLabel);
        Assert.NotNull(registry.StatusText);

        await vm.ActivateCommand.ExecuteAsync(registry);
        Assert.True(vm.IsExpertConfirmOpen);
        Assert.False(vm.IsToolOpen);

        vm.CancelExpertCommand.Execute(null);
        Assert.False(vm.IsExpertConfirmOpen);
        Assert.False(shell.Preferences.ExpertMode);
        Assert.True(registry.IsLocked);

        // OpenTool (the tour) goes the same way.
        vm.OpenTool(ToolIds.Registry);
        Assert.True(vm.IsExpertConfirmOpen);
        await vm.ConfirmExpertCommand.ExecuteAsync(null);
        Assert.True(shell.Preferences.ExpertMode);
        Assert.False(registry.IsLocked);
        Assert.Equal(ToolIds.Registry, vm.OpenToolId);

        // Expert mode off again: the Expert tool closes and locks.
        shell.Preferences.ExpertMode = false;
        Assert.True(registry.IsLocked);
        Assert.False(vm.IsToolOpen);
        Assert.False(vm.Registry.ScanCommand.CanExecute(null));
    }

    [Fact]
    public async Task Registry_fix_needs_two_confirmations_and_reports_the_backup()
    {
        var (vm, _, _, tools) = Create(expert: true);
        vm.OpenTool(ToolIds.Registry);
        await vm.Registry.ScanCommand.ExecuteAsync(null);
        Assert.Equal(2, vm.Registry.Groups.Count);
        Assert.Equal(2, vm.Registry.SelectedCount);

        vm.Registry.FixCommand.Execute(null);
        Assert.Equal(ConfirmStage.Warning, vm.Registry.Confirm);
        await vm.Registry.ConfirmCommand.ExecuteAsync(null);
        Assert.Equal(ConfirmStage.Final, vm.Registry.Confirm);
        Assert.Null(tools.FixedIds);

        await vm.Registry.ConfirmCommand.ExecuteAsync(null);
        Assert.Equal(ConfirmStage.None, vm.Registry.Confirm);
        Assert.Equal(["r1", "r2"], tools.FixedIds!.Order());
        Assert.Contains(@"C:\backup.reg", vm.Registry.ResultText);
    }

    [Fact]
    public async Task Shadow_copies_delete_only_after_the_second_confirmation()
    {
        var (vm, _, _, tools) = Create(expert: true);
        vm.OpenTool(ToolIds.ShadowCopies);
        await Task.Yield();
        Assert.Equal(1, vm.ShadowCopies.OlderCount);
        vm.ShadowCopies.DeleteOlderCommand.Execute(null);
        await vm.ShadowCopies.ConfirmCommand.ExecuteAsync(null);
        Assert.Equal(0, tools.ShadowDeletes);
        vm.ShadowCopies.CancelConfirmCommand.Execute(null);
        Assert.Equal(ConfirmStage.None, vm.ShadowCopies.Confirm);
        Assert.Equal(0, tools.ShadowDeletes);

        vm.ShadowCopies.DeleteOlderCommand.Execute(null);
        await vm.ShadowCopies.ConfirmCommand.ExecuteAsync(null);
        await vm.ShadowCopies.ConfirmCommand.ExecuteAsync(null);
        Assert.Equal(1, tools.ShadowDeletes);
    }

    // ---------- open and close ----------

    [Fact]
    public async Task OpenTool_and_CloseTool_show_and_hide_a_panel()
    {
        var (vm, _, sound, _) = Create();
        vm.OpenTool(ToolIds.Dns);
        await Task.Yield();
        Assert.True(vm.IsToolOpen);
        Assert.Same(vm.Dns, vm.OpenPanel);
        Assert.Equal(L.T("ToolDnsTitle"), vm.OpenTitle);
        Assert.Contains(SoundEvent.Open, sound.Played);

        vm.CloseTool();
        Assert.False(vm.IsToolOpen);
        Assert.Null(vm.OpenPanel);
        Assert.Equal(SoundEvent.Close, sound.Played[^1]);

        vm.CloseTool(); // nothing open: no sound
        Assert.Equal(1, sound.Played.Count(s => s == SoundEvent.Close));

        vm.OpenTool("no-such-tool");
        Assert.False(vm.IsToolOpen);
    }

    [Fact]
    public void Windows_settings_and_Startup_cards_go_to_their_pages()
    {
        var (vm, shell, _, _) = Create();
        vm.OpenTool(ToolIds.Tweaks);
        Assert.Equal(ModuleId.Tweaks, shell.Current);
        Assert.False(vm.IsToolOpen);

        vm.OpenTool(ToolIds.Startup);
        Assert.Equal(ModuleId.Performance, shell.Current);
        Assert.Equal(ToolsViewModel.StartupTab, shell.GetModule(ModuleId.Performance).SelectedTab);
        Assert.Contains(shell.GetModule(ModuleId.Performance).Tabs, t => t.Key == ToolsViewModel.StartupTab);
    }

    [Fact]
    public async Task Navigating_to_My_Tools_with_a_tool_id_opens_it()
    {
        var (vm, shell, _, _) = Create();
        shell.GoTo(ModuleId.Tools, ToolIds.Hosts);
        await Task.Yield();
        Assert.Equal(ToolIds.Hosts, vm.OpenToolId);
        shell.GoTo(ModuleId.Tools);
        Assert.False(vm.IsToolOpen);
    }

    // ---------- debloat presets ----------

    [Fact]
    public void Every_preset_id_exists_in_the_catalog_and_none_is_Expert()
    {
        var catalog = CatalogTweaks();
        var ids = DebloatPresets.Classic.Concat(DebloatPresets.Quiet).ToList();
        Assert.Equal(ids.Count, ids.Distinct().Count());
        foreach (var id in ids)
        {
            Assert.True(catalog.TryGetValue(id, out var risk), $"{id} is not in catalog/tweaks");
            Assert.NotEqual("expert", risk);
        }
        Assert.Contains("context.classic-menu", DebloatPresets.Classic);
        Assert.Contains("taskbar.align-left", DebloatPresets.Classic);
        Assert.Contains("start.bing-search-off", DebloatPresets.Classic);
    }

    [Fact]
    public async Task Debloat_detects_first_and_applies_only_what_is_off_in_one_run()
    {
        var tweaks = new FakeTweaks(DebloatPresets.Classic.Select((id, i) => new TweakInfo(id, id, "", "Taskbar", Risk.Safe, IsOn: i % 2 == 0)).ToList());
        var (vm, _, _, _) = Create(tweaks: tweaks);
        vm.OpenTool(ToolIds.Debloat);
        await Task.Yield();
        var d = vm.Debloat;
        Assert.Equal("classic", d.SelectedPreset!.Id);
        Assert.Equal(DebloatPresets.Classic.Count, d.Items.Count);
        var off = DebloatPresets.Classic.Where((_, i) => i % 2 == 1).ToList();
        Assert.Equal(off.Count, d.ToChangeCount);

        await d.ApplyCommand.ExecuteAsync(null);
        Assert.Single(tweaks.Applied);
        Assert.Equal(off, tweaks.Applied[0].Select(c => c.Id));
        Assert.All(tweaks.Applied[0], c => Assert.True(c.TurnOn));
        Assert.Equal(0, d.ToChangeCount);
        Assert.False(d.ApplyCommand.CanExecute(null));
    }

    [Fact]
    public async Task Debloat_marks_ids_the_PC_does_not_have_as_unavailable()
    {
        var tweaks = new FakeTweaks([new TweakInfo("context.classic-menu", "Classic menu", "", "Context menu", Risk.Safe, false)]);
        var (vm, _, _, _) = Create(tweaks: tweaks);
        await vm.Debloat.DetectAsync(vm.Debloat.Presets[0]);
        Assert.Equal(DebloatItemState.WillChange, vm.Debloat.Items.Single(i => i.Id == "context.classic-menu").State);
        Assert.All(vm.Debloat.Items.Where(i => i.Id != "context.classic-menu"), i => Assert.Equal(DebloatItemState.Unavailable, i.State));
    }

    // ---------- DNS ----------

    [Fact]
    public async Task Choosing_a_DNS_provider_calls_the_service()
    {
        var (vm, _, _, tools) = Create();
        vm.OpenTool(ToolIds.Dns);
        await Task.Yield();
        Assert.Single(vm.Dns.Adapters);
        Assert.Equal(DnsProvider.Automatic, vm.Dns.Selected);

        vm.Dns.ChooseCommand.Execute(vm.Dns.Choices.Single(c => c.Provider == DnsProvider.Quad9));
        await vm.Dns.ApplyCommand.ExecuteAsync(null);
        Assert.Equal([DnsProvider.Quad9], tools.DnsSet);
        Assert.Equal(MessageKind.Success, UserMessages.KindOf(vm.Dns.Message));
    }

    [Fact]
    public async Task Network_reset_asks_first_and_says_to_restart()
    {
        var (vm, _, _, tools) = Create();
        vm.Dns.ResetNetworkCommand.Execute(null);
        Assert.True(vm.Dns.IsResetConfirmOpen);
        Assert.Empty(tools.Repairs);
        await vm.Dns.ConfirmResetCommand.ExecuteAsync(null);
        Assert.Equal([RepairKind.ResetNetwork], tools.Repairs);
        Assert.True(vm.Dns.RestartNeeded);
    }

    // ---------- System Repair ----------

    [Fact]
    public async Task Repair_streams_console_lines_and_finishes()
    {
        var (vm, _, _, tools) = Create();
        vm.Repair.PickCommand.Execute(vm.Repair.Jobs.Single(j => j.Kind == RepairKind.DismRestoreHealth));
        await vm.Repair.RunCommand.ExecuteAsync(null);
        Assert.Equal([RepairKind.DismRestoreHealth], tools.Repairs);
        Assert.Equal(2, vm.Repair.Lines.Count);
        Assert.Equal(RepairStatus.Succeeded, vm.Repair.Status);
        Assert.Contains("line 2", vm.Repair.ConsoleText);
    }

    [Fact]
    public void Repair_offers_no_Stop_for_jobs_the_helper_cannot_stop_safely()
    {
        var (vm, _, _, _) = Create();
        Assert.All(vm.Repair.Jobs, j => Assert.False(j.CanStop)); // SFC and DISM run to the end
        Assert.False(vm.Repair.StopCommand.CanExecute(null));
    }

    // ---------- Check & optimize drive ----------

    [Fact]
    public async Task Drive_card_shows_the_drive_pill_and_defaults_to_C()
    {
        var (vm, _, _, _) = Create();
        var card = vm.Card(ToolIds.Drive)!;
        Assert.True(card.UsesDrive);
        Assert.Equal(ToolCardKind.Panel, card.Kind);
        Assert.Equal(L.T("Scan"), card.ActionLabel);
        Assert.All(vm.AllCards.Where(c => c.Id != ToolIds.Drive), c => Assert.False(c.UsesDrive));
        Assert.Equal(L.T("ToolDriveLetter", 'C'), vm.Drive.SelectedLabel); // before the list is read

        await vm.Drive.LoadDrivesAsync();
        Assert.Equal(['C', 'D'], vm.Drive.Drives.Select(d => d.Letter));
        Assert.Equal('C', vm.Drive.SelectedDrive!.Letter);
        Assert.Contains("SSD", DriveToolViewModel.Detail(vm.Drive.SelectedDrive));

        vm.Drive.SelectDriveCommand.Execute(vm.Drive.Drives.Single(d => d.Letter == 'D'));
        Assert.Equal(L.T("ToolDriveLetter", 'D'), vm.Drive.SelectedLabel);
        // Opening the panel reads the drives again and keeps the pick.
        vm.OpenTool(ToolIds.Drive);
        await Task.Yield();
        Assert.Equal(ToolIds.Drive, vm.OpenToolId);
        Assert.Equal('D', vm.Drive.SelectedDrive!.Letter);
    }

    [Fact]
    public async Task Optimize_streams_the_console_for_the_picked_drive()
    {
        var (vm, _, _, tools) = Create();
        await vm.Drive.LoadDrivesAsync();
        await vm.Drive.OptimizeCommand.ExecuteAsync(null);
        Assert.Equal(['C'], tools.Optimized);
        Assert.Equal(2, vm.Drive.Lines.Count);
        Assert.Equal(RepairStatus.Succeeded, vm.Drive.Status);
        Assert.Contains("Retrim", vm.Drive.ConsoleText);
        Assert.Equal(MessageKind.Success, UserMessages.KindOf(vm.Drive.Message));
    }

    [Fact]
    public async Task Check_at_next_restart_asks_first()
    {
        var (vm, _, _, tools) = Create();
        await vm.Drive.LoadDrivesAsync();
        vm.Drive.CheckAtRestartCommand.Execute(null);
        Assert.True(vm.Drive.IsCheckConfirmOpen);
        Assert.Empty(tools.CheckScheduled);
        vm.Drive.CancelCheckCommand.Execute(null);
        Assert.False(vm.Drive.IsCheckConfirmOpen);
        Assert.Empty(tools.CheckScheduled);

        vm.Drive.CheckAtRestartCommand.Execute(null);
        await vm.Drive.ConfirmCheckCommand.ExecuteAsync(null);
        Assert.Equal(['C'], tools.CheckScheduled);
        Assert.Equal(MessageKind.Success, UserMessages.KindOf(vm.Drive.Message));
    }

    // ---------- hosts ----------

    [Theory]
    [InlineData("0.0.0.0", true)]
    [InlineData("127.0.0.1", true)]
    [InlineData("::1", true)]
    [InlineData("1.2.3", false)]
    [InlineData("example.com", false)]
    [InlineData("fe80::1%3", false)]
    [InlineData("", false)]
    public void Hosts_addresses_follow_the_helper_rules(string address, bool ok) => Assert.Equal(ok, HostsRules.CheckAddress(address) is null);

    [Theory]
    [InlineData("ads.example.com", true)]
    [InlineData("localhost", true)]
    [InlineData("-bad.example.com", false)]
    [InlineData("bad..example", false)]
    [InlineData("has space.com", false)]
    [InlineData("under_score.com", false)]
    [InlineData("", false)]
    public void Hosts_names_follow_the_helper_rules(string host, bool ok) => Assert.Equal(ok, HostsRules.CheckHost(host) is null);

    [Fact]
    public async Task Hosts_editor_adds_validates_saves_after_confirmation_and_reverts()
    {
        var (vm, _, _, tools) = Create();
        var h = vm.Hosts;
        await h.LoadAsync();
        Assert.Single(h.Entries);
        Assert.False(h.IsDirty);
        Assert.False(h.SaveCommand.CanExecute(null));

        h.NewHost = "ads.example.com";
        Assert.True(h.AddCommand.CanExecute(null));
        h.AddCommand.Execute(null);
        Assert.Equal(2, h.Entries.Count);
        Assert.True(h.IsDirty);
        Assert.True(h.SaveCommand.CanExecute(null));

        h.Entries[1].Host = "bad host";
        Assert.Equal(1, h.ErrorCount);
        Assert.False(h.SaveCommand.CanExecute(null));
        h.Entries[1].Host = "ads.example.com";

        h.SaveCommand.Execute(null);
        Assert.True(h.IsSaveConfirmOpen);
        Assert.Null(tools.SavedHosts);
        await h.ConfirmSaveCommand.ExecuteAsync(null);
        Assert.Equal(2, tools.SavedHosts!.Count);
        Assert.False(h.IsDirty);

        h.Entries[0].Enabled = false;
        Assert.True(h.IsDirty);
        h.RevertCommand.Execute(null);
        Assert.True(h.Entries[0].Enabled);
        Assert.False(h.IsDirty);
    }

    // ---------- CPU Parker ----------

    [Fact]
    public async Task Cpu_parker_reads_cores_unparks_and_undoes_through_history()
    {
        var (vm, _, _, tools) = Create();
        vm.OpenTool(ToolIds.CpuParker);
        await Task.Yield();
        var c = vm.CpuParker;
        Assert.Equal(4, c.Cores.Count);
        Assert.Equal(2, c.Cores.Count(x => x.Parked == true));
        Assert.Equal(50, c.SliderValue);
        Assert.False(c.WindowsDefaultCommand.CanExecute(null));

        await c.UnparkAllCommand.ExecuteAsync(null);
        Assert.Equal([100], tools.ParkingSet);
        Assert.Equal(100, c.MinCoresPercent);
        Assert.True(c.WindowsDefaultCommand.CanExecute(null));

        await c.WindowsDefaultCommand.ExecuteAsync(null);
        Assert.False(c.HasSessionChange);
        var entries = await tools.History!.GetEntriesAsync(CancellationToken.None);
        Assert.Contains(entries, e => e.Id == tools.LastEntryId && e.Undone);

        vm.CloseTool();
        Assert.Null(vm.OpenPanel);
    }

    [Fact]
    public async Task Timer_fix_needs_Expert_mode_then_a_confirmation()
    {
        var tweaks = new FakeTweaks([new TweakInfo(CpuParkerViewModel.PlatformClockTweak, "Platform clock", "", "Gaming", Risk.Expert, false)]);
        var (vm, shell, _, tools) = Create(tweaks: tweaks);
        tools.Timer = new TimerStatus(15.625, 0.5, 15.625, true);
        await vm.CpuParker.LoadAsync();
        Assert.True(vm.CpuParker.CanFixTimer);

        vm.CpuParker.FixTimerCommand.Execute(null);
        Assert.True(vm.IsExpertConfirmOpen);
        Assert.False(vm.CpuParker.IsTimerConfirmOpen);
        await vm.ConfirmExpertCommand.ExecuteAsync(null);
        Assert.True(shell.Preferences.ExpertMode);

        vm.CpuParker.FixTimerCommand.Execute(null);
        Assert.True(vm.CpuParker.IsTimerConfirmOpen);
        Assert.Empty(tweaks.Applied);
        await vm.CpuParker.ConfirmFixTimerCommand.ExecuteAsync(null);
        Assert.Equal(CpuParkerViewModel.PlatformClockTweak, Assert.Single(Assert.Single(tweaks.Applied)).Id);
    }

    [Fact]
    public async Task Cpu_parker_closed_while_loading_never_starts_its_live_view()
    {
        var (vm, shell, _, tools) = Create();
        shell.GoTo(ModuleId.Tools);
        tools.ParkingGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        vm.OpenTool(ToolIds.CpuParker);
        await Until(() => tools.ParkingReads == 1);
        vm.CloseTool(); // Back while the helper is still answering

        tools.ParkingGate.SetResult();
        await Until(() => vm.CpuParker.IsLoaded);
        await Task.Delay(50);
        Assert.False(vm.CpuParker.IsLive);
        Assert.Equal(1, tools.ParkingReads);

        // Opened again and left open: now it runs, and closing stops it.
        tools.ParkingGate = null;
        vm.OpenTool(ToolIds.CpuParker);
        await Until(() => vm.CpuParker.IsLive);
        vm.CloseTool();
        Assert.False(vm.CpuParker.IsLive);
    }

    [Fact]
    public async Task Cpu_parker_live_view_reads_nothing_while_the_window_is_hidden()
    {
        var (vm, shell, _, tools) = Create();
        shell.GoTo(ModuleId.Tools);
        var tick = new SemaphoreSlim(0);
        int waits = 0;
        vm.Delay = async (_, ct) => { Interlocked.Increment(ref waits); await tick.WaitAsync(ct); };
        vm.IsWindowShown = false;
        vm.OpenTool(ToolIds.CpuParker);
        await Until(() => Volatile.Read(ref waits) == 1);
        int reads = tools.ParkingReads;

        tick.Release();
        await Until(() => Volatile.Read(ref waits) == 2);
        Assert.Equal(reads, tools.ParkingReads); // in the tray or minimised: no helper calls

        vm.IsWindowShown = true;
        tick.Release();
        await Until(() => Volatile.Read(ref waits) == 3);
        Assert.Equal(reads + 1, tools.ParkingReads);
        vm.CloseTool();
    }

    [Fact]
    public async Task Cpu_parker_says_when_the_value_is_already_set_and_records_nothing()
    {
        var (vm, _, _, _) = Create();
        var c = vm.CpuParker;
        await c.LoadAsync();
        await c.UnparkAllCommand.ExecuteAsync(null);
        await c.UnparkAllCommand.ExecuteAsync(null); // already 100 %
        Assert.Equal(L.T("ToolCpuSetAlready", 100), c.Message);
        Assert.NotEqual(MessageKind.Success, UserMessages.KindOf(c.Message));
        Assert.Contains("5", c.CoresText); // the battery minimum is shown too
    }

    [Fact]
    public async Task Cpu_parker_plans_come_from_the_tools_service_when_it_knows_them()
    {
        var tweaks = new FakeTweaks([]); // the Tweaks list never has the Performance-module plans
        var (vm, _, _, tools) = Create(tweaks: tweaks);
        tools.Plans = [new(CpuParkerViewModel.UltimateTweak, true, false), new(CpuParkerViewModel.BitsumTweak, false, null)];
        tools.ById = [new TweakInfo(CpuParkerViewModel.PlatformClockTweak, "Platform clock", "", "Gaming", Risk.Expert, false)];
        tools.Timer = new TimerStatus(15.625, 0.5, 15.625, true);
        await vm.CpuParker.LoadAsync();
        var ultimate = vm.CpuParker.Plans[0];
        Assert.True(ultimate.Available);
        Assert.False(ultimate.IsOn);
        Assert.False(vm.CpuParker.Plans[1].Available);
        Assert.True(vm.CpuParker.CanFixTimer);

        await vm.CpuParker.UsePlanCommand.ExecuteAsync(ultimate);
        Assert.Equal(CpuParkerViewModel.UltimateTweak, Assert.Single(Assert.Single(tweaks.Applied)).Id);
    }

    [Fact]
    public async Task Debloat_reads_the_presets_ids_across_modules()
    {
        var tweaks = new FakeTweaks([]); // Quiet's Protection items are not in the Tweaks module's list
        var (vm, _, _, tools) = Create(tweaks: tweaks);
        tools.ById = DebloatPresets.Quiet.Select(id => new TweakInfo(id, id, "", "Privacy", Risk.Safe, false)).ToList();
        await vm.Debloat.DetectAsync(vm.Debloat.Presets.Single(p => p.TweakIds.SequenceEqual(DebloatPresets.Quiet)));
        Assert.All(vm.Debloat.Items, i => Assert.Equal(DebloatItemState.WillChange, i.State));
        Assert.Equal(DebloatPresets.Quiet, tools.ByIdAsked[^1]);
    }

    // ---------- third-party tools ----------

    [Fact]
    public async Task Third_party_tools_install_when_missing_and_launch_when_installed()
    {
        var (vm, _, _, tools) = Create();
        await vm.ActivateAsync();
        var autoruns = vm.Card(ToolIds.Autoruns)!;
        var revo = vm.Card(ToolIds.Revo)!;
        Assert.True(autoruns.IsInstalled);
        Assert.Equal(L.T("ToolsLaunch"), autoruns.ActionLabel);
        Assert.False(revo.IsInstalled);
        Assert.Equal(L.T("Install"), revo.ActionLabel);
        Assert.False(vm.Card(ToolIds.ParkControl)!.CanAct); // not reported by the service

        await vm.ActivateCommand.ExecuteAsync(autoruns);
        Assert.Equal([ToolIds.Autoruns], tools.Launched);

        await vm.ActivateCommand.ExecuteAsync(revo);
        Assert.True(revo.IsInstalled);
        Assert.Equal(L.T("ToolsLaunch"), revo.ActionLabel);
        Assert.Equal(MessageKind.Success, UserMessages.KindOf(vm.Message));

        // OpenTool never installs or launches.
        vm.OpenTool(ToolIds.Revo);
        Assert.Single(tools.Launched);
    }

    // ---------- helpers ----------

    private static async Task Until(Func<bool> condition)
    {
        for (int i = 0; i < 400 && !condition(); i++) await Task.Delay(10);
        Assert.True(condition());
    }

    private static Dictionary<string, string> CatalogTweaks()
    {
        DirectoryInfo? dir = new(AppContext.BaseDirectory);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "catalog", "tweaks"))) dir = dir.Parent;
        Assert.NotNull(dir);
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var file in Directory.EnumerateFiles(Path.Combine(dir!.FullName, "catalog", "tweaks"), "*.json"))
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(file));
            foreach (var t in doc.RootElement.EnumerateArray())
                map[t.GetProperty("id").GetString()!] = t.TryGetProperty("risk", out var r) ? r.GetString() ?? "" : "";
        }
        return map;
    }
}

internal sealed class FakeTweaks(IReadOnlyList<TweakInfo> list) : ITweakService
{
    private List<TweakInfo> _list = list.ToList();
    public List<IReadOnlyList<TweakChange>> Applied { get; } = [];

    public Task<IReadOnlyList<TweakInfo>> GetTweaksAsync(CancellationToken ct) => Task.FromResult<IReadOnlyList<TweakInfo>>(_list.ToList());

    public Task<ApplyResult> ApplyAsync(IReadOnlyList<TweakChange> changes, IProgress<double>? progress, CancellationToken ct)
    {
        Applied.Add(changes);
        _list = _list.Select(t => changes.FirstOrDefault(c => c.Id == t.Id) is { } c ? t with { IsOn = c.TurnOn } : t).ToList();
        return Task.FromResult(new ApplyResult(changes.Count, 0, false, "h1", []));
    }
}

internal sealed class FakeToolsService : ISystemToolsService
{
    private readonly List<HostsEntry> _hosts = [new("127.0.0.1", "localhost", true)];
    private int _minCores = 50;
    private readonly HashSet<string> _installed = [ToolIds.Autoruns];

    public List<DnsProvider> DnsSet { get; } = [];
    public List<int> ParkingSet { get; } = [];
    public List<RepairKind> Repairs { get; } = [];
    public List<string> Launched { get; } = [];
    public IReadOnlyList<HostsEntry>? SavedHosts { get; private set; }
    public IReadOnlyCollection<string>? FixedIds { get; private set; }
    public int ShadowDeletes { get; private set; }
    public string? LastEntryId { get; set; }
    public TimerStatus Timer { get; set; } = new(15.625, 0.5, 15.625, false);
    public IHistoryService? History { get; set; }
    /// <summary>Core parking reads wait for this (a slow helper).</summary>
    public TaskCompletionSource? ParkingGate { get; set; }
    public int ParkingReads => Volatile.Read(ref _parkingReads);
    private int _parkingReads;
    /// <summary>What GetTweaksByIdAsync / GetPowerPlansAsync answer; null = "can't" (the VM falls back to the Tweaks list).</summary>
    public IReadOnlyList<TweakInfo>? ById { get; set; }
    public IReadOnlyList<PowerPlanState>? Plans { get; set; }
    public List<IReadOnlyCollection<string>> ByIdAsked { get; } = [];

    public Task<IReadOnlyList<TweakInfo>?> GetTweaksByIdAsync(IReadOnlyCollection<string> ids, CancellationToken ct)
    {
        ByIdAsked.Add(ids);
        return Task.FromResult(ById is null ? null : (IReadOnlyList<TweakInfo>?)ById.Where(t => ids.Contains(t.Id)).ToList());
    }

    public Task<IReadOnlyList<PowerPlanState>?> GetPowerPlansAsync(IReadOnlyCollection<string> tweakIds, CancellationToken ct) => Task.FromResult(Plans);

    public Task<IReadOnlyList<AdapterDns>> GetDnsAsync(CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<AdapterDns>>([new("eth0", "Ethernet", ["192.168.1.1"], true, null)]);

    public Task<OperationResult> SetDnsAsync(DnsProvider provider, CancellationToken ct)
    {
        DnsSet.Add(provider);
        return Task.FromResult(new OperationResult(1, 0, false, "dns1"));
    }

    public async Task<CoreParkingSnapshot> GetCoreParkingAsync(CancellationToken ct)
    {
        Interlocked.Increment(ref _parkingReads);
        if (ParkingGate is { } gate) await gate.Task.WaitAsync(ct);
        var parked = _minCores < 100;
        return new CoreParkingSnapshot(
            [new(0, false, 30), new(1, false, 12), new(2, parked, 0), new(3, parked, 0)], _minCores, 100, true, MinCoresOnBatteryPercent: 5);
    }

    public async Task<OperationResult> SetCoreParkingAsync(int minCoresPercent, CancellationToken ct)
    {
        ParkingSet.Add(minCoresPercent);
        if (minCoresPercent == _minCores) return new OperationResult(0, 0); // the helper changes and records nothing
        _minCores = minCoresPercent;
        var e = await History!.RecordAsync(ModuleId.Tools, "Core parking", minCoresPercent + "%", true, ct);
        LastEntryId = e.Id;
        return new OperationResult(1, 0, false, LastEntryId);
    }

    public Task<OperationResult> RunRepairAsync(RepairKind kind, IProgress<ConsoleLine> output, CancellationToken ct)
    {
        Repairs.Add(kind);
        output.Report(new ConsoleLine("line 1"));
        output.Report(new ConsoleLine("line 2"));
        return Task.FromResult(new OperationResult(1, 0, kind == RepairKind.ResetNetwork));
    }

    public Task<ToolRestorePointResult> CreateRestorePointAsync(CancellationToken ct) =>
        Task.FromResult(new ToolRestorePointResult(true, false, DateTimeOffset.Now));

    public Task<IReadOnlyList<HostsEntry>> GetHostsAsync(CancellationToken ct) => Task.FromResult<IReadOnlyList<HostsEntry>>(_hosts.ToList());

    public Task<OperationResult> SaveHostsAsync(IReadOnlyList<HostsEntry> entries, CancellationToken ct)
    {
        SavedHosts = entries;
        _hosts.Clear();
        _hosts.AddRange(entries);
        return Task.FromResult(new OperationResult(1, 0, false, "hosts1"));
    }

    public Task<IReadOnlyList<RegistryIssue>> ScanRegistryAsync(IProgress<ScanProgress>? progress, CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<RegistryIssue>>(
        [
            new("r1", RegistryIssueKind.OrphanedUninstallEntry, "Old app", "HKLM\\…\\Uninstall\\Old"),
            new("r2", RegistryIssueKind.BrokenAppPath, "gone.exe", "C:\\gone.exe"),
        ]);

    public Task<RegistryFixResult> FixRegistryAsync(IReadOnlyCollection<string> issueIds, CancellationToken ct)
    {
        FixedIds = issueIds;
        return Task.FromResult(new RegistryFixResult(issueIds.Count, 0, @"C:\backup.reg", "reg1"));
    }

    public Task<IReadOnlyList<ShadowCopyInfo>> GetShadowCopiesAsync(CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<ShadowCopyInfo>>(
        [
            new("s1", "C:", new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.Zero), false),
            new("s2", "C:", new DateTimeOffset(2026, 12, 7, 0, 0, 0, TimeSpan.Zero), true),
        ]);

    public Task<OperationResult> DeleteOlderShadowCopiesAsync(CancellationToken ct)
    {
        ShadowDeletes++;
        return Task.FromResult(new OperationResult(1, 0));
    }

    public Task<TimerStatus> GetTimerStatusAsync(CancellationToken ct) => Task.FromResult(Timer);

    public Task<IReadOnlyList<ExternalTool>> GetExternalToolsAsync(CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<ExternalTool>>(
        [
            new(ToolIds.Autoruns, "Autoruns", "autoruns", _installed.Contains(ToolIds.Autoruns)),
            new(ToolIds.Revo, "Revo Uninstaller", "revo", _installed.Contains(ToolIds.Revo)),
            new(ToolIds.ProfileInspector, "NVIDIA Profile Inspector", "npi", false),
        ]);

    public Task<OperationResult> LaunchExternalToolAsync(string toolId, CancellationToken ct)
    {
        Launched.Add(toolId);
        return Task.FromResult(new OperationResult(1, 0));
    }

    internal void MarkInstalled(string id) => _installed.Add(id);

    // Drive check & optimize
    public List<char> Optimized { get; } = [];
    public List<char> CheckScheduled { get; } = [];

    public Task<IReadOnlyList<ToolDrive>> GetDrivesAsync(CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<ToolDrive>>(
        [
            new('D', "Data", 2_000_000_000_000, 900_000_000_000, false),
            new('C', "Windows", 512_000_000_000, 120_000_000_000, true),
        ]);

    public Task<OperationResult> OptimizeDriveAsync(char drive, IProgress<ConsoleLine> output, CancellationToken ct)
    {
        Optimized.Add(drive);
        output.Report(new ConsoleLine("Retrim: 100% complete."));
        output.Report(new ConsoleLine("The operation completed successfully."));
        return Task.FromResult(new OperationResult(1, 0));
    }

    public Task<OperationResult> ScheduleCheckDiskAsync(char drive, CancellationToken ct)
    {
        CheckScheduled.Add(drive);
        return Task.FromResult(new OperationResult(1, 0, true));
    }
}

/// <summary>Only InstallAsync is used by My Tools: it installs into the fake tool list.</summary>
internal sealed class FakeApps(FakeToolsService tools) : IAppsService
{
    public List<string> Installed { get; } = [];

    public Task<OperationResult> InstallAsync(IReadOnlyCollection<string> catalogIds, IProgress<RunProgress>? progress, CancellationToken ct)
    {
        foreach (var id in catalogIds)
        {
            progress?.Report(new RunProgress(id, 1));
            Installed.Add(id);
            if (id == "revo") tools.MarkInstalled(ToolIds.Revo);
        }
        return Task.FromResult(new OperationResult(catalogIds.Count, 0));
    }

    public Task<IReadOnlyList<InstalledApp>> GetInstalledAsync(CancellationToken ct) => throw new NotSupportedException();
    public Task<IReadOnlyList<AppLeftover>> GetLeftoversAsync(string appId, CancellationToken ct) => throw new NotSupportedException();
    public Task<OperationResult> UninstallAsync(string appId, IReadOnlyCollection<string> leftoverIds, IProgress<double>? progress, CancellationToken ct) => throw new NotSupportedException();
    public Task<IReadOnlyList<AppUpdate>> GetUpdatesAsync(CancellationToken ct) => throw new NotSupportedException();
    public Task<OperationResult> UpdateAsync(IReadOnlyCollection<string> updateIds, IProgress<RunProgress>? progress, CancellationToken ct) => throw new NotSupportedException();
    public Task<IReadOnlyList<BuiltInApp>> GetBuiltInAppsAsync(CancellationToken ct) => throw new NotSupportedException();
    public Task<OperationResult> RemoveBuiltInAsync(IReadOnlyCollection<string> ids, IProgress<double>? progress, CancellationToken ct) => throw new NotSupportedException();
    public Task<OperationResult> ReinstallBuiltInAsync(string id, CancellationToken ct) => throw new NotSupportedException();
    public Task<IReadOnlyList<CatalogApp>> GetCatalogAsync(CancellationToken ct) => throw new NotSupportedException();
    public Task<IReadOnlyList<CatalogPreset>> GetCatalogPresetsAsync(CancellationToken ct) => throw new NotSupportedException();
    public Task<IReadOnlyList<OptionalFeature>> GetOptionalFeaturesAsync(CancellationToken ct) => throw new NotSupportedException();
    public Task<OperationResult> SetFeaturesAsync(IReadOnlyDictionary<string, bool> changes, IProgress<double>? progress, CancellationToken ct) => throw new NotSupportedException();
}
