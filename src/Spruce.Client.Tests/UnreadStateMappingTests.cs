using Spruce.Client.Services;
using Spruce.Core.Catalog;
using Spruce.Ipc;

namespace Spruce.Client.Tests;

/// <summary>A state the fallback couldn't read (Unknown, or no answer at all) is carried to the UI as "not known", never
/// folded into "off" / "not protected", and never ticked.</summary>
public class UnreadStateMappingTests
{
    private static Dictionary<string, TweakStatus> States(IReadOnlyList<TweakDefinition> defs, params TweakStatus[] statuses) =>
        defs.Select((d, i) => (d.Id, Status: statuses[i])).ToDictionary(x => x.Id, x => x.Status);

    [Fact]
    public void Tweaks_mark_unknown_and_unanswered_as_not_known()
    {
        var defs = TestEnv.Catalog.Tweaks.Where(t => t.Module == Module.Tweaks).Take(5).ToList();
        var states = States(defs, TweakStatus.On, TweakStatus.Off, TweakStatus.Partial, TweakStatus.Unknown, TweakStatus.On);
        states.Remove(defs[4].Id); // nobody answered for it

        var infos = ClientTweakService.ToInfos(defs, states).ToDictionary(i => i.Id);

        Assert.True(infos[defs[0].Id].Known);
        Assert.True(infos[defs[1].Id].Known);
        Assert.True(infos[defs[2].Id].Known);
        Assert.False(infos[defs[3].Id].Known);
        Assert.False(infos[defs[4].Id].Known);
    }

    [Fact]
    public void Features_mark_unknown_as_not_known_and_leave_not_applicable_out()
    {
        var defs = TestEnv.Catalog.Tweaks.Where(t => t.Module == Module.Applications && t.Kind == TweakKind.Toggle
            && string.Equals(t.Group, "Windows features", StringComparison.OrdinalIgnoreCase)).Take(3).ToList();
        Assert.Equal(3, defs.Count);
        var states = States(defs, TweakStatus.On, TweakStatus.Unknown, TweakStatus.NotApplicable);

        var features = ClientAppsService.ToFeatures(defs, states);

        Assert.Equal(2, features.Count);
        Assert.True(features[0].Known);
        Assert.True(features[0].Enabled);
        Assert.False(features[1].Known);
        Assert.False(features[1].Enabled);
    }

    [Fact]
    public void Privacy_items_that_couldnt_be_read_are_not_known_and_not_ticked()
    {
        var safe = TestEnv.Catalog.Tweaks.Where(t => t.Module == Module.Protection && t.Kind == TweakKind.Toggle && t.Risk == Risk.Safe).Take(2).ToList();
        Assert.Equal(2, safe.Count);
        var states = States(safe, TweakStatus.Off, TweakStatus.Unknown);

        var items = ClientProtectionService.ToPrivacyItems(safe, states).ToDictionary(i => i.Id);

        Assert.True(items[safe[0].Id].Known);
        Assert.True(items[safe[0].Id].SelectedByDefault);
        Assert.False(items[safe[1].Id].Known);
        Assert.False(items[safe[1].Id].SelectedByDefault);
        Assert.False(items[safe[1].Id].AlreadyProtected);
    }
}
