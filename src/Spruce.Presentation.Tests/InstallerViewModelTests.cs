using Spruce.Presentation.Demo;
using Spruce.Presentation.Infrastructure;
using Spruce.Presentation.Models;
using Spruce.Presentation.Services;
using Spruce.Presentation.ViewModels;
using Xunit;

namespace Spruce.Presentation.Tests;

public class InstallerViewModelTests
{
    private static async Task<(InstallerViewModel Vm, RecordingSound Sound, ShellViewModel Shell)> LoadedAsync(Func<IAppsService, IAppsService>? wrap = null)
    {
        TestEnv.NoSyncContext();
        var sound = new RecordingSound();
        var services = DemoServices.Create(new DemoTiming(0), FakeClock.On(2026, 12, 8), new InMemorySettingsStore(new AppSettings(OnboardingSeen: true)), sound);
        if (wrap is not null) services = services with { Apps = wrap(services.Apps) };
        var shell = new ShellViewModel(services, isDemo: true);
        var vm = (InstallerViewModel)shell.GetModule(ModuleId.Installer);
        await vm.LoadAsync();
        return (vm, sound, shell);
    }

    [Fact]
    public async Task Loads_the_catalogue_by_category_with_chips_and_presets()
    {
        var (vm, _, _) = await LoadedAsync();
        Assert.False(vm.IsLoading);
        Assert.True(vm.IsBrowsing);
        Assert.Equal(6, vm.Categories.Count);
        Assert.Equal(vm.Categories.Count + 1, vm.Chips.Count);
        Assert.Null(vm.Chips[0].Name); // "All"
        Assert.Equal(vm.Apps.Count, vm.Categories.Sum(c => c.Apps.Count));
        Assert.Equal(Enumerable.Range(0, 6), vm.Categories.Select(c => c.ColorIndex));
        Assert.Contains(vm.Presets, p => p.Id == "gaming");
        Assert.Contains(vm.Presets, p => p.Id == "tweaking");
        Assert.Contains(vm.Presets, p => p.Id == "essentials");
        Assert.Equal(0, vm.SelectedCount);
        Assert.False(vm.InstallSelectedCommand.CanExecute(null));
    }

    [Fact]
    public async Task Search_and_the_category_filter_narrow_the_grid()
    {
        var (vm, _, _) = await LoadedAsync();
        vm.SearchText = "firefox";
        var only = Assert.Single(vm.Categories);
        Assert.Contains(only.Apps, a => a.Id == "c-firefox");
        Assert.All(vm.Categories.SelectMany(c => c.Apps), a => Assert.Contains("fire", a.Name + a.Description + a.WingetId, StringComparison.OrdinalIgnoreCase));

        vm.SearchText = "Mozilla.Firefox"; // the winget id is searchable too
        Assert.Contains(vm.Categories.SelectMany(c => c.Apps), a => a.Id == "c-firefox");

        vm.SearchText = "no such app at all";
        Assert.Empty(vm.Categories);
        Assert.True(vm.NoMatches);

        vm.SearchText = "";
        vm.SelectCategoryCommand.Execute(vm.Chips[2].Name);
        var cat = Assert.Single(vm.Categories);
        Assert.Equal(vm.Chips[2].Name, cat.Name);
        vm.SelectCategoryCommand.Execute(null);
        Assert.Equal(6, vm.Categories.Count);
        Assert.False(vm.NoMatches);
    }

    [Fact]
    public async Task Toggle_selects_and_counts_but_never_an_installed_app()
    {
        var (vm, sound, _) = await LoadedAsync();
        vm.Toggle("c-firefox");
        vm.Toggle("c-audacity");
        Assert.Equal(2, vm.SelectedCount);
        Assert.True(vm.InstallSelectedCommand.CanExecute(null));
        Assert.Contains("2", vm.InstallButtonText);
        Assert.Contains(SoundEvent.Select, sound.Played);

        var chrome = vm.Apps.Single(a => a.Id == "c-chrome"); // installed in the demo data
        Assert.True(chrome.IsInstalled);
        vm.Toggle("c-chrome");
        chrome.IsSelected = true;
        Assert.False(chrome.IsSelected);
        Assert.Equal(2, vm.SelectedCount);

        vm.Toggle("c-firefox");
        Assert.Equal(1, vm.SelectedCount);
        vm.Toggle("no-such-id"); // ignored
        Assert.Equal(1, vm.SelectedCount);

        vm.ClearSelectionCommand.Execute(null);
        Assert.Equal(0, vm.SelectedCount);
    }

    [Fact]
    public async Task A_preset_ticks_only_what_is_not_installed()
    {
        var (vm, _, _) = await LoadedAsync();
        var gaming = vm.Presets.Single(p => p.Id == "gaming");
        vm.ApplyPresetCommand.Execute(gaming);
        var picked = vm.Apps.Where(a => a.IsSelected).Select(a => a.Id).ToHashSet();
        Assert.NotEmpty(picked);
        Assert.All(picked, id => Assert.Contains(id, gaming.AppIds));
        Assert.All(vm.Apps.Where(a => gaming.AppIds.Contains(a.Id)), a => Assert.Equal(!a.IsInstalled, a.IsSelected));
        Assert.Contains("c-directx", picked);
        Assert.DoesNotContain("c-steam", picked); // installed in the demo data
    }

    [Fact]
    public async Task Install_runs_each_app_through_its_phases_and_records_the_history()
    {
        var (vm, sound, _) = await LoadedAsync();
        var firefox = vm.Apps.Single(a => a.Id == "c-firefox");
        var phases = new List<InstallPhase?>();
        var percents = new List<int>();
        firefox.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(InstallerAppViewModel.Phase) && phases.LastOrDefault() != firefox.Phase) phases.Add(firefox.Phase);
            if (e.PropertyName == nameof(InstallerAppViewModel.DownloadPercent) && firefox.DownloadPercent is { } d) percents.Add(d);
        };
        var states = new List<InstallerState>();
        vm.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(InstallerViewModel.State)) states.Add(vm.State); };
        vm.Toggle("c-firefox");
        vm.Toggle("c-audacity");

        await vm.InstallSelectedCommand.ExecuteAsync(null);

        Assert.Equal([InstallerState.Installing, InstallerState.Finished], states);
        Assert.Equal([InstallPhase.Queued, InstallPhase.Downloading, InstallPhase.Installing, InstallPhase.Installed], phases);
        Assert.Equal(100, percents.Max());
        Assert.Equal(percents.OrderBy(p => p), percents);
        Assert.Equal(2, vm.Queue.Count);
        Assert.All(vm.Queue, a =>
        {
            Assert.Equal(InstallPhase.Installed, a.Phase);
            Assert.True(a.IsInstalled);
            Assert.False(a.IsSelected);
            Assert.Equal(1, a.Progress);
        });
        Assert.Equal(1, vm.OverallProgress);
        Assert.Equal(0, vm.SelectedCount);
        Assert.NotNull(vm.HistoryEntryId);
        Assert.Contains("2", vm.ResultText);
        Assert.Contains(SoundEvent.Done, sound.Played);
        Assert.True(vm.FinishCommand.CanExecute(null));

        // Toggling during and after a run is refused; Done goes back to the grid.
        vm.Toggle("c-brave");
        Assert.Equal(0, vm.SelectedCount);
        vm.FinishCommand.Execute(null);
        Assert.True(vm.IsBrowsing);
        Assert.Empty(vm.Queue);
        Assert.Null(firefox.Phase);
        vm.Toggle("c-firefox"); // now installed
        Assert.Equal(0, vm.SelectedCount);
    }

    [Fact]
    public async Task Each_app_shows_its_own_status_failed_with_the_reason_and_already_installed_as_skipped()
    {
        var (vm, sound, _) = await LoadedAsync(inner => new ScriptedApps(inner)
        {
            Install = (ids, progress, _) =>
            {
                var list = ids.ToList();
                foreach (var id in list) progress?.Report(InstallProgress.Report(id, InstallPhase.Queued));
                progress?.Report(InstallProgress.Report(list[0], InstallPhase.Downloading, 40));
                progress?.Report(InstallProgress.Report(list[0], InstallPhase.Failed, reason: "the download failed | twice"));
                progress?.Report(InstallProgress.Report(list[1], InstallPhase.AlreadyInstalled));
                return Task.FromResult(new OperationResult(0, 1, Message: "1 app couldn't be installed."));
            },
        });
        vm.Toggle("c-brave");
        vm.Toggle("c-zen");
        await vm.InstallSelectedCommand.ExecuteAsync(null);

        var brave = vm.Queue.Single(a => a.Id == "c-brave");
        var zen = vm.Queue.Single(a => a.Id == "c-zen");
        Assert.Equal(InstallPhase.Failed, brave.Phase);
        Assert.Equal("the download failed | twice", brave.FailureReason);
        Assert.Contains("the download failed | twice", brave.StatusText);
        Assert.True(brave.IsSelected); // stays ticked for another try
        Assert.False(brave.IsInstalled);
        Assert.Equal(InstallPhase.AlreadyInstalled, zen.Phase);
        Assert.True(zen.IsInstalled);
        Assert.True(vm.IsFinished);
        Assert.Contains(SoundEvent.Error, sound.Played);
        Assert.NotNull(vm.ResultText);
    }

    [Fact]
    public async Task Cancel_stops_the_run_and_the_rest_show_as_cancelled()
    {
        var started = new TaskCompletionSource();
        var (vm, _, _) = await LoadedAsync(inner => new ScriptedApps(inner)
        {
            Install = async (ids, progress, ct) =>
            {
                var list = ids.ToList();
                foreach (var id in list) progress?.Report(InstallProgress.Report(id, InstallPhase.Queued));
                progress?.Report(InstallProgress.Report(list[0], InstallPhase.Downloading, 10));
                started.SetResult();
                await Task.Delay(Timeout.Infinite, ct);
                return new OperationResult(0, 0);
            },
        });
        vm.Toggle("c-brave");
        vm.Toggle("c-zen");
        var run = vm.InstallSelectedCommand.ExecuteAsync(null);
        await started.Task;
        Assert.True(vm.IsInstalling);
        Assert.Equal(InstallPhase.Downloading, vm.Queue[0].Phase);
        Assert.Contains("10", vm.Queue[0].StatusText);
        Assert.Contains(vm.Queue[0].Name, vm.ProgressText);
        Assert.True(vm.CancelCommand.CanExecute(null));
        Assert.False(vm.InstallSelectedCommand.CanExecute(null));

        vm.CancelCommand.Execute(null);
        await run;

        Assert.True(vm.IsFinished);
        Assert.All(vm.Queue, a => Assert.Equal(InstallPhase.Cancelled, a.Phase));
        Assert.All(vm.Queue, a => Assert.True(a.IsSelected));
        Assert.False(vm.IsCancelling);
    }

    [Fact]
    public async Task When_winget_is_missing_the_grid_comes_back_with_the_ticks_and_the_message()
    {
        var (vm, _, _) = await LoadedAsync(inner => new ScriptedApps(inner)
        {
            Install = (_, _, _) => throw new InvalidOperationException("App Installer (winget) isn't available on this PC."),
        });
        vm.Toggle("c-brave");
        await vm.InstallSelectedCommand.ExecuteAsync(null);
        Assert.True(vm.IsBrowsing);
        Assert.Empty(vm.Queue);
        Assert.Equal(1, vm.SelectedCount);
        Assert.Null(vm.Apps.Single(a => a.Id == "c-brave").Phase);
        Assert.False(string.IsNullOrEmpty(vm.Message));
    }

    [Fact]
    public void Install_progress_round_trips_through_RunProgress()
    {
        var p = InstallProgress.Report("c-x", InstallPhase.Downloading, 42);
        Assert.Equal("c-x", p.CardKey);
        Assert.InRange(p.Fraction, 0.05, 0.8);
        Assert.True(InstallProgress.TryRead(p, out var phase, out var pct, out var reason));
        Assert.Equal(InstallPhase.Downloading, phase);
        Assert.Equal(42, pct);
        Assert.Null(reason);

        Assert.True(InstallProgress.TryRead(InstallProgress.Report("c-x", InstallPhase.Failed, reason: "a|b"), out phase, out pct, out reason));
        Assert.Equal(InstallPhase.Failed, phase);
        Assert.Null(pct);
        Assert.Equal("a|b", reason);

        Assert.Equal(1, InstallProgress.Report("c-x", InstallPhase.Installed).Fraction);
        Assert.Equal(0, InstallProgress.Report("c-x", InstallPhase.Queued).Fraction);
        Assert.False(InstallProgress.TryRead(new RunProgress("c-x", 0.5, "Firefox"), out _, out _, out _));
        Assert.False(InstallProgress.TryRead(new RunProgress("c-x", 0.5, "install|Bogus||"), out _, out _, out _));
    }

    [Theory]
    [InlineData("VLC media player", "VLC")]
    [InlineData("Google Chrome", "GC")]
    [InlineData("PowerToys", "PT")]
    [InlineData("7-Zip", "7Z")]
    [InlineData("Steam", "S")]
    [InlineData("HWiNFO64", "HW")]
    [InlineData("qBittorrent", "QB")]
    [InlineData(".NET Desktop Runtime 8", "NET")]
    [InlineData("Visual C++ 2015-2022 (x64)", "VC")]
    [InlineData("", "?")]
    public void Monograms_are_short_and_our_own(string name, string expected) => Assert.Equal(expected, InstallerAppViewModel.MakeMonogram(name));

    [Fact]
    public async Task The_shell_lists_the_installer_and_applications_no_longer_has_an_install_tab()
    {
        var (_, _, shell) = await LoadedAsync();
        var apps = (ApplicationsViewModel)shell.GetModule(ModuleId.Applications);
        Assert.DoesNotContain(apps.Tabs, t => t.Key == "install");
        Assert.Equal(["", "uninstaller", "updater", "builtin", "features"], apps.Tabs.Select(t => t.Key));
    }

    [Fact]
    public async Task Showing_the_page_again_rereads_which_apps_are_installed()
    {
        ScriptedApps? apps = null;
        var (vm, _, _) = await LoadedAsync(inner => apps = new ScriptedApps(inner));
        var chrome = vm.Apps.Single(a => a.Id == "c-chrome");
        var firefox = vm.Apps.Single(a => a.Id == "c-firefox");
        Assert.True(chrome.IsInstalled);
        Assert.False(firefox.IsInstalled);
        vm.Toggle("c-firefox");
        Assert.True(firefox.IsSelected);

        // Chrome was uninstalled in the Uninstaller; Firefox was installed from My Tools.
        apps!.Catalog = list => list.Select(a => a.Id switch
        {
            "c-chrome" => a with { Installed = false },
            "c-firefox" => a with { Installed = true },
            _ => a,
        }).ToList();
        await vm.RefreshInstalledAsync();

        Assert.False(chrome.IsInstalled);
        Assert.True(chrome.CanSelect);
        vm.Toggle("c-chrome");
        Assert.True(chrome.IsSelected);
        Assert.True(firefox.IsInstalled);
        Assert.False(firefox.IsSelected); // an installed app loses its tick
        Assert.Equal(1, vm.SelectedCount);
    }

    [Fact]
    public async Task A_failed_reread_keeps_the_grid_as_it_was()
    {
        ScriptedApps? apps = null;
        var (vm, _, _) = await LoadedAsync(inner => apps = new ScriptedApps(inner));
        apps!.Catalog = _ => throw new InvalidOperationException("winget broke");
        await vm.RefreshInstalledAsync();
        Assert.True(vm.Apps.Single(a => a.Id == "c-chrome").IsInstalled);
        Assert.Null(vm.Message);
    }

    /// <summary>The demo apps service with a scripted install.</summary>
    private sealed class ScriptedApps(IAppsService inner) : IAppsService
    {
        public Func<IReadOnlyCollection<string>, IProgress<RunProgress>?, CancellationToken, Task<OperationResult>>? Install { get; init; }

        public Task<OperationResult> InstallAsync(IReadOnlyCollection<string> catalogIds, IProgress<RunProgress>? progress, CancellationToken ct) =>
            Install is { } f ? f(catalogIds, progress, ct) : inner.InstallAsync(catalogIds, progress, ct);

        public Task<IReadOnlyList<InstalledApp>> GetInstalledAsync(CancellationToken ct) => inner.GetInstalledAsync(ct);
        public Task<IReadOnlyList<AppLeftover>> GetLeftoversAsync(string appId, CancellationToken ct) => inner.GetLeftoversAsync(appId, ct);
        public Task<OperationResult> UninstallAsync(string appId, IReadOnlyCollection<string> leftoverIds, IProgress<double>? progress, CancellationToken ct) => inner.UninstallAsync(appId, leftoverIds, progress, ct);
        public Task<IReadOnlyList<AppUpdate>> GetUpdatesAsync(CancellationToken ct) => inner.GetUpdatesAsync(ct);
        public Task<OperationResult> UpdateAsync(IReadOnlyCollection<string> updateIds, IProgress<RunProgress>? progress, CancellationToken ct) => inner.UpdateAsync(updateIds, progress, ct);
        public Task<IReadOnlyList<BuiltInApp>> GetBuiltInAppsAsync(CancellationToken ct) => inner.GetBuiltInAppsAsync(ct);
        public Task<OperationResult> RemoveBuiltInAsync(IReadOnlyCollection<string> ids, IProgress<double>? progress, CancellationToken ct) => inner.RemoveBuiltInAsync(ids, progress, ct);
        public Task<OperationResult> ReinstallBuiltInAsync(string id, CancellationToken ct) => inner.ReinstallBuiltInAsync(id, ct);
        public Func<IReadOnlyList<CatalogApp>, IReadOnlyList<CatalogApp>>? Catalog { get; set; }

        public async Task<IReadOnlyList<CatalogApp>> GetCatalogAsync(CancellationToken ct)
        {
            var apps = await inner.GetCatalogAsync(ct);
            return Catalog is { } f ? f(apps) : apps;
        }
        public Task<IReadOnlyList<CatalogPreset>> GetCatalogPresetsAsync(CancellationToken ct) => inner.GetCatalogPresetsAsync(ct);
        public Task<IReadOnlyList<OptionalFeature>> GetOptionalFeaturesAsync(CancellationToken ct) => inner.GetOptionalFeaturesAsync(ct);
        public Task<OperationResult> SetFeaturesAsync(IReadOnlyDictionary<string, bool> changes, IProgress<double>? progress, CancellationToken ct) => inner.SetFeaturesAsync(changes, progress, ct);
    }
}
