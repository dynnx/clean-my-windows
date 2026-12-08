using Spruce.Presentation.Infrastructure;
using Spruce.Presentation.Models;
using Spruce.Presentation.Services;
using Spruce.Presentation.ViewModels;

namespace Spruce.Presentation.Tests;

/// <summary>When the helper comes back while the app runs (no restart needed), Windows features and privacy items whose
/// state couldn't be read are read again and stop being locked; the user's own choices stay.</summary>
public class HelperRereadTests
{
    private static HelperNoticeViewModel MissingHelper() => new(HelperIssue.Stopped, realData: true);

    [Fact]
    public async Task An_unread_feature_unlocks_when_the_helper_comes_back_and_pending_switches_stay()
    {
        TestEnv.NoSyncContext();
        var helper = MissingHelper();
        var apps = new FeatureApps();
        var vm = new FeaturesViewModel(apps, new RecordingSound(), helper);
        await vm.LoadAsync();

        var telnet = vm.Features.Single(f => f.Model.Id == "telnet");
        telnet.IsEnabled = true; // the user's pending switch
        Assert.False(vm.Features.Single(f => f.Model.Id == "wsl").CanChange);

        Assert.False(helper.Recheck(HelperIssue.None, restartNeeded: false));

        Assert.Equal(2, apps.Reads);
        var wsl = vm.Features.Single(f => f.Model.Id == "wsl");
        Assert.True(wsl.CanChange);
        Assert.Null(wsl.UnreadNote);
        wsl.IsEnabled = true;
        Assert.True(wsl.IsEnabled);

        Assert.Same(telnet, vm.Features.Single(f => f.Model.Id == "telnet"));
        Assert.True(telnet.IsPending);
        Assert.Equal(2, vm.PendingCount);
        Assert.True(vm.ApplyCommand.CanExecute(null));
    }

    [Fact]
    public async Task Features_are_not_read_again_while_a_restart_is_still_needed()
    {
        TestEnv.NoSyncContext();
        var helper = MissingHelper();
        var apps = new FeatureApps();
        var vm = new FeaturesViewModel(apps, new RecordingSound(), helper);
        await vm.LoadAsync();

        helper.Recheck(HelperIssue.None, restartNeeded: true); // the strip offers a restart; this run can't use the helper

        Assert.Equal(1, apps.Reads);
        Assert.False(vm.Features.Single(f => f.Model.Id == "wsl").CanChange);
    }

    [Fact]
    public async Task A_helper_that_comes_back_during_Apply_rereads_after_Apply_finishes()
    {
        TestEnv.NoSyncContext();
        var helper = MissingHelper();
        var apps = new FeatureApps { Apply = new TaskCompletionSource<OperationResult>() };
        var vm = new FeaturesViewModel(apps, new RecordingSound(), helper);
        await vm.LoadAsync();
        vm.Features.Single(f => f.Model.Id == "telnet").IsEnabled = true;

        var apply = vm.ApplyCommand.ExecuteAsync(null);
        helper.Recheck(HelperIssue.None, restartNeeded: false);
        Assert.Equal(1, apps.Reads); // not while Apply runs

        apps.Apply.SetResult(new OperationResult(1, 0));
        await apply;

        Assert.Equal(2, apps.Reads);
        Assert.True(vm.Features.Single(f => f.Model.Id == "wsl").CanChange);
        Assert.False(vm.HasPending);
    }

    [Fact]
    public async Task An_unread_privacy_item_unlocks_unticked_when_the_helper_comes_back_and_ticks_stay()
    {
        TestEnv.NoSyncContext();
        var helper = MissingHelper();
        var protection = new PrivacyProtection();
        var vm = new PrivacyViewModel(protection, new PreferencesViewModel(new InMemorySettingsStore()), new RecordingSound(), helper);
        await vm.LoadAsync();

        PrivacyItemViewModel Item(string id) => vm.Groups.SelectMany(g => g.Items).Single(i => i.Model.Id == id);
        var adid = Item("adid");
        Assert.True(adid.IsSelected);
        Assert.False(Item("telemetry").CanChange);
        Assert.Equal(1, vm.SelectedCount);

        Assert.False(helper.Recheck(HelperIssue.None, restartNeeded: false));

        Assert.Equal(2, protection.Reads);
        var telemetry = Item("telemetry");
        Assert.True(telemetry.CanChange);
        Assert.Null(telemetry.UnreadNote);
        Assert.False(telemetry.IsSelected); // never ticked behind the user's back
        Assert.Same(adid, Item("adid"));
        Assert.True(adid.IsSelected);

        telemetry.IsSelected = true;
        Assert.True(telemetry.IsSelected);
        Assert.Equal(2, vm.SelectedCount);
        Assert.True(vm.ApplyCommand.CanExecute(null));
    }

    [Fact]
    public async Task A_helper_that_comes_back_during_the_first_feature_read_unlocks_the_list_when_it_finishes()
    {
        TestEnv.NoSyncContext();
        var helper = MissingHelper();
        var apps = new FeatureApps { FirstRead = new TaskCompletionSource() };
        var vm = new FeaturesViewModel(apps, new RecordingSound(), helper);

        var load = vm.LoadAsync();
        Assert.False(helper.Recheck(HelperIssue.None, restartNeeded: false)); // the list is still empty
        apps.FirstRead.SetResult();
        await load;

        Assert.Equal(2, apps.Reads);
        Assert.True(vm.Features.Single(f => f.Model.Id == "wsl").CanChange);
        Assert.Equal(2, vm.Features.Count);
    }

    [Fact]
    public async Task A_first_feature_read_with_the_helper_unchanged_reads_once()
    {
        TestEnv.NoSyncContext();
        var helper = MissingHelper();
        var apps = new FeatureApps { FirstRead = new TaskCompletionSource() };
        var vm = new FeaturesViewModel(apps, new RecordingSound(), helper);

        var load = vm.LoadAsync();
        apps.FirstRead.SetResult();
        await load;

        Assert.Equal(1, apps.Reads);
        Assert.False(vm.Features.Single(f => f.Model.Id == "wsl").CanChange);
    }

    [Fact]
    public async Task A_helper_that_comes_back_during_the_first_privacy_read_unlocks_the_list_when_it_finishes()
    {
        TestEnv.NoSyncContext();
        var helper = MissingHelper();
        var protection = new PrivacyProtection { FirstRead = new TaskCompletionSource() };
        var vm = new PrivacyViewModel(protection, new PreferencesViewModel(new InMemorySettingsStore()), new RecordingSound(), helper);

        var load = vm.LoadAsync();
        Assert.False(helper.Recheck(HelperIssue.None, restartNeeded: false)); // the list is still empty
        protection.FirstRead.SetResult();
        await load;

        Assert.Equal(2, protection.Reads);
        var telemetry = vm.Groups.SelectMany(g => g.Items).Single(i => i.Model.Id == "telemetry");
        Assert.True(telemetry.CanChange);
        Assert.False(telemetry.IsSelected);
    }

    /// <summary>First read: "wsl" unread. Every later read: both read.</summary>
    private sealed class FeatureApps : IAppsService
    {
        public int Reads { get; private set; }
        public TaskCompletionSource<OperationResult>? Apply { get; init; }
        /// <summary>When set, the first read waits for it (a slow read without the helper).</summary>
        public TaskCompletionSource? FirstRead { get; init; }

        public async Task<IReadOnlyList<OptionalFeature>> GetOptionalFeaturesAsync(CancellationToken ct)
        {
            var known = ++Reads > 1;
            if (!known && FirstRead is not null) await FirstRead.Task;
            return
            [
                new("wsl", "Windows Subsystem for Linux", "", false, true, Known: known),
                new("telnet", "Telnet client", "", false, false),
            ];
        }

        public Task<OperationResult> SetFeaturesAsync(IReadOnlyDictionary<string, bool> changes, IProgress<double>? progress, CancellationToken ct) =>
            Apply?.Task ?? Task.FromResult(new OperationResult(changes.Count, 0));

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
        public Task<OperationResult> InstallAsync(IReadOnlyCollection<string> catalogIds, IProgress<RunProgress>? progress, CancellationToken ct) => throw new NotSupportedException();
    }

    /// <summary>First read: "telemetry" unread. Every later read: both read.</summary>
    private sealed class PrivacyProtection : IProtectionService
    {
        public int Reads { get; private set; }
        /// <summary>When set, the first read waits for it (a slow read without the helper).</summary>
        public TaskCompletionSource? FirstRead { get; init; }

        public async Task<IReadOnlyList<PrivacyItem>> GetPrivacyItemsAsync(CancellationToken ct)
        {
            var known = ++Reads > 1;
            if (!known && FirstRead is not null) await FirstRead.Task;
            return
            [
                new("telemetry", "Diagnostic data", "", Risk.Safe, false, true, "Diagnostics", Known: known),
                new("adid", "Advertising ID", "", Risk.Safe, false, true, "Ads"),
            ];
        }

        public Task<OperationResult> ApplyPrivacyAsync(IReadOnlyCollection<string> itemIds, IProgress<double>? progress, CancellationToken ct) =>
            Task.FromResult(new OperationResult(itemIds.Count, 0));

        public Task<DefenderStatus> GetDefenderStatusAsync(CancellationToken ct) => throw new NotSupportedException();
        public Task<DefenderScanResult> RunDefenderScanAsync(DefenderScanKind kind, IProgress<ScanProgress>? progress, CancellationToken ct) => throw new NotSupportedException();
        public Task<OperationResult> RemoveThreatsAsync(IReadOnlyCollection<string> threatIds, CancellationToken ct) => throw new NotSupportedException();
        public Task<DefenderStatus> UpdateDefinitionsAsync(CancellationToken ct) => throw new NotSupportedException();
    }
}
