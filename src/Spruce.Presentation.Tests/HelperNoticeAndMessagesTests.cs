using Spruce.Presentation.Infrastructure;
using Spruce.Presentation.Models;
using Spruce.Presentation.ViewModels;

namespace Spruce.Presentation.Tests;

/// <summary>POLISH_PLAN 0.13 (example-data strip and blocked Clean / Run) and 1.9 (plain error sentences, message kinds).</summary>
public class HelperNoticeAndMessagesTests
{
    public HelperNoticeAndMessagesTests() => TestEnv.NoSyncContext();

    // ---------------- messages ----------------

    [Fact]
    public void Errors_become_plain_sentences_and_are_logged()
    {
        var logged = new List<(string Where, Exception E)>();
        UserMessages.Log = (w, e) => { lock (logged) logged.Add((w, e)); };
        try
        {
            var boom = new InvalidOperationException("Object reference not set to an instance of an object at 0x7ff");
            var text = UserMessages.Error(boom);
            Assert.Equal(UserMessages.Generic, text);
            Assert.DoesNotContain("0x7ff", text);
            Assert.Equal(MessageKind.Error, UserMessages.KindOf(text));
            lock (logged) Assert.Contains(logged, l => ReferenceEquals(l.E, boom) && l.Where.Contains(nameof(Errors_become_plain_sentences_and_are_logged)));
        }
        finally
        {
            UserMessages.Log = null;
        }
    }

    [Theory]
    [InlineData(unchecked((int)0x80070070), "The drive is full. Free some space, then try again.")]
    [InlineData(unchecked((int)0x80070020), "A file is in use by another app. Close that app, then try again.")]
    [InlineData(unchecked((int)0x80004005), "Windows couldn't read or change a file. Try again.")]
    public void Io_failures_are_told_apart(int hresult, string expected)
    {
        Assert.Equal(expected, UserMessages.Describe(new IOException("raw", hresult)));
    }

    [Fact]
    public void Known_failures_have_their_own_sentence()
    {
        Assert.StartsWith("Windows didn't allow that.", UserMessages.Describe(new UnauthorizedAccessException("Access to C:\\x is denied.")));
        Assert.StartsWith("Windows took too long", UserMessages.Describe(new TimeoutException()));
        Assert.StartsWith("An item was moved or removed", UserMessages.Describe(new FileNotFoundException("x")));
        Assert.StartsWith("Stopped before it finished", UserMessages.Describe(new OperationCanceledException()));
        // Wrapped helper failures (recognised by type name and code: Presentation doesn't reference Spruce.Ipc).
        Assert.Equal("Another task is still running. Wait for it to finish, then try again.",
            UserMessages.Describe(new InvalidOperationException("outer", new HelperException(FakeCode.Busy))));
        Assert.Equal("Clean My Windows couldn't reach its helper. Make sure the helper is running, then try again.",
            UserMessages.Describe(new HelperUnavailableException()));
    }

    [Fact]
    public void Success_and_plain_messages_keep_their_kind()
    {
        var ok = UserMessages.Success("Moved 3 items (1 GB) to the Recycle Bin.");
        Assert.Equal(MessageKind.Success, UserMessages.KindOf(ok));
        Assert.Equal(MessageKind.Info, UserMessages.KindOf("Something nobody registered"));
        Assert.Equal(MessageKind.Info, UserMessages.KindOf(null));
        Assert.Equal(MessageKind.Error, UserMessages.KindOf(UserMessages.Failure("Applied 1, 1 could not be changed.")));
    }

    // Stand-ins named like the real Spruce.Ipc / Spruce.Client types.
    private enum FakeCode { Busy }
    private sealed class HelperException(FakeCode code) : Exception("raw helper text")
    {
        public FakeCode Code { get; } = code;
    }
    private sealed class HelperUnavailableException() : InvalidOperationException("pipe raw text");

    // ---------------- helper notice ----------------

    [Theory]
    [InlineData(HelperIssue.NotInstalled, "Install helper")]
    [InlineData(HelperIssue.Stopped, "Start helper")]
    [InlineData(HelperIssue.Unreachable, "Repair helper")]
    public void Strip_shows_while_on_example_data_with_the_needed_action(HelperIssue issue, string label)
    {
        var vm = new HelperNoticeViewModel(issue);
        Assert.True(vm.ShowStrip);
        Assert.True(vm.BlocksActions);
        Assert.Equal(label, vm.ActionLabel);
        Assert.Equal("The helper isn't running: changes that need administrator rights are off", vm.StripText);

        // The screenshot tour hides it and lets the demo run.
        vm.IsHidden = true;
        vm.AllowExampleActions = true;
        Assert.False(vm.ShowStrip);
        Assert.False(vm.BlocksActions);
    }

    [Theory]
    [InlineData(HelperIssue.NotInstalled)]
    [InlineData(HelperIssue.Stopped)]
    [InlineData(HelperIssue.Unreachable)]
    public void Without_the_helper_the_real_services_run_and_only_helper_changes_open_the_sheet(HelperIssue issue)
    {
        var vm = new HelperNoticeViewModel(issue, realData: true);
        Assert.True(vm.ShowStrip);
        Assert.True(vm.IsLimited);
        Assert.False(vm.IsExampleData);
        Assert.False(vm.BlocksActions); // Clean / Run work: the user's own files are cleaned without the helper

        // Something else failing doesn't open the sheet.
        Assert.False(vm.OfferHelper(new IOException("disk")));
        Assert.False(vm.IsExplainOpen);

        // A change that needs the helper opens it, with a plain sentence for the page.
        var text = HelperNoticeViewModel.Fail(vm, new InvalidOperationException("wrapped", new NeedsHelper()), ModuleId.Tweaks);
        Assert.True(vm.IsExplainOpen);
        Assert.False(vm.IsElevationOffer);
        Assert.False(string.IsNullOrWhiteSpace(text));
    }

    [Fact]
    public void Example_data_never_offers_the_helper_sheet_for_errors_and_demo_stays_example_data()
    {
        var example = new HelperNoticeViewModel(HelperIssue.NotInstalled);
        Assert.True(example.IsExampleData);
        Assert.False(example.OfferHelper(new NeedsHelper()));
        Assert.False(example.IsExplainOpen);
        var demo = new HelperNoticeViewModel(HelperIssue.DemoRequested, realData: true);
        Assert.True(demo.IsExampleData); // --demo always means example data
        Assert.False(demo.OfferHelper(new NeedsHelper()));
        Assert.False(demo.IsExplainOpen);
        var real = new HelperNoticeViewModel(HelperIssue.None, realData: true);
        Assert.False(real.ShowStrip);
        Assert.False(real.OfferHelper(new IOException("disk")));   // other errors never touch the notice
        Assert.False(real.ShowStrip);
    }

    private sealed class NeedsHelper() : Spruce.Presentation.Services.HelperNeededException("This needs the helper.");

    [Fact]
    public void Real_data_and_demo_mode()
    {
        Assert.False(new HelperNoticeViewModel(HelperIssue.None).ShowStrip);
        var demo = new HelperNoticeViewModel(HelperIssue.DemoRequested);
        Assert.True(demo.ShowStrip);
        Assert.False(demo.BlocksActions); // --demo is on purpose: the demo cleans as before
    }

    [Fact]
    public async Task Blocked_run_says_what_is_needed_and_opens_the_notice_instead_of_running()
    {
        var scan = new ScriptedScanService();
        var sound = new RecordingSound();
        var flow = TestEnv.Flow(scan, sound);
        var notice = new HelperNoticeViewModel(HelperIssue.NotInstalled, null, sound);
        flow.Helper = notice;

        var s = flow.ScanCommand.ExecuteAsync(null);
        scan.Scan.SetResult(ScriptedScanService.SampleResult());
        await s;
        Assert.Equal(FlowState.Results, flow.State);
        Assert.Equal("Install helper", flow.PrimaryLabel);
        Assert.Equal("Install helper", flow.Review!.FooterText);

        await flow.PrimaryCommand.ExecuteAsync(null);
        Assert.Equal(FlowState.Results, flow.State);     // nothing ran
        Assert.Null(scan.RunIds);
        Assert.True(notice.IsExplainOpen);
        Assert.Equal("The helper isn't installed", notice.ExplainTitle);

        notice.CloseExplainCommand.Execute(null);
        Assert.False(notice.IsExplainOpen);
    }

    [Fact]
    public async Task Repair_reports_success_and_offers_a_restart()
    {
        bool restarted = false;
        var notice = new HelperNoticeViewModel(HelperIssue.Stopped)
        {
            RepairHandler = (_, _) => Task.FromResult(new HelperRepairResult(true)),
            RestartHandler = () => restarted = true,
        };
        Assert.True(notice.CanRepair);
        await notice.RepairCommand.ExecuteAsync(null);
        Assert.True(notice.Fixed);
        Assert.True(notice.CanRestart);
        Assert.Equal("The helper is running", notice.ExplainTitle);
        notice.RestartCommand.Execute(null);
        Assert.True(restarted);
    }

    [Fact]
    public async Task Failed_repair_keeps_a_plain_reason()
    {
        var notice = new HelperNoticeViewModel(HelperIssue.Stopped)
        {
            RepairHandler = (_, _) => throw new IOException("raw", unchecked((int)0x80070005)),
        };
        await notice.RepairCommand.ExecuteAsync(null);
        Assert.False(notice.Fixed);
        Assert.Equal("Windows couldn't read or change a file. Try again.", notice.Outcome);
        Assert.False(notice.IsRepairing);
        Assert.False(new HelperNoticeViewModel(HelperIssue.NotInstalled) { RepairHandler = (_, _) => Task.FromResult(new HelperRepairResult(false)) }.CanRepair);
    }

    [Fact]
    public void Shell_passes_the_notice_to_every_flow()
    {
        TestEnv.NoSyncContext();
        var sound = new RecordingSound();
        var store = new InMemorySettingsStore(new AppSettings(OnboardingSeen: true));
        var services = Demo.DemoServices.Create(new Demo.DemoTiming(0), FakeClock.On(2026, 11, 20), store, sound);
        var notice = new HelperNoticeViewModel(HelperIssue.Stopped);
        var shell = new ShellViewModel(services, isDemo: true, helperNotice: notice);
        Assert.Same(notice, shell.HelperNotice);
        Assert.Same(notice, shell.GetModule(ModuleId.Cleanup).Flow!.Helper);
        Assert.Equal("Start helper", ((TweaksViewModel)shell.GetModule(ModuleId.Tweaks)).ApplyLabel);
    }

    [Fact]
    public void Close_to_tray_and_window_placement_are_saved()
    {
        var store = new InMemorySettingsStore();
        var prefs = new PreferencesViewModel(store);
        Assert.True(prefs.CloseToTray);
        Assert.False(prefs.TrayNoticeSeen);
        prefs.CloseToTray = false;
        prefs.TrayNoticeSeen = true;
        prefs.Window = new WindowPlacement(10, 20, 1375, 900, true);
        var again = new PreferencesViewModel(store);
        Assert.False(again.CloseToTray);
        Assert.True(again.TrayNoticeSeen);
        Assert.Equal(new WindowPlacement(10, 20, 1375, 900, true), again.Window);
    }

    [Fact]
    public void Settings_json_round_trips_the_new_fields()
    {
        var path = Path.Combine(Path.GetTempPath(), "spruce-settings-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            var store = new JsonFileSettingsStore(path);
            store.Save(new AppSettings(CloseToTray: false, TrayNoticeSeen: true, Window: new WindowPlacement(-1900, 40, 1100, 720, false)));
            var back = store.Load();
            Assert.False(back.CloseToTray);
            Assert.True(back.TrayNoticeSeen);
            Assert.Equal(new WindowPlacement(-1900, 40, 1100, 720, false), back.Window);
        }
        finally
        {
            File.Delete(path);
        }
    }
}
