using Spruce.Core.Abstractions;
using Spruce.Core.Catalog;
using Spruce.Core.Cleanup;
using Spruce.Core.Engine;
using Spruce.Core.Journal;
using Spruce.Core.Tests.Fakes;
using static Spruce.Core.Tests.TestCatalog;

namespace Spruce.Core.Tests;

/// <summary>docs/POLISH_PLAN.md phase 0, items 0.3 to 0.10, on the engine side.</summary>
public sealed class PolishPhase0Tests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "spruce-tests", Guid.NewGuid().ToString("N"));
    private readonly FakeSystem _sys = new();
    private readonly UndoJournal _journal;
    private readonly TweakEngine _engine;
    private const string Temp = @"C:\Users\bob\AppData\Local\Temp";
    private const string Ps = @"%WINDIR%\System32\WindowsPowerShell\v1.0\powershell.exe";

    public PolishPhase0Tests()
    {
        _journal = new UndoJournal(_dir, _sys.Clock);
        _engine = new TweakEngine(_sys.Access, _journal, _sys.Clock);
        _sys.RestorePoints.Last = _sys.Clock.Now;
    }

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }

    private DateTimeOffset Old => _sys.Clock.Now.AddDays(-10);

    private JunkScanner Scanner(IEnumerable<IJunkHandler>? handlers = null) =>
        new(_sys.Files, _sys.RunningApps, _sys.RecycleBin, _sys.Clock, handlers, _sys.Files);

    private JunkCleaner Cleaner(CleanOptions? options = null, IEnumerable<IJunkHandler>? handlers = null) =>
        new(_sys.Files, _sys.Files, handlers, _sys.RunningApps, options);

    // ── 0.3: held bytes are not freed bytes ──

    [Fact]
    public async Task Held_bytes_are_reported_apart_from_deleted_bytes()
    {
        _sys.Files.AddFile($@"{Temp}\a.tmp", 300, Old);
        _sys.Files.AddFile($@"{Temp}\b.tmp", 700, Old);
        var f = (await Scanner().ScanAsync([Junk("temp", "%TEMP%")])).Findings[0];

        var held = await Cleaner(new CleanOptions { HoldingRoot = @"C:\ProgramData\Spruce\holding\r1" }).CleanAsync([f]);
        Assert.Equal(1000, held.FreedBytes);   // gone from where it was
        Assert.Equal(1000, held.HeldBytes);    // but still on the disk
        Assert.Equal(0, held.DeletedBytes);

        _sys.Files.AddFile($@"{Temp}\c.tmp", 400, Old);
        var f2 = (await Scanner().ScanAsync([Junk("temp", "%TEMP%")])).Findings[0];
        var deleted = await Cleaner().CleanAsync([f2]);
        Assert.Equal(400, deleted.FreedBytes);
        Assert.Equal(0, deleted.HeldBytes);
        Assert.Equal(400, deleted.DeletedBytes);
    }

    // ── 0.4: the hold is the rule's explicit field ──

    [Fact]
    public void Hold_comes_from_the_rule_not_its_name()
    {
        var cache = Junk("junk.some-cache", "%TEMP%", group: "App caches");
        Assert.True(JunkHolding.ShouldHold(cache with { Hold = true }));      // "cache" in the id no longer decides
        Assert.False(JunkHolding.ShouldHold(cache with { Hold = false }));
        Assert.True(JunkHolding.ShouldHold(cache with { Hold = null }));      // unset: the safe default is to hold
        Assert.False(JunkHolding.ShouldHold(Junk("bin", "", handler: JunkHandler.RecycleBin) with { Hold = true })); // handlers can't hold
    }

    [Fact]
    public void The_hold_field_reads_from_json()
    {
        var rules = System.Text.Json.JsonSerializer.Deserialize<List<JunkRule>>("""
            [{"id":"junk.a","name":"a","group":"g","description":"d","risk":"safe","hold":true},
             {"id":"junk.b","name":"b","group":"g","description":"d","risk":"safe","hold":false},
             {"id":"junk.c","name":"c","group":"g","description":"d","risk":"safe"}]
            """, CatalogLoader.Json)!;
        Assert.Equal([true, false, null], rules.Select(r => r.Hold));
    }

    // ── 0.5: the Recycle Bin is emptied only when it holds nothing new ──

    private RecycleBinEntry Entry(string name, int minutesAgo) => new(@"C:\" + name, _sys.Clock.Now.AddMinutes(-minutesAgo));

    private async Task<JunkFinding> ScanBin()
    {
        var rule = Junk("bin", "", handler: JunkHandler.RecycleBin);
        return (await Scanner([new RecycleBinHandler(_sys.RecycleBin)]).ScanAsync([rule])).Findings[0];
    }

    [Fact]
    public async Task An_unchanged_bin_is_emptied()
    {
        _sys.RecycleBin.SizeBytes = 2_000;
        _sys.RecycleBin.ItemCount = 2;
        _sys.RecycleBin.Entries = [Entry("$IAAAAAA.txt", 60), Entry("$IBBBBBB.jpg", 30)];
        var f = await ScanBin();

        var res = await Cleaner(handlers: [new RecycleBinHandler(_sys.RecycleBin)]).CleanAsync([f]);

        Assert.Null(res.Rules.Single().Error);
        Assert.Equal(2_000, res.FreedBytes);
        Assert.Equal(1, _sys.RecycleBin.EmptyCalls);
    }

    /// <summary>The user restored one item and deleted another of the same size: count and size are unchanged, but the
    /// new item would be destroyed. Its index entry is new, so nothing is emptied.</summary>
    [Fact]
    public async Task A_new_entry_stops_the_empty_even_when_count_and_size_did_not_grow()
    {
        _sys.RecycleBin.SizeBytes = 2_000;
        _sys.RecycleBin.ItemCount = 2;
        _sys.RecycleBin.Entries = [Entry("$IAAAAAA.txt", 60), Entry("$IBBBBBB.jpg", 30)];
        var f = await ScanBin();
        _sys.RecycleBin.Entries = [Entry("$IAAAAAA.txt", 60), Entry("$ICCCCCC.docx", 0)];

        var res = await Cleaner(handlers: [new RecycleBinHandler(_sys.RecycleBin)]).CleanAsync([f]);

        Assert.Contains("after the scan", res.Rules.Single().Error);
        Assert.Equal(0, res.FreedBytes);
        Assert.Equal(0, _sys.RecycleBin.EmptyCalls);
    }

    [Fact]
    public async Task A_reused_index_name_with_a_new_deletion_time_counts_as_new()
    {
        _sys.RecycleBin.SizeBytes = 100;
        _sys.RecycleBin.ItemCount = 1;
        _sys.RecycleBin.Entries = [Entry("$IAAAAAA.txt", 60)];
        var f = await ScanBin();
        _sys.RecycleBin.Entries = [Entry("$IAAAAAA.txt", 0)];

        var res = await Cleaner(handlers: [new RecycleBinHandler(_sys.RecycleBin)]).CleanAsync([f]);

        Assert.NotNull(res.Rules.Single().Error);
        Assert.Equal(0, _sys.RecycleBin.EmptyCalls);
    }

    [Fact]
    public async Task A_bin_that_could_be_listed_at_the_scan_but_not_now_is_left_alone()
    {
        _sys.RecycleBin.SizeBytes = 100;
        _sys.RecycleBin.ItemCount = 1;
        _sys.RecycleBin.Entries = [Entry("$IAAAAAA.txt", 60)];
        var f = await ScanBin();
        _sys.RecycleBin.Entries = null;

        var res = await Cleaner(handlers: [new RecycleBinHandler(_sys.RecycleBin)]).CleanAsync([f]);

        Assert.Equal(RecycleBinHandler.UncheckedMessage, res.Rules.Single().Error);
        Assert.Equal(0, _sys.RecycleBin.EmptyCalls);
    }

    [Fact]
    public async Task A_bin_that_could_not_be_listed_at_the_scan_but_can_now_is_left_alone()
    {
        _sys.RecycleBin.SizeBytes = 100;
        _sys.RecycleBin.ItemCount = 1;
        var f = await ScanBin();
        _sys.RecycleBin.Entries = [Entry("$IAAAAAA.txt", 60)];

        var res = await Cleaner(handlers: [new RecycleBinHandler(_sys.RecycleBin)]).CleanAsync([f]);

        Assert.Equal(RecycleBinHandler.UncheckedMessage, res.Rules.Single().Error);
        Assert.Equal(0, _sys.RecycleBin.EmptyCalls);
    }

    [Fact]
    public void New_entries_compare_name_and_deletion_time()
    {
        var t = _sys.Clock.Now;
        Assert.False(RecycleBinHandler.HasNewEntries([new(@"C:\$IA.txt", t)], [new(@"c:\$ia.TXT", t)]));
        Assert.False(RecycleBinHandler.HasNewEntries([new(@"C:\$IA.txt", t), new(@"D:\$IB.txt", t)], [new(@"C:\$IA.txt", t)])); // one restored
        Assert.True(RecycleBinHandler.HasNewEntries([new(@"C:\$IA.txt", t)], [new(@"D:\$IA.txt", t)]));                      // other drive
        Assert.True(RecycleBinHandler.HasNewEntries([new(@"C:\$IA.txt", t)], [new(@"C:\$IA.txt", t.AddSeconds(1))]));
        Assert.True(RecycleBinHandler.HasNewEntries([], [new(@"C:\$IA.txt", t)]));
    }

    // ── 0.8: run-end records, interrupted runs, undo of steps with no result ──

    private const string Adv = @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced";
    private static TweakDefinition ShowExt() => Tweak("explorer.show-ext", Risk.Safe, Reg(RegHive.HKCU, Adv, "HideFileExt", 0));

    [Fact]
    public async Task A_finished_run_has_an_end_record_and_is_not_interrupted()
    {
        var r = await _engine.ApplyAsync([new(ShowExt(), true)]);

        Assert.False(_journal.GetRun(r.RunId!)!.Interrupted);
        Assert.False(new UndoJournal(_dir, _sys.Clock).GetRun(r.RunId!)!.Interrupted);
        var file = Directory.EnumerateFiles(_dir, "run-*.jsonl").Single();
        Assert.Contains("\"type\":\"end\"", File.ReadAllLines(file)[^1]);
    }

    [Fact]
    public void A_run_cut_short_is_interrupted_once_its_process_is_gone_and_stays_marked()
    {
        var runId = _journal.BeginRun("cut short");
        _journal.AppendStep(runId, "t", "T", 0, true, new RegistryValueState(RegHive.HKCU, @"Software\T", "X", null, null), "Set X");
        Assert.False(_journal.GetRun(runId)!.Interrupted);      // still running in this process

        var afterRestart = new UndoJournal(_dir, _sys.Clock);   // the helper starts again
        Assert.True(afterRestart.GetRun(runId)!.Interrupted);
        Assert.Equal([runId], afterRestart.MarkInterruptedRuns());
        Assert.Empty(afterRestart.MarkInterruptedRuns());         // marked once

        var later = new UndoJournal(_dir, _sys.Clock);
        Assert.True(later.GetRun(runId)!.Interrupted);
        Assert.Empty(later.MarkInterruptedRuns());
    }

    [Fact]
    public void Runs_from_journals_before_end_records_are_not_called_interrupted()
    {
        File.WriteAllText(Path.Combine(_dir, "run-20261201-100000-abcdef.jsonl"),
            """{"type":"run","runId":"20261201-100000-abcdef","timeUtc":"2026-12-01T10:00:00+00:00","title":"Tweaks","seq":1}""" + "\n");
        var j = new UndoJournal(_dir, _sys.Clock);
        Assert.False(j.GetRun("20261201-100000-abcdef")!.Interrupted);
        Assert.Empty(j.MarkInterruptedRuns());
    }

    [Fact]
    public async Task Steps_record_the_value_they_are_about_to_write()
    {
        var r = await _engine.ApplyAsync([new(ShowExt(), true)]);
        var e = _journal.GetRun(r.RunId!)!.Entries.Single();
        var on = Assert.IsType<RegistryValueState>(e.OnState);
        Assert.Equal(0ul, on.Value!.Number);
    }

    /// <summary>A crash between the step record and its result: Spruce can't know whether the change happened.</summary>
    private string CrashedRun(uint onValue, uint? prior)
    {
        if (prior is { } p) _sys.Registry.SetValue(RegHive.HKCU, Adv, "HideFileExt", new RegValue(RegValueKind.DWord, p));
        var runId = _journal.BeginRun("crashed");
        _journal.AppendStep(runId, "explorer.show-ext", "Show extensions", 0, true,
            StepOps.CaptureValue(_sys.Registry, RegHive.HKCU, Adv, "HideFileExt"), "Set HideFileExt",
            onState: new RegistryValueState(RegHive.HKCU, Adv, "HideFileExt", RegValueData.From(new RegValue(RegValueKind.DWord, onValue)), null));
        return runId;
    }

    [Fact]
    public async Task Undo_restores_an_unfinished_step_while_the_target_holds_its_on_value()
    {
        var runId = CrashedRun(onValue: 0, prior: 1);
        _sys.Registry.SetValue(RegHive.HKCU, Adv, "HideFileExt", new RegValue(RegValueKind.DWord, 0u)); // the write did happen

        var undo = await new UndoJournal(_dir, _sys.Clock).UndoRunAsync(runId, _sys.Access);

        Assert.True(undo.Ok);
        Assert.Equal(1u, (uint)_sys.Registry.GetValue(RegHive.HKCU, Adv, "HideFileExt")!.Data);
    }

    [Fact]
    public async Task Undo_leaves_an_unfinished_step_whose_target_holds_something_else()
    {
        var runId = CrashedRun(onValue: 0, prior: 1);
        _sys.Registry.SetValue(RegHive.HKCU, Adv, "HideFileExt", new RegValue(RegValueKind.DWord, 7u)); // someone else's value since

        var undo = await new UndoJournal(_dir, _sys.Clock).UndoRunAsync(runId, _sys.Access);

        var failure = Assert.Single(undo.Failures);
        Assert.True(failure.Unfinished);
        Assert.Contains("didn't finish", failure.Error);
        Assert.Equal(7u, (uint)_sys.Registry.GetValue(RegHive.HKCU, Adv, "HideFileExt")!.Data);
    }

    [Fact]
    public async Task Undo_of_an_unfinished_step_that_changed_nothing_has_nothing_to_do()
    {
        var runId = CrashedRun(onValue: 0, prior: 1); // the crash came before the write: the value is still the prior
        var writes = _sys.Registry.WriteCount;

        var undo = await new UndoJournal(_dir, _sys.Clock).UndoRunAsync(runId, _sys.Access);

        Assert.True(undo.Ok);
        Assert.Equal(1, undo.Restored);
        Assert.Equal(writes, _sys.Registry.WriteCount);
        Assert.True(new UndoJournal(_dir, _sys.Clock).GetRun(runId)!.FullyUndone);
    }

    [Fact]
    public async Task Undo_never_restores_an_unfinished_step_from_an_older_journal_blindly()
    {
        _sys.Registry.SetValue(RegHive.HKCU, Adv, "HideFileExt", new RegValue(RegValueKind.DWord, 1u));
        var runId = _journal.BeginRun("old");
        _journal.AppendStep(runId, "explorer.show-ext", "Show extensions", 0, true,
            StepOps.CaptureValue(_sys.Registry, RegHive.HKCU, Adv, "HideFileExt"), "Set HideFileExt"); // no OnState: written before 0.8
        _sys.Registry.SetValue(RegHive.HKCU, Adv, "HideFileExt", new RegValue(RegValueKind.DWord, 0u));

        var undo = await _journal.UndoRunAsync(runId, _sys.Access);

        Assert.True(Assert.Single(undo.Failures).Unfinished);
        Assert.Equal(0u, (uint)_sys.Registry.GetValue(RegHive.HKCU, Adv, "HideFileExt")!.Data);
    }

    [Fact]
    public async Task Undo_of_an_unfinished_service_step_checks_the_startup_it_was_setting()
    {
        _sys.Services.Add("DiagTrack", ServiceStartup.Automatic, running: false);
        var t = Tweak("privacy.diagtrack", Risk.Safe, new ServiceStep("DiagTrack", ServiceStartup.Disabled));
        var runId = _journal.BeginRun("crashed");
        _journal.AppendStep(runId, t.Id, t.Name, 0, true, new ServiceState("DiagTrack", ServiceStartup.Automatic, false), "Service off",
            onState: StepOps.OnStateOf(t.Steps[0], new ServiceState("DiagTrack", ServiceStartup.Automatic, false)));
        _sys.Services.SetStartup("DiagTrack", ServiceStartup.Disabled);

        Assert.True((await _journal.UndoRunAsync(runId, _sys.Access)).Ok);
        Assert.Equal(ServiceStartup.Automatic, _sys.Services.GetStartup("DiagTrack"));
    }

    // ── 0.9: a command is turned off only when Clean My Windows ran it ──

    private static TweakDefinition Hibernate() => Tweak("power.hibernate-off", Risk.Safe,
        new CommandStep(Ps, ["off"], ["on"], ["detect"]));

    private void DetectSays(int exit) =>
        _sys.Processes.Handler = (_, a) => a[0] == "detect" ? new ProcessResult(exit, "", "") : new ProcessResult(0, "", "");

    private bool RanUndoScript() => _sys.Processes.Calls.Any(c => c.Args.Count == 1 && c.Args[0] == "on");

    [Fact]
    public async Task A_command_set_outside_Clean_My_Windows_is_not_turned_off()
    {
        DetectSays(0); // it is on, but nothing in the journal says Spruce did it

        var r = await _engine.ApplyAsync([new(Hibernate(), false)]);

        var change = r.Changes.Single();
        Assert.Equal(ChangeStatus.SetOutside, change.Status);
        Assert.True(change.Failures.Single().SetOutside);
        Assert.Contains("Set outside Clean My Windows", change.Failures.Single().Error);
        Assert.False(RanUndoScript());
        Assert.Empty(_journal.GetRun(r.RunId!)!.Entries); // nothing was done, so nothing is journaled
    }

    [Fact]
    public async Task A_command_Clean_My_Windows_ran_is_turned_off_with_its_undo_script()
    {
        DetectSays(1);
        await _engine.ApplyAsync([new(Hibernate(), true)]);
        DetectSays(0);

        var r = await _engine.ApplyAsync([new(Hibernate(), false)]);

        Assert.Equal(ChangeStatus.Applied, r.Changes.Single().Status);
        Assert.True(RanUndoScript());
    }

    [Fact]
    public async Task A_command_whose_run_was_undone_or_turned_off_is_set_outside_again()
    {
        DetectSays(1);
        var on = await _engine.ApplyAsync([new(Hibernate(), true)]);
        await _engine.UndoRunAsync(on.RunId!);
        _sys.Processes.Calls.Clear();
        DetectSays(0);

        Assert.Equal(ChangeStatus.SetOutside, (await _engine.ApplyAsync([new(Hibernate(), false)])).Changes.Single().Status);
        Assert.False(RanUndoScript());

        DetectSays(1);
        await _engine.ApplyAsync([new(Hibernate(), true)]);
        DetectSays(0);
        await _engine.ApplyAsync([new(Hibernate(), false)]);
        _sys.Processes.Calls.Clear();
        Assert.Equal(ChangeStatus.SetOutside, (await _engine.ApplyAsync([new(Hibernate(), false)])).Changes.Single().Status);
        Assert.False(RanUndoScript());
    }

    [Fact]
    public async Task A_command_whose_run_never_finished_is_not_turned_off_blindly()
    {
        _sys.Processes.Handler = (_, a) => a[0] switch
        {
            "detect" => new ProcessResult(1, "", ""),
            "off" => new ProcessResult(0, "", "", TimedOut: true),
            _ => new ProcessResult(0, "", ""),
        };
        await _engine.ApplyAsync([new(Hibernate(), true)]);
        DetectSays(0);

        var r = await _engine.ApplyAsync([new(Hibernate(), false)]);

        var failure = r.Changes.Single().Failures.Single();
        Assert.False(failure.SetOutside);
        Assert.Contains("didn't finish", failure.Error);
        Assert.False(RanUndoScript());
    }

    // ── 0.10: undoing a key deletion brings back its owner and permissions ──

    private const string Ns = @"Software\Microsoft\Windows\CurrentVersion\Explorer\Desktop\NameSpace\{f874310e-b6b7-47dc-bc84-b9e6b38f5903}";
    private const string Sd = "O:S-1-5-80-956008885-3418522649-1831038044-1853292631-2271478464G:SYD:P(A;CI;KR;;;BU)(A;CI;KA;;;SY)";
    private const string ChildSd = "O:BAG:SYD:(A;;KA;;;BA)";

    [Fact]
    public async Task Undo_of_a_key_deletion_restores_each_keys_security()
    {
        _sys.Registry.SetValue(RegHive.HKCU, Ns, "", new RegValue(RegValueKind.String, "Home"));
        _sys.Registry.SetValue(RegHive.HKCU, Ns + @"\Child", "V", new RegValue(RegValueKind.DWord, 1u));
        _sys.Registry.SetKeySecurity(RegHive.HKCU, Ns, Sd);
        _sys.Registry.SetKeySecurity(RegHive.HKCU, Ns + @"\Child", ChildSd);
        var before = _sys.Snapshot();
        var removeHome = Tweak("explorer.home-off", Risk.Safe, new RegistryKeyStep(RegHive.HKCU, Ns, Present: false));

        var r = await _engine.ApplyAsync([new(removeHome, true)]);
        Assert.False(_sys.Registry.KeyExists(RegHive.HKCU, Ns));
        var prior = Assert.IsType<RegistryKeyState>(_journal.GetRun(r.RunId!)!.Entries.Single().Prior);
        Assert.Equal(Sd, prior.Tree![0].Security);

        Assert.True((await _engine.UndoRunAsync(r.RunId!)).Ok);
        Assert.Equal(Sd, _sys.Registry.GetKeySecurity(RegHive.HKCU, Ns));
        Assert.Equal(ChildSd, _sys.Registry.GetKeySecurity(RegHive.HKCU, Ns + @"\Child"));
        Assert.Equal(before, _sys.Snapshot());
    }

    [Fact]
    public async Task Undo_says_so_when_Windows_refuses_the_keys_owner()
    {
        _sys.Registry.SetValue(RegHive.HKCU, Ns, "", new RegValue(RegValueKind.String, "Home"));
        _sys.Registry.SetKeySecurity(RegHive.HKCU, Ns, Sd);
        var r = await _engine.ApplyAsync([new(Tweak("explorer.home-off", Risk.Safe, new RegistryKeyStep(RegHive.HKCU, Ns, Present: false)), true)]);
        _sys.Registry.DenySecurity.Add(@"HKCU\" + Ns);

        var undo = await _engine.UndoRunAsync(r.RunId!);

        Assert.Contains("owner and permissions", Assert.Single(undo.Failures).Error);
        Assert.Equal("Home", _sys.Registry.GetValue(RegHive.HKCU, Ns, "")!.Data); // the key and its values are back
    }

    [Fact]
    public async Task A_recreated_key_that_already_has_its_recorded_security_is_not_written_again()
    {
        // Windows gives a re-created key its inherited entries; when that is what was recorded, nothing is set (a
        // second write would only add the auto-inherit flag, and needs privileges). Denying the write proves it.
        _sys.Registry.DefaultSecurity = ChildSd;
        _sys.Registry.SetValue(RegHive.HKCU, Ns, "", new RegValue(RegValueKind.String, "Home"));
        var r = await _engine.ApplyAsync([new(Tweak("explorer.home-off", Risk.Safe, new RegistryKeyStep(RegHive.HKCU, Ns, Present: false)), true)]);
        _sys.Registry.DenySecurity.Add(@"HKCU\" + Ns);

        var undo = await _engine.UndoRunAsync(r.RunId!);

        Assert.True(undo.Ok);
        Assert.Equal(ChildSd, _sys.Registry.GetKeySecurity(RegHive.HKCU, Ns));
    }

    [Fact]
    public void A_tree_journaled_before_security_was_captured_still_restores()
    {
        var json = """{"kind":"registryKey","hive":"hkcu","path":"Software\\X","exists":true,"tree":[{"subPath":"","values":[]}]}""";
        var state = Assert.IsType<RegistryKeyState>(System.Text.Json.JsonSerializer.Deserialize<StepState>(json, UndoJournal.Json));
        Assert.Null(state.Tree![0].Security);
    }
}
