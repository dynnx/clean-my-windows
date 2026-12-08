using Spruce.Client.Helper;
using Spruce.Client.Services;
using Spruce.Client.State;
using Spruce.Core.Catalog;
using Spruce.Core.Engine;
using Spruce.Ipc;
using Spruce.Presentation.Infrastructure;
using Spruce.Presentation.Services;
using M = Spruce.Presentation.Models;

namespace Spruce.Client.Tests;

/// <summary>The client's use of the helper's newer reply fields (docs/HELPER.md §2, §3.2): held bytes apart from freed
/// ones, interrupted runs, setOutside / notRestoredUnfinished codes, and "needs elevation" refusals.</summary>
public class HelperFollowUpTests
{
    private const string Temp = @"C:\Users\bob\AppData\Local\Temp";
    private static readonly DateTimeOffset Old = new(2026, 11, 1, 0, 0, 0, TimeSpan.Zero);

    private const string ElevationText =
        "This change reaches beyond your own settings, so it needs you to confirm as an administrator. Run Clean My Windows as administrator and try again.";

    private static void HelperJunk(TestEnv env, CleanResult clean)
    {
        env.Helper.Handle = (r, _) => Task.FromResult<HelperResult>(r switch
        {
            ScanJunkRequest => new JunkScanResult("tok-0123456789abcdef", env.Sys.Clock.GetUtcNow().AddMinutes(30),
            [
                new JunkItem("i1", "junk.windows-temp", "Windows temporary files", "System junk", JunkItemStatus.Ready, 5_000_000, 10, true, [], null),
            ]),
            CleanJunkRequest => clean,
            _ => throw new HelperException(IpcErrorCode.Unsupported, "no"),
        });
    }

    // ---------- 1. held bytes ----------

    [Fact]
    public async Task Helper_held_bytes_are_reported_apart_when_it_says_so()
    {
        await using var env = new TestEnv();
        env.Helper.Capabilities.Add("heldBytes");
        var expires = env.Sys.Clock.GetUtcNow().AddDays(7);
        HelperJunk(env, new CleanResult(1_000_000, 10, 0, [], "hold-1", HeldBytes: 4_000_000, HoldExpiresUtc: expires));
        var scan = new ClientScanService(env.Rt);
        await scan.ScanAsync(M.ModuleId.Cleanup, new ListProgress<M.ScanProgress>(), default);

        var sum = await scan.RunAsync(M.ModuleId.Cleanup, ["h:i1"], new ListProgress<M.RunProgress>(), default);

        Assert.Equal(1_000_000, sum.FreedBytes);
        Assert.Equal(4_000_000, sum.HeldBytes);
        Assert.Equal(expires, sum.HeldUntil);
        Assert.StartsWith($"1 MB freed now, 4 MB frees on {Format.Day(expires)}.", sum.Sub);
        var rec = env.Rt.History.Find(sum.HistoryEntryId!);
        Assert.Equal($"Cleanup: 1 MB freed now, 4 MB frees on {Format.Day(expires)}", rec!.Title);
    }

    [Fact]
    public async Task An_older_helper_without_the_capability_is_not_split()
    {
        await using var env = new TestEnv();
        // A stray field from a helper that doesn't list "heldBytes" is ignored: its FreedBytes is the whole amount.
        HelperJunk(env, new CleanResult(5_000_000, 10, 0, [], "hold-1", HeldBytes: 4_000_000, HoldExpiresUtc: env.Sys.Clock.GetUtcNow().AddDays(7)));
        var scan = new ClientScanService(env.Rt);
        await scan.ScanAsync(M.ModuleId.Cleanup, new ListProgress<M.ScanProgress>(), default);

        var sum = await scan.RunAsync(M.ModuleId.Cleanup, ["h:i1"], new ListProgress<M.RunProgress>(), default);

        Assert.Equal(5_000_000, sum.FreedBytes);
        Assert.Equal(0, sum.HeldBytes);
        Assert.Null(sum.HeldUntil);
        Assert.StartsWith("5 MB freed.", sum.Sub);
    }

    [Fact]
    public async Task Clean_service_reports_the_local_hold_as_held_not_freed()
    {
        await using var env = new TestEnv();
        env.Helper.Down = true;
        env.Sys.Files.AddFile(Temp + @"\old.tmp", 2_000_000, Old, Old);
        await new ClientScanService(env.Rt).ScanAsync(M.ModuleId.Cleanup, new ListProgress<M.ScanProgress>(), default);

        var r = await new ClientCleanService(env.Rt).CleanAsync(["u:junk.user-temp"], null, default);

        Assert.Equal(0, r.FreedBytes);
        Assert.Equal(2_000_000, r.HeldBytes);
        Assert.Equal(env.Sys.Clock.GetUtcNow().AddDays(7), r.HeldUntil);
        Assert.Equal(7, r.HeldForDays);
    }

    // ---------- 6. Spotify cache is held ----------

    [Fact]
    public async Task Spotify_cache_goes_to_the_hold()
    {
        await using var env = new TestEnv();
        env.Helper.Down = true;
        const string spotify = @"C:\Users\bob\AppData\Local\Spotify\Data";
        env.Sys.Files.AddFile(spotify + @"\a1\song.file", 3_000_000, Old, Old);
        var scan = new ClientScanService(env.Rt);
        var found = await scan.ScanAsync(M.ModuleId.Cleanup, new ListProgress<M.ScanProgress>(), default);
        Assert.Contains(found.Categories.SelectMany(c => c.Items), i => i.Id == "u:junk.spotify-cache");

        var sum = await scan.RunAsync(M.ModuleId.Cleanup, ["u:junk.spotify-cache"], new ListProgress<M.RunProgress>(), default);

        Assert.False(env.Sys.Files.FileExists(spotify + @"\a1\song.file"));
        Assert.Contains(env.Sys.Files.AllFiles(), f => f.StartsWith(@"C:\Hold\", StringComparison.OrdinalIgnoreCase));
        Assert.Equal(0, sum.FreedBytes);
        Assert.Equal(3_000_000, sum.HeldBytes);
        Assert.Equal(UndoKind.HeldCleanup, env.Rt.History.Find(sum.HistoryEntryId!)!.UndoKind);
    }

    // ---------- 2. interrupted runs ----------

    [Fact]
    public void Merge_flags_interrupted_runs_on_both_sides()
    {
        var now = new DateTimeOffset(2026, 12, 7, 10, 0, 0, TimeSpan.Zero);
        var local = new List<LocalHistoryRecord>
        {
            new("run:h1", now, M.ModuleId.Tweaks, "Tweaks: 2 changes", "", UndoKind.JournalRun, "h1"),
            new("lrun:l1", now.AddMinutes(-1), M.ModuleId.Tweaks, "Tweaks: 1 change", "", UndoKind.LocalRun, "l1"),
            new("run:h3", now.AddMinutes(-2), M.ModuleId.Applications, "Removed 1 built-in app", "", UndoKind.SplitRun, "h3|l3"),
        };
        IReadOnlyList<RunSummary> helperRuns =
        [
            new("h1", now, "Tweaks", 2, false, Interrupted: true),
            new("h2", now.AddMinutes(-5), "Tweaks", 3, false, Interrupted: true),
            new("h3", now.AddMinutes(-2), "Tweaks", 1, false),
        ];
        IReadOnlyList<RunSummary> localRuns =
        [
            new("l1", now.AddMinutes(-1), "Tweaks", 1, false, Interrupted: true),
            new("l3", now.AddMinutes(-2), "Tweaks", 1, false, Interrupted: true),
            new("l4", now.AddMinutes(-9), "Tweaks", 2, false, Interrupted: true),   // cut off before its history line
            new("l5", now.AddMinutes(-9), "Tweaks", 2, false),                       // finished, no line: not listed
        ];

        var merged = ClientHistoryService.Merge(local, helperRuns, localRuns).ToDictionary(e => e.Id);

        Assert.True(merged["run:h1"].Interrupted);
        Assert.True(merged["lrun:l1"].Interrupted);
        Assert.True(merged["run:h3"].Interrupted);       // its local half was cut off
        Assert.True(merged["run:h2"].Interrupted);
        Assert.True(merged["run:h2"].CanUndo);
        Assert.True(merged["lrun:l4"].Interrupted);
        Assert.True(merged["lrun:l4"].CanUndo);
        Assert.False(merged.ContainsKey("lrun:l5"));
        Assert.Equal("Made by Clean My Windows on this PC", merged["run:h2"].Detail);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, true)]
    public async Task Interrupted_flag_is_read_only_from_helpers_that_send_it(bool runEnds, bool expected)
    {
        await using var env = new TestEnv();
        if (runEnds) env.Helper.Capabilities.Add("runEnds");
        env.Helper.Handle = (r, _) => Task.FromResult<HelperResult>(r switch
        {
            ListRunsRequest => new RunListResult([new RunSummary("r9", env.Sys.Clock.GetUtcNow(), "Tweaks", 2, false, Interrupted: true)]),
            _ => throw new HelperException(IpcErrorCode.Unsupported, "no"),
        });

        var entries = await new ClientHistoryService(env.Rt).GetEntriesAsync(default);

        var e = Assert.Single(entries, x => x.Id == "run:r9");
        Assert.Equal(expected, e.Interrupted);
        Assert.True(e.CanUndo);
    }

    // ---------- 3. setOutside / notRestoredUnfinished ----------

    private static TweakDefinition HelperTweak() =>
        TestEnv.Catalog.Tweaks.First(t => t.Steps.Count > 0 && t.Risk != Risk.Expert && TweakRouting.Route(t) == TweakRoute.Helper);

    [Fact]
    public async Task Set_outside_from_the_helper_is_named_in_the_result()
    {
        await using var env = new TestEnv();
        env.Helper.Capabilities.Add("setOutside");
        var tweak = HelperTweak();
        env.Helper.Handle = (r, _) => Task.FromResult<HelperResult>(r switch
        {
            ApplyTweaksRequest => new RunResult("run-1", [new TweakOutcome(tweak.Id, false, "set outside", TweakOutcomeCode.SetOutside)], RestartKind.None, false),
            _ => throw new HelperException(IpcErrorCode.Unsupported, "no"),
        });

        var r = await new ClientTweakService(env.Rt).ApplyAsync([new M.TweakChange(tweak.Id, false)], null, default);

        Assert.Equal(1, r.Failed);
        Assert.Equal([tweak.Name], r.SetOutside);
        Assert.Contains("set outside Clean My Windows", UserMessages.SetOutside(r.SetOutside!));
    }

    [Fact]
    public void Local_set_outside_status_is_recognised()
    {
        var outside = new ChangeResult("t", "T", false, ChangeStatus.SetOutside, [new StepFailure(0, "d", "e", SetOutside: true)], RestartNeed.None);
        var failedOutside = new ChangeResult("t", "T", false, ChangeStatus.Failed, [new StepFailure(0, "d", "e", SetOutside: true)], RestartNeed.None);
        var failed = new ChangeResult("t", "T", false, ChangeStatus.Failed, [new StepFailure(0, "d", "access denied")], RestartNeed.None);

        Assert.True(LocalTweaks.IsSetOutside(outside));
        Assert.True(LocalTweaks.IsSetOutside(failedOutside));
        Assert.False(LocalTweaks.IsSetOutside(failed));
        Assert.Equal("Set outside Clean My Windows, so it wasn't turned off.", LocalTweaks.Error(outside));
        Assert.Equal("access denied", LocalTweaks.Error(failed));
    }

    [Fact]
    public async Task Unfinished_steps_left_alone_get_a_plain_reason()
    {
        await using var env = new TestEnv();
        env.Helper.Handle = (r, _) => Task.FromResult<HelperResult>(r switch
        {
            UndoRunRequest u => new UndoResult(u.RunId, 2, 0, [new TweakOutcome("x", false, "x: this step didn't finish", TweakOutcomeCode.NotRestoredUnfinished)]),
            _ => throw new HelperException(IpcErrorCode.Unsupported, "no"),
        });
        env.Rt.Record(M.ModuleId.Tweaks, "t", "d", UndoKind.JournalRun, "r1", "run:r1");

        var e = await Assert.ThrowsAsync<UserMessageException>(() => new ClientHistoryService(env.Rt).UndoAsync("run:r1", default));

        Assert.StartsWith("Put back 2 changes; 1 change was left as it is: the run stopped part-way", e.Message);
        Assert.DoesNotContain("didn't finish", e.Message);
        Assert.Equal(e.Message, UserMessages.Describe(e));
    }

    // ---------- 4. needs elevation ----------

    [Theory]
    [InlineData(ElevationText, "This change reaches beyond your own settings, so it needs you to confirm as an administrator.")]
    [InlineData("Expert changes turn off Windows protection, so they need you to confirm as an administrator. Run Spruce as administrator and try again.",
        "Expert changes turn off Windows protection, so they need you to confirm as an administrator.")]
    [InlineData("Only an administrator can change this, because it affects every account on this PC. Sign in with an administrator account and try again.", null)]
    [InlineData("Expert mode is off. Needed for: x", null)]
    public void Elevation_refusals_are_told_apart(string message, string? reason)
    {
        Assert.Equal(reason, HelperErrors.ElevationReason(message));
        var mapped = HelperErrors.ToUser(new HelperException(IpcErrorCode.NotAllowed, message));
        if (reason is null) Assert.IsNotType<ElevationRequiredException>(mapped);
        else Assert.Equal(reason, Assert.IsType<ElevationRequiredException>(mapped).Reason);
    }

    [Fact]
    public async Task Machine_wide_tweak_without_elevation_asks_for_it()
    {
        await using var env = new TestEnv();
        var tweak = HelperTweak();
        env.Helper.Handle = (_, _) => throw new HelperException(IpcErrorCode.NotAllowed, ElevationText);

        var e = await Assert.ThrowsAsync<ElevationRequiredException>(() =>
            new ClientTweakService(env.Rt).ApplyAsync([new M.TweakChange(tweak.Id, true)], null, default));

        Assert.DoesNotContain("try again", e.Reason);
        Assert.EndsWith("Restart Clean My Windows as administrator to do it.", UserMessages.Describe(e));
    }

    [Fact]
    public async Task Removing_threats_unelevated_asks_for_elevation_before_calling_the_helper()
    {
        await using var env = new TestEnv();
        env.Sys.Info.IsElevated = false;

        var e = await Assert.ThrowsAsync<ElevationRequiredException>(() => new ClientProtectionService(env.Rt).RemoveThreatsAsync(["1"], default));

        Assert.Contains("every account's files", e.Reason);
        Assert.Empty(env.Helper.Requests.OfType<RemoveThreatsRequest>());
    }

    [Fact]
    public void Elevated_restart_reopens_the_same_page()
    {
        Assert.Equal("--page cleanup", ElevatedRelaunch.Arguments(M.ModuleId.Cleanup));
        Assert.Equal("--page tweaks --holiday on", ElevatedRelaunch.Arguments(M.ModuleId.Tweaks, M.HolidayMode.On));
        Assert.Equal("", ElevatedRelaunch.Arguments(null));
        Assert.False(ElevatedRelaunch.Start(M.ModuleId.Smart, exePath: ""));
    }

    // ---------- 5. threats outside the caller's account ----------

    [Fact]
    public void Threats_with_no_paths_left_are_marked_hidden()
    {
        var now = DateTimeOffset.UtcNow;
        var threats = ClientProtectionService.MapThreats(
        [
            new ThreatInfo(1, "Mine", "Severe", [@"file:_C:\Users\bob\x.exe"], true),
            new ThreatInfo(2, "Elsewhere", "Severe", [], true),
            new ThreatInfo(3, "Gone", "Low", [], false),
        ], now);

        Assert.Equal(2, threats.Count);
        Assert.Equal(@"C:\Users\bob\x.exe", threats[0].Path);
        Assert.False(threats[0].LocationHidden);
        Assert.Equal("", threats[1].Path);
        Assert.True(threats[1].LocationHidden);
    }
}
