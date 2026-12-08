using Spruce.Client.State;
using Spruce.Core.Catalog;
using Spruce.Ipc;
using Spruce.Presentation.Infrastructure;
using M = Spruce.Presentation.Models;

namespace Spruce.Client.Helper;

/// <summary>
/// Catalog tweaks: read their state, apply them, and record the change in the user's undo history. Each tweak runs where
/// it can work (<see cref="TweakRouting"/>): machine-wide ones in the helper (detectTweaks / applyTweaks), per-user ones
/// and Store apps here as the user (<see cref="LocalTweaks"/>), and a tweak with both kinds of step in both: the helper
/// first, then its Store-app steps here. Both sides journal what they change; one history entry undoes both.
/// </summary>
internal sealed class TweakGateway(ClientRuntime rt)
{
    /// <summary>State per id. Ids nobody answers for are left out.</summary>
    public async Task<IReadOnlyDictionary<string, TweakStatus>> DetectAsync(IReadOnlyList<string> ids, CancellationToken ct)
    {
        if (ids.Count == 0) return new Dictionary<string, TweakStatus>();
        var localDefs = ids.Distinct(StringComparer.Ordinal).Select(rt.Catalog.Tweak).OfType<TweakDefinition>()
            .Where(d => TweakRouting.Route(d) != TweakRoute.Helper).ToList();
        var localIds = localDefs.Select(d => d.Id).ToHashSet(StringComparer.Ordinal);
        var helperIds = ids.Where(id => !localIds.Contains(id)).ToList();

        // A split tweak is read whole here: the helper can't see its Store-app steps and would answer "unknown".
        var localTask = localDefs.Count == 0
            ? Task.FromResult<IReadOnlyDictionary<string, TweakStatus>>(new Dictionary<string, TweakStatus>())
            : rt.LocalTweaks.DetectAsync(localDefs, ct);
        var states = new Dictionary<string, TweakStatus>(StringComparer.Ordinal);
        if (helperIds.Count > 0)
        {
            try
            {
                var r = await rt.Helper.CallAsync((c, t) => c.DetectTweaksAsync(helperIds, null, t), ct).ConfigureAwait(false);
                foreach (var s in r.States) states.TryAdd(s.Id, s.Status);
            }
            catch (HelperUnavailableException) when (!ct.IsCancellationRequested)
            {
                // No helper: read them here instead (reading needs no administrator rights; what can't be read is
                // Unknown). Only changing them needs the helper, and that opens the helper sheet.
                var defs = helperIds.Select(rt.Catalog.Tweak).OfType<TweakDefinition>().ToList();
                foreach (var (id, s) in await rt.LocalTweaks.DetectAsync(defs, ct).ConfigureAwait(false)) states.TryAdd(id, s);
            }
        }
        foreach (var (id, s) in await localTask.ConfigureAwait(false)) states[id] = s;
        return states;
    }

    /// <summary>SetOutsideIds: failures that were command settings made outside Clean My Windows, so it didn't run the
    /// command that turns them off (helper outcome code <c>setOutside</c>, or the local engine's
    /// <see cref="Spruce.Core.Engine.ChangeStatus.SetOutside"/>). <see cref="SetOutsideNames"/> names them for the UI.</summary>
    public sealed record Applied(int Ok, int Failed, IReadOnlyList<string> FailedIds, bool Restart, string? HistoryId,
        IReadOnlyList<string>? SetOutsideIds = null, IReadOnlyList<string>? SetOutsideNames = null)
    {
        public IReadOnlyList<string> SetOutside => SetOutsideNames ?? [];

        /// <summary>The plain sentence about the settings set outside Clean My Windows, or null when there are none.</summary>
        public string? SetOutsideMessage => SetOutside.Count > 0 ? Spruce.Presentation.Infrastructure.UserMessages.SetOutside(SetOutside) : null;
    }

    private sealed record Planned(string Id, bool On, TweakDefinition? Def, TweakRoute Route);

    /// <summary>Applies changes. <paramref name="title"/> and <paramref name="detail"/> go to the undo history.
    /// Nothing is changed when this throws, except after the helper's part ran: from then on problems in the local
    /// part are reported per tweak, so the helper's run is always recorded and can be undone.</summary>
    public async Task<Applied> ApplyAsync(IReadOnlyList<(string Id, bool On)> changes, M.ModuleId module, string title, string detail,
        IProgress<double>? progress, CancellationToken ct)
    {
        if (changes.Count == 0) return new Applied(0, 0, [], false, null);
        var expert = rt.ExpertMode;
        var plan = changes.Select(c =>
        {
            var def = rt.Catalog.Tweak(c.Id);
            return new Planned(c.Id, c.On, def, def is null ? TweakRoute.Helper : TweakRouting.Route(def));
        }).ToList();

        // Same rule as the helper and the engine, checked before either side starts, so the two never disagree half-way.
        var blocked = plan.Where(p => p.On && p.Def is { Risk: Risk.Expert }).Select(p => p.Def!.Name).ToList();
        if (blocked.Count > 0 && !expert)
            throw new InvalidOperationException(L.T("TweaksExpertOff", string.Join(L.T("ListSeparator"), blocked)));

        var failures = new Dictionary<string, string?>(StringComparer.Ordinal);
        var setOutside = new HashSet<string>(StringComparer.Ordinal);
        var toHelper = plan.Where(p => p.Route != TweakRoute.Local).ToList();
        var helperShare = toHelper.Count / (double)plan.Count;

        // 1. The helper's part (machine-wide steps). A failure here throws before anything else changed.
        RunResult? run = null;
        if (toHelper.Count > 0)
        {
            var p = Progresses.Fraction((f, _) => progress?.Report(f * helperShare));
            run = await rt.Helper.CallAsync((c, t) => c.ApplyTweaksAsync(toHelper.Select(x => new Spruce.Ipc.TweakChange(x.Id, x.On)).ToList(), expert, p, t), ct)
                .ConfigureAwait(false);
        }
        var helperRunId = string.IsNullOrEmpty(run?.RunId) ? null : run.RunId;
        var outcomes = (run?.Outcomes ?? []).GroupBy(o => o.Id, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);

        // 2. What runs here: per-user tweaks, and the Store-app steps of split tweaks whose helper part went through.
        var local = new List<Planned>();
        foreach (var p in plan)
        {
            var o = outcomes.GetValueOrDefault(p.Id);
            switch (p.Route)
            {
                case TweakRoute.Helper:
                    // Ids the helper didn't mention were already in the asked state: they count as done.
                    if (o is { Ok: false })
                    {
                        failures[p.Id] = o.Error;
                        if (o.Code == TweakOutcomeCode.SetOutside) setOutside.Add(p.Id);
                    }
                    break;
                case TweakRoute.Split when run is { Cancelled: true }:
                    failures[p.Id] = o is { Ok: false } ? o.Error : "Stopped";
                    break;
                case TweakRoute.Split when o is { Ok: false } && !TweakRouting.OnlyAppxRefused(o.Error):
                    failures[p.Id] = o.Error;
                    if (o.Code == TweakOutcomeCode.SetOutside) setOutside.Add(p.Id);
                    break;
                default:
                    local.Add(p);
                    break;
            }
        }

        LocalTweaks.Run? localRun = null;
        if (local.Count > 0)
        {
            if (run is { Cancelled: true } || ct.IsCancellationRequested)
            {
                foreach (var p in local) failures[p.Id] = "Stopped";
            }
            else
            {
                try
                {
                    localRun = await rt.LocalTweaks.ApplyAsync(local.Select(p => (TweakRouting.UserPart(p.Def!), p.On)).ToList(), title, expert,
                        progress is null ? null : new SyncProgress<double>(f => progress.Report(helperShare + (1 - helperShare) * f)), ct).ConfigureAwait(false);
                }
                catch (Exception e) when (helperRunId is not null)
                {
                    // The helper already changed things: keep its run undoable, report the local part as not done.
                    foreach (var p in local) failures[p.Id] = e is OperationCanceledException ? "Stopped" : e.Message;
                }
                foreach (var c in localRun?.Changes ?? [])
                {
                    if (LocalTweaks.Succeeded(c)) continue;
                    failures[c.TweakId] = LocalTweaks.Error(c);
                    if (LocalTweaks.IsSetOutside(c)) setOutside.Add(c.TweakId);
                }
            }
        }
        progress?.Report(1);

        var failed = plan.Select(p => p.Id).Where(failures.ContainsKey).Distinct(StringComparer.Ordinal).ToList();
        var ok = changes.Count - failed.Count;
        string? historyId = null;
        var localRunId = localRun?.RunId;
        if (helperRunId is not null || localRunId is not null)
        {
            var note = detail + (failed.Count > 0 ? " " + L.Plural("HistoryNotApplied", failed.Count) : "");
            historyId = (helperRunId, localRunId) switch
            {
                ({ } h, null) => rt.Record(module, title, note, UndoKind.JournalRun, h, LocalHistory.RunEntryId(h)).Id,
                (null, { } l) => rt.Record(module, title, note, UndoKind.LocalRun, l, LocalHistory.LocalRunEntryId(l)).Id,
                _ => rt.Record(module, title, note, UndoKind.SplitRun, SplitRun.Make(helperRunId!, localRunId!), LocalHistory.RunEntryId(helperRunId!)).Id,
            };
        }
        var restart = (run is not null && Mapping.NeedsRestart(run.Restart)) || localRun is { Restarts.Count: > 0 };
        var outside = failed.Where(setOutside.Contains).ToList();
        return new Applied(ok, failed.Count, failed, restart, historyId, outside,
            outside.Select(id => rt.Catalog.Tweak(id)?.Name ?? id).ToList());
    }

    public static bool IsOn(TweakStatus s) => s == TweakStatus.On;

    /// <summary>Whether <paramref name="id"/>'s state was read for certain: On, Off or Partial. Unknown (the fallback
    /// without the helper couldn't read it) and ids nobody answered for are not; callers must not show those as off.</summary>
    public static bool IsKnown(IReadOnlyDictionary<string, TweakStatus> states, string id) =>
        states.TryGetValue(id, out var s) && s is TweakStatus.On or TweakStatus.Off or TweakStatus.Partial;

    public TweakDefinition? Definition(string id) => rt.Catalog.Tweak(id);
}

/// <summary>Undo recipe for a run made on both sides: "&lt;helper run id&gt;|&lt;local run id&gt;".</summary>
internal static class SplitRun
{
    public static string Make(string helperRunId, string localRunId) => helperRunId + "|" + localRunId;

    public static (string HelperRunId, string LocalRunId) Parse(string arg)
    {
        var i = arg.IndexOf('|', StringComparison.Ordinal);
        return i > 0 && i < arg.Length - 1 ? (arg[..i], arg[(i + 1)..]) : throw new InvalidOperationException(L.T("HistoryCantUndo"));
    }
}
