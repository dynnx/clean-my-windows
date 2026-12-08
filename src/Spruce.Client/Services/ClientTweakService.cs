using Spruce.Client.Helper;
using Spruce.Core.Catalog;
using Spruce.Ipc;
using Spruce.Presentation.Infrastructure;
using M = Spruce.Presentation.Models;
using Spruce.Presentation.Services;

namespace Spruce.Client.Services;

/// <summary>The Tweaks page: every catalog toggle of the Tweaks module, plus the Performance module's (Gaming, Services,
/// Optimization, Power, Network: SysMain, DiagTrack, Fax, Print Spooler, MMCSS, the platform clock…), which have no switch
/// list of their own. Live state read by the helper (detectTweaks), changed by the helper as one journaled, undoable run
/// (applyTweaks). Expert items show only in Expert mode, with the page's red label and second confirmation.</summary>
public sealed class ClientTweakService(ClientRuntime rt) : ITweakService
{
    /// <summary>The modules whose toggles the Tweaks page lists.</summary>
    internal static readonly Module[] ListedModules = [Module.Tweaks, Module.Performance];

    public async Task<IReadOnlyList<M.TweakInfo>> GetTweaksAsync(CancellationToken ct)
    {
        var defs = ListedModules.SelectMany(rt.Catalog.Toggles).ToList();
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

    /// <summary>What a Tweaks scan suggests: the Tweaks module's tweaks in the Gentle or Balanced speed presets, applied.
    /// Thorough-only and Expert ones are left for the user to choose; Performance items are suggested by Performance ›
    /// Presets, not here.</summary>
    public static bool? Recommended(TweakDefinition d) =>
        d.Module == Module.Tweaks && d.Risk != Risk.Expert && d.Presets.Any(p => p.Equals("gentle", StringComparison.OrdinalIgnoreCase) || p.Equals("balanced", StringComparison.OrdinalIgnoreCase))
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
