using Spruce.Client.Helper;
using Spruce.Client.Services;
using Spruce.Core.Catalog;
using Spruce.Ipc;
using M = Spruce.Presentation.Models;

namespace Spruce.Client.Tests;

/// <summary>The Protection scan lists only privacy settings it could read: one whose state is unknown is neither
/// counted as "to tighten" nor offered as a tickable item.</summary>
public class ProtectionScanUnreadTests
{
    [Fact]
    public async Task Privacy_settings_that_couldnt_be_read_are_left_out_of_the_scan()
    {
        await using var env = new TestEnv();
        env.Helper.Handle = (r, _) => Task.FromResult<HelperResult>(r switch
        {
            DetectTweaksRequest d => new TweakStatesResult(d.TweakIds.Select(id => new TweakState(id, TweakStatus.Unknown, null)).ToList()),
            _ => throw new HelperException(IpcErrorCode.Unsupported, "no"),
        });
        var helperIds = env.Rt.Catalog.Toggles(Module.Protection).Where(t => TweakRouting.Route(t) == TweakRoute.Helper)
            .Select(t => "pv:" + t.Id).ToHashSet();
        Assert.NotEmpty(helperIds);

        var r = await new ClientScanService(env.Rt).ScanAsync(M.ModuleId.Protection, new ListProgress<M.ScanProgress>(), default);

        var listed = r.Categories.SelectMany(c => c.Items).Select(i => i.Id).ToList();
        Assert.DoesNotContain(listed, helperIds.Contains);
    }
}
