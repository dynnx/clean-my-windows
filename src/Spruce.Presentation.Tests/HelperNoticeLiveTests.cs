using System.ComponentModel;
using Spruce.Presentation.Infrastructure;
using Spruce.Presentation.Models;
using Spruce.Presentation.Services;
using Spruce.Presentation.ViewModels;

namespace Spruce.Presentation.Tests;

/// <summary>The helper notice follows the helper during the run (a delayed-start service comes up after sign-in), and
/// helper-only actions (Defender scans, the tray's Free up RAM) open the helper sheet with the helper's own sentence.</summary>
public class HelperNoticeLiveTests
{
    private const string Offline = "This needs the Clean My Windows helper, which isn't installed. Run the Clean My Windows installer to add it.";

    public HelperNoticeLiveTests() => TestEnv.NoSyncContext();

    // ---------------- live notice ----------------

    [Fact]
    public void Helper_that_answers_later_clears_the_strip_and_raises_the_changes()
    {
        var vm = new HelperNoticeViewModel(HelperIssue.Stopped, realData: true);
        var changed = new List<string?>();
        vm.PropertyChanged += (_, e) => changed.Add(e.PropertyName);
        Assert.True(vm.ShowStrip);
        Assert.True(vm.WantsRecheck);

        Assert.False(vm.Recheck(HelperIssue.None, restartNeeded: false)); // stop checking
        Assert.Equal(HelperIssue.None, vm.Issue);
        Assert.False(vm.ShowStrip);
        Assert.False(vm.IsLimited);
        Assert.False(vm.Fixed);
        Assert.False(vm.WantsRecheck);
        foreach (var name in new[]
                 {
                     nameof(HelperNoticeViewModel.Issue), nameof(HelperNoticeViewModel.ShowStrip), nameof(HelperNoticeViewModel.StripText),
                     nameof(HelperNoticeViewModel.ActionLabel), nameof(HelperNoticeViewModel.ExplainTitle), nameof(HelperNoticeViewModel.ExplainBody),
                     nameof(HelperNoticeViewModel.IsLimited), nameof(HelperNoticeViewModel.IsExampleData), nameof(HelperNoticeViewModel.BlocksActions),
                     nameof(HelperNoticeViewModel.CanRepair),
                 })
            Assert.Contains(name, changed);
    }

    [Fact]
    public void Helper_still_missing_keeps_checking_and_follows_its_state()
    {
        var vm = new HelperNoticeViewModel(HelperIssue.Stopped, realData: true);
        Assert.True(vm.Recheck(HelperIssue.Starting, restartNeeded: false));
        Assert.Equal(HelperIssue.Starting, vm.Issue);
        Assert.Equal("Check again", vm.ActionLabel);
        Assert.Equal("The helper is starting", vm.ExplainTitle);
        Assert.True(vm.ShowStrip);
    }

    [Fact]
    public void Offline_connection_keeps_the_strip_and_offers_a_restart()
    {
        bool restarted = false;
        var vm = new HelperNoticeViewModel(HelperIssue.NotInstalled, realData: true) { RestartHandler = () => restarted = true };
        Assert.False(vm.Recheck(HelperIssue.None, restartNeeded: true));
        Assert.Equal(HelperIssue.NotInstalled, vm.Issue);
        Assert.True(vm.Fixed);
        Assert.True(vm.ShowStrip);
        Assert.Equal("The helper is running: restart to turn on administrator changes", vm.StripText);
        Assert.Equal("Restart Clean My Windows", vm.ActionLabel);
        Assert.Equal("The helper is running", vm.ExplainTitle);
        Assert.Equal("Restart Clean My Windows to turn on the changes that need administrator rights.", vm.ExplainBody);
        Assert.True(vm.CanRestart);
        vm.RestartCommand.Execute(null);
        Assert.True(restarted);
    }

    [Fact]
    public async Task Start_helper_on_the_real_connection_clears_the_strip_without_a_restart()
    {
        var sound = new RecordingSound();
        var vm = new HelperNoticeViewModel(HelperIssue.Stopped, sound: sound, realData: true)
        {
            RepairHandler = (_, _) => Task.FromResult(new HelperRepairResult(true, RestartNeeded: false)),
            RestartHandler = () => { },
        };
        vm.ExplainCommand.Execute(null);
        await vm.RepairCommand.ExecuteAsync(null);
        Assert.Equal(HelperIssue.None, vm.Issue);
        Assert.False(vm.Fixed);
        Assert.False(vm.CanRestart);
        Assert.False(vm.ShowStrip);
        Assert.False(vm.IsExplainOpen);
        Assert.False(vm.IsRepairing);
        Assert.False(vm.WantsRecheck); // the app's timer stops at its next tick
        Assert.Contains(SoundEvent.Done, sound.Played);
    }

    [Fact]
    public async Task Start_helper_on_the_offline_connection_offers_the_restart()
    {
        var vm = new HelperNoticeViewModel(HelperIssue.Stopped, realData: true)
        {
            RepairHandler = (_, _) => Task.FromResult(new HelperRepairResult(true, RestartNeeded: true)),
            RestartHandler = () => { },
        };
        await vm.RepairCommand.ExecuteAsync(null);
        Assert.Equal(HelperIssue.Stopped, vm.Issue);
        Assert.True(vm.Fixed);
        Assert.True(vm.CanRestart);
        Assert.True(vm.ShowStrip);
        Assert.Equal("Restart Clean My Windows", vm.ActionLabel);
    }

    [Fact]
    public void Open_sheet_closes_when_the_helper_answers_but_an_elevation_offer_stays()
    {
        var vm = new HelperNoticeViewModel(HelperIssue.Stopped, realData: true);
        vm.ExplainCommand.Execute(null);
        Assert.True(vm.IsExplainOpen);
        vm.Recheck(HelperIssue.None, restartNeeded: false);
        Assert.False(vm.IsExplainOpen);

        var elevation = new HelperNoticeViewModel(HelperIssue.Stopped, realData: true);
        Assert.True(elevation.OfferElevation(new ElevationRequiredException("Removing threats changes the whole PC."), ModuleId.Protection));
        elevation.Recheck(HelperIssue.None, restartNeeded: false);
        Assert.True(elevation.IsExplainOpen);
        Assert.True(elevation.IsElevationOffer);
    }

    [Theory]
    [InlineData(HelperIssue.None)]
    [InlineData(HelperIssue.DemoRequested)]
    [InlineData(HelperIssue.VersionMismatch)]
    public void Nothing_to_wait_for_means_no_recheck(HelperIssue issue)
    {
        var vm = new HelperNoticeViewModel(issue, realData: true);
        Assert.False(vm.WantsRecheck);
        Assert.False(vm.Recheck(HelperIssue.None, restartNeeded: false));
        Assert.Equal(issue, vm.Issue);
    }

    [Fact]
    public void Demo_services_are_never_rechecked()
    {
        var tour = new HelperNoticeViewModel(HelperIssue.NotInstalled); // the tour: demo data with the helper-missing look
        Assert.False(tour.WantsRecheck);
        Assert.False(tour.Recheck(HelperIssue.None, restartNeeded: false));
        Assert.Equal(HelperIssue.NotInstalled, tour.Issue);
    }

    /// <summary>Settings > General shows its "helper limited" row (or "example data" with the demo services) from
    /// IsLimited / IsExampleData and labels its button with ActionLabel, re-reading them on PropertyChanged: each change
    /// of the helper's state has to raise them.</summary>
    [Fact]
    public void Settings_row_follows_the_helper_through_its_states()
    {
        var vm = new HelperNoticeViewModel(HelperIssue.Stopped, realData: true);
        var changed = new List<string?>();
        vm.PropertyChanged += (_, e) => changed.Add(e.PropertyName);
        Assert.True(vm.IsLimited);
        Assert.False(vm.IsExampleData);
        Assert.Equal("Start helper", vm.ActionLabel);

        Assert.True(vm.Recheck(HelperIssue.Starting, restartNeeded: false));
        Assert.Contains(nameof(HelperNoticeViewModel.ActionLabel), changed);
        Assert.Equal("Check again", vm.ActionLabel);
        Assert.True(vm.IsLimited);

        changed.Clear();
        Assert.False(vm.Recheck(HelperIssue.None, restartNeeded: false));
        Assert.Contains(nameof(HelperNoticeViewModel.IsLimited), changed);
        Assert.Contains(nameof(HelperNoticeViewModel.IsExampleData), changed);
        Assert.False(vm.IsLimited);

        // The demo services keep the "example data" row: a re-check never clears it.
        var demo = new HelperNoticeViewModel(HelperIssue.DemoRequested);
        Assert.True(demo.IsExampleData);
        Assert.False(demo.Recheck(HelperIssue.None, restartNeeded: false));
        Assert.True(demo.IsExampleData);
        Assert.True(demo.IsLimited);
    }

    // ---------------- messages ----------------

    [Fact]
    public void Helper_needed_keeps_its_own_sentence()
    {
        Assert.Equal(Offline, UserMessages.Describe(new NeedsHelper(Offline)));
        Assert.Equal(Offline, UserMessages.Describe(new InvalidOperationException("outer", new NeedsHelper(Offline))));
        Assert.Equal(Offline, UserMessages.Describe(new AggregateException(new NeedsHelper(Offline))));
    }

    // ---------------- helper-only actions ----------------

    [Fact]
    public async Task Defender_scan_without_the_helper_opens_the_helper_sheet()
    {
        var notice = new HelperNoticeViewModel(HelperIssue.NotInstalled, realData: true);
        var sound = new RecordingSound();
        var vm = new MalwareViewModel(new NoHelperProtection(), sound, FakeClock.On(2026, 12, 8), notice);
        await vm.ScanCommand.ExecuteAsync(null);
        Assert.True(notice.IsExplainOpen);
        Assert.Equal(Offline, vm.Message);
        Assert.Contains(SoundEvent.Error, sound.Played);
        Assert.False(vm.IsScanning);
    }

    [Fact]
    public async Task Tray_free_ram_without_the_helper_opens_the_shell_notice()
    {
        var sound = new RecordingSound();
        var store = new InMemorySettingsStore(new AppSettings(OnboardingSeen: true));
        var services = Demo.DemoServices.Create(new Demo.DemoTiming(0), FakeClock.On(2026, 12, 8), store, sound) with
        {
            SystemStatus = new NoHelperStatus(),
        };
        var notice = new HelperNoticeViewModel(HelperIssue.Stopped, realData: true);
        var shell = new ShellViewModel(services, helperNotice: notice);
        await shell.Tray.FreeRamCommand.ExecuteAsync(null);
        Assert.True(notice.IsExplainOpen);
        Assert.Equal(Offline, shell.Tray.Message);
        Assert.Equal(MessageKind.Error, UserMessages.KindOf(shell.Tray.Message));
    }

    private sealed class NeedsHelper(string message) : HelperNeededException(message);

    private sealed class NoHelperProtection : IProtectionService
    {
        public Task<DefenderStatus> GetDefenderStatusAsync(CancellationToken ct) =>
            Task.FromResult(new DefenderStatus(true, DateTimeOffset.Now, "1", null));
        public Task<DefenderScanResult> RunDefenderScanAsync(DefenderScanKind kind, IProgress<ScanProgress>? progress, CancellationToken ct) =>
            Task.FromException<DefenderScanResult>(new NeedsHelper(Offline));
        public Task<OperationResult> RemoveThreatsAsync(IReadOnlyCollection<string> threatIds, CancellationToken ct) =>
            Task.FromException<OperationResult>(new NeedsHelper(Offline));
        public Task<DefenderStatus> UpdateDefinitionsAsync(CancellationToken ct) => GetDefenderStatusAsync(ct);
        public Task<IReadOnlyList<PrivacyItem>> GetPrivacyItemsAsync(CancellationToken ct) => Task.FromResult<IReadOnlyList<PrivacyItem>>([]);
        public Task<OperationResult> ApplyPrivacyAsync(IReadOnlyCollection<string> itemIds, IProgress<double>? progress, CancellationToken ct) =>
            Task.FromResult(new OperationResult(0, 0));
    }

    private sealed class NoHelperStatus : ISystemStatusService
    {
        public async IAsyncEnumerable<SystemMetrics> WatchAsync(TimeSpan interval, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct)
        {
            await Task.Yield();
            yield break;
        }
        public Task<long> FreeRamAsync(CancellationToken ct) => Task.FromException<long>(new NeedsHelper(Offline));
    }

    // ---------------- helper lost after it answered ----------------

    private sealed class Gone() : HelperNeededException("Clean My Windows couldn't reach its helper.");

    [Fact]
    public void A_failed_call_after_the_helper_answered_only_asks_the_app_to_check()
    {
        var vm = new HelperNoticeViewModel(HelperIssue.None, realData: true);
        var lost = 0;
        vm.HelperLost += (_, _) => lost++;

        var text = HelperNoticeViewModel.Fail(vm, new InvalidOperationException("wrapped", new Gone()), ModuleId.Tweaks);

        Assert.False(string.IsNullOrWhiteSpace(text));   // the page shows its message
        Assert.Equal(1, lost);
        Assert.Equal(HelperIssue.None, vm.Issue);         // no strip, no sheet until the app's check says so
        Assert.False(vm.ShowStrip);
        Assert.False(vm.IsExplainOpen);
    }

    [Fact]
    public void Helper_found_gone_brings_the_strip_back_and_the_next_change_opens_the_sheet()
    {
        var vm = new HelperNoticeViewModel(HelperIssue.None, realData: true);
        var lost = 0;
        vm.HelperLost += (_, _) => lost++;

        vm.Lost(HelperIssue.Stopped);

        Assert.Equal(HelperIssue.Stopped, vm.Issue);
        Assert.True(vm.ShowStrip);
        Assert.False(vm.IsExplainOpen);
        Assert.True(vm.WantsRecheck);                      // the app's timer starts again
        Assert.True(vm.OfferHelper(new Gone()));           // strip up: the sheet opens, no second "lost"
        Assert.True(vm.IsExplainOpen);
        Assert.Equal(0, lost);

        // A later answer on the same (real) connection takes the strip away again.
        Assert.False(vm.Recheck(HelperIssue.None, restartNeeded: false));
        Assert.False(vm.ShowStrip);
    }

    [Fact]
    public void Lost_is_ignored_when_the_strip_is_up_for_none_and_for_example_data()
    {
        var up = new HelperNoticeViewModel(HelperIssue.Starting, realData: true);
        up.Lost(HelperIssue.Stopped);
        Assert.Equal(HelperIssue.Starting, up.Issue);     // the re-check owns it

        var fine = new HelperNoticeViewModel(HelperIssue.None, realData: true);
        fine.Lost(HelperIssue.None);
        Assert.False(fine.ShowStrip);

        var demo = new HelperNoticeViewModel(HelperIssue.DemoRequested, realData: true);
        demo.Lost(HelperIssue.Stopped);
        Assert.Equal(HelperIssue.DemoRequested, demo.Issue);
    }

    [Fact]
    public void Other_errors_and_example_data_never_mark_the_helper_lost()
    {
        var real = new HelperNoticeViewModel(HelperIssue.None, realData: true);
        var demo = new HelperNoticeViewModel(HelperIssue.DemoRequested, realData: true);
        var lost = 0;
        real.HelperLost += (_, _) => lost++;
        demo.HelperLost += (_, _) => lost++;

        HelperNoticeViewModel.Fail(real, new IOException("disk"), null);
        HelperNoticeViewModel.Fail(demo, new Gone(), null);

        Assert.Equal(HelperIssue.None, real.Issue);
        Assert.False(real.IsExplainOpen);
        Assert.Equal(HelperIssue.DemoRequested, demo.Issue);
        Assert.Equal(0, lost);
    }
}
