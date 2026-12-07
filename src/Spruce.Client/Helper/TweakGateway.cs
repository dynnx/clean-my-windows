using Spruce.Client.State;
using Spruce.Core.Catalog;
using Spruce.Ipc;
using M = Spruce.Presentation.Models;

namespace Spruce.Client.Helper;

/// <summary>Catalog tweaks through the helper: read their state, apply them as one journaled run, and record the run
/// in the user's undo history (undone later by run id).</summary>
internal sealed class TweakGateway(ClientRuntime rt)
{
    /// <summary>State per id. Ids the helper doesn't answer for are left out.</summary>
    public async Task<IReadOnlyDictionary<string, TweakStatus>> DetectAsync(IReadOnlyList<string> ids, CancellationToken ct)
    {
        if (ids.Count == 0) return new Dictionary<string, TweakStatus>();
        var r = await rt.Helper.CallAsync((c, t) => c.DetectTweaksAsync(ids, null, t), ct).ConfigureAwait(false);
        return r.States.GroupBy(s => s.Id, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First().Status, StringComparer.Ordinal);
    }

    public sealed record Applied(RunResult Run, int Ok, int Failed, IReadOnlyList<string> FailedIds, bool Restart, string? HistoryId);

    /// <summary>Applies changes. <paramref name="title"/> and <paramref name="detail"/> go to the undo history.</summary>
    public async Task<Applied> ApplyAsync(IReadOnlyList<(string Id, bool On)> changes, M.ModuleId module, string title, string detail,
        IProgress<double>? progress, CancellationToken ct)
    {
        if (changes.Count == 0) return new Applied(new RunResult("", [], RestartKind.None, false), 0, 0, [], false, null);
        var expert = rt.ExpertMode;
        var p = Progresses.Fraction((f, _) => progress?.Report(f));
        var run = await rt.Helper.CallAsync((c, t) => c.ApplyTweaksAsync(changes.Select(x => new Spruce.Ipc.TweakChange(x.Id, x.On)).ToList(), expert, p, t), ct)
            .ConfigureAwait(false);
        progress?.Report(1);
        var failed = run.Outcomes.Where(o => !o.Ok).Select(o => o.Id).ToList();
        // Ids the helper didn't mention were already in the asked state: count them as done.
        var ok = changes.Count - failed.Count;
        string? historyId = null;
        if (!string.IsNullOrEmpty(run.RunId))
        {
            var failNote = failed.Count > 0 ? $" ({failed.Count} didn't apply)" : "";
            historyId = rt.Record(module, title, detail + failNote, UndoKind.JournalRun, run.RunId, LocalHistory.RunEntryId(run.RunId)).Id;
        }
        return new Applied(run, ok, failed.Count, failed, Mapping.NeedsRestart(run.Restart), historyId);
    }

    public static bool IsOn(TweakStatus s) => s == TweakStatus.On;

    public TweakDefinition? Definition(string id) => rt.Catalog.Tweak(id);
}
