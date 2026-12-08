using System.Text.Json;
using Spruce.Core.Abstractions;
using Spruce.Core.Catalog;
using Spruce.Helper;

namespace Spruce.Ipc.Tests;

/// <summary>HelperPolicy (linked from Spruce.Helper) and the helper's scan store, after the 2026-12-07 helper review.</summary>
public sealed class HelperPolicyTests
{
    private const string Alice = "S-1-5-21-1000-1000-1000-1001";
    private const string Bob = "S-1-5-21-1000-1000-1000-1002";

    private static readonly ClientIdentity Standard = new(1, null, "PC\\bob", Bob);
    private static readonly ClientIdentity UnelevatedAdmin = new(2, null, "PC\\alice", Alice, IsAdmin: true);
    private static readonly ClientIdentity ElevatedAdmin = new(3, null, "PC\\alice", Alice, IsAdmin: true, IsElevated: true);

    private static TweakDefinition T(string id, Risk risk, params TweakStep[] steps) => new()
    {
        Id = id, Module = Module.Tweaks, Group = "G", Name = id, Description = "d", Risk = risk, Kind = TweakKind.Toggle,
        Warning = risk == Risk.Expert ? "w" : null, Steps = steps,
    };

    private static RegistryStep Reg(RegHive hive, string path) =>
        new(hive, path, "V", RegValueKind.DWord, JsonDocument.Parse("1").RootElement.Clone(), null, true);

    [Fact]
    public void Expert_on_and_off_need_an_elevated_administrator()
    {
        var uacOff = T("security.uac-off", Risk.Expert, Reg(RegHive.HKLM, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\System"));

        Assert.Equal(HelperPolicy.NeedsElevation, HelperPolicy.Refusal(uacOff, turnOn: true, UnelevatedAdmin));
        Assert.Equal(HelperPolicy.NeedsAdmin, HelperPolicy.Refusal(uacOff, turnOn: true, Standard));
        Assert.Null(HelperPolicy.Refusal(uacOff, turnOn: true, ElevatedAdmin));

        // Polish plan 0.6: every machine-wide change, off included, needs an elevated client.
        Assert.Equal(HelperPolicy.NeedsElevationMachine, HelperPolicy.Refusal(uacOff, turnOn: false, UnelevatedAdmin));
        Assert.Null(HelperPolicy.Refusal(uacOff, turnOn: false, ElevatedAdmin));
        Assert.Equal(HelperPolicy.NeedsAdmin, HelperPolicy.Refusal(uacOff, turnOn: false, Standard));
    }

    [Fact]
    public void A_standard_user_cannot_write_their_own_policies_key_through_the_helper()
    {
        var spotlight = T("privacy.spotlight-off", Risk.Safe, Reg(RegHive.HKCU, @"Software\Policies\Microsoft\Windows\CloudContent"));
        var ownSetting = T("explorer.ext", Risk.Safe, Reg(RegHive.HKCU, @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced"));
        var policiesRoot = T("x.policies", Risk.Safe, new RegistryKeyStep(RegHive.HKCU, @"SOFTWARE\POLICIES", true));

        Assert.Equal(HelperPolicy.NeedsAdmin, HelperPolicy.Refusal(spotlight, turnOn: false, Standard));
        Assert.Equal(HelperPolicy.NeedsAdmin, HelperPolicy.Refusal(policiesRoot, turnOn: true, Standard));
        Assert.Null(HelperPolicy.Refusal(ownSetting, turnOn: true, Standard));
        // Policy keys are beyond the account's own settings: an administrator confirms through UAC (polish plan 0.6).
        Assert.Equal(HelperPolicy.NeedsElevationChange, HelperPolicy.Refusal(spotlight, turnOn: false, UnelevatedAdmin));
        Assert.Null(HelperPolicy.Refusal(spotlight, turnOn: false, ElevatedAdmin));
        Assert.Null(HelperPolicy.Refusal(ownSetting, turnOn: true, UnelevatedAdmin));
    }

    [Fact]
    public void One_accounts_scans_never_push_out_another_accounts_scan()
    {
        var store = new JunkScanStore(TimeProvider.System);
        var items = new Dictionary<string, object> { ["i0"] = new object() };
        var alices = store.Add(Alice, items);
        for (var i = 0; i < 20; i++) store.Add(Bob, items);

        Assert.Single(store.Take(alices.Token, Alice, ["i0"]));
    }

    [Fact]
    public void Peeking_at_a_scan_checks_it_without_using_it_up()
    {
        var store = new JunkScanStore(TimeProvider.System);
        var scan = store.Add(Alice, new Dictionary<string, object> { ["r0"] = "finding" });

        Assert.Equal(IpcErrorCode.NotFound, Assert.Throws<HelperException>(() => store.Peek(scan.Token, Bob, ["r0"])).Code);
        Assert.Equal(IpcErrorCode.NotFound, Assert.Throws<HelperException>(() => store.Peek(scan.Token, Alice, ["r9"])).Code);
        Assert.Single(store.Peek(scan.Token, Alice, ["r0"]));
        // A failed restore point comes between Peek and Take: the scan is still there for the retry.
        Assert.Single(store.Peek(scan.Token, Alice, ["r0"]));
        Assert.Single(store.Take(scan.Token, Alice, ["r0"]));
        Assert.Throws<HelperException>(() => store.Take(scan.Token, Alice, ["r0"]));
    }

    // ---- safety review 3 (2026-12-07) ----

    private static JunkRule Rule(string id, JunkHandler handler = JunkHandler.Files, bool admin = true) => new()
    {
        Id = id, Name = id, Group = "G", Description = "d", Risk = Risk.Safe, Handler = handler, NeedsAdmin = admin,
    };

    [Fact]
    public void Only_administrators_scan_or_clean_machine_junk_and_handler_rules_need_elevation()
    {
        var windowsTemp = Rule("junk.windows-temp");
        var windowsOld = Rule("junk.windows-old", JunkHandler.WindowsOld);
        var userTemp = Rule("junk.user-temp", admin: false);

        // A standard user: no machine-wide file rule either (other accounts' Windows Temp files, dumps, logs).
        Assert.Equal(HelperPolicy.NeedsAdmin, HelperPolicy.JunkScanRefusal([windowsTemp], Standard));
        Assert.Equal(HelperPolicy.NeedsAdmin, HelperPolicy.JunkCleanRefusal([windowsTemp], Standard));
        // Per-user rules are never the helper's, whoever asks.
        Assert.Contains("cleaned by Clean My Windows itself", HelperPolicy.JunkScanRefusal([userTemp], ElevatedAdmin));

        Assert.Null(HelperPolicy.JunkScanRefusal([windowsTemp, windowsOld], UnelevatedAdmin)); // reading is fine
        Assert.Null(HelperPolicy.JunkCleanRefusal([windowsTemp], UnelevatedAdmin));
        Assert.Equal(HelperPolicy.NeedsElevationMachine, HelperPolicy.JunkCleanRefusal([windowsTemp, windowsOld], UnelevatedAdmin));
        Assert.Null(HelperPolicy.JunkCleanRefusal([windowsTemp, windowsOld], ElevatedAdmin));
    }

    [Fact]
    public void Maintenance_needs_an_administrator_and_machine_resets_an_elevated_one()
    {
        Assert.Equal(HelperPolicy.NeedsAdmin, HelperPolicy.MaintenanceRefusal(false, Standard));
        Assert.Null(HelperPolicy.MaintenanceRefusal(false, UnelevatedAdmin));
        Assert.Equal(HelperPolicy.NeedsElevationMachine, HelperPolicy.MaintenanceRefusal(true, UnelevatedAdmin));
        Assert.Null(HelperPolicy.MaintenanceRefusal(true, ElevatedAdmin));
    }

    [Theory]
    [InlineData(@"Software\Microsoft\Windows\CurrentVersion\Policies\Explorer")]
    [InlineData(@"SOFTWARE\MICROSOFT\WINDOWS\CURRENTVERSION\POLICIES\System")]
    [InlineData(@"\Software\\Microsoft\Windows\CurrentVersion\Policies")]
    [InlineData(@"Software/Policies/Microsoft/Windows/Explorer")]
    public void A_standard_user_cannot_write_the_older_user_policy_keys_either(string path)
    {
        var t = T("x.restrict", Risk.Safe, Reg(RegHive.HKCU, path));
        Assert.Equal(HelperPolicy.NeedsAdmin, HelperPolicy.Refusal(t, turnOn: true, Standard));
        Assert.Equal(HelperPolicy.NeedsElevationChange, HelperPolicy.Refusal(t, turnOn: true, UnelevatedAdmin));
        Assert.Null(HelperPolicy.Refusal(t, turnOn: true, ElevatedAdmin));
        // Similar names that aren't the policy keys stay the user's own.
        Assert.False(HelperPolicy.IsPolicyPath(@"Software\Microsoft\Windows\CurrentVersion\PoliciesX"));
        Assert.False(HelperPolicy.IsPolicyPath(@"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced"));
    }

    private sealed class ManualTime : TimeProvider
    {
        public long Ticks;
        public override long GetTimestamp() => Ticks;
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
    }

    [Fact]
    public void Rate_gate_lets_one_pass_through_per_interval()
    {
        var time = new ManualTime { Ticks = 1000 };
        var gate = new RateGate(TimeSpan.FromSeconds(30), time);
        Assert.True(gate.TryEnter());
        Assert.False(gate.TryEnter());
        time.Ticks += TimeSpan.FromSeconds(29).Ticks;
        Assert.False(gate.TryEnter());
        time.Ticks += TimeSpan.FromSeconds(2).Ticks;
        Assert.True(gate.TryEnter());
    }
}
