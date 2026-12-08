using Spruce.Presentation.Infrastructure;
using Spruce.Presentation.Models;
using Spruce.Presentation.ViewModels;

namespace Spruce.Presentation.Tests;

public class ModuleFlowTests
{
    public ModuleFlowTests() => TestEnv.NoSyncContext();

    private static RunSummary Summary() => new("6 GB cleaned", [new("6 GB", "cleaned")], 6_000_000_000);

    [Fact]
    public async Task Full_flow_walks_every_state_and_plays_sounds_in_order()
    {
        var scan = new ScriptedScanService();
        var sound = new RecordingSound();
        var flow = TestEnv.Flow(scan, sound);
        var seen = new List<FlowState>();
        flow.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(flow.State)) seen.Add(flow.State); };

        Assert.Equal(FlowState.Idle, flow.State);
        Assert.Equal("Scan", flow.PrimaryLabel);

        var scanning = flow.ScanCommand.ExecuteAsync(null);
        Assert.Equal(FlowState.Scanning, flow.State);
        Assert.Equal("Stop", flow.PrimaryLabel);
        Assert.True(flow.IsBusy);

        scan.ScanProgress!.Report(new ScanProgress(0.5, @"C:\Windows\Temp\x.tmp"));
        Assert.Equal(0.5, flow.Progress);
        Assert.Equal(@"C:\Windows\Temp\x.tmp", flow.Ticker);

        scan.Scan.SetResult(ScriptedScanService.SampleResult());
        await scanning;
        Assert.Equal(FlowState.Results, flow.State);
        Assert.Equal("Clean", flow.PrimaryLabel);
        Assert.Equal(2, flow.Cards.Count);
        Assert.NotNull(flow.Review);
        Assert.True(flow.IsArtSmall);

        flow.OpenReviewCommand.Execute("browsers");
        Assert.Equal(FlowState.Review, flow.State);
        Assert.Equal("edge", flow.Review!.SelectedCategory!.Id);

        flow.BackCommand.Execute(null);
        Assert.Equal(FlowState.Results, flow.State);

        var running = flow.RunCommand.ExecuteAsync(null);
        Assert.Equal(FlowState.Running, flow.State);
        scan.RunProgress!.Report(new RunProgress("junk", 0.5));
        Assert.Equal(0.5, flow.Cards[0].RunFraction);
        Assert.Equal(2_500_000_000, flow.Cards[0].DisplayValue);
        scan.RunProgress.Report(new RunProgress("junk", 1));
        Assert.True(flow.Cards[0].IsDone);

        scan.Run.SetResult(Summary());
        await running;
        Assert.Equal(FlowState.Done, flow.State);
        Assert.Equal("Well done!", flow.DoneTitle);
        Assert.Equal("6 GB cleaned", flow.DoneSub);
        Assert.Single(flow.DoneStats);
        Assert.Equal("Done", flow.PrimaryLabel);

        flow.DoneCommand.Execute(null);
        Assert.Equal(FlowState.Idle, flow.State);
        Assert.Empty(flow.Cards);

        Assert.Equal(
            [FlowState.Scanning, FlowState.Results, FlowState.Review, FlowState.Results, FlowState.Running, FlowState.Done, FlowState.Idle],
            seen);
        Assert.Equal(
            [SoundEvent.Scan, SoundEvent.Found, SoundEvent.Tock, SoundEvent.Tock, SoundEvent.Sweep, SoundEvent.Done, SoundEvent.Tock],
            sound.Meaningful);
    }

    [Fact]
    public async Task Stop_mid_scan_returns_to_idle_and_ignores_a_late_result()
    {
        var scan = new ScriptedScanService();
        var sound = new RecordingSound();
        var flow = TestEnv.Flow(scan, sound);

        var scanning = flow.ScanCommand.ExecuteAsync(null);
        scan.ScanProgress!.Report(new ScanProgress(0.3, "C:\\a"));
        var oldProgress = scan.ScanProgress;
        Assert.True(flow.StopCommand.CanExecute(null));

        flow.StopCommand.Execute(null);
        await scanning;

        Assert.Equal(FlowState.Idle, flow.State);
        Assert.Equal(0, flow.Progress);
        Assert.Equal("", flow.Ticker);
        Assert.True(scan.ScanToken.IsCancellationRequested);

        // A late progress report from the cancelled scan must not move anything.
        oldProgress.Report(new ScanProgress(0.9, "C:\\late"));
        Assert.Equal(0, flow.Progress);
        Assert.Equal(FlowState.Idle, flow.State);

        Assert.Equal([SoundEvent.Scan, SoundEvent.Tock], sound.Meaningful);

        // It can scan again straight away.
        var again = flow.ScanCommand.ExecuteAsync(null);
        Assert.Equal(FlowState.Scanning, flow.State);
        scan.Scan.SetResult(ScriptedScanService.SampleResult());
        await again;
        Assert.Equal(FlowState.Results, flow.State);
        Assert.Equal(2, scan.ScanCalls);
    }

    [Fact]
    public async Task Scan_error_shows_error_state_and_back_returns_to_idle()
    {
        var scan = new ScriptedScanService();
        var sound = new RecordingSound();
        var flow = TestEnv.Flow(scan, sound);

        var scanning = flow.ScanCommand.ExecuteAsync(null);
        scan.Scan.SetException(new IOException("The helper service is not running."));
        await scanning;

        Assert.Equal(FlowState.Error, flow.State);
        Assert.True(flow.ShowError);
        // Plain sentence, never the raw exception text (POLISH_PLAN 1.9).
        Assert.Equal("Windows couldn't read or change a file. Try again.", flow.ErrorMessage);
        Assert.Equal(MessageKind.Error, UserMessages.KindOf(flow.ErrorMessage));
        Assert.Equal("Try again", flow.PrimaryLabel);
        Assert.Equal([SoundEvent.Scan, SoundEvent.Error], sound.Meaningful);

        flow.BackCommand.Execute(null);
        Assert.Equal(FlowState.Idle, flow.State);
        Assert.Equal("", flow.ErrorMessage);
    }

    [Fact]
    public async Task Primary_from_error_scans_again()
    {
        var scan = new ScriptedScanService();
        var flow = TestEnv.Flow(scan, new RecordingSound());
        var s = flow.ScanCommand.ExecuteAsync(null);
        scan.Scan.SetException(new InvalidOperationException("boom"));
        await s;
        Assert.Equal(FlowState.Error, flow.State);

        var p = flow.PrimaryCommand.ExecuteAsync(null);
        Assert.Equal(FlowState.Scanning, flow.State);
        scan.Scan.SetResult(ScriptedScanService.SampleResult());
        await p;
        Assert.Equal(FlowState.Results, flow.State);
    }

    [Fact]
    public async Task Run_error_goes_to_error_state()
    {
        var scan = new ScriptedScanService();
        var sound = new RecordingSound();
        var flow = TestEnv.Flow(scan, sound);
        var s = flow.ScanCommand.ExecuteAsync(null);
        scan.Scan.SetResult(ScriptedScanService.SampleResult());
        await s;

        var r = flow.RunCommand.ExecuteAsync(null);
        scan.Run.SetException(new UnauthorizedAccessException("Access is denied."));
        await r;

        Assert.Equal(FlowState.Error, flow.State);
        Assert.Equal("Windows didn't allow that. The item may be protected or in use by another app.", flow.ErrorMessage);
        Assert.Equal([SoundEvent.Scan, SoundEvent.Found, SoundEvent.Sweep, SoundEvent.Error], sound.Meaningful);
    }

    [Fact]
    public async Task Stop_mid_run_returns_to_results()
    {
        var scan = new ScriptedScanService();
        var sound = new RecordingSound();
        var flow = TestEnv.Flow(scan, sound);
        var s = flow.ScanCommand.ExecuteAsync(null);
        scan.Scan.SetResult(ScriptedScanService.SampleResult());
        await s;

        var r = flow.RunCommand.ExecuteAsync(null);
        scan.RunProgress!.Report(new RunProgress("junk", 0.4));
        flow.StopCommand.Execute(null);
        await r;

        Assert.Equal(FlowState.Results, flow.State);
        Assert.True(scan.RunToken.IsCancellationRequested);
        Assert.Equal(0, flow.Cards[0].RunFraction);
        Assert.Equal([SoundEvent.Scan, SoundEvent.Found, SoundEvent.Sweep, SoundEvent.Tock], sound.Meaningful);
    }

    [Fact]
    public async Task Run_sends_the_review_selection_and_cards_follow_it()
    {
        var scan = new ScriptedScanService();
        var flow = TestEnv.Flow(scan, new RecordingSound());
        var s = flow.ScanCommand.ExecuteAsync(null);
        scan.Scan.SetResult(ScriptedScanService.SampleResult());
        await s;

        var junk = flow.Cards.Single(c => c.Key == "junk");
        Assert.Equal(5_000_000_000, junk.Value);
        Assert.Equal("5", junk.ValueText);
        Assert.Equal("GB", junk.UnitText);

        flow.Review!.Categories.Single(c => c.Id == "temp").Items[0].IsSelected = false;
        Assert.Equal(2_000_000_000, junk.Value);

        var r = flow.RunCommand.ExecuteAsync(null);
        Assert.Equal(["e1", "t2"], scan.RunIds!.OrderBy(x => x));
        scan.Run.SetResult(Summary());
        await r;
    }

    [Fact]
    public async Task Run_is_disabled_when_nothing_is_selected()
    {
        var scan = new ScriptedScanService();
        var flow = TestEnv.Flow(scan, new RecordingSound());
        var s = flow.ScanCommand.ExecuteAsync(null);
        scan.Scan.SetResult(ScriptedScanService.SampleResult());
        await s;

        flow.Review!.SetAll(false);
        Assert.False(flow.RunCommand.CanExecute(null));
        Assert.False(flow.Review.RunCommand.CanExecute(null));
        flow.Review.Categories[0].IsChecked = true;
        Assert.True(flow.RunCommand.CanExecute(null));
    }

    [Fact]
    public async Task Commands_are_gated_by_state()
    {
        var flow = TestEnv.Flow(new ScriptedScanService(), new RecordingSound());
        Assert.True(flow.ScanCommand.CanExecute(null));
        Assert.False(flow.StopCommand.CanExecute(null));
        Assert.False(flow.RunCommand.CanExecute(null));
        Assert.False(flow.DoneCommand.CanExecute(null));
        Assert.False(flow.OpenReviewCommand.CanExecute("junk"));
        var scanning = flow.ScanCommand.ExecuteAsync(null);
        Assert.False(flow.ScanCommand.CanExecute(null));
        Assert.True(flow.StopCommand.CanExecute(null));
        flow.StopCommand.Execute(null);
        await scanning;
        Assert.True(flow.ScanCommand.CanExecute(null));
    }

    [Fact]
    public async Task Holiday_changes_done_title_and_landing_copy()
    {
        var scan = new ScriptedScanService();
        bool holiday = true;
        var flow = new ModuleFlowViewModel(Infrastructure.ModuleCatalog.Get(ModuleId.Smart), scan, new RecordingSound(), FakeClock.On(2026, 12, 7), () => holiday, () => 0);
        Assert.EndsWith("ready for the holidays.", flow.Sub);
        var s = flow.ScanCommand.ExecuteAsync(null);
        scan.Scan.SetResult(ScriptedScanService.SampleResult());
        await s;
        var r = flow.RunCommand.ExecuteAsync(null);
        scan.Run.SetResult(Summary());
        await r;
        Assert.Equal("Merry and clean!", flow.DoneTitle);
        holiday = false;
        Assert.DoesNotContain("holidays", flow.Sub);
    }

    [Fact]
    public async Task Scan_ticks_are_throttled_to_eight_per_second()
    {
        var scan = new ScriptedScanService();
        var sound = new RecordingSound();
        long ms = 0;
        var flow = new ModuleFlowViewModel(Infrastructure.ModuleCatalog.Get(ModuleId.Cleanup), scan, sound, FakeClock.On(2026, 11, 1), () => false, () => ms);
        var s = flow.ScanCommand.ExecuteAsync(null);
        for (int i = 0; i < 100; i++) { ms = i * 10; scan.ScanProgress!.Report(new ScanProgress(i / 100.0, "C:\\f" + i)); } // 1 second
        Assert.InRange(sound.Played.Count(x => x == SoundEvent.Tick), 7, 8);
        scan.Scan.SetResult(ScriptedScanService.SampleResult());
        await s;
    }
}
