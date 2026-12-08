using Spruce.Core.Abstractions;
using Spruce.Core.Catalog;
using Spruce.Core.Cleanup;
using Spruce.Core.Engine;
using Spruce.Core.Journal;
using Spruce.Core.Tests.Fakes;
using static Spruce.Core.Tests.TestCatalog;

namespace Spruce.Core.Tests;

/// <summary>Regression tests for the second 2026-12-07 safety review (undo correctness). Each failed before its fix.</summary>
public sealed class UndoSafetyReview2Tests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "spruce-tests", Guid.NewGuid().ToString("N"));
    private readonly FakeSystem _sys = new();
    private readonly UndoJournal _journal;
    private readonly TweakEngine _engine;

    private const string Ps = @"%WINDIR%\System32\WindowsPowerShell\v1.0\powershell.exe";
    private const string Tcpip6 = @"SYSTEM\CurrentControlSet\Services\Tcpip6\Parameters";

    public UndoSafetyReview2Tests()
    {
        _journal = new UndoJournal(_dir, _sys.Clock);
        _engine = new TweakEngine(_sys.Access, _journal, _sys.Clock);
        _sys.RestorePoints.Last = _sys.Clock.Now; // a fresh restore point exists
    }

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }

    private static TweakDefinition Feature(string id, params string[] names) => Tweak(id, Risk.Moderate,
        names.Select(n => (TweakStep)new CommandStep(Ps, ["enable", n], ["disable", n], DetectArgs: ["detect", n], TimeoutSeconds: 1800)).ToArray())
        with { Restart = RestartNeed.Reboot };

    private static bool Ran(FakeSystem sys, string verb, string name) =>
        sys.Processes.Calls.Any(c => c.Args.Count == 2 && c.Args[0] == verb && c.Args[1] == name);

    // ── finding 2: stop / timeout is "interrupted", not "failed, nothing to reverse" ──

    [Fact]
    public async Task A_command_that_times_out_is_journaled_as_interrupted_and_undo_does_not_call_it_restored()
    {
        var t = Feature("features.hyper-v", "Hyper-V");
        _sys.Processes.Handler = (_, a) => a[0] switch
        {
            "detect" => new ProcessResult(1, "", ""),                        // off now
            "enable" => new ProcessResult(-1, "", "[spruce] timed out", TimedOut: true),
            _ => new ProcessResult(0, "", ""),
        };

        var r = await _engine.ApplyAsync([new(t, true)]);

        var entry = _journal.GetRun(r.RunId!)!.Entries.Single();
        Assert.Null(entry.Ok); // unknown, not false
        Assert.Equal(ChangeStatus.PartiallyApplied, r.Changes[0].Status);
        Assert.Equal([RestartNeed.Reboot], r.RestartNeeds);

        var undo = await _engine.UndoRunAsync(r.RunId!);
        Assert.False(undo.Ok);
        Assert.Equal(0, undo.Restored);
        Assert.False(_journal.GetRun(r.RunId!)!.FullyUndone);
    }

    [Fact]
    public async Task Stop_never_kills_a_running_command_and_a_change_stopped_part_way_keeps_its_restart()
    {
        using var cts = new CancellationTokenSource();
        var t = Feature("features.wsl", "VirtualMachinePlatform", "Microsoft-Windows-Subsystem-Linux");
        _sys.Processes.Handler = (_, a) =>
        {
            if (a[0] == "enable") cts.Cancel(); // the user presses Stop while DISM runs
            return a[0] == "detect" ? new ProcessResult(1, "", "") : new ProcessResult(0, "", "");
        };

        var r = await _engine.ApplyAsync([new(t, true)], ct: cts.Token);

        // The first program ran to the end (FakeProcessRunner throws if handed a cancelled token), the second never started.
        Assert.True(Ran(_sys, "enable", "VirtualMachinePlatform"));
        Assert.False(Ran(_sys, "enable", "Microsoft-Windows-Subsystem-Linux"));
        Assert.Equal(RunOutcome.Cancelled, r.Outcome);
        Assert.Equal(ChangeStatus.PartiallyApplied, r.Changes[0].Status);
        Assert.Equal([RestartNeed.Reboot], r.RestartNeeds);
        Assert.True(_journal.GetRun(r.RunId!)!.Entries.Single().Ok); // finished and recorded as such: undo can reverse it
    }

    // ── finding 3: OFF never reverses a command step Spruce found already done ──

    [Fact]
    public async Task Turning_off_skips_a_bundled_feature_that_was_already_on_when_spruce_turned_the_tweak_on()
    {
        var t = Feature("features.dotnet", "NetFx3", "NetFx4-AdvSrvs");
        var enabled = new HashSet<string> { "NetFx4-AdvSrvs" }; // Windows' default
        _sys.Processes.Handler = (_, a) =>
        {
            switch (a[0])
            {
                case "detect": return new ProcessResult(enabled.Contains(a[1]) ? 0 : 1, "", "");
                case "enable": enabled.Add(a[1]); break;
                case "disable": enabled.Remove(a[1]); break;
            }
            return new ProcessResult(0, "", "");
        };

        await _engine.ApplyAsync([new(t, true)]);
        Assert.Equal(TweakState.On, await _engine.DetectAsync(t));

        var off = await _engine.ApplyAsync([new(t, false)]);

        Assert.Equal(RunOutcome.Completed, off.Outcome);
        Assert.DoesNotContain("NetFx3", enabled);
        Assert.Contains("NetFx4-AdvSrvs", enabled); // Spruce never enabled it, so it never disables it
        Assert.False(Ran(_sys, "disable", "NetFx4-AdvSrvs"));
    }

    // ── finding 4: a failed detect is "can't tell", never "already off" ──

    [Fact]
    public async Task A_detect_that_fails_does_not_count_as_already_off()
    {
        var t = Feature("features.sandbox", "Containers-DisposableClientVM");
        _sys.Processes.Handler = (_, a) => a[0] == "detect" ? new ProcessResult(-1, "", "DISM is busy") : new ProcessResult(0, "", "");

        Assert.Equal(TweakState.Unknown, await _engine.DetectAsync(t));
        _sys.RestorePoints.Last = _sys.Clock.Now;
        await _engine.ApplyAsync([new(t, true)]); // Clean My Windows enabled it (turning off needs that record: polish plan 0.9)
        var off = await _engine.ApplyAsync([new(t, false)]);

        Assert.True(Ran(_sys, "disable", "Containers-DisposableClientVM"));
        Assert.False(_journal.GetRun(off.RunId!)!.Entries.Single().Prior is CommandState { AlreadyDone: true });

        _sys.Processes.Calls.Clear();
        _sys.Processes.Handler = (_, a) => a[0] == "detect" ? new ProcessResult(1, "", "", TimedOut: true) : new ProcessResult(0, "", "");
        Assert.Equal(TweakState.Unknown, await _engine.DetectAsync(t));
        await _engine.ApplyAsync([new(t, true)]);
        await _engine.ApplyAsync([new(t, false)]);
        Assert.True(Ran(_sys, "disable", "Containers-DisposableClientVM"));
    }

    // ── finding 9: OFF only takes back what is still this tweak's ──

    [Fact]
    public async Task Turning_one_toggle_off_does_not_undo_another_toggle_that_wrote_the_same_value()
    {
        var ipv6Off = Tweak("network.ipv6-off", Risk.Expert, Reg(RegHive.HKLM, Tcpip6, "DisabledComponents", 255));
        var preferV4 = Tweak("network.prefer-ipv4", Risk.Moderate, Reg(RegHive.HKLM, Tcpip6, "DisabledComponents", 32));
        _sys.Registry.CreateKey(RegHive.HKLM, Tcpip6);

        await _engine.ApplyAsync([new(ipv6Off, true)], new ApplyOptions { ExpertMode = true });
        await _engine.ApplyAsync([new(preferV4, true)]);
        await _engine.ApplyAsync([new(ipv6Off, false)]);

        Assert.Equal(32u, (uint)_sys.Registry.GetValue(RegHive.HKLM, Tcpip6, "DisabledComponents")!.Data);
        Assert.Equal(TweakState.On, _engine.Detect(preferV4));
    }

    [Fact]
    public async Task Turning_off_the_newer_of_two_overlapping_toggles_puts_the_older_ones_value_back()
    {
        var ipv6Off = Tweak("network.ipv6-off", Risk.Expert, Reg(RegHive.HKLM, Tcpip6, "DisabledComponents", 255));
        var preferV4 = Tweak("network.prefer-ipv4", Risk.Moderate, Reg(RegHive.HKLM, Tcpip6, "DisabledComponents", 32));
        _sys.Registry.CreateKey(RegHive.HKLM, Tcpip6);

        await _engine.ApplyAsync([new(preferV4, true)]);
        await _engine.ApplyAsync([new(ipv6Off, true)], new ApplyOptions { ExpertMode = true });
        await _engine.ApplyAsync([new(ipv6Off, false)]);

        Assert.Equal(32u, (uint)_sys.Registry.GetValue(RegHive.HKLM, Tcpip6, "DisabledComponents")!.Data);
    }

    [Fact]
    public async Task Turning_off_one_toggle_leaves_a_value_another_toggle_that_is_still_on_also_set()
    {
        const string pol = @"SOFTWARE\Policies\Microsoft\Windows\WindowsCopilot";
        var copilot = Tweak("privacy.copilot", Risk.Safe, Reg(RegHive.HKLM, pol, "TurnOffWindowsCopilot", 1));
        var windowsAi = Tweak("privacy.windows-ai", Risk.Moderate, Reg(RegHive.HKLM, pol, "TurnOffWindowsCopilot", 1));

        await _engine.ApplyAsync([new(copilot, true)]);
        await _engine.ApplyAsync([new(windowsAi, true)]);
        await _engine.ApplyAsync([new(copilot, false)]);
        Assert.Equal(1u, (uint)_sys.Registry.GetValue(RegHive.HKLM, pol, "TurnOffWindowsCopilot")!.Data); // windows-ai still on

        var lastOff = await _engine.ApplyAsync([new(windowsAi, false)]);
        Assert.Null(_sys.Registry.GetValue(RegHive.HKLM, pol, "TurnOffWindowsCopilot")); // nobody holds it now

        // Undoing the OFF that left the value alone changes nothing and reports nothing.
        _sys.Registry.SetValue(RegHive.HKLM, pol, "TurnOffWindowsCopilot", new RegValue(RegValueKind.DWord, 0u));
        var copilotOffRun = _journal.ListRuns()[1].RunId;
        var undo = await _engine.UndoRunAsync(copilotOffRun);
        Assert.True(undo.Ok, string.Join("; ", undo.Failures.Select(f => f.Error)));
        Assert.Equal(0u, (uint)_sys.Registry.GetValue(RegHive.HKLM, pol, "TurnOffWindowsCopilot")!.Data);
        Assert.NotNull(lastOff.RunId);
    }

    // ── finding 10: run order follows Seq, not the clock ──

    [Fact]
    public async Task Turning_off_after_the_clock_went_back_uses_the_newest_run_not_the_latest_timestamp()
    {
        const string adv = @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced";
        var t = Tweak("explorer.ext", Risk.Safe, Reg(RegHive.HKCU, adv, "HideFileExt", 0));
        _sys.Registry.SetValue(RegHive.HKCU, adv, "HideFileExt", new RegValue(RegValueKind.DWord, 1u));

        await _engine.ApplyAsync([new(t, true)]);   // prior 1
        await _engine.ApplyAsync([new(t, false)]);  // back to 1
        _sys.Clock.Advance(TimeSpan.FromDays(-30)); // the CMOS battery died
        _sys.Registry.SetValue(RegHive.HKCU, adv, "HideFileExt", new RegValue(RegValueKind.DWord, 2u)); // the user's own value now
        await _engine.ApplyAsync([new(t, true)]);   // prior 2, but timestamped before the runs above
        await _engine.ApplyAsync([new(t, false)]);

        Assert.Equal(2u, (uint)_sys.Registry.GetValue(RegHive.HKCU, adv, "HideFileExt")!.Data);
        Assert.Equal(4, _journal.ListRuns().Count);
        Assert.Equal(4, _journal.ListRuns()[0].Seq);
    }

    // ── finding 13: odd registry types are never journaled (they'd come back as REG_BINARY) ──

    [Fact]
    public async Task Deleting_a_key_that_holds_a_value_spruce_cannot_record_is_refused()
    {
        const string key = @"Software\Microsoft\Windows\CurrentVersion\Explorer\Desktop\NameSpace\{f874310e-b6b7-47dc-bc84-b9e6b38f5903}";
        _sys.Registry.SetValue(RegHive.HKCU, key, "", new RegValue(RegValueKind.String, "Home"));
        _sys.Registry.SetValue(RegHive.HKCU, key, "Link", new RegValue(RegValueKind.Other, new byte[] { 1, 2 }));
        var t = Tweak("explorer.remove-home", Risk.Safe, new RegistryKeyStep(RegHive.HKCU, key, false));

        var r = await _engine.ApplyAsync([new(t, true)]);

        Assert.Equal(ChangeStatus.Failed, r.Changes[0].Status);
        Assert.Contains("can't record", r.Changes[0].Failures[0].Error);
        Assert.True(_sys.Registry.KeyExists(RegHive.HKCU, key));
        Assert.Equal(RegValueKind.Other, _sys.Registry.GetValue(RegHive.HKCU, key, "Link")!.Kind);
    }

    // ── finding 15: the gate runs before the restore point ──

    [Fact]
    public async Task A_change_the_gate_refuses_does_not_create_a_restore_point()
    {
        _sys.RestorePoints.Last = null;
        var t = Tweak("privacy.location", Risk.Moderate, Reg(RegHive.HKLM, @"SOFTWARE\Policies\X", "Y", 1));

        var r = await _engine.ApplyAsync([new(t, true)], new ApplyOptions { Gate = _ => "Only an administrator can change this." });

        Assert.Equal(0, _sys.RestorePoints.Created);
        Assert.Equal(RestorePointUse.NotNeeded, r.RestorePoint);
        Assert.Equal(ChangeStatus.Failed, r.Changes[0].Status);
        Assert.Null(_sys.Registry.GetValue(RegHive.HKLM, @"SOFTWARE\Policies\X", "Y"));
    }

    // ── finding 11: desktop-only tweaks are not offered on laptops ──

    [Fact]
    public void A_desktop_only_tweak_is_not_applicable_on_a_laptop()
    {
        var t = Tweak("power.hibernation-off", Risk.Moderate, new CommandStep(@"%WINDIR%\System32\powercfg.exe", ["/hibernate", "off"], ["/hibernate", "on"], ["/a"]))
            with { Os = new OsRange(null, null, null, DesktopOnly: true) };
        Assert.True(_engine.IsApplicable(t));
        _sys.Info.Os = _sys.Info.Os with { IsLaptop = true };
        Assert.False(_engine.IsApplicable(t));
    }

    // ── reviewer 2 finding 7: a scan keeps a bounded number of files per rule ──

    [Fact]
    public async Task A_junk_rule_stops_at_its_file_cap_and_says_so()
    {
        var old = _sys.Clock.Now.AddDays(-10);
        for (var i = 0; i < 30; i++) _sys.Files.AddFile($@"C:\Windows\Temp\f{i}.tmp", 1, old);
        var scanner = new JunkScanner(_sys.Files, _sys.RunningApps, _sys.RecycleBin, _sys.Clock, null, _sys.Files) { MaxFilesPerRule = 10 };

        var report = await scanner.ScanAsync([Junk("wt", @"C:\Windows\Temp")]);

        Assert.Equal(10, report.Findings[0].ItemCount);
        Assert.Contains("first 10", report.Findings[0].Note);
    }
}
