using Spruce.Presentation.Demo;
using Spruce.Presentation.Infrastructure;
using Spruce.Presentation.Models;
using Spruce.Presentation.Services;
using Spruce.Presentation.ViewModels;

namespace Spruce.Presentation.Tests;

/// <summary>Items whose NotRemovableReason is set (the delete guard refuses them) can't be ticked, are skipped by
/// select-all and are never handed to removal, whatever the page does (the view-models enforce it themselves).</summary>
public sealed class NotRemovableTests
{
    private sealed class FakeApps : IAppsService
    {
        public IReadOnlyCollection<string>? UninstalledLeftovers { get; private set; }

        public Task<IReadOnlyList<InstalledApp>> GetInstalledAsync(CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<InstalledApp>>([new("zoom", "Zoom", "Zoom Video", "6.0", 300_000_000, null, AppSource.Win32)]);

        public Task<IReadOnlyList<AppLeftover>> GetLeftoversAsync(string appId, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<AppLeftover>>(
            [
                new("l1", "Folder", @"C:\Users\me\AppData\Roaming\Zoom", 40_000_000),
                new("l2", "Folder", @"C:\Windows\System32\zoomhook", 9_000_000, Selected: true, NotRemovableReason: "Windows needs this folder."),
                new("l3", "Registry", @"HKCU\Software\Zoom", 1_000, Selected: false),
            ]);

        public Task<OperationResult> UninstallAsync(string appId, IReadOnlyCollection<string> leftoverIds, IProgress<double>? progress, CancellationToken ct)
        {
            UninstalledLeftovers = leftoverIds;
            return Task.FromResult(new OperationResult(1, 0));
        }

        public Task<IReadOnlyList<AppUpdate>> GetUpdatesAsync(CancellationToken ct) => Task.FromResult<IReadOnlyList<AppUpdate>>([]);
        public Task<OperationResult> UpdateAsync(IReadOnlyCollection<string> updateIds, IProgress<RunProgress>? progress, CancellationToken ct) => Task.FromResult(new OperationResult(0, 0));
        public Task<IReadOnlyList<BuiltInApp>> GetBuiltInAppsAsync(CancellationToken ct) => Task.FromResult<IReadOnlyList<BuiltInApp>>([]);
        public Task<OperationResult> RemoveBuiltInAsync(IReadOnlyCollection<string> ids, IProgress<double>? progress, CancellationToken ct) => Task.FromResult(new OperationResult(0, 0));
        public Task<OperationResult> ReinstallBuiltInAsync(string id, CancellationToken ct) => Task.FromResult(new OperationResult(0, 0));
        public Task<IReadOnlyList<CatalogApp>> GetCatalogAsync(CancellationToken ct) => Task.FromResult<IReadOnlyList<CatalogApp>>([]);
        public Task<IReadOnlyList<CatalogPreset>> GetCatalogPresetsAsync(CancellationToken ct) => Task.FromResult<IReadOnlyList<CatalogPreset>>([]);
        public Task<OperationResult> InstallAsync(IReadOnlyCollection<string> catalogIds, IProgress<RunProgress>? progress, CancellationToken ct) => Task.FromResult(new OperationResult(0, 0));
        public Task<IReadOnlyList<OptionalFeature>> GetOptionalFeaturesAsync(CancellationToken ct) => Task.FromResult<IReadOnlyList<OptionalFeature>>([]);
        public Task<OperationResult> SetFeaturesAsync(IReadOnlyDictionary<string, bool> changes, IProgress<double>? progress, CancellationToken ct) => Task.FromResult(new OperationResult(0, 0));
    }

    private sealed class FakeLens : ISpaceLensService
    {
        public IReadOnlyCollection<string>? Removed { get; private set; }

        public Task<IReadOnlyList<DriveSummary>> GetDrivesAsync(CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<DriveSummary>>([new(@"C:\", "Windows (C:)", 1_000_000_000_000, 400_000_000_000)]);

        public Task<SpaceNode> ScanAsync(string root, IProgress<ScanProgress>? progress, CancellationToken ct) =>
            Task.FromResult(new SpaceNode("C:", @"C:\", 600, true,
            [
                SpaceNode.File("big.iso", @"C:\big.iso", 300),
                SpaceNode.File("pagefile.sys", @"C:\pagefile.sys", 200, "Windows uses this file."),
                SpaceNode.File("notes.txt", @"C:\notes.txt", 100),
            ]));

        public Task<long> RemoveAsync(IReadOnlyCollection<string> paths, CancellationToken ct)
        {
            Removed = paths;
            return Task.FromResult(400L);
        }
    }

    private static async Task<UninstallerViewModel> UninstallerWithLeftoversAsync(FakeApps apps)
    {
        TestEnv.NoSyncContext();
        var vm = new UninstallerViewModel(apps, new RecordingSound(), FakeClock.On(2026, 11, 20));
        await vm.LoadAsync();
        vm.SelectedApp = vm.VisibleApps[0];
        // Leftovers load on selection; the fake answers at once, so give the continuation a turn.
        for (int i = 0; i < 20 && vm.Leftovers.Count == 0; i++) await Task.Yield();
        Assert.Equal(3, vm.Leftovers.Count);
        return vm;
    }

    [Fact]
    public async Task Uninstaller_never_ticks_a_refused_leftover()
    {
        var vm = await UninstallerWithLeftoversAsync(new FakeApps());
        var blocked = vm.Leftovers.Single(l => l.Model.Id == "l2");
        Assert.False(blocked.CanSelect);
        Assert.False(blocked.IsSelected); // the service said Selected: true
        blocked.IsSelected = true;
        Assert.False(blocked.IsSelected);
        Assert.Equal(40_000_000, vm.LeftoverBytes);
    }

    [Fact]
    public async Task Uninstaller_select_all_skips_refused_leftovers()
    {
        var vm = await UninstallerWithLeftoversAsync(new FakeApps());
        vm.SelectAllLeftoversCommand.Execute(true);
        Assert.Equal(["l1", "l3"], vm.Leftovers.Where(l => l.IsSelected).Select(l => l.Model.Id).ToArray());
        vm.SelectAllLeftoversCommand.Execute(false);
        Assert.DoesNotContain(vm.Leftovers, l => l.IsSelected);
    }

    [Fact]
    public async Task Uninstaller_never_passes_a_refused_leftover_to_removal()
    {
        var apps = new FakeApps();
        var vm = await UninstallerWithLeftoversAsync(apps);
        vm.SelectAllLeftoversCommand.Execute(true);
        await vm.UninstallCommand.ExecuteAsync(null);
        Assert.NotNull(apps.UninstalledLeftovers);
        Assert.Equal(["l1", "l3"], apps.UninstalledLeftovers!.ToArray());
    }

    private static async Task<(SpaceLensViewModel Lens, FakeLens Service)> ScannedLensAsync()
    {
        TestEnv.NoSyncContext();
        var clock = FakeClock.On(2026, 11, 1);
        var store = new InMemorySettingsStore(new AppSettings(OnboardingSeen: true));
        var sound = new RecordingSound();
        var fake = new FakeLens();
        var services = DemoServices.Create(new DemoTiming(0), clock, store, sound) with { SpaceLens = fake };
        var shell = new ShellViewModel(services, isDemo: true);
        shell.GoTo(ModuleId.Lens);
        var lens = (SpaceLensViewModel)shell.GetModule(ModuleId.Lens); // My Clutter's Space Lens tab
        await lens.ActivateAsync();
        await lens.ScanCommand.ExecuteAsync(null);
        Assert.Equal(LensState.Map, lens.State);
        return (lens, fake);
    }

    [Fact]
    public async Task Space_lens_never_ticks_a_refused_item()
    {
        var (lens, _) = await ScannedLensAsync();
        var pagefile = lens.Root!.Children.Single(n => n.Name == "pagefile.sys");
        Assert.False(pagefile.CanRemove);
        pagefile.IsSelected = true;
        Assert.False(pagefile.IsSelected);
        Assert.Empty(lens.SelectedItems);
        Assert.False(lens.RemoveSelectedCommand.CanExecute(null));
    }

    [Fact]
    public async Task Space_lens_select_all_skips_refused_items_and_removal_never_gets_them()
    {
        var (lens, service) = await ScannedLensAsync();
        lens.SelectAllCommand.Execute(null);
        Assert.Equal(["big.iso", "notes.txt"], lens.SelectedItems.Select(n => n.Name).Order().ToArray());
        Assert.Equal(400, lens.SelectedBytes);

        await lens.RemoveSelectedCommand.ExecuteAsync(null); // opens the confirmation
        await lens.RemoveSelectedCommand.ExecuteAsync(null); // confirms
        Assert.NotNull(service.Removed);
        Assert.Equal([@"C:\big.iso", @"C:\notes.txt"], service.Removed!.Order().ToArray());
        Assert.Contains(lens.Root!.Children, n => n.Name == "pagefile.sys");
    }
}
