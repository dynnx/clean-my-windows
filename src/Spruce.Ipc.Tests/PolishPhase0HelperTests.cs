using System.Text;
using System.Text.Json;
using Spruce.Core.Abstractions;
using Spruce.Core.Catalog;
using Spruce.Core.Cleanup;
using Spruce.Core.Journal;
using Spruce.Helper;

namespace Spruce.Ipc.Tests;

/// <summary>docs/POLISH_PLAN.md phase 0, items 0.3 to 0.9, on the helper and wire side (HelperPolicy and HoldPurge are
/// compiled in from Spruce.Helper).</summary>
public sealed class PolishPhase0HelperTests : IDisposable
{
    private const string Alice = "S-1-5-21-1000-1000-1000-1001";
    private const string Bob = "S-1-5-21-1000-1000-1000-1002";

    private static readonly ClientIdentity Standard = new(1, null, "PC\\bob", Bob);
    private static readonly ClientIdentity UnelevatedAdmin = new(2, null, "PC\\alice", Alice, IsAdmin: true);
    private static readonly ClientIdentity ElevatedAdmin = new(3, null, "PC\\alice", Alice, IsAdmin: true, IsElevated: true);

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "spruce-ipc-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }

    // ── 0.3: expired holds go at start and daily, not only at the next clean ──

    [Fact]
    public void Purge_removes_holds_past_their_week_and_keeps_newer_ones()
    {
        var holding = Path.Combine(_dir, "holding");
        Directory.CreateDirectory(Path.Combine(holding, "old", "C", "Windows", "Temp"));
        File.WriteAllText(Path.Combine(holding, "old", "C", "Windows", "Temp", "x.tmp"), "x");
        var clock = new PurgeClock(Path.Combine(_dir, "purge-clock.json"));
        var now = DateTimeOffset.UtcNow;
        Assert.Equal(0, HoldPurge.PurgeExpired(holding, now, clock));           // first pass: still inside the week
        Assert.True(Directory.Exists(Path.Combine(holding, "old")));

        Directory.CreateDirectory(Path.Combine(holding, "new"));
        // Eight days later (and the clock state from a day ago, so no jump is seen): only folders made before the
        // cutoff go. "new" was made now too, so purge with a one-hour hold and a creation time set back for "old".
        Directory.SetCreationTimeUtc(Path.Combine(holding, "old"), now.UtcDateTime.AddDays(-8));
        Assert.Equal(1, HoldPurge.PurgeExpired(holding, now.AddMinutes(1), clock));
        Assert.False(Directory.Exists(Path.Combine(holding, "old")));
        Assert.True(Directory.Exists(Path.Combine(holding, "new")));
    }

    [Fact]
    public void Purge_holds_back_after_the_clock_jumps_forward()
    {
        var holding = Path.Combine(_dir, "holding");
        Directory.CreateDirectory(Path.Combine(holding, "run"));
        var clock = new PurgeClock(Path.Combine(_dir, "purge-clock.json"));
        var now = DateTimeOffset.UtcNow;
        HoldPurge.PurgeExpired(holding, now, clock);

        Assert.Equal(0, HoldPurge.PurgeExpired(holding, now.AddDays(60), clock)); // a 60-day jump: kept for now
        Assert.True(Directory.Exists(Path.Combine(holding, "run")));
    }

    [Fact]
    public void Purge_of_a_missing_holding_folder_is_a_no_op()
    {
        Assert.Equal(0, HoldPurge.PurgeExpired(Path.Combine(_dir, "nope"), DateTimeOffset.UtcNow, new PurgeClock(Path.Combine(_dir, "c.json"))));
    }

    [Fact]
    public void Clean_result_carries_held_bytes_and_when_they_free()
    {
        var expires = new DateTimeOffset(2026, 12, 14, 10, 0, 0, TimeSpan.Zero);
        var msg = new ResultMessage(new CleanResult(4_000, 10, 0, [], "run-1", HeldBytes: 6_000, HoldExpiresUtc: expires)) { Id = 8 };
        var json = Encoding.UTF8.GetString(IpcSerializer.Serialize(msg));
        Assert.Contains("\"heldBytes\":6000", json);
        Assert.Contains("\"holdExpiresUtc\":\"2026-12-14T10:00:00+00:00\"", json);

        var back = (CleanResult)((ResultMessage)IpcSerializer.Deserialize(Encoding.UTF8.GetBytes(json))).Result;
        Assert.Equal(6_000, back.HeldBytes);
        Assert.Equal(expires, back.HoldExpiresUtc);

        // An older helper's reply has neither field.
        var old = (CleanResult)((ResultMessage)IpcSerializer.Deserialize(
            """{"op":"result","id":8,"result":{"kind":"clean","freedBytes":10,"filesRemoved":1,"filesSkipped":0,"failedItemIds":[]}}"""u8)).Result;
        Assert.Equal(0, old.HeldBytes);
        Assert.Null(old.HoldExpiresUtc);
    }

    // ── 0.6: elevation for every change beyond the caller's own settings ──

    private static TweakDefinition T(string id, Risk risk, bool needsAdmin, params TweakStep[] steps) => new()
    {
        Id = id, Module = Module.Tweaks, Group = "G", Name = id, Description = "d", Risk = risk, Kind = TweakKind.Toggle,
        NeedsAdmin = needsAdmin, Warning = risk == Risk.Expert ? "w" : null, Steps = steps,
    };

    private static RegistryStep Reg(RegHive hive, string path) =>
        new(hive, path, "V", Spruce.Core.Abstractions.RegValueKind.DWord, JsonDocument.Parse("1").RootElement.Clone(), null, true);

    [Fact]
    public void Machine_wide_changes_need_an_elevated_administrator_on_and_off()
    {
        // The plan's examples: pausing updates and Defender samples are Moderate machine-wide policies.
        var pauseUpdates = T("updates.pause", Risk.Moderate, true, Reg(RegHive.HKLM, @"SOFTWARE\Policies\Microsoft\Windows\WindowsUpdate\AU"));
        var service = T("svc.x", Risk.Safe, true, new ServiceStep("DiagTrack", ServiceStartup.Disabled));

        foreach (var on in new[] { true, false })
        {
            Assert.Equal(HelperPolicy.NeedsElevationMachine, HelperPolicy.Refusal(pauseUpdates, on, UnelevatedAdmin));
            Assert.Equal(HelperPolicy.NeedsElevationMachine, HelperPolicy.Refusal(service, on, UnelevatedAdmin));
            Assert.Equal(HelperPolicy.NeedsAdmin, HelperPolicy.Refusal(pauseUpdates, on, Standard));
            Assert.Null(HelperPolicy.Refusal(pauseUpdates, on, ElevatedAdmin));
            Assert.Null(HelperPolicy.Refusal(service, on, ElevatedAdmin));
        }
    }

    [Fact]
    public void Own_account_changes_need_no_uac_prompt()
    {
        var own = @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced";
        var safe = T("explorer.ext", Risk.Safe, false, Reg(RegHive.HKCU, own));
        var moderate = T("explorer.thing", Risk.Moderate, false, Reg(RegHive.HKCU, own));

        Assert.Null(HelperPolicy.Refusal(safe, true, Standard));
        Assert.Null(HelperPolicy.Refusal(safe, true, UnelevatedAdmin));
        Assert.Null(HelperPolicy.Refusal(moderate, true, UnelevatedAdmin));
        Assert.Equal(HelperPolicy.NeedsAdmin, HelperPolicy.Refusal(moderate, true, Standard)); // unchanged: standard users only Safe
        // Expert ON still needs an elevated client even when it only touches the caller's hive.
        var expert = T("x.expert", Risk.Expert, false, Reg(RegHive.HKCU, own));
        Assert.Equal(HelperPolicy.NeedsElevation, HelperPolicy.Refusal(expert, true, UnelevatedAdmin));
    }

    [Fact]
    public void Junk_deleted_outright_needs_an_elevated_administrator()
    {
        JunkRule Rule(string id, bool? hold) => new()
        {
            Id = id, Name = id, Group = "G", Description = "d", Risk = Risk.Safe, NeedsAdmin = true, Hold = hold,
        };
        var windowsTemp = Rule("junk.windows-temp", true);           // held: can be put back
        var updateDownloads = Rule("junk.windows-update-downloads", false); // deleted at once

        Assert.Null(HelperPolicy.JunkCleanRefusal([windowsTemp], UnelevatedAdmin));
        Assert.Equal(HelperPolicy.NeedsElevationMachine, HelperPolicy.JunkCleanRefusal([windowsTemp, updateDownloads], UnelevatedAdmin));
        Assert.Null(HelperPolicy.JunkCleanRefusal([updateDownloads], ElevatedAdmin));
        Assert.Equal(HelperPolicy.NeedsAdmin, HelperPolicy.JunkCleanRefusal([windowsTemp], Standard));
    }

    [Theory]
    [InlineData("maint.reset-network", true)]
    [InlineData("maint.sfc", true)]
    [InlineData("maint.dism-restore-health", true)]
    [InlineData("maint.component-cleanup", true)]
    [InlineData("maint.optimize-drives", true)]
    [InlineData("maint.check-disk-on-restart", true)]
    [InlineData("maint.some-future-job", true)]
    [InlineData("maint.flush-dns", false)]
    [InlineData("maint.restart-audio", false)]
    public void Maintenance_that_changes_machine_state_needs_elevation(string id, bool elevated)
    {
        Assert.Equal(elevated, HelperPolicy.MaintenanceNeedsElevation(id));
        Assert.Equal(elevated ? HelperPolicy.NeedsElevationMachine : null,
            HelperPolicy.MaintenanceRefusal(HelperPolicy.MaintenanceNeedsElevation(id), UnelevatedAdmin));
    }

    private static JournalEntry Entry(StepState prior, bool undone = false) =>
        new(1, "t", "T", 0, true, prior, "d", DateTimeOffset.UnixEpoch, true, null, null, undone, null, null);

    [Fact]
    public void Undo_of_machine_wide_or_other_accounts_runs_needs_an_elevated_administrator()
    {
        var ownHkcu = Entry(new RegistryValueState(RegHive.HKCU, @"Software\X", "V", null, null));
        var hkcuPolicy = Entry(new RegistryValueState(RegHive.HKCU, @"Software\Policies\X", "V", null, null));
        var hklm = Entry(new RegistryValueState(RegHive.HKLM, @"SOFTWARE\X", "V", null, null));
        var service = Entry(new ServiceState("DiagTrack", ServiceStartup.Automatic, true));

        Assert.Null(HelperPolicy.UndoRefusal([ownHkcu], Bob, Standard));
        Assert.Null(HelperPolicy.UndoRefusal([ownHkcu], Alice, UnelevatedAdmin));
        Assert.Equal(HelperPolicy.NeedsElevationChange, HelperPolicy.UndoRefusal([ownHkcu], Bob, UnelevatedAdmin)); // someone else's hive
        Assert.Equal(HelperPolicy.NeedsElevationChange, HelperPolicy.UndoRefusal([ownHkcu, hklm], Alice, UnelevatedAdmin));
        Assert.Equal(HelperPolicy.NeedsElevationChange, HelperPolicy.UndoRefusal([service], Alice, UnelevatedAdmin));
        Assert.Equal(HelperPolicy.NeedsElevationChange, HelperPolicy.UndoRefusal([hkcuPolicy], Alice, UnelevatedAdmin));
        Assert.Equal(HelperPolicy.NeedsAdmin, HelperPolicy.UndoRefusal([hkcuPolicy], Bob, Standard));
        Assert.Null(HelperPolicy.UndoRefusal([ownHkcu, hklm, service], Bob, ElevatedAdmin));
        // Entries already undone don't count.
        Assert.Null(HelperPolicy.UndoRefusal([ownHkcu, Entry(hklm.Prior, undone: true)], Alice, UnelevatedAdmin));
        // A run with no recorded owner is never "own".
        Assert.Equal(HelperPolicy.NeedsElevationChange, HelperPolicy.UndoRefusal([ownHkcu], null, UnelevatedAdmin));
    }

    // ── 0.7: threat removal and threat paths ──

    [Fact]
    public void Removing_threats_is_for_elevated_administrators()
    {
        Assert.Equal(OpAccess.ElevatedAdminOnly, OpInfo.Access(new RemoveThreatsRequest()));
        Assert.Equal(OpAccess.AnyCaller, OpInfo.Access(new DefenderScanRequest(DefenderScanType.Quick)));
    }

    [Fact]
    public void Non_administrators_see_only_their_own_threat_paths()
    {
        var resources = new List<string>
        {
            @"file:_C:\Users\bob\Downloads\eicar.com",
            @"containerfile:_C:\Users\bob\Downloads\x.zip->(Zip)eicar.com",
            @"file:_C:\Users\alice\Desktop\secret-plan.exe",
            @"file:_C:\Users\bobby\x.exe",
            @"file:_C:\Windows\Temp\dropper.exe",
            @"file:_C:\Users\bob\..\alice\x.exe",
            @"file:_\\?\C:\Users\bob\AppData\Local\Temp\y.exe",
            @"regkey:_HKCU@" + Bob + @"\Software\Microsoft\Windows\CurrentVersion\Run\\evil",
            @"regkey:_HKCU@" + Alice + @"\Software\Microsoft\Windows\CurrentVersion\Run\\evil",
            @"regkey:_HKCU@" + Bob + @"0\Software\x",
            "process:_pid:1234,ProcessStart:1",
        };

        var visible = HelperPolicy.VisibleThreatResources(resources, @"C:\Users\bob", Bob);

        Assert.Equal(
        [
            @"file:_C:\Users\bob\Downloads\eicar.com",
            @"containerfile:_C:\Users\bob\Downloads\x.zip->(Zip)eicar.com",
            @"file:_\\?\C:\Users\bob\AppData\Local\Temp\y.exe",
            @"regkey:_HKCU@" + Bob + @"\Software\Microsoft\Windows\CurrentVersion\Run\\evil",
        ], visible);
        Assert.Empty(HelperPolicy.VisibleThreatResources(resources, null, null)); // unknown profile: no paths at all
        Assert.DoesNotContain(HelperPolicy.VisibleThreatResources(resources, @"C:\", Bob), r => r.StartsWith("file:", StringComparison.Ordinal));
    }

    // ── 0.8 / 0.9: wire fields ──

    [Fact]
    public void Run_list_flags_interrupted_runs_and_outcomes_carry_a_code()
    {
        var runs = new ResultMessage(new RunListResult([new RunSummary("r1", DateTimeOffset.UnixEpoch, "Tweaks", 2, false, Interrupted: true)])) { Id = 6 };
        var json = Encoding.UTF8.GetString(IpcSerializer.Serialize(runs));
        Assert.Contains("\"interrupted\":true", json);
        Assert.True(((RunListResult)((ResultMessage)IpcSerializer.Deserialize(Encoding.UTF8.GetBytes(json))).Result).Runs[0].Interrupted);

        var outcome = new ResultMessage(new RunResult("r1", [new TweakOutcome("power.hibernate-off", false, "Set outside", TweakOutcomeCode.SetOutside)],
            RestartKind.None, false)) { Id = 3 };
        json = Encoding.UTF8.GetString(IpcSerializer.Serialize(outcome));
        Assert.Contains("\"code\":\"setOutside\"", json);
        var back = (RunResult)((ResultMessage)IpcSerializer.Deserialize(Encoding.UTF8.GetBytes(json))).Result;
        Assert.Equal(TweakOutcomeCode.SetOutside, back.Outcomes[0].Code);

        var undo = new ResultMessage(new UndoResult("r1", 0, 0, [new TweakOutcome("t", false, "x", TweakOutcomeCode.NotRestoredUnfinished)])) { Id = 4 };
        json = Encoding.UTF8.GetString(IpcSerializer.Serialize(undo));
        Assert.Contains("\"code\":\"notRestoredUnfinished\"", json);

        // Older helpers send neither.
        var old = (RunListResult)((ResultMessage)IpcSerializer.Deserialize(
            """{"op":"result","id":6,"result":{"kind":"runList","runs":[{"runId":"r","startedUtc":"2026-12-07T00:00:00+00:00","kind":"Tweaks","itemCount":1,"undone":false}]}}"""u8)).Result;
        Assert.False(old.Runs[0].Interrupted);
    }
}
