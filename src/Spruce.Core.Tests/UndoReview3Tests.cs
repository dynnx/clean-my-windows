using Spruce.Core.Abstractions;
using Spruce.Core.Catalog;
using Spruce.Core.Engine;
using Spruce.Core.Journal;
using Spruce.Core.Tests.Fakes;
using static Spruce.Core.Tests.TestCatalog;

namespace Spruce.Core.Tests;

/// <summary>Regression tests for the third 2026-12-07 safety review (undo lane, engine side).</summary>
public sealed class UndoReview3Tests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "spruce-tests", Guid.NewGuid().ToString("N"));
    private readonly FakeSystem _sys = new();
    private readonly UndoJournal _journal;
    private readonly TweakEngine _engine;

    private const string Ps = @"%WINDIR%\System32\WindowsPowerShell\v1.0\powershell.exe";
    private const string Copilot = @"SOFTWARE\Policies\Microsoft\Windows\WindowsCopilot";

    public UndoReview3Tests()
    {
        _journal = new UndoJournal(_dir, _sys.Clock);
        _engine = new TweakEngine(_sys.Access, _journal, _sys.Clock);
        _sys.RestorePoints.Last = _sys.Clock.Now;
    }

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }

    // ── 3: a failed command may have changed part of what it does ──

    [Fact]
    public async Task A_command_that_fails_part_way_is_not_taken_for_changed_nothing()
    {
        var t = Tweak("privacy.razer-autoinstall", Risk.Moderate, new CommandStep(Ps, ["make-folder-then-icacls"], ["remove"]));
        _sys.Processes.Handler = (_, a) => a[0] == "make-folder-then-icacls" ? new ProcessResult(1, "", "icacls failed") : new ProcessResult(0, "", "");

        var r = await _engine.ApplyAsync([new(t, true)]);

        Assert.Null(_journal.GetRun(r.RunId!)!.Entries.Single().Ok); // unknown, like a timeout
        Assert.Equal(ChangeStatus.PartiallyApplied, r.Changes[0].Status);
        var undo = await _engine.UndoRunAsync(r.RunId!);
        Assert.False(undo.Ok);                       // never "restored"
        Assert.Equal(0, undo.Restored);
        Assert.Contains("can't tell", undo.Failures.Single().Error);
    }

    [Fact]
    public async Task Exit_code_3_means_refused_before_changing_anything()
    {
        var t = Tweak("maintenance.reset-windows-update", Risk.Moderate, new CommandStep(Ps, ["repair"]));
        _sys.Processes.Handler = (_, _) => new ProcessResult(StepOps.RefusedExitCode, "Windows is installing updates.", "");

        var r = await _engine.ApplyAsync([new(t, true)]);

        Assert.False(_journal.GetRun(r.RunId!)!.Entries.Single().Ok);
        Assert.Equal(ChangeStatus.Failed, r.Changes[0].Status);
        Assert.Contains("installing updates", r.Changes[0].Failures.Single().Error);
        Assert.True((await _engine.UndoRunAsync(r.RunId!)).Ok); // nothing to reverse
    }

    // ── 4: undo leaves a setting another tweak that is still on also set ──

    [Fact]
    public async Task Undoing_one_run_leaves_a_value_another_tweak_still_holds()
    {
        var copilot = Tweak("privacy.copilot", Risk.Safe, Reg(RegHive.HKLM, Copilot, "TurnOffWindowsCopilot", 1));
        var windowsAi = Tweak("privacy.windows-ai", Risk.Moderate, Reg(RegHive.HKLM, Copilot, "TurnOffWindowsCopilot", 1));
        var first = await _engine.ApplyAsync([new(copilot, true)]);
        await _engine.ApplyAsync([new(windowsAi, true)]);

        var undo = await _engine.UndoRunAsync(first.RunId!);

        Assert.False(undo.Ok);
        Assert.Contains("privacy.windows-ai", undo.Failures.Single().Error);
        Assert.Equal(1u, (uint)_sys.Registry.GetValue(RegHive.HKLM, Copilot, "TurnOffWindowsCopilot")!.Data);

        // Once that tweak is off as well, the first run undoes normally.
        await _engine.ApplyAsync([new(windowsAi, false)]);
        _sys.Registry.SetValue(RegHive.HKLM, Copilot, "TurnOffWindowsCopilot", new RegValue(RegValueKind.DWord, 1u));
        Assert.True((await _engine.UndoRunAsync(first.RunId!)).Ok);
        Assert.Null(_sys.Registry.GetValue(RegHive.HKLM, Copilot, "TurnOffWindowsCopilot"));
    }

    [Fact]
    public async Task Undoing_a_run_that_set_both_tweaks_together_still_restores()
    {
        var copilot = Tweak("privacy.copilot", Risk.Safe, Reg(RegHive.HKLM, Copilot, "TurnOffWindowsCopilot", 1));
        var windowsAi = Tweak("privacy.windows-ai", Risk.Moderate, Reg(RegHive.HKLM, Copilot, "TurnOffWindowsCopilot", 1));
        var r = await _engine.ApplyAsync([new(copilot, true), new(windowsAi, true)]);

        var undo = await _engine.UndoRunAsync(r.RunId!);

        Assert.True(undo.Ok, string.Join("; ", undo.Failures.Select(f => f.Error)));
        Assert.Null(_sys.Registry.GetValue(RegHive.HKLM, Copilot, "TurnOffWindowsCopilot"));
    }

    // ── 7: OFF without a record never removes what the organisation set ──

    [Fact]
    public async Task Turning_off_a_policy_Spruce_never_set_leaves_it()
    {
        const string edu = @"SOFTWARE\Microsoft\PolicyManager\current\device\Education";
        var telemetry = Tweak("privacy.telemetry", Risk.Safe, Reg(RegHive.HKLM, @"SOFTWARE\Policies\Microsoft\Windows\DataCollection", "AllowTelemetry", 0, offDelete: true));
        var education = Tweak("start.education", Risk.Safe, Reg(RegHive.HKLM, edu, "IsEducationEnvironment", 1, offDelete: true));
        _sys.Registry.SetValue(RegHive.HKLM, @"SOFTWARE\Policies\Microsoft\Windows\DataCollection", "AllowTelemetry", new RegValue(RegValueKind.DWord, 0u)); // domain GPO
        _sys.Registry.SetValue(RegHive.HKLM, edu, "IsEducationEnvironment", new RegValue(RegValueKind.DWord, 1u));                                   // MDM profile

        var r = await _engine.ApplyAsync([new(telemetry, false), new(education, false)]);

        Assert.All(r.Changes, c => Assert.Equal(ChangeStatus.SetOutside, c.Status));
        Assert.Contains("organisation", r.Changes[0].Failures.Single().Error);
        Assert.True(r.Changes[0].Failures.Single().SetOutside);
        Assert.NotNull(_sys.Registry.GetValue(RegHive.HKLM, @"SOFTWARE\Policies\Microsoft\Windows\DataCollection", "AllowTelemetry"));
        Assert.NotNull(_sys.Registry.GetValue(RegHive.HKLM, edu, "IsEducationEnvironment"));
    }

    [Fact]
    public async Task Applying_over_a_managed_value_does_not_make_it_Spruces_to_remove()
    {
        const string dc = @"SOFTWARE\Policies\Microsoft\Windows\DataCollection";
        var telemetry = Tweak("privacy.telemetry", Risk.Safe, Reg(RegHive.HKLM, dc, "AllowTelemetry", 0, offDelete: true));
        _sys.Registry.SetValue(RegHive.HKLM, dc, "AllowTelemetry", new RegValue(RegValueKind.DWord, 0u)); // already set by GPO
        await _engine.ApplyAsync([new(telemetry, true)]);   // "applies" over it: nothing really changed

        var off = await _engine.ApplyAsync([new(telemetry, false)]);

        Assert.Equal(ChangeStatus.SetOutside, off.Changes[0].Status);
        Assert.NotNull(_sys.Registry.GetValue(RegHive.HKLM, dc, "AllowTelemetry"));
    }

    [Fact]
    public async Task A_policy_Spruce_set_is_still_turned_off()
    {
        const string dc = @"SOFTWARE\Policies\Microsoft\Windows\DataCollection";
        var telemetry = Tweak("privacy.telemetry", Risk.Safe, Reg(RegHive.HKLM, dc, "AllowTelemetry", 0, offDelete: true));
        await _engine.ApplyAsync([new(telemetry, true)]);
        var off = await _engine.ApplyAsync([new(telemetry, false)]);
        Assert.Equal(ChangeStatus.Applied, off.Changes[0].Status);
        Assert.Null(_sys.Registry.GetValue(RegHive.HKLM, dc, "AllowTelemetry"));
    }

    [Fact]
    public async Task Turning_off_without_a_record_keeps_a_key_others_added_settings_to()
    {
        const string clsid = @"Software\Classes\CLSID\{86ca1aa0-34aa-4e8b-a509-50c905bae2a2}\InprocServer32";
        var classic = Tweak("context.classic-menu", Risk.Safe, new RegistryKeyStep(RegHive.HKCU, clsid, Present: true, DefaultValue: ""));
        _sys.Registry.CreateKey(RegHive.HKCU, clsid);
        _sys.Registry.SetValue(RegHive.HKCU, clsid, "", new RegValue(RegValueKind.String, ""));
        _sys.Registry.SetValue(RegHive.HKCU, clsid, "ThreadingModel", new RegValue(RegValueKind.String, "Both")); // someone else's

        var off = await _engine.ApplyAsync([new(classic, false)]);

        Assert.Equal(ChangeStatus.Failed, off.Changes[0].Status);
        Assert.True(_sys.Registry.KeyExists(RegHive.HKCU, clsid));
    }

    // ── privilege 1: the journal trust hook ──

    [Fact]
    public async Task Entries_the_trust_check_refuses_are_not_undone_or_used()
    {
        const string adv = @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced";
        var t = Tweak("explorer.ext", Risk.Safe, Reg(RegHive.HKCU, adv, "HideFileExt", 0, off: 1));
        _sys.Registry.SetValue(RegHive.HKCU, adv, "HideFileExt", new RegValue(RegValueKind.DWord, 5u));
        var r = await _engine.ApplyAsync([new(t, true)]);

        var refusing = new UndoJournal(_dir, _sys.Clock) { EntryRefusal = _ => "no" };
        Assert.Null(refusing.FindPriorForTurningOff("explorer.ext", 0, _ => false));
        var undo = await new TweakEngine(_sys.Access, refusing, _sys.Clock).UndoRunAsync(r.RunId!);
        Assert.Equal("no", undo.Failures.Single().Error);
        Assert.Equal(0u, (uint)_sys.Registry.GetValue(RegHive.HKCU, adv, "HideFileExt")!.Data);

        // The catalogue check itself: same tweak, same step, same target; HKCU only for the client.
        var entry = _journal.GetRun(r.RunId!)!.Entries.Single();
        Assert.Null(JournalTrust.Refusal(entry, t, perUserOnly: true));
        Assert.Equal(JournalTrust.Mismatch, JournalTrust.Refusal(entry, null, perUserOnly: true));
        Assert.Equal(JournalTrust.Mismatch, JournalTrust.Refusal(entry with { Prior = ((RegistryValueState)entry.Prior) with { Hive = RegHive.HKLM } }, t, false));
        var hklm = Tweak("x", Risk.Safe, Reg(RegHive.HKLM, adv, "HideFileExt", 0));
        var hklmEntry = entry with { TweakId = "x", Prior = ((RegistryValueState)entry.Prior) with { Hive = RegHive.HKLM }, After = null };
        Assert.Null(JournalTrust.Refusal(hklmEntry, hklm, perUserOnly: false));
        Assert.Equal(JournalTrust.Mismatch, JournalTrust.Refusal(hklmEntry, hklm, perUserOnly: true));
    }

    [Fact]
    public void Command_entries_must_name_the_catalogue_program_and_arguments()
    {
        var step = new CommandStep(Ps, ["on"], ["off"]);
        var t = Tweak("c", Risk.Safe, step);
        JournalEntry E(CommandState s) => new(1, "c", "c", 0, true, s, "", DateTimeOffset.UnixEpoch, true, null, null, false, null, null);
        Assert.Null(JournalTrust.Refusal(E(new CommandState(Ps, ["on"], ["off"], step.TimeoutSeconds)), t, true));
        Assert.Null(JournalTrust.Refusal(E(new CommandState(Ps, ["off"], ["on"], step.TimeoutSeconds)), t, true)); // an OFF record
        Assert.NotNull(JournalTrust.Refusal(E(new CommandState(@"C:\evil.exe", ["on"], ["off"], step.TimeoutSeconds)), t, true));
        Assert.NotNull(JournalTrust.Refusal(E(new CommandState(Ps, ["on"], ["-Command", "evil"], step.TimeoutSeconds)), t, true));
    }

    [Theory]
    [InlineData(@"SOFTWARE\Policies\Microsoft\Windows\DataCollection", true)]
    [InlineData(@"Software\Microsoft\Windows\CurrentVersion\Policies\Explorer", true)]
    [InlineData(@"SOFTWARE\Microsoft\PolicyManager\current\device\Education", true)]
    [InlineData(@"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", false)]
    public void Managed_paths(string path, bool managed) => Assert.Equal(managed, StepOps.IsManagedPath(path));

    // ── 10: stopping a service never takes its dependents down unrecorded ──

    [Fact]
    public async Task A_service_others_depend_on_is_not_stopped_now()
    {
        _sys.Services.Add("WSearch", ServiceStartup.AutomaticDelayed, running: true);
        _sys.Services.WithRunningDependents.Add("WSearch");
        var t = Tweak("services.search-off", Risk.Moderate, new ServiceStep("WSearch", ServiceStartup.Disabled, StopNow: true));

        var r = await _engine.ApplyAsync([new(t, true)]);

        Assert.Equal(ChangeStatus.Applied, r.Changes[0].Status);
        Assert.Equal(ServiceStartup.Disabled, _sys.Services.GetStartup("WSearch")); // takes effect at the restart
        Assert.True(_sys.Services.IsRunning("WSearch"));
    }
}
