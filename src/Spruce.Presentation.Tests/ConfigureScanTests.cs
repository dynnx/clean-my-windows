using Spruce.Presentation.Infrastructure;
using Spruce.Presentation.Models;
using Spruce.Presentation.Services;
using Spruce.Presentation.ViewModels;

namespace Spruce.Presentation.Tests;

/// <summary>Configure Scan (brief 2): the parts each module offers, the sheet, what is saved, and that the scan honours it.</summary>
public class ConfigureScanTests
{
    public ConfigureScanTests() => TestEnv.NoSyncContext();

    private sealed class ScopedScan : IScanService, IScopedScanService
    {
        public ScanScope? Seen { get; private set; }
        public int PlainCalls { get; private set; }
        public IReadOnlyCollection<string>? RunIds { get; private set; }

        public Task<ModuleScanResult> ScanAsync(ModuleId module, IProgress<ScanProgress> progress, CancellationToken ct)
        {
            PlainCalls++;
            return Task.FromResult(ScriptedScanService.SampleResult());
        }

        public Task<ModuleScanResult> ScanAsync(ModuleId module, ScanScope scope, IProgress<ScanProgress> progress, CancellationToken ct)
        {
            Seen = scope;
            return Task.FromResult(ScriptedScanService.SampleResult());
        }

        public Task<RunSummary> RunAsync(ModuleId module, IReadOnlyCollection<string> selectedItemIds, IProgress<RunProgress> progress, CancellationToken ct)
        {
            RunIds = selectedItemIds;
            return Task.FromResult(new RunSummary("done", []));
        }

        public Task<IReadOnlyList<Recommendation>> GetRecommendationsAsync(CancellationToken ct) => Task.FromResult<IReadOnlyList<Recommendation>>([]);
    }

    [Fact]
    public void Every_scanning_module_offers_its_parts_keyed_by_its_cards()
    {
        Assert.Equal(["cleanup", "protection", "performance", "applications", "clutter"], ModuleCatalog.ScanParts(ModuleId.Smart).Select(p => p.Key));
        Assert.Equal(["junk", "browsers", "recycle"], ModuleCatalog.ScanParts(ModuleId.Cleanup).Select(p => p.Key));
        Assert.Equal(["threats", "privacy"], ModuleCatalog.ScanParts(ModuleId.Protection).Select(p => p.Key));
        Assert.Equal(["maintenance", "startup"], ModuleCatalog.ScanParts(ModuleId.Performance).Select(p => p.Key));
        Assert.Equal(["updater", "uninstaller", "builtin"], ModuleCatalog.ScanParts(ModuleId.Applications).Select(p => p.Key));
        Assert.Equal(["large", "duplicates", "photos", "downloads"], ModuleCatalog.ScanParts(ModuleId.Clutter).Select(p => p.Key));
        foreach (var id in new[] { ModuleId.Lens, ModuleId.Tweaks, ModuleId.Tools, ModuleId.Installer, ModuleId.Activity })
            Assert.Empty(ModuleCatalog.ScanParts(id));
        Assert.All(ModuleCatalog.All.SelectMany(m => ModuleCatalog.ScanParts(m.Id)), p => Assert.False(string.IsNullOrWhiteSpace(p.Label)));
    }

    [Theory]
    [InlineData(ModuleId.Smart)]
    [InlineData(ModuleId.Cleanup)]
    [InlineData(ModuleId.Protection)]
    [InlineData(ModuleId.Performance)]
    [InlineData(ModuleId.Applications)]
    [InlineData(ModuleId.Clutter)]
    public async Task Demo_scan_cards_match_the_parts_offered(ModuleId id)
    {
        var (shell, _, _, _) = TestEnv.Shell(FakeClock.On(2026, 11, 1));
        shell.GoTo(id);
        var flow = shell.CurrentModule.Flow!;
        flow.PlayScanTicks = false;
        await flow.ScanCommand.ExecuteAsync(null);
        Assert.Equal(ModuleCatalog.ScanParts(id).Select(p => p.Key), flow.Cards.Select(c => c.Key));
    }

    [Fact]
    public void The_sheet_saves_the_choice_and_it_survives_a_restart()
    {
        var (shell, sound, store, clock) = TestEnv.Shell(FakeClock.On(2026, 11, 1));
        var flow = shell.GetModule(ModuleId.Smart).Flow!;
        Assert.True(flow.CanConfigureScan);
        Assert.True(flow.Scope.IsEverything);

        flow.OpenConfigureCommand.Execute(null);
        Assert.True(flow.IsConfigureOpen);
        Assert.All(flow.ConfigureParts, c => Assert.True(c.IsIncluded));
        Assert.Contains(SoundEvent.Open, sound.Played);
        flow.ConfigureParts.Single(c => c.Key == "applications").IsIncluded = false;
        flow.ConfigureParts.Single(c => c.Key == "clutter").IsIncluded = false;
        flow.SaveConfigureCommand.Execute(null);

        Assert.False(flow.IsConfigureOpen);
        Assert.False(flow.Scope.Includes("applications"));
        Assert.True(flow.Scope.Includes("cleanup"));
        Assert.Equal(["applications", "clutter"], store.Current.ScanExclusions!["Smart"]);
        // Other modules are untouched.
        Assert.True(shell.GetModule(ModuleId.Cleanup).Flow!.Scope.IsEverything);

        // A new shell over the same settings file reads it back, and the sheet opens with the saved ticks.
        var services = Spruce.Presentation.Demo.DemoServices.Create(new Spruce.Presentation.Demo.DemoTiming(0), clock, store, new RecordingSound());
        var again = new ShellViewModel(services, isDemo: true).GetModule(ModuleId.Smart).Flow!;
        Assert.Equal(flow.Scope, again.Scope);
        again.OpenConfigureCommand.Execute(null);
        Assert.False(again.ConfigureParts.Single(c => c.Key == "clutter").IsIncluded);

        // Everything ticked again removes the entry.
        again.IncludeAllPartsCommand.Execute(null);
        again.SaveConfigureCommand.Execute(null);
        Assert.Null(store.Current.ScanExclusions);
    }

    [Fact]
    public void Cancel_keeps_the_saved_choice_and_at_least_one_part_must_stay()
    {
        var (shell, _, store, _) = TestEnv.Shell(FakeClock.On(2026, 11, 1));
        var flow = shell.GetModule(ModuleId.Cleanup).Flow!;
        flow.OpenConfigureCommand.Execute(null);
        foreach (var c in flow.ConfigureParts) c.IsIncluded = false;
        Assert.False(flow.SaveConfigureCommand.CanExecute(null));
        flow.SaveConfigureCommand.Execute(null);
        Assert.True(flow.IsConfigureOpen);
        flow.CancelConfigureCommand.Execute(null);
        Assert.False(flow.IsConfigureOpen);
        Assert.True(flow.Scope.IsEverything);
        Assert.Null(store.Current.ScanExclusions);
    }

    [Fact]
    public async Task The_scan_leaves_out_what_was_unticked_and_never_runs_it()
    {
        var (shell, _, _, _) = TestEnv.Shell(FakeClock.On(2026, 11, 1));
        shell.Preferences.SetScanScope(new ScanScope(ModuleId.Cleanup, ["browsers"]));
        var scan = new ScopedScan();
        var flow = new ModuleFlowViewModel(ModuleCatalog.Get(ModuleId.Cleanup), scan, new RecordingSound(), FakeClock.On(2026, 11, 20), () => false, () => 0)
        {
            Preferences = shell.Preferences,
        };
        await flow.ScanCommand.ExecuteAsync(null);

        // A service that can skip parts is told which; either way the result holds only the parts left in.
        Assert.Equal(0, scan.PlainCalls);
        Assert.Equal(new ScanScope(ModuleId.Cleanup, ["browsers"]), scan.Seen);
        Assert.Equal(["junk"], flow.Cards.Select(c => c.Key));
        Assert.All(flow.Review!.Categories, c => Assert.Equal("junk", c.CardKey));

        await flow.RunCommand.ExecuteAsync(null);
        Assert.Equal(["t1", "t2"], scan.RunIds!.Order());
    }

    [Fact]
    public async Task A_plain_service_scans_everything_but_the_flow_still_drops_the_parts_left_out()
    {
        var (shell, _, _, _) = TestEnv.Shell(FakeClock.On(2026, 11, 1));
        shell.Preferences.SetScanScope(new ScanScope(ModuleId.Cleanup, ["junk", "browsers"]));
        var scan = new ScriptedScanService();
        var flow = new ModuleFlowViewModel(ModuleCatalog.Get(ModuleId.Cleanup), scan, new RecordingSound(), FakeClock.On(2026, 11, 20), () => false, () => 0)
        {
            Preferences = shell.Preferences,
        };
        var scanning = flow.ScanCommand.ExecuteAsync(null);
        scan.Scan.SetResult(ScriptedScanService.SampleResult());
        await scanning;
        Assert.Empty(flow.Cards);
        Assert.Null(flow.Review);

        // Nothing is left to run: the service is not asked (an empty selection would run all of the scan's safe items).
        await flow.RunCommand.ExecuteAsync(null);
        Assert.Null(scan.RunIds);
        Assert.Equal(FlowState.Done, flow.State);
    }

    [Fact]
    public void Within_filters_cards_and_categories_by_part()
    {
        var r = ScriptedScanService.SampleResult();
        Assert.Same(r, ModuleFlowViewModel.Within(r, ScanScope.Everything(ModuleId.Cleanup)));
        var only = ModuleFlowViewModel.Within(r, new ScanScope(ModuleId.Cleanup, ["junk"]));
        Assert.Equal(["browsers"], only.Cards.Select(c => c.Key));
        Assert.Equal(["edge"], only.Categories.Select(c => c.Id));
    }
}
