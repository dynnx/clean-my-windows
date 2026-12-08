using Spruce.Core.Abstractions;
using Spruce.Core.Catalog;
using Spruce.Core.Engine;
using Spruce.Core.Journal;
using Spruce.Core.Tests.Fakes;
using static Spruce.Core.Tests.TestCatalog;

namespace Spruce.Core.Tests;

public sealed class TweakEngineTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "spruce-tests", Guid.NewGuid().ToString("N"));
    private readonly FakeSystem _sys = new();
    private readonly UndoJournal _journal;
    private readonly TweakEngine _engine;

    public TweakEngineTests()
    {
        _journal = new UndoJournal(_dir, _sys.Clock);
        _engine = new TweakEngine(_sys.Access, _journal, _sys.Clock);
        // A lived-in baseline
        _sys.Registry.SetValue(RegHive.HKLM, @"SOFTWARE\Microsoft\Windows\CurrentVersion", "ProgramFilesDir", new RegValue(RegValueKind.String, @"C:\Program Files"));
        _sys.Registry.SetValue(RegHive.HKCU, @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "HideFileExt", new RegValue(RegValueKind.DWord, 1u));
        _sys.Registry.SetValue(RegHive.HKCU, @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "Blob", new RegValue(RegValueKind.Binary, new byte[] { 1, 2, 3 }));
        _sys.Registry.CreateKey(RegHive.HKLM, @"SOFTWARE\Policies\Microsoft\Windows");
        _sys.Services.Add("DiagTrack", ServiceStartup.Automatic, running: true).Add("dmwappushservice", ServiceStartup.Manual);
        _sys.Tasks.Add(@"\Microsoft\Windows\Application Experience\Microsoft Compatibility Appraiser", true);
        _sys.Appx.Add("Microsoft.BingNews").Add("Microsoft.WindowsCalculator");
    }

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }

    private static TweakDefinition Telemetry() => Tweak("privacy.telemetry", Risk.Safe,
        Reg(RegHive.HKLM, @"SOFTWARE\Policies\Microsoft\Windows\DataCollection", "AllowTelemetry", 0),          // key missing
        Reg(RegHive.HKLM, @"SOFTWARE\Policies\Microsoft\Windows\DataCollection", "MaxTelemetryAllowed", 0),     // same new key
        new ServiceStep("DiagTrack", ServiceStartup.Disabled, StopNow: true),
        new ServiceStep("NotInstalledService", ServiceStartup.Disabled),
        new ScheduledTaskStep(@"\Microsoft\Windows\Application Experience\Microsoft Compatibility Appraiser", false));

    private static TweakDefinition ShowExt() => Tweak("explorer.ext", Risk.Safe,
        Reg(RegHive.HKCU, @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "HideFileExt", 0));

    private static TweakDefinition ClassicMenu() => Tweak("context.classic", Risk.Safe,
        new RegistryKeyStep(RegHive.HKCU, @"Software\Classes\CLSID\{86ca1aa0-34aa-4e8b-a509-50c905bae2a2}\InprocServer32", true, ""))
        with { Restart = RestartNeed.Explorer };

    private static TweakDefinition Debloat() => Tweak("apps.bingnews", Risk.Moderate, new AppxStep("Microsoft.BingNews"));

    [Fact]
    public async Task Apply_then_undo_restores_the_system_byte_for_byte()
    {
        var before = _sys.Snapshot();
        _sys.RestorePoints.Last = _sys.Clock.Now.AddHours(-1); // fresh restore point exists

        var result = await _engine.ApplyAsync([new(Telemetry(), true), new(ShowExt(), true), new(ClassicMenu(), true), new(Debloat(), true)]);

        Assert.Equal(RunOutcome.Completed, result.Outcome);
        Assert.All(result.Changes, c => Assert.Equal(ChangeStatus.Applied, c.Status));
        Assert.NotEqual(before, _sys.Snapshot());
        Assert.Equal(TweakState.On, _engine.Detect(Telemetry()));
        Assert.Equal(TweakState.On, _engine.Detect(ShowExt()));
        Assert.Equal(TweakState.On, _engine.Detect(ClassicMenu()));
        Assert.Equal(TweakState.On, _engine.Detect(Debloat()));
        Assert.False(_sys.Services.IsRunning("DiagTrack"));
        Assert.Equal([RestartNeed.Explorer], result.RestartNeeds);

        var undo = await _engine.UndoRunAsync(result.RunId!);

        Assert.True(undo.Ok, string.Join("; ", undo.Failures.Select(f => f.Error)));
        Assert.Equal(before, _sys.Snapshot());
        Assert.True(_journal.GetRun(result.RunId!)!.FullyUndone);

        // Undoing again changes nothing and reports everything as already undone.
        var again = await _engine.UndoRunAsync(result.RunId!);
        Assert.Equal(0, again.Restored);
        Assert.Equal(before, _sys.Snapshot());
    }

    [Fact]
    public async Task Undo_one_tweak_reverts_only_that_tweak()
    {
        var before = _sys.Snapshot();
        var result = await _engine.ApplyAsync([new(ShowExt(), true), new(ClassicMenu(), true)]);
        await _engine.UndoTweakAsync(result.RunId!, "context.classic");

        Assert.Equal(TweakState.On, _engine.Detect(ShowExt()));
        Assert.Equal(TweakState.Off, _engine.Detect(ClassicMenu()));
        var run = _journal.GetRun(result.RunId!)!;
        Assert.All(run.Entries.Where(e => e.TweakId == "context.classic"), e => Assert.True(e.Undone));
        Assert.All(run.Entries.Where(e => e.TweakId == "explorer.ext"), e => Assert.False(e.Undone));

        await _engine.UndoTweakAsync(result.RunId!, "explorer.ext");
        Assert.Equal(before, _sys.Snapshot());
    }

    [Fact]
    public async Task A_failed_step_is_reported_and_the_rest_continues()
    {
        _sys.Registry.DenyWrites.Add(@"HKLM\SOFTWARE\Policies\Microsoft\Windows\DataCollection");
        var result = await _engine.ApplyAsync([new(Telemetry(), true), new(ShowExt(), true)]);

        Assert.Equal(RunOutcome.CompletedWithErrors, result.Outcome);
        var tel = result.Changes.Single(c => c.TweakId == "privacy.telemetry");
        Assert.Equal(ChangeStatus.PartiallyApplied, tel.Status);
        Assert.Equal(2, tel.Failures.Count);
        Assert.Contains("Access denied", tel.Failures[0].Error);
        Assert.Equal(ServiceStartup.Disabled, _sys.Services.GetStartup("DiagTrack"));   // later steps still ran
        Assert.Equal(ChangeStatus.Applied, result.Changes.Single(c => c.TweakId == "explorer.ext").Status);
        Assert.Equal(TweakState.Partial, _engine.Detect(Telemetry()));

        var run = _journal.GetRun(result.RunId!)!;
        Assert.Equal(2, run.Entries.Count(e => e.Ok == false));

        // Undo still puts back what did change.
        _sys.Registry.DenyWrites.Clear();
        var undo = await _engine.UndoRunAsync(result.RunId!);
        Assert.True(undo.Ok);
        Assert.Equal(ServiceStartup.Automatic, _sys.Services.GetStartup("DiagTrack"));
        Assert.True(_sys.Services.IsRunning("DiagTrack"));
    }

    [Fact]
    public async Task Expert_tweaks_are_refused_without_expert_mode()
    {
        var before = _sys.Snapshot();
        var uac = Tweak("security.uac-off", Risk.Expert, Reg(RegHive.HKLM, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\System", "EnableLUA", 0));

        var refused = await _engine.ApplyAsync([new(ShowExt(), true), new(uac, true)]);

        Assert.Equal(RunOutcome.Refused, refused.Outcome);
        Assert.Null(refused.RunId);
        Assert.Contains("Expert mode", refused.Message);
        Assert.Equal(before, _sys.Snapshot());
        Assert.Empty(_journal.ListRuns());
        Assert.Equal(0, _sys.RestorePoints.Created);

        var allowed = await _engine.ApplyAsync([new(uac, true)], new ApplyOptions { ExpertMode = true });
        Assert.Equal(RunOutcome.Completed, allowed.Outcome);
        Assert.Equal(RestorePointUse.Created, allowed.RestorePoint);
    }

    [Fact]
    public async Task Restore_point_policy()
    {
        // Safe only: none needed.
        var safe = await _engine.ApplyAsync([new(ShowExt(), true)]);
        Assert.Equal(RestorePointUse.NotNeeded, safe.RestorePoint);
        Assert.Equal(0, _sys.RestorePoints.Created);

        // Moderate: one is made first.
        var moderate = await _engine.ApplyAsync([new(Debloat(), true)]);
        Assert.Equal(RestorePointUse.Created, moderate.RestorePoint);
        Assert.Equal(1, _sys.RestorePoints.Created);

        // Within 24 h: reused.
        _sys.Clock.Advance(TimeSpan.FromHours(23));
        var reuse = await _engine.ApplyAsync([new(Debloat(), false)]);
        Assert.Equal(RestorePointUse.Reused, reuse.RestorePoint);
        Assert.Equal(1, _sys.RestorePoints.Created);

        // After 24 h: a new one.
        _sys.Clock.Advance(TimeSpan.FromHours(2));
        var fresh = await _engine.ApplyAsync([new(Debloat(), true)]);
        Assert.Equal(RestorePointUse.Created, fresh.RestorePoint);
        Assert.Equal(2, _sys.RestorePoints.Created);

        // A Safe tweak with an irreversible command also needs one.
        _sys.Clock.Advance(TimeSpan.FromDays(2));
        var irreversible = Tweak("perf.compact", Risk.Safe, new CommandStep(@"%WINDIR%\System32\compact.exe", ["/compactos:always"]));
        Assert.True(TweakEngine.NeedsRestorePoint([new(irreversible, true)]));
        var cmd = await _engine.ApplyAsync([new(irreversible, true)]);
        Assert.Equal(RestorePointUse.Created, cmd.RestorePoint);
        Assert.Equal(@"C:\Windows\System32\compact.exe /compactos:always", _sys.Processes.CommandLines().Single());
    }

    [Fact]
    public async Task When_a_required_restore_point_fails_nothing_changes_unless_the_user_allows_it()
    {
        _sys.RestorePoints.Succeeds = false;
        var before = _sys.Snapshot();

        var stopped = await _engine.ApplyAsync([new(Debloat(), true)]);
        Assert.Equal(RunOutcome.RestorePointFailed, stopped.Outcome);
        Assert.Equal(before, _sys.Snapshot());
        Assert.Empty(_journal.ListRuns());

        var go = await _engine.ApplyAsync([new(Debloat(), true)], new ApplyOptions { ContinueWithoutRestorePoint = true });
        Assert.Equal(RunOutcome.Completed, go.Outcome);
        Assert.Equal(RestorePointUse.Failed, go.RestorePoint);
        Assert.DoesNotContain(_sys.Appx.ListInstalled(), p => p.Name == "Microsoft.BingNews");
    }

    [Fact]
    public async Task Os_gating_marks_tweaks_not_applicable_and_skips_them()
    {
        var win11Only = ShowExt() with { Id = "w11", Os = new OsRange(22000, null, null) };
        var win10Only = ShowExt() with { Id = "w10", Os = new OsRange(null, 19045, null) };
        var laptop = ShowExt() with { Id = "lap", Os = new OsRange(null, null, true) };

        _sys.Info.Os = _sys.Info.Os with { Build = 19045, IsLaptop = false };
        Assert.Equal(TweakState.NotApplicable, _engine.Detect(win11Only));
        Assert.Equal(TweakState.Off, _engine.Detect(win10Only));
        Assert.Equal(TweakState.NotApplicable, _engine.Detect(laptop));

        var before = _sys.Snapshot();
        var r = await _engine.ApplyAsync([new(win11Only, true), new(laptop, true)]);
        Assert.All(r.Changes, c => Assert.Equal(ChangeStatus.NotApplicable, c.Status));
        Assert.Equal(before, _sys.Snapshot());

        _sys.Info.Os = _sys.Info.Os with { Build = 26100, IsLaptop = true };
        Assert.Equal(TweakState.Off, _engine.Detect(win11Only));
        Assert.Equal(TweakState.NotApplicable, _engine.Detect(win10Only));
        Assert.Equal(TweakState.Off, _engine.Detect(laptop));
    }

    [Fact]
    public void Detect_reports_unknown_for_commands_and_not_applicable_when_nothing_exists()
    {
        Assert.Equal(TweakState.Unknown, _engine.Detect(Tweak("c", Risk.Safe, new CommandStep("x.exe", ["a"], ["b"]))));
        Assert.Equal(TweakState.NotApplicable, _engine.Detect(Tweak("s", Risk.Safe, new ServiceStep("Nope", ServiceStartup.Disabled))));
        Assert.Equal(TweakState.Off, _engine.Detect(Telemetry()));
    }

    [Fact]
    public async Task DetectAsync_runs_detect_args()
    {
        var t = Tweak("hib", Risk.Moderate, new CommandStep(@"%WINDIR%\System32\powercfg.exe", ["/hibernate", "off"], ["/hibernate", "on"], DetectArgs: ["/a"]));
        _sys.Processes.Handler = (_, _) => new ProcessResult(0, "", "");
        Assert.Equal(TweakState.On, await _engine.DetectAsync(t));
        _sys.Processes.Handler = (_, _) => new ProcessResult(1, "", "");
        Assert.Equal(TweakState.Off, await _engine.DetectAsync(t));
    }

    [Fact]
    public async Task Turning_off_uses_journal_then_off_value_then_off_delete_then_inverse()
    {
        const string adv = @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced";
        var withOffValue = Tweak("a", Risk.Safe, Reg(RegHive.HKCU, adv, "TaskbarAl", 0, off: 1));
        var withOffDelete = Tweak("b", Risk.Safe, Reg(RegHive.HKCU, adv, "ShowCopilotButton", 0, offDelete: true));
        var journaled = ShowExt(); // HideFileExt was 1 before Spruce
        var inverse = Tweak("d", Risk.Safe, Reg(RegHive.HKCU, adv, "NeverTouched", 5));
        var offValueOnly = Tweak("e", Risk.Safe, Reg(RegHive.HKCU, adv, "SetElsewhere", 0, off: 1));

        _sys.Registry.SetValue(RegHive.HKCU, adv, "TaskbarAl", new RegValue(RegValueKind.DWord, 7u)); // the user's own value
        await _engine.ApplyAsync([new(withOffValue, true), new(withOffDelete, true), new(journaled, true)]);
        _sys.Registry.SetValue(RegHive.HKCU, adv, "NeverTouched", new RegValue(RegValueKind.DWord, 5u)); // ON, set outside Spruce
        _sys.Registry.SetValue(RegHive.HKCU, adv, "SetElsewhere", new RegValue(RegValueKind.DWord, 0u)); // ON, set outside Spruce

        var off = await _engine.ApplyAsync([new(withOffValue, false), new(withOffDelete, false), new(journaled, false), new(inverse, false), new(offValueOnly, false)]);

        Assert.Equal(RunOutcome.Completed, off.Outcome);
        Assert.Equal(7u, (uint)_sys.Registry.GetValue(RegHive.HKCU, adv, "TaskbarAl")!.Data);      // journal prior beats the off value
        Assert.Null(_sys.Registry.GetValue(RegHive.HKCU, adv, "ShowCopilotButton"));
        Assert.Equal(1u, (uint)_sys.Registry.GetValue(RegHive.HKCU, adv, "HideFileExt")!.Data);   // journal prior
        Assert.Null(_sys.Registry.GetValue(RegHive.HKCU, adv, "NeverTouched"));                     // inverse = not set
        Assert.Equal(1u, (uint)_sys.Registry.GetValue(RegHive.HKCU, adv, "SetElsewhere")!.Data);  // no journal: off value
        Assert.All([withOffValue, withOffDelete, journaled, inverse, offValueOnly], t => Assert.Equal(TweakState.Off, _engine.Detect(t)));

        // The OFF run is itself journaled and can be undone.
        await _engine.UndoRunAsync(off.RunId!);
        Assert.Equal(TweakState.On, _engine.Detect(journaled));
        Assert.Equal(TweakState.On, _engine.Detect(inverse));
    }

    [Fact]
    public async Task Turning_off_services_tasks_apps_and_commands()
    {
        var svc = Tweak("svc", Risk.Safe, new ServiceStep("dmwappushservice", ServiceStartup.Disabled));
        var task = Tweak("task", Risk.Safe, new ScheduledTaskStep(@"\Microsoft\Windows\Application Experience\Microsoft Compatibility Appraiser", false));
        var reversible = Tweak("hib", Risk.Safe, new CommandStep(@"%WINDIR%\System32\powercfg.exe", ["/hibernate", "off"], ["/hibernate", "on"]));
        var oneWay = Tweak("oneway", Risk.Safe, new CommandStep(@"%WINDIR%\System32\compact.exe", ["/compactos:always"]));

        // Service never changed by Spruce: inverse of Disabled is Manual.
        _sys.Services.SetStartup("dmwappushservice", ServiceStartup.Disabled);
        _sys.RestorePoints.Last = _sys.Clock.Now;
        var r = await _engine.ApplyAsync([new(svc, false), new(task, false), new(Debloat(), false), new(reversible, false), new(oneWay, false)]);

        Assert.Equal(ServiceStartup.Manual, _sys.Services.GetStartup("dmwappushservice"));
        Assert.True(_sys.Tasks.IsEnabled(@"\Microsoft\Windows\Application Experience\Microsoft Compatibility Appraiser"));
        // Commands Spruce never ran are "set outside Clean My Windows": their undo scripts don't run (polish plan 0.9).
        Assert.Equal(ChangeStatus.SetOutside, r.Changes.Single(c => c.TweakId == "hib").Status);
        Assert.Equal(ChangeStatus.SetOutside, r.Changes.Single(c => c.TweakId == "oneway").Status);
        Assert.DoesNotContain(_sys.Processes.CommandLines(), c => c.EndsWith("powercfg.exe /hibernate on", StringComparison.Ordinal));
        Assert.DoesNotContain(_sys.Processes.CommandLines(), c => c.Contains("compact", StringComparison.Ordinal));

        // Commands Spruce ran: the reversible one is reversed, the one-way one points at the restore point.
        await _engine.ApplyAsync([new(reversible, true), new(oneWay, true)]);
        var r2 = await _engine.ApplyAsync([new(reversible, false), new(oneWay, false)]);
        Assert.Contains(_sys.Processes.CommandLines(), c => c.EndsWith("powercfg.exe /hibernate on", StringComparison.Ordinal));
        var oneWayResult = r2.Changes.Single(c => c.TweakId == "oneway");
        Assert.Equal(ChangeStatus.Failed, oneWayResult.Status);
        Assert.Contains("restore point", oneWayResult.Failures[0].Error);

        // App removed by Spruce then turned off: reinstalled from the Store.
        await _engine.ApplyAsync([new(Debloat(), true)]);
        Assert.Equal(TweakState.On, _engine.Detect(Debloat()));
        await _engine.ApplyAsync([new(Debloat(), false)]);
        Assert.Equal(TweakState.Off, _engine.Detect(Debloat()));
    }

    [Fact]
    public async Task Reapplying_then_turning_off_restores_the_original_not_the_on_value()
    {
        await _engine.ApplyAsync([new(ShowExt(), true)]);
        await _engine.ApplyAsync([new(ShowExt(), true)]); // second run's prior is already ON
        await _engine.ApplyAsync([new(ShowExt(), false)]);
        Assert.Equal(1u, (uint)_sys.Registry.GetValue(RegHive.HKCU, @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "HideFileExt")!.Data);
    }

    [Fact]
    public async Task Journal_persists_and_reloads_and_undo_works_from_a_fresh_instance()
    {
        var before = _sys.Snapshot();
        _sys.RestorePoints.Last = _sys.Clock.Now;
        var result = await _engine.ApplyAsync([new(Telemetry(), true), new(Debloat(), true)], new ApplyOptions { Title = "Privacy preset" });

        var files = Directory.GetFiles(_dir);
        Assert.Single(files);
        Assert.EndsWith(".jsonl", files[0], StringComparison.Ordinal);
        Assert.Empty(Directory.GetFiles(_dir, "*.tmp"));
        var lines = File.ReadAllLines(files[0]);
        Assert.StartsWith("{\"type\":\"run\"", lines[0], StringComparison.Ordinal);
        Assert.All(lines, l => System.Text.Json.JsonDocument.Parse(l).Dispose());

        // A second process (the helper restarting) sees the same run.
        var reloaded = new UndoJournal(_dir, _sys.Clock);
        var run = Assert.Single(reloaded.ListRuns());
        Assert.Equal(result.RunId, run.RunId);
        Assert.Equal("Privacy preset", run.Title);
        Assert.Equal(_journal.GetRun(result.RunId!)!.Entries.Count, run.Entries.Count);
        var aValue = Assert.IsType<RegistryValueState>(run.Entries[0].Prior);
        Assert.Equal(@"SOFTWARE\Policies\Microsoft\Windows\DataCollection", aValue.MissingKeyFrom);
        Assert.All(run.Entries, e => Assert.True(e.Ok));

        var undo = await reloaded.UndoRunAsync(run.RunId, _sys.Access);
        Assert.True(undo.Ok);
        Assert.Equal(before, _sys.Snapshot());

        // Undone marks are on disk too.
        var third = new UndoJournal(_dir, _sys.Clock);
        Assert.True(third.GetRun(run.RunId)!.FullyUndone);
        Assert.Equal(lines.Length + run.Entries.Count, File.ReadAllLines(files[0]).Length); // append-only
    }

    [Fact]
    public async Task Runs_list_newest_first_and_a_crash_mid_step_still_undoes()
    {
        var r1 = await _engine.ApplyAsync([new(ShowExt(), true)], new ApplyOptions { Title = "first" });
        var r2 = await _engine.ApplyAsync([new(ClassicMenu(), true)], new ApplyOptions { Title = "second" });
        Assert.Equal([r2.RunId, r1.RunId], _journal.ListRuns().Select(r => r.RunId));

        // Simulate a crash: a step record with no result line.
        var before = _sys.Snapshot();
        var runId = _journal.BeginRun("crashed");
        var prior = new RegistryValueState(RegHive.HKCU, @"Software\Test", "X", null, @"Software\Test");
        _journal.AppendStep(runId, "t", "T", 0, true, prior, "Set X",
            onState: new RegistryValueState(RegHive.HKCU, @"Software\Test", "X", RegValueData.From(new RegValue(RegValueKind.DWord, 1u)), null));
        _sys.Registry.SetValue(RegHive.HKCU, @"Software\Test", "X", new RegValue(RegValueKind.DWord, 1u));
        var reloaded = new UndoJournal(_dir, _sys.Clock);
        Assert.Null(reloaded.GetRun(runId)!.Entries[0].Ok);
        await reloaded.UndoRunAsync(runId, _sys.Access);
        Assert.Equal(before, _sys.Snapshot());
    }

    [Fact]
    public async Task Undo_reports_a_failure_when_the_store_is_unreachable()
    {
        _sys.RestorePoints.Last = _sys.Clock.Now;
        var r = await _engine.ApplyAsync([new(Debloat(), true)]);
        _sys.Appx.StoreReachable = false;
        var undo = await _engine.UndoRunAsync(r.RunId!);
        Assert.False(undo.Ok);
        Assert.Contains("Store", undo.Failures[0].Error);
        Assert.False(_journal.GetRun(r.RunId!)!.Entries[0].Undone);

        _sys.Appx.StoreReachable = true;
        Assert.True((await _engine.UndoRunAsync(r.RunId!)).Ok);
        Assert.Equal(TweakState.Off, _engine.Detect(Debloat()));
    }

    [Fact]
    public async Task Progress_is_reported_and_cancel_stops_before_the_next_tweak()
    {
        var seen = new List<ApplyProgress>();
        using var cts = new CancellationTokenSource();
        var progress = new Spruce.Core.SmartCare.SyncProgress<ApplyProgress>(p =>
        {
            seen.Add(p);
            if (p.TweakId == "explorer.ext") cts.Cancel();
        });
        var r = await _engine.ApplyAsync([new(ShowExt(), true), new(ClassicMenu(), true)], null, progress, cts.Token);
        Assert.Equal(RunOutcome.Cancelled, r.Outcome);
        Assert.Equal(ChangeStatus.Skipped, r.Changes[1].Status);
        Assert.Equal(TweakState.Off, _engine.Detect(ClassicMenu()));
        Assert.Contains(seen, p => p.Phase == ApplyPhase.Applying);
    }

    [Fact]
    public void RegValues_parse_catalogue_forms()
    {
        Assert.Equal(0xFFFFFFFFu, RegValues.FromJson(RegValueKind.DWord, J("-1")).Data);
        Assert.Equal(31u, RegValues.FromJson(RegValueKind.DWord, J("\"0x1F\"")).Data);
        Assert.Equal(new byte[] { 1, 10, 255 }, (byte[])RegValues.FromJson(RegValueKind.Binary, J("\"01 0a ff\"")).Data);
        Assert.Equal(new byte[] { 1, 2 }, (byte[])RegValues.FromJson(RegValueKind.Binary, J("[1,2]")).Data);
        Assert.Equal(["a", "b"], (string[])RegValues.FromJson(RegValueKind.MultiString, J("[\"a\",\"b\"]")).Data);
        Assert.Throws<FormatException>(() => RegValues.FromJson(RegValueKind.DWord, J("4294967296")));
    }
}
