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
    public void Expert_on_needs_an_elevated_client_and_expert_off_only_an_administrator()
    {
        var uacOff = T("security.uac-off", Risk.Expert, Reg(RegHive.HKLM, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\System"));

        Assert.Equal(HelperPolicy.NeedsElevation, HelperPolicy.Refusal(uacOff, turnOn: true, UnelevatedAdmin));
        Assert.Equal(HelperPolicy.NeedsAdmin, HelperPolicy.Refusal(uacOff, turnOn: true, Standard));
        Assert.Null(HelperPolicy.Refusal(uacOff, turnOn: true, ElevatedAdmin));

        Assert.Null(HelperPolicy.Refusal(uacOff, turnOn: false, UnelevatedAdmin)); // putting protection back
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
        Assert.Null(HelperPolicy.Refusal(spotlight, turnOn: false, UnelevatedAdmin));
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
}
