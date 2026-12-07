using Spruce.Core.Abstractions;
using Spruce.Core.Catalog;
using Spruce.Core.Cleanup;
using Spruce.Core.Engine;
using Spruce.Core.Journal;
using Spruce.Core.Tests.Fakes;
using static Spruce.Core.Tests.TestCatalog;

namespace Spruce.Core.Tests;

/// <summary>Regression tests for the 2026-12-07 safety review findings (each test failed before its fix).</summary>
public sealed class SafetyReviewTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "spruce-tests", Guid.NewGuid().ToString("N"));
    private readonly FakeSystem _sys = new();
    private readonly UndoJournal _journal;
    private readonly TweakEngine _engine;
    private const string WinTemp = @"C:\Windows\Temp";
    private const string Temp = @"C:\Users\bob\AppData\Local\Temp";
    private DateTimeOffset Old => _sys.Clock.Now.AddDays(-10);

    public SafetyReviewTests()
    {
        _journal = new UndoJournal(_dir, _sys.Clock);
        _engine = new TweakEngine(_sys.Access, _journal, _sys.Clock);
        _sys.RestorePoints.Last = _sys.Clock.Now; // a fresh restore point exists
    }

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }

    private JunkScanner Scanner() => new(_sys.Files, _sys.RunningApps, _sys.RecycleBin, _sys.Clock, null, _sys.Files);
    private JunkCleaner Cleaner() => new(_sys.Files, _sys.Files, null, _sys.RunningApps);

    // ── cleanup ──

    [Fact]
    public async Task A_folder_swapped_for_a_junction_mid_clean_is_not_followed()
    {
        _sys.Files.AddFile($@"{WinTemp}\x\a1.tmp", 10, Old);
        _sys.Files.AddFile($@"{WinTemp}\x\a2.tmp", 10, Old);
        _sys.Files.AddFile($@"{WinTemp}\x\a3.tmp", 10, Old);
        var report = await Scanner().ScanAsync([Junk("wt", WinTemp, minAgeHours: 24)]);
        Assert.Equal(3, report.Findings[0].ItemCount);

        // The attacker turns x into a link as soon as the first file goes.
        _sys.Files.AfterRemove = p => { if (p.EndsWith("a1.tmp", StringComparison.OrdinalIgnoreCase)) _sys.Files.MakeLink($@"{WinTemp}\x"); };
        var r = await Cleaner().CleanAsync(report.Findings);

        Assert.Equal([$@"{WinTemp}\x\a1.tmp"], _sys.Files.Deleted);
        Assert.Equal(2, r.Rules[0].Skipped.Count(s => s.Reason.Contains("link", StringComparison.OrdinalIgnoreCase)));
    }

    [Fact]
    public async Task A_file_rewritten_after_the_scan_is_kept()
    {
        _sys.Files.AddFile($@"{Temp}\a.tmp", 10, Old);
        var b = _sys.Files.AddFile($@"{Temp}\b.tmp", 10, Old);
        var report = await Scanner().ScanAsync([Junk("t", "%TEMP%", minAgeHours: 24)]);

        b.Write = _sys.Clock.Now; // an installer rewrote it
        var r = await Cleaner().CleanAsync(report.Findings);

        Assert.Equal([$@"{Temp}\a.tmp"], _sys.Files.Deleted);
        Assert.Contains(r.Rules[0].Skipped, s => s.Path.EndsWith("b.tmp", StringComparison.Ordinal) && s.Reason.Contains("Changed", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Minimum_age_uses_creation_time_too()
    {
        // Unpacked from a ZIP a minute ago: old write time, new creation time.
        _sys.Files.AddFile($@"{Temp}\unzipped.docx", 10, Old, created: _sys.Clock.Now.AddMinutes(-1));
        _sys.Files.AddFile($@"{Temp}\old.tmp", 10, Old, created: Old);
        var report = await Scanner().ScanAsync([Junk("t", "%TEMP%", minAgeHours: 24)]);
        Assert.Equal([$@"{Temp}\old.tmp"], report.Findings[0].Files.Select(f => f.Path));
    }

    [Fact]
    public async Task Low_integrity_temp_folder_is_never_removed()
    {
        _sys.Files.AddFile($@"{Temp}\Low\x.tmp", 10, Old);
        var report = await Scanner().ScanAsync([Junk("t", "%TEMP%")]);
        await Cleaner().CleanAsync(report.Findings);
        Assert.Contains($@"{Temp}\Low\x.tmp", _sys.Files.Deleted);
        Assert.True(_sys.Files.HasDirectory($@"{Temp}\Low"));
    }

    [Theory]
    [InlineData(@"C:\Windows\Installer\1a2b.msi")]
    [InlineData(@"C:\Windows\Fonts\arial.ttf")]
    [InlineData(@"C:\Windows\servicing\x.cat")]
    [InlineData(@"C:\Windows\INF\oem1.inf")]
    [InlineData(@"C:\ProgramData\Microsoft\Crypto\RSA\key")]
    [InlineData(@"C:\ProgramData\Microsoft\Windows Defender\x.bin")]
    [InlineData(@"C:\Users\alice\AppData\Roaming\Microsoft\Protect\S-1\key")]
    [InlineData(@"C:\Users\alice\AppData\Roaming\Microsoft\Credentials\abc")]
    [InlineData(@"C:\Users\alice\AppData\Local\Microsoft\Outlook\mail.ost")]
    [InlineData(@"C:\Users\alice\Dropbox\a.txt")]
    [InlineData(@"C:\Users\alice\Google Drive\a.txt")]
    [InlineData(@"C:\Users\alice\iCloudDrive\a.txt")]
    [InlineData(@"\\localhost\C$\Windows\Temp\a.tmp")]
    public void Guard_refuses_more_trees(string file)
    {
        var guard = new PathGuard(_sys.Files);
        Assert.NotNull(guard.FileRefusal(file));
    }

    [Theory]
    [InlineData(@"C:\Users\alice\AppData\Local")]
    [InlineData(@"C:\Users\alice\AppData\Roaming")]
    [InlineData(@"C:\Users\alice\AppData")]
    [InlineData(@"\\localhost\C$\Windows\Temp")]
    public void Guard_refuses_other_profiles_appdata_and_unc_as_recursive_roots(string root)
    {
        var guard = new PathGuard(_sys.Files);
        Assert.NotNull(guard.RootRefusal(root, recursive: true, "*"));
    }

    // ── registry undo ──

    [Fact]
    public async Task Undo_keeps_values_others_added_under_a_key_Spruce_created()
    {
        const string wu = @"SOFTWARE\Policies\Microsoft\Windows\WindowsUpdate";
        _sys.Registry.CreateKey(RegHive.HKLM, @"SOFTWARE\Policies\Microsoft\Windows");
        var t = Tweak("wu.au", Risk.Safe, Reg(RegHive.HKLM, wu + @"\AU", "NoAutoRebootWithLoggedOnUsers", 1));
        var run = await _engine.ApplyAsync([new(t, true)]);

        // Later: Group Policy writes its own WSUS server under the key Spruce created.
        _sys.Registry.SetValue(RegHive.HKLM, wu, "WUServer", new RegValue(RegValueKind.String, "https://wsus"));

        var undo = await _engine.UndoRunAsync(run.RunId!);
        Assert.True(undo.Ok, string.Join("; ", undo.Failures.Select(f => f.Error)));
        Assert.Equal("https://wsus", (string)_sys.Registry.GetValue(RegHive.HKLM, wu, "WUServer")!.Data);
        Assert.Null(_sys.Registry.GetValue(RegHive.HKLM, wu + @"\AU", "NoAutoRebootWithLoggedOnUsers"));
        Assert.False(_sys.Registry.KeyExists(RegHive.HKLM, wu + @"\AU")); // the empty key Spruce made is gone
    }

    [Fact]
    public async Task Undo_of_an_untouched_created_key_still_restores_absence()
    {
        _sys.Registry.CreateKey(RegHive.HKLM, @"SOFTWARE\Policies\Microsoft\Windows");
        var t = Tweak("dc", Risk.Safe, Reg(RegHive.HKLM, @"SOFTWARE\Policies\Microsoft\Windows\DataCollection\Sub", "AllowTelemetry", 0));
        var before = _sys.Snapshot();
        var run = await _engine.ApplyAsync([new(t, true)]);
        var undo = await _engine.UndoRunAsync(run.RunId!);
        Assert.True(undo.Ok);
        Assert.Equal(before, _sys.Snapshot());
    }

    // ── turning off ──

    [Fact]
    public async Task Turning_off_a_Manual_tweak_never_makes_a_default_Manual_service_Automatic()
    {
        _sys.Services.Add("Fax", ServiceStartup.Manual);
        var t = Tweak("services.manual", Risk.Safe, new ServiceStep("Fax", ServiceStartup.Manual));
        await _engine.ApplyAsync([new(t, true)]);
        await _engine.ApplyAsync([new(t, false)]);
        Assert.Equal(ServiceStartup.Manual, _sys.Services.GetStartup("Fax"));
    }

    [Fact]
    public async Task Turning_off_restores_the_recorded_prior_over_the_catalog_off_value()
    {
        const string p = @"SYSTEM\CurrentControlSet\Control\DeviceGuard\Scenarios\HypervisorEnforcedCodeIntegrity";
        _sys.Registry.SetValue(RegHive.HKLM, p, "Enabled", new RegValue(RegValueKind.DWord, 2u)); // some other prior state
        var t = Tweak("core-isolation-off", Risk.Safe, Reg(RegHive.HKLM, p, "Enabled", 0, off: 1));
        await _engine.ApplyAsync([new(t, true)]);
        await _engine.ApplyAsync([new(t, false)]);
        Assert.Equal(2u, (uint)_sys.Registry.GetValue(RegHive.HKLM, p, "Enabled")!.Data);
    }

    [Fact]
    public async Task A_failed_service_step_still_counts_as_the_prior_for_turning_off()
    {
        _sys.Services.Add("DiagTrack", ServiceStartup.Automatic, running: true);
        var t = Tweak("telemetry", Risk.Safe, new ServiceStep("DiagTrack", ServiceStartup.Disabled, StopNow: true));
        _sys.Services.FailStop.Add("DiagTrack"); // startup changes, then stopping times out
        var on = await _engine.ApplyAsync([new(t, true)]);
        Assert.Equal(ChangeStatus.Failed, on.Changes[0].Status);
        Assert.Equal(ServiceStartup.Disabled, _sys.Services.GetStartup("DiagTrack"));

        _sys.Services.FailStop.Clear();
        await _engine.ApplyAsync([new(t, false)]);
        Assert.Equal(ServiceStartup.Automatic, _sys.Services.GetStartup("DiagTrack"));
    }

    // ── commands ──

    private static CommandStep Feature(string name) => new(@"%WINDIR%\System32\WindowsPowerShell\v1.0\powershell.exe",
        ["enable", name], ["disable", name], ["detect", name]);

    [Fact]
    public async Task A_command_whose_target_state_already_held_is_not_run_and_not_reversed_on_undo()
    {
        _sys.Processes.Handler = (_, args) => new ProcessResult(args[0] == "detect" ? 0 : 0, "", ""); // WSL already enabled
        var t = Tweak("features.wsl", Risk.Safe, Feature("WSL"));
        var run = await _engine.ApplyAsync([new(t, true)]);
        Assert.Equal(ChangeStatus.Applied, run.Changes[0].Status);
        Assert.DoesNotContain(_sys.Processes.CommandLines(), c => c.Contains(" enable ", StringComparison.Ordinal));

        var undo = await _engine.UndoRunAsync(run.RunId!);
        Assert.True(undo.Ok);
        Assert.DoesNotContain(_sys.Processes.CommandLines(), c => c.Contains(" disable ", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_command_with_no_recorded_outcome_is_not_reversed_blindly()
    {
        var t = Tweak("bitlocker", Risk.Safe, new CommandStep(@"C:\Windows\System32\x.exe", ["off"], ["on"]));
        var runId = _journal.BeginRun("crashed");
        _journal.AppendStep(runId, t.Id, t.Name, 0, true, new CommandState(@"C:\Windows\System32\x.exe", ["off"], ["on"], 60), "Run x off");
        // the app stopped before the result line was written

        var undo = await _engine.UndoRunAsync(runId);
        Assert.False(undo.Ok);
        Assert.DoesNotContain(_sys.Processes.CommandLines(), c => c.EndsWith(" on", StringComparison.Ordinal));
    }

    // ── restore points ──

    [Fact]
    public void Safe_runs_that_change_services_or_run_commands_need_a_restore_point()
    {
        Assert.True(TweakEngine.NeedsRestorePoint([new(Tweak("s", Risk.Safe, new ServiceStep("x", ServiceStartup.Disabled)), true)]));
        Assert.True(TweakEngine.NeedsRestorePoint([new(Tweak("c", Risk.Safe, new CommandStep("x.exe", ["a"], ["b"])), true)]));
        Assert.False(TweakEngine.NeedsRestorePoint([new(Tweak("r", Risk.Safe, Reg(RegHive.HKCU, @"Software\X", "Y", 1)), true)]));
    }

    // ── per-user journal ──

    [Fact]
    public async Task Another_users_HKCU_prior_is_never_used_to_turn_a_toggle_off()
    {
        const string adv = @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced";
        var t = Tweak("explorer.ext", Risk.Safe, Reg(RegHive.HKCU, adv, "HideFileExt", 0));
        _sys.Registry.SetValue(RegHive.HKCU, adv, "HideFileExt", new RegValue(RegValueKind.DWord, 1u));
        await _engine.ApplyAsync([new(t, true)], new ApplyOptions { OwnerSid = "S-1-5-21-A" });

        // User B (the same fake hive stands in for B's hive) never ran this tweak and turns it off.
        _sys.Registry.SetValue(RegHive.HKCU, adv, "HideFileExt", new RegValue(RegValueKind.DWord, 0u));
        await _engine.ApplyAsync([new(t, false)], new ApplyOptions { OwnerSid = "S-1-5-21-B" });
        Assert.Null(_sys.Registry.GetValue(RegHive.HKCU, adv, "HideFileExt")); // catalog default (delete), not A's "1"
        Assert.Equal("S-1-5-21-A", _journal.ListRuns().Last().OwnerSid);
    }

    [Fact]
    public async Task A_gated_change_fails_without_touching_anything()
    {
        var t = Tweak("x", Risk.Safe, Reg(RegHive.HKLM, @"SOFTWARE\X", "Y", 1));
        var before = _sys.Snapshot();
        var r = await _engine.ApplyAsync([new(t, true)], new ApplyOptions { Gate = _ => "Needs an administrator." });
        Assert.Equal(ChangeStatus.Failed, r.Changes[0].Status);
        Assert.Equal("Needs an administrator.", r.Changes[0].Failures[0].Error);
        Assert.Equal(before, _sys.Snapshot());
    }

    [Fact]
    public async Task Undoing_an_old_run_leaves_a_setting_changed_since_and_says_so()
    {
        const string adv = @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced";
        _sys.Registry.SetValue(RegHive.HKCU, adv, "HideFileExt", new RegValue(RegValueKind.DWord, 1u));
        _sys.Services.Add("Fax", ServiceStartup.Manual);
        var ext = Tweak("explorer.ext", Risk.Safe, Reg(RegHive.HKCU, adv, "HideFileExt", 0));
        var fax = Tweak("fax", Risk.Safe, new ServiceStep("Fax", ServiceStartup.Disabled));
        var run = await _engine.ApplyAsync([new(ext, true), new(fax, true)]);

        _sys.Registry.SetValue(RegHive.HKCU, adv, "HideFileExt", new RegValue(RegValueKind.DWord, 5u)); // the user changed it later
        var undo = await _engine.UndoRunAsync(run.RunId!);

        Assert.Equal(5u, (uint)_sys.Registry.GetValue(RegHive.HKCU, adv, "HideFileExt")!.Data);
        Assert.Contains(undo.Failures, f => f.TweakId == "explorer.ext" && f.Error.Contains("changed since", StringComparison.Ordinal));
        Assert.Equal(ServiceStartup.Manual, _sys.Services.GetStartup("Fax")); // untouched entries still undo
    }
}
