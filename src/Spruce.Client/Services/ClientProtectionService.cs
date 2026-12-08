using Spruce.Client.Helper;
using Spruce.Core.Catalog;
using Spruce.Ipc;
using Spruce.Presentation.Infrastructure;
using M = Spruce.Presentation.Models;
using Spruce.Presentation.Services;

namespace Spruce.Client.Services;

/// <summary>Protection: Microsoft Defender through the helper (status, scan, remove threats), definition updates
/// in-process, and the privacy items (catalog toggles of the Protection module) through the helper.</summary>
public sealed class ClientProtectionService(ClientRuntime rt) : IProtectionService
{
    public async Task<M.DefenderStatus> GetDefenderStatusAsync(CancellationToken ct)
    {
        try
        {
            return Map(await rt.Helper.CallAsync((c, t) => c.DefenderStatusAsync(t), ct).ConfigureAwait(false));
        }
        catch (HelperUnavailableException)
        {
            // Reading the status needs no admin rights; ask Defender directly.
            var s = await rt.System.Defender.GetStatusAsync(ct).ConfigureAwait(false);
            return Map(new DefenderStatusResult(s.Available, s.RealTimeOn, s.SignaturesUpdatedUtc, s.EngineVersion, s.LastQuickScanUtc));
        }
    }

    public static M.DefenderStatus Map(DefenderStatusResult s) => new(
        s.RealTimeOn,
        s.SignaturesUpdatedUtc?.ToLocalTime() ?? DateTimeOffset.MinValue,
        s.EngineVersion ?? "",
        s.LastQuickScanUtc?.ToLocalTime(),
        s.Available);

    public async Task<M.DefenderScanResult> RunDefenderScanAsync(M.DefenderScanKind kind, IProgress<M.ScanProgress>? progress, CancellationToken ct)
    {
        var label = kind == M.DefenderScanKind.Full ? L.T("ProtDefenderFullScan") : L.T("ProtDefenderQuickScan");
        var r = await rt.Helper.CallAsync((c, t) => c.DefenderScanAsync(kind == M.DefenderScanKind.Full ? DefenderScanType.Full : DefenderScanType.Quick,
            Progresses.Fraction((f, d) => progress?.Report(new M.ScanProgress(f, Format.MiddleTrim(d ?? label)))), t), ct).ConfigureAwait(false);
        progress?.Report(new M.ScanProgress(1, label));
        return new M.DefenderScanResult(0, MapThreats(r.Threats, rt.Now));
    }

    /// <summary>Active threats only; the Path is the first file Defender names. Defender doesn't report a detection
    /// time through this call, so "now" stands in. For a standard account the helper keeps only resources inside the
    /// caller's own profile or hive (docs/HELPER.md §3): a threat with none left is elsewhere on the PC, and is marked
    /// <see cref="M.Threat.LocationHidden"/> so the UI says so instead of showing an empty row.</summary>
    public static IReadOnlyList<M.Threat> MapThreats(IReadOnlyList<ThreatInfo> threats, DateTimeOffset now) =>
        threats.Where(t => t.Active)
            .Select(t =>
            {
                var path = t.Resources.Select(StripPrefix).FirstOrDefault(r => !string.IsNullOrWhiteSpace(r)) ?? "";
                return new M.Threat(t.ThreatId.ToString(System.Globalization.CultureInfo.InvariantCulture), t.Name,
                    path, t.Severity, now, LocationHidden: path.Length == 0);
            })
            .ToList();

    /// <summary>Defender writes resources as "file:_C:\path"; show the path.</summary>
    private static string StripPrefix(string resource)
    {
        var i = resource.IndexOf(":_", StringComparison.Ordinal);
        return i is > 0 and < 16 ? resource[(i + 2)..] : resource;
    }

    public async Task<M.OperationResult> RemoveThreatsAsync(IReadOnlyCollection<string> threatIds, CancellationToken ct)
    {
        // Removal acts on every account's files as SYSTEM, so the helper takes it only from an elevated administrator
        // (OpAccess.ElevatedAdminOnly). Said here before asking, with the offer to restart as administrator.
        if (OpInfo.Access(new RemoveThreatsRequest()) == OpAccess.ElevatedAdminOnly && !rt.System.Core.Info.IsElevated)
            throw new ElevationRequiredException(RemoveThreatsNeedsElevation);
        // Defender acts on every threat it currently lists; it has no per-threat removal here.
        var r = await rt.Helper.CallAsync((c, t) => c.RemoveThreatsAsync(t), ct).ConfigureAwait(false);
        if (r.Ok) rt.Record(M.ModuleId.Protection, L.Plural("HistoryThreatsRemoved", threatIds.Count), L.T("HistoryThreatsRemovedDetail"));
        return new M.OperationResult(r.Ok ? threatIds.Count : 0, r.Ok ? 0 : threatIds.Count, Message: r.Detail);
    }

    internal static string RemoveThreatsNeedsElevation => L.T("ProtRemoveThreatsNeedsAdmin");

    public async Task<M.DefenderStatus> UpdateDefinitionsAsync(CancellationToken ct)
    {
        if (!await rt.System.Defender.UpdateSignaturesAsync(ct).ConfigureAwait(false))
            throw new InvalidOperationException(L.T("ProtDefinitionsFailed"));
        return await GetDefenderStatusAsync(ct).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<M.PrivacyItem>> GetPrivacyItemsAsync(CancellationToken ct)
    {
        var defs = rt.Catalog.Toggles(Module.Protection);
        var states = await rt.Tweaks.DetectAsync(defs.Select(d => d.Id).ToList(), ct).ConfigureAwait(false);
        return ToPrivacyItems(defs, states);
    }

    /// <summary>Safe items not yet in place are ticked by default; Moderate and Expert ones never are, nor are items whose
    /// state couldn't be read (Known false: shown with a note, not as "not protected").</summary>
    public static IReadOnlyList<M.PrivacyItem> ToPrivacyItems(IReadOnlyList<TweakDefinition> defs, IReadOnlyDictionary<string, TweakStatus> states) =>
        defs.Where(d => !states.TryGetValue(d.Id, out var s) || s != TweakStatus.NotApplicable)
            .Select(d =>
            {
                var on = states.TryGetValue(d.Id, out var s) && TweakGateway.IsOn(s);
                var known = TweakGateway.IsKnown(states, d.Id);
                return new M.PrivacyItem(d.Id, d.Name, d.Description, Mapping.Risk(d.Risk), on, known && !on && d.Risk == Risk.Safe, d.Group, known);
            })
            .ToList();

    public async Task<M.OperationResult> ApplyPrivacyAsync(IReadOnlyCollection<string> itemIds, IProgress<double>? progress, CancellationToken ct)
    {
        var names = itemIds.Select(id => rt.Catalog.Tweak(id)?.Name ?? id).ToList();
        var r = await rt.Tweaks.ApplyAsync(itemIds.Select(id => (id, true)).ToList(), M.ModuleId.Protection,
            L.Plural("HistoryPrivacy", itemIds.Count), string.Join(L.T("ListSeparator"), names), progress, ct).ConfigureAwait(false);
        return new M.OperationResult(r.Ok, r.Failed, r.Restart, r.HistoryId,
            r.Failed > 0 ? L.Plural("RunSettingsNotChanged", r.Failed) : null);
    }
}
