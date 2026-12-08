using Spruce.Client.Helper;
using Spruce.Client.State;
using Spruce.Presentation.Infrastructure;
using Spruce.Presentation.Models;
using Spruce.Presentation.Services;

namespace Spruce.Client.Services;

/// <summary>
/// Settings → Undo history. Entries come from the user's history file; entries backed by a helper journal run are
/// undone by the helper (undoRun) and take their "undone" state from the journal, so undoing from another session
/// shows up here too. Journal runs this user never recorded (another account, an older install) are listed as
/// Tweaks entries. Runs made here as the user (per-user tweaks, Store apps) are undone from the user's own journal; a
/// change made on both sides is undone on both, this side first, and only once the helper answers (so a missing helper
/// leaves both halves as they were). Held cleanups are undone by moving the files back
/// (from the user's own hold, the helper's, or both); startup changes by switching the item back.
///
/// Interrupted runs (docs/HELPER.md §3.2: the helper or the PC stopped part-way, so the run has no end record) are
/// flagged on their entry (<see cref="HistoryEntry.Interrupted"/>) and keep their Undo. The helper sends the flag only
/// when its hello lists <c>runEnds</c>; the user's own journal flags its runs itself. A run cut off before its history
/// line was written is listed from its journal.
/// </summary>
public sealed class ClientHistoryService : IHistoryService
{
    private readonly ClientRuntime _rt;

    public ClientHistoryService(ClientRuntime rt)
    {
        _rt = rt;
        rt.HistoryChanged += (_, _) => Changed?.Invoke(this, EventArgs.Empty);
    }

    public event EventHandler? Changed;

    /// <summary>Hello capability: the helper's <c>listRuns</c> sends <c>interrupted</c>.</summary>
    public const string RunEndsCapability = "runEnds";

    public async Task<IReadOnlyList<HistoryEntry>> GetEntriesAsync(CancellationToken ct)
    {
        var local = _rt.History.All();
        IReadOnlyList<Ipc.RunSummary> runs = [];
        try
        {
            runs = (await _rt.Helper.CallAsync((c, t) => c.ListRunsAsync(t), ct).ConfigureAwait(false)).Runs;
            var hello = await _rt.Helper.HelloAsync(ct).ConfigureAwait(false);
            // An older helper never sends the flag; don't trust a stray one.
            if (!hello.Capabilities.Contains(RunEndsCapability, StringComparer.Ordinal))
                runs = runs.Select(r => r.Interrupted ? r with { Interrupted = false } : r).ToList();
        }
        catch (InvalidOperationException) { /* helper down: the file alone */ }
        return Merge(local, runs, LocalRuns());
    }

    /// <summary>Runs in the user's own journal (per-user tweaks, Store apps), as summaries. Never throws: a journal that
    /// can't be read just adds nothing.</summary>
    private IReadOnlyList<Ipc.RunSummary> LocalRuns()
    {
        try
        {
            return _rt.LocalTweaks.Journal.ListRuns()
                .Select(r => new Ipc.RunSummary(r.RunId, r.TimeUtc, r.Title, r.TweakIds.Count(), r.FullyUndone, r.Interrupted))
                .ToList();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or System.Text.Json.JsonException or InvalidOperationException)
        {
            return [];
        }
    }

    /// <summary>Local entries with journal "undone" and "interrupted" state applied, plus helper journal runs with no
    /// local entry, plus interrupted runs of the user's own journal with no local entry (cut off before the entry was
    /// written). Newest first.</summary>
    public static IReadOnlyList<HistoryEntry> Merge(IReadOnlyList<LocalHistoryRecord> local, IReadOnlyList<Ipc.RunSummary> runs,
        IReadOnlyList<Ipc.RunSummary>? localRuns = null)
    {
        localRuns ??= [];
        var byRun = runs.GroupBy(r => r.RunId, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
        var byLocalRun = localRuns.GroupBy(r => r.RunId, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
        bool HelperInterrupted(string id) => byRun.TryGetValue(id, out var run) && run.Interrupted;
        bool LocalInterrupted(string id) => byLocalRun.TryGetValue(id, out var run) && run.Interrupted;

        var list = new List<HistoryEntry>(local.Count + runs.Count);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var seenLocal = new HashSet<string>(StringComparer.Ordinal);
        foreach (var r in local)
        {
            var e = r.ToEntry();
            switch (r.UndoKind)
            {
                case UndoKind.JournalRun when r.UndoArg is { } runId:
                    seen.Add(runId);
                    if (byRun.TryGetValue(runId, out var run))
                        e = e with { Undone = e.Undone || run.Undone, Interrupted = run.Interrupted };
                    break;
                // Its helper half is this entry's too (its "undone" state stays the entry's own: the local half may not be).
                case UndoKind.SplitRun when r.UndoArg is { } split && split.IndexOf('|', StringComparison.Ordinal) is > 0 and var bar:
                    seen.Add(split[..bar]);
                    seenLocal.Add(split[(bar + 1)..]);
                    if (HelperInterrupted(split[..bar]) || LocalInterrupted(split[(bar + 1)..])) e = e with { Interrupted = true };
                    break;
                case UndoKind.LocalRun when r.UndoArg is { } localRunId:
                    seenLocal.Add(localRunId);
                    if (LocalInterrupted(localRunId)) e = e with { Interrupted = true };
                    break;
            }
            list.Add(e);
        }
        foreach (var run in runs.Where(r => !seen.Contains(r.RunId)))
            list.Add(new HistoryEntry(LocalHistory.RunEntryId(run.RunId), run.StartedUtc.ToLocalTime(), ModuleId.Tweaks,
                L.Plural("HistoryRunTitle", run.ItemCount, run.Kind), L.T("HistoryRunDetail"), true, run.Undone, run.Interrupted));
        // A run of the user's own journal normally has its entry; one cut off before the entry was written is listed here.
        foreach (var run in localRuns.Where(r => r.Interrupted && r.ItemCount > 0 && !seenLocal.Contains(r.RunId)))
            list.Add(new HistoryEntry(LocalHistory.LocalRunEntryId(run.RunId), run.StartedUtc.ToLocalTime(), ModuleId.Tweaks,
                L.Plural("HistoryRunTitle", run.ItemCount, run.Kind), L.T("HistoryRunDetail"), true, run.Undone, true));
        return list.OrderByDescending(e => e.Timestamp).ToList();
    }

    public Task<HistoryEntry> RecordAsync(ModuleId module, string title, string detail, bool canUndo, CancellationToken ct) =>
        // Entries recorded from outside the client services carry no undo recipe, so they can't be undone here.
        Task.FromResult(_rt.Record(module, title, detail));

    public async Task UndoAsync(string entryId, CancellationToken ct)
    {
        var rec = _rt.History.Find(entryId);
        if (rec is null && entryId.StartsWith("run:", StringComparison.Ordinal))
            rec = new LocalHistoryRecord(entryId, _rt.Now, ModuleId.Tweaks, "", "", UndoKind.JournalRun, entryId["run:".Length..]);
        if (rec is null && entryId.StartsWith("lrun:", StringComparison.Ordinal))
            rec = new LocalHistoryRecord(entryId, _rt.Now, ModuleId.Tweaks, "", "", UndoKind.LocalRun, entryId["lrun:".Length..]);
        if (rec is null) throw new InvalidOperationException(L.T("HistoryGone"));
        if (rec.Undone || !rec.CanUndo || rec.UndoArg is null) throw new InvalidOperationException(L.T("HistoryCantUndo"));

        switch (rec.UndoKind)
        {
            case UndoKind.JournalRun:
            {
                var r = await _rt.Helper.CallAsync((c, t) => c.UndoRunAsync(rec.UndoArg, null, t), ct).ConfigureAwait(false);
                ThrowIfIncomplete(r.Restored, Failures(r.Failures));
                break;
            }
            case UndoKind.LocalRun:
            {
                var r = await _rt.LocalTweaks.UndoAsync(rec.UndoArg, ct).ConfigureAwait(false);
                ThrowIfIncomplete(r.Restored, Failures(r.Failures));
                break;
            }
            case UndoKind.SplitRun:
            {
                // Applied helper first, then here: undone the other way round.
                var (helperRun, localRun) = SplitRun.Parse(rec.UndoArg);
                // Both halves or neither: without the helper, stop before the local half is put back.
                await _rt.Helper.HelloAsync(ct).ConfigureAwait(false);
                var mine = await _rt.LocalTweaks.UndoAsync(localRun, ct).ConfigureAwait(false);
                var failures = Failures(mine.Failures).ToList();
                var restored = mine.Restored;
                var theirs = await _rt.Helper.CallAsync((c, t) => c.UndoRunAsync(helperRun, null, t), ct).ConfigureAwait(false);
                failures.AddRange(Failures(theirs.Failures));
                ThrowIfIncomplete(restored + theirs.Restored, failures);
                break;
            }
            case UndoKind.HeldCleanup:
            {
                var r = await _rt.Holds.RestoreAsync(rec.UndoArg, ct).ConfigureAwait(false);
                if (r.Stuck > 0)
                    throw new UserMessageException(L.T("HistoryHeldStuck", L.Plural("HoldsPutBackFiles", r.Restored), L.Plural("HoldsStuckFiles", r.Stuck)));
                break;
            }
            case UndoKind.Startup:
            {
                var (id, enabled) = StartupUndo.Parse(rec.UndoArg);
                await Task.Run(() => _rt.System.Startup.SetEnabled(id, enabled), ct).ConfigureAwait(false);
                break;
            }
            default:
                throw new InvalidOperationException(L.T("HistoryCantUndo"));
        }

        // Journal runs with no local line take their "undone" state from the journal itself.
        if (_rt.History.Find(entryId) is not null) _rt.History.MarkUndone(entryId);
        _rt.RaiseHistoryChanged();
    }

    /// <summary>One step undo couldn't put back. Unfinished: its run was cut off and the setting has changed since
    /// (helper code <c>notRestoredUnfinished</c>, or the local journal's <c>Unfinished</c>), so it was left alone.</summary>
    internal sealed record UndoFailure(string Error, bool Unfinished);

    internal static IReadOnlyList<UndoFailure> Failures(IEnumerable<Ipc.TweakOutcome> failures) =>
        failures.Select(f => new UndoFailure(f.Error ?? "", f.Code == Ipc.TweakOutcomeCode.NotRestoredUnfinished)).ToList();

    internal static IReadOnlyList<UndoFailure> Failures(IEnumerable<Spruce.Core.Journal.UndoFailure> failures) =>
        failures.Select(f => new UndoFailure(f.Error, f.Unfinished)).ToList();

    /// <summary>The sentence for an undo that put back only part of a change (UserMessages.UndoIncomplete).</summary>
    internal static string IncompleteMessage(int restored, IReadOnlyList<UndoFailure> failures) =>
        UserMessages.UndoIncomplete(restored, failures.Count, failures.Count(f => f.Unfinished),
            failures.FirstOrDefault(f => !f.Unfinished)?.Error);

    private void ThrowIfIncomplete(int restored, IReadOnlyList<UndoFailure> failures)
    {
        if (failures.Count == 0) return;
        _rt.RaiseHistoryChanged();
        throw new UserMessageException(IncompleteMessage(restored, failures));
    }
}

/// <summary>Undo recipe for a startup switch: "&lt;0|1&gt;:&lt;item id&gt;" = set the item back to that state.</summary>
internal static class StartupUndo
{
    public static string Make(string id, bool restoreEnabled) => (restoreEnabled ? "1:" : "0:") + id;

    public static (string Id, bool Enabled) Parse(string arg) =>
        arg.Length > 2 && arg[1] == ':' ? (arg[2..], arg[0] == '1') : throw new InvalidOperationException(L.T("HistoryCantUndo"));
}
