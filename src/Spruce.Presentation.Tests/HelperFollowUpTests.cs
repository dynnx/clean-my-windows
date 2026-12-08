using Spruce.Presentation.Demo;
using Spruce.Presentation.Infrastructure;
using Spruce.Presentation.Models;
using Spruce.Presentation.Services;
using Spruce.Presentation.ViewModels;

namespace Spruce.Presentation.Tests;

/// <summary>The view-model side of the helper's newer answers: held bytes, interrupted runs, set-outside and
/// unfinished undo messages, the restart-as-administrator offer, and threats outside the caller's account.</summary>
public class HelperFollowUpTests
{
    public HelperFollowUpTests() => TestEnv.NoSyncContext();

    private const string Why = "This change reaches beyond your own settings, so it needs you to confirm as an administrator.";

    // ---------- restart as administrator ----------

    [Fact]
    public void Elevation_refusal_opens_the_sheet_with_the_reason()
    {
        var sound = new RecordingSound();
        var notice = new HelperNoticeViewModel(HelperIssue.None, null, sound);

        Assert.False(notice.OfferElevation(new InvalidOperationException("other"), ModuleId.Tweaks));
        Assert.False(notice.IsExplainOpen);

        Assert.True(notice.OfferElevation(new InvalidOperationException("wrapped", new ElevationRequiredException(Why)), ModuleId.Tweaks));
        Assert.True(notice.IsExplainOpen);
        Assert.True(notice.IsElevationOffer);
        Assert.Equal(ModuleId.Tweaks, notice.ElevationPage);
        Assert.Equal("This needs administrator rights", notice.ExplainTitle);
        Assert.Equal(HelperNoticeViewModel.RestartAsAdminLabel, notice.ActionLabel);
        // The app hasn't supplied a restart: the sheet only explains what to do.
        Assert.False(notice.CanRepair);
        Assert.StartsWith(Why, notice.ExplainBody);
        Assert.Contains("Run as administrator", notice.ExplainBody);
        Assert.Contains(SoundEvent.Open, sound.Played);

        notice.CloseExplainCommand.Execute(null);
        Assert.False(notice.IsElevationOffer);
        Assert.Equal("Repair helper", notice.ActionLabel);
    }

    [Fact]
    public async Task Restart_as_administrator_runs_the_app_handler_with_the_page()
    {
        ModuleId? asked = null;
        var answer = false;
        var notice = new HelperNoticeViewModel(HelperIssue.None) { ElevatedRestartHandler = p => { asked = p; return answer; } };
        notice.OfferElevation(new ElevationRequiredException(Why), ModuleId.Cleanup);

        Assert.True(notice.CanRepair);
        Assert.Contains("opens again on this page", notice.ExplainBody);

        // UAC prompt declined: this copy keeps running and says so.
        await notice.RepairCommand.ExecuteAsync(null);
        Assert.Equal(ModuleId.Cleanup, asked);
        Assert.Contains("didn't restart as administrator", notice.Outcome);

        answer = true;
        notice.Outcome = null;
        await notice.RepairCommand.ExecuteAsync(null);
        Assert.Null(notice.Outcome);
    }

    [Fact]
    public async Task Failed_run_that_needs_elevation_offers_the_restart()
    {
        var scan = new ScriptedScanService();
        var sound = new RecordingSound();
        var flow = TestEnv.Flow(scan, sound);
        var notice = new HelperNoticeViewModel(HelperIssue.None, null, sound);
        flow.Helper = notice;

        var s = flow.ScanCommand.ExecuteAsync(null);
        scan.Scan.SetResult(ScriptedScanService.SampleResult());
        await s;
        var run = flow.RunCommand.ExecuteAsync(null);
        scan.Run.SetException(new ElevationRequiredException(Why));
        await run;

        Assert.Equal(FlowState.Error, flow.State);
        Assert.Equal(Why + " Restart Clean My Windows as administrator to do it.", flow.ErrorMessage);
        Assert.True(notice.IsExplainOpen);
        Assert.Equal(ModuleId.Cleanup, notice.ElevationPage);
    }

    [Fact]
    public void Page_switch_and_elevated_restart_arguments()
    {
        Assert.Equal(ModuleId.Lens, LaunchOptions.Parse(["--page", "lens"]).Page);
        Assert.Equal(ModuleId.Tweaks, LaunchOptions.Parse(["--page=TWEAKS"]).Page);
        Assert.Null(LaunchOptions.Parse(["--page", "nowhere"]).Page);
        Assert.Null(LaunchOptions.Parse([]).Page);
        Assert.Equal(["--page", "cleanup", "--holiday", "off"], LaunchOptions.ElevatedRestartArguments(ModuleId.Cleanup, HolidayMode.Off));
        // The restarted copy parses back to the same page.
        Assert.Equal(ModuleId.Performance, LaunchOptions.Parse(LaunchOptions.ElevatedRestartArguments(ModuleId.Performance)).Page);
    }

    // ---------- messages ----------

    [Fact]
    public void Plain_sentences_for_the_new_answers()
    {
        Assert.Equal(Why + " Restart Clean My Windows as administrator to do it.", UserMessages.Describe(new ElevationRequiredException(Why)));
        Assert.Equal("Put back 1 file.", UserMessages.Describe(new UserMessageException("Put back 1 file.")));

        Assert.Equal("Hibernation was set outside Clean My Windows (by Windows, you or another app), so Clean My Windows didn't turn it off. "
                     + "Change it where it was set, or use a restore point.", UserMessages.SetOutside(["Hibernation"]));
        Assert.StartsWith("A, B, C and 2 more were set outside", UserMessages.SetOutside(["A", "B", "C", "D", "E"]));
        Assert.Contains("didn't turn them off. Change them where they were set", UserMessages.SetOutside(["A", "B"]));

        var unfinished = UserMessages.UndoIncomplete(3, 1, 1);
        Assert.StartsWith("Put back 3 changes; 1 change was left as it is: the run stopped part-way", unfinished);
        var mixed = UserMessages.UndoIncomplete(0, 3, 1, "Access denied.");
        Assert.StartsWith("2 changes couldn't be undone. Access denied. 1 more stopped part-way", mixed);
        Assert.EndsWith("To go back fully, use System Restore.", mixed);
    }

    [Fact]
    public void Freed_and_held_text()
    {
        var on = new DateTimeOffset(2026, 12, 14, 12, 0, 0, TimeSpan.Zero);
        Assert.Equal($"1.2 GB freed now, 300 MB frees on {Format.Day(on)}", Format.FreedAndHeld(1_200_000_000, 300_000_000, on));
        Assert.Equal("1.2 GB freed", Format.FreedAndHeld(1_200_000_000, 0, null));
        Assert.Equal("1.2 GB freed", Format.FreedAndHeld(1_200_000_000, 5, null));
        Assert.Equal(on.ToLocalTime().ToString("MMM d", System.Globalization.CultureInfo.InvariantCulture), Format.Day(on));
    }

    // ---------- done screens and history ----------

    [Fact]
    public async Task Demo_cleanup_done_screen_says_what_is_freed_now_and_what_later()
    {
        var clock = FakeClock.On(2026, 12, 7);
        var services = DemoServices.Create(new DemoTiming(0), clock);
        var scan = await services.Scan.ScanAsync(ModuleId.Cleanup, new Progress<ScanProgress>(), default);
        var ids = scan.Categories.SelectMany(c => c.Items).Select(i => i.Id).ToList();

        var sum = await services.Scan.RunAsync(ModuleId.Cleanup, ids, new Progress<RunProgress>(), default);

        Assert.True(sum.HeldBytes > 0);
        Assert.Equal(clock.Now.AddDays(7), sum.HeldUntil);
        Assert.Contains(" freed now, ", sum.Sub);
        Assert.Contains($"frees on {Format.Day(clock.Now.AddDays(7))}", sum.Sub);
        Assert.Equal("freed now", sum.Stats[0].Label);
        Assert.Equal(Format.Bytes(sum.FreedBytes), sum.Stats[0].Value);
        var history = await services.History.GetEntriesAsync(default);
        Assert.Contains(history, e => e.Title == $"Cleanup: {Format.FreedAndHeld(sum.FreedBytes, sum.HeldBytes, sum.HeldUntil)}");
    }

    [Fact]
    public async Task Interrupted_runs_show_a_chip_and_keep_undo()
    {
        var (shell, _, _, _) = TestEnv.Shell(FakeClock.On(2026, 12, 7));
        await shell.Settings.LoadAsync();

        var interrupted = Assert.Single(shell.Settings.History, h => h.IsInterrupted);
        Assert.Equal("Interrupted", interrupted.ChipText);
        Assert.StartsWith(UserMessages.InterruptedNote, interrupted.Detail);
        Assert.True(interrupted.CanUndo);
        Assert.True(interrupted.UndoCommand.CanExecute(null));
        Assert.All(shell.Settings.History.Where(h => !h.IsInterrupted), h => Assert.Null(h.ChipText));

        await interrupted.UndoCommand.ExecuteAsync(null);
        Assert.True(interrupted.IsUndone);
    }

    // ---------- threats outside the caller's account ----------

    [Fact]
    public void Scan_text_says_when_threats_are_outside_the_account()
    {
        var now = DateTimeOffset.Now;
        Threat Mine(string id) => new(id, "Mine", @"C:\Users\bob\x.exe", "Severe", now);
        Threat Hidden(string id) => new(id, "Elsewhere", "", "Severe", now, LocationHidden: true);

        Assert.Equal("No threats found.", MalwareViewModel.ScanResultText(new DefenderScanResult(0, [])));
        Assert.Equal("No threats found in 1,200 items.", MalwareViewModel.ScanResultText(new DefenderScanResult(1200, [])));
        Assert.Equal("1 threat found.", MalwareViewModel.ScanResultText(new DefenderScanResult(0, [Mine("1")])));
        Assert.Equal("2 threats found. 1 is outside your account, so only an administrator can see where.",
            MalwareViewModel.ScanResultText(new DefenderScanResult(0, [Mine("1"), Hidden("2")])));
        Assert.Equal("1 threat found. It is outside your account, so only an administrator can see where it is or remove it.",
            MalwareViewModel.ScanResultText(new DefenderScanResult(0, [Hidden("2")])));
    }
}
