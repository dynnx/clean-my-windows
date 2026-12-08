using Spruce.Client.Helper;
using Spruce.Core.Catalog;
using Spruce.Ipc;
using Spruce.Presentation.Infrastructure;
using M = Spruce.Presentation.Models;
using Spruce.Presentation.Services;

namespace Spruce.Client.Services;

/// <summary>The Tweaks module: every catalog toggle of the Tweaks module, with its live state read by the helper
/// (detectTweaks), changed by the helper as one journaled, undoable run (applyTweaks).</summary>
public sealed class ClientTweakService(ClientRuntime rt) : ITweakService
{
    public async Task<IReadOnlyList<M.TweakInfo>> GetTweaksAsync(CancellationToken ct)
    {
        var defs = rt.Catalog.Toggles(Module.Tweaks);
        var states = await rt.Tweaks.DetectAsync(defs.Select(d => d.Id).ToList(), ct).ConfigureAwait(false);
        return ToInfos(defs, states);
    }

    /// <summary>Catalog toggles → rows. Not applicable on this PC (wrong build, desktop-only) = left out.
    /// "Partial" shows as off, so switching it on finishes the job. Unknown or unanswered = Known false (shown with a
    /// note, not as off).</summary>
    public static IReadOnlyList<M.TweakInfo> ToInfos(IReadOnlyList<TweakDefinition> defs, IReadOnlyDictionary<string, TweakStatus> states) =>
        defs.Where(d => !states.TryGetValue(d.Id, out var s) || s != TweakStatus.NotApplicable)
            .Select(d => new M.TweakInfo(
                d.Id, d.Name, d.Description, d.Group, Mapping.Risk(d.Risk),
                states.TryGetValue(d.Id, out var s) && TweakGateway.IsOn(s),
                d.Restart != RestartNeed.None,
                d.Warning,
                d.Source?.Repo,
                Recommended(d),
                TweakGateway.IsKnown(states, d.Id)))
            .ToList();

    /// <summary>What a Tweaks scan suggests: the tweaks in the Gentle or Balanced speed presets, applied. Thorough-only
    /// and Expert ones are left for the user to choose.</summary>
    public static bool? Recommended(TweakDefinition d) =>
        d.Risk != Risk.Expert && d.Presets.Any(p => p.Equals("gentle", StringComparison.OrdinalIgnoreCase) || p.Equals("balanced", StringComparison.OrdinalIgnoreCase))
            ? true
            : null;

    public async Task<M.ApplyResult> ApplyAsync(IReadOnlyList<M.TweakChange> changes, IProgress<double>? progress, CancellationToken ct)
    {
        var detail = string.Join(L.T("ListSeparator"), changes.Select(c => ClientAppsService.OnOff(rt.Catalog.Tweak(c.Id)?.Name ?? c.Id, c.TurnOn)));
        var r = await rt.Tweaks.ApplyAsync(changes.Select(c => (c.Id, c.TurnOn)).ToList(), M.ModuleId.Tweaks,
            L.Plural("HistoryTweaks", changes.Count), detail, progress, ct).ConfigureAwait(false);
        return new M.ApplyResult(r.Ok, r.Failed, r.Restart, r.HistoryId, r.FailedIds, r.SetOutside);
    }
}
