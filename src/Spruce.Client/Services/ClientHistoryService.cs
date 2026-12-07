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
/// change made on both sides is undone on both, this side first. Held cleanups are undone by moving the files back
/// (from the user's own hold, the helper's, or both); startup changes by switching the item back.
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

    public async Task<IReadOnlyList<HistoryEntry>> GetEntriesAsync(CancellationToken ct)
    {
        var local = _rt.History.All();
        IReadOnlyList<Ipc.RunSummary> runs = [];
        try { runs = (await _rt.Helper.CallAsync((c, t) => c.ListRunsAsync(t), ct).ConfigureAwait(false)).Runs; }
        catch (InvalidOperationException) { /* helper down: the file alone */ }
        return Merge(local, runs);
    }

    /// <summary>Local entries with journal "undone" state applied, plus journal runs with no local entry. Newest first.</summary>
    public static IReadOnlyList<HistoryEntry> Merge(IReadOnlyList<LocalHistoryRecord> local, IReadOnlyList<Ipc.RunSummary> runs)
    {
        var byRun = runs.ToDictionary(r => r.RunId, StringComparer.Ordinal);
        var list = new List<HistoryEntry>(local.Count + runs.Count);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var r in local)
        {
            var e = r.ToEntry();
            if (r.UndoKind == UndoKind.JournalRun && r.UndoArg is { } runId)
            {
                seen.Add(runId);
                if (byRun.TryGetValue(runId, out var run) && run.Undone) e = e with { Undone = true };
            }
            // Its helper half is this entry's too (its "undone" state stays the entry's own: the local half may not be).
            else if (r.UndoKind == UndoKind.SplitRun && r.UndoArg is { } split && split.IndexOf('|', StringComparison.Ordinal) is > 0 and var bar)
                seen.Add(split[..bar]);
            list.Add(e);
        }
        foreach (var run in runs.Where(r => !seen.Contains(r.RunId)))
            list.Add(new HistoryEntry(LocalHistory.RunEntryId(run.RunId), run.StartedUtc.ToLocalTime(), ModuleId.Tweaks,
                $"{run.Kind}: {Format.Plural(run.ItemCount, "change")}", "Made by Spruce on this PC", true, run.Undone));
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
        if (rec is null) throw new InvalidOperationException("That change is no longer in the history.");
        if (rec.Undone || !rec.CanUndo || rec.UndoArg is null) throw new InvalidOperationException("That change can't be undone.");

        switch (rec.UndoKind)
        {
            case UndoKind.JournalRun:
            {
                var r = await _rt.Helper.CallAsync((c, t) => c.UndoRunAsync(rec.UndoArg, null, t), ct).ConfigureAwait(false);
                ThrowIfIncomplete(r.Restored, r.Failures.Select(f => f.Error ?? "").ToList());
                break;
            }
            case UndoKind.LocalRun:
            {
                var r = await _rt.LocalTweaks.UndoAsync(rec.UndoArg, ct).ConfigureAwait(false);
                ThrowIfIncomplete(r.Restored, r.Failures.Select(f => f.Error).ToList());
                break;
            }
            case UndoKind.SplitRun:
            {
                // Applied helper first, then here: undone the other way round.
                var (helperRun, localRun) = SplitRun.Parse(rec.UndoArg);
                var mine = await _rt.LocalTweaks.UndoAsync(localRun, ct).ConfigureAwait(false);
                var errors = mine.Failures.Select(f => f.Error).ToList();
                var restored = mine.Restored;
                var theirs = await _rt.Helper.CallAsync((c, t) => c.UndoRunAsync(helperRun, null, t), ct).ConfigureAwait(false);
                errors.AddRange(theirs.Failures.Select(f => f.Error ?? ""));
                ThrowIfIncomplete(restored + theirs.Restored, errors);
                break;
            }
            case UndoKind.HeldCleanup:
            {
                var r = await _rt.Holds.RestoreAsync(rec.UndoArg, ct).ConfigureAwait(false);
                if (r.Stuck > 0)
                    throw new InvalidOperationException($"Put back {Format.Plural(r.Restored, "file")}; {Format.Plural(r.Stuck, "file")} couldn't go back and stay held.");
                break;
            }
            case UndoKind.Startup:
            {
                var (id, enabled) = StartupUndo.Parse(rec.UndoArg);
                await Task.Run(() => _rt.System.Startup.SetEnabled(id, enabled), ct).ConfigureAwait(false);
                break;
            }
            default:
                throw new InvalidOperationException("That change can't be undone.");
        }

        // Journal runs with no local line take their "undone" state from the journal itself.
        if (_rt.History.Find(entryId) is not null) _rt.History.MarkUndone(entryId);
        _rt.RaiseHistoryChanged();
    }

    private void ThrowIfIncomplete(int restored, IReadOnlyList<string> errors)
    {
        if (errors.Count == 0) return;
        _rt.RaiseHistoryChanged();
        throw new InvalidOperationException(
            $"Put back {Format.Plural(restored, "change")}; {Format.Plural(errors.Count, "change")} couldn't be undone: {errors[0]} To go back fully, use System Restore (Spruce makes or reuses a restore point before bigger changes; small registry-only changes may not have one).");
    }
}

/// <summary>Undo recipe for a startup switch: "&lt;0|1&gt;:&lt;item id&gt;" = set the item back to that state.</summary>
internal static class StartupUndo
{
    public static string Make(string id, bool restoreEnabled) => (restoreEnabled ? "1:" : "0:") + id;

    public static (string Id, bool Enabled) Parse(string arg) =>
        arg.Length > 2 && arg[1] == ':' ? (arg[2..], arg[0] == '1') : throw new InvalidOperationException("That change can't be undone.");
}
