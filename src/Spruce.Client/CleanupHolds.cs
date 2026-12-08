using Spruce.Client.State;
using Spruce.Ipc;
using M = Spruce.Presentation.Models;

namespace Spruce.Client;

/// <summary>
/// The 7-day "Undo cleanup" across both sides. One cleanup can hold files in two places: the user's own junk in
/// %LocalAppData%\Clean My Windows\Holding (<see cref="HoldingStore"/>), and system junk the helper cleaned in
/// %ProgramData%\Clean My Windows\holding (listHoldings / restoreHolding, the caller's own holds or, for an administrator, all).
/// A held cleanup's id is a <see cref="HeldRef"/>, the same string the history entry carries, so "Undo cleanup" and the
/// history's Undo put back the same files.
/// </summary>
internal sealed class CleanupHolds(ClientRuntime rt)
{
    /// <summary>Current holds, newest first. A cleanup that held files on both sides is one row. When the helper can't
    /// be reached its holds are left out (they stay held and show up again later).</summary>
    public async Task<IReadOnlyList<M.HeldCleanup>> ListAsync(CancellationToken ct)
    {
        var local = await Task.Run(() => rt.Holding.List(rt.Time.GetUtcNow()), ct).ConfigureAwait(false);
        var helper = await HelperHoldsAsync(ct).ConfigureAwait(false) ?? [];
        return Combine(local, helper, rt.History.All());
    }

    /// <summary>The helper's holds, or null when it can't list them (not running, an older helper).</summary>
    public async Task<IReadOnlyList<HoldingInfo>?> HelperHoldsAsync(CancellationToken ct)
    {
        try { return (await rt.Helper.CallAsync((c, t) => c.ListHoldingsAsync(t), ct).ConfigureAwait(false)).Holdings; }
        catch (InvalidOperationException) { return null; }
    }

    /// <summary>Joins the two halves of each cleanup the history knows about; every other hold is a row of its own.</summary>
    public static IReadOnlyList<M.HeldCleanup> Combine(IReadOnlyList<M.HeldCleanup> local, IReadOnlyList<HoldingInfo> helper,
        IReadOnlyList<LocalHistoryRecord> history)
    {
        var localById = local.ToDictionary(h => h.Id, StringComparer.Ordinal);
        var helperById = helper.Where(h => h.ItemCount > 0).GroupBy(h => h.RunId, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
        var list = new List<M.HeldCleanup>();
        foreach (var rec in history.Where(r => r.UndoKind == UndoKind.HeldCleanup && !r.Undone && r.UndoArg is not null))
        {
            if (!HeldRef.TryParse(rec.UndoArg!, out var l, out var h) || l is null || h is null) continue;
            if (!localById.TryGetValue(l, out var lh) || !helperById.TryGetValue(h, out var hh)) continue;
            localById.Remove(l);
            helperById.Remove(h);
            list.Add(Join(lh, hh));
        }
        list.AddRange(localById.Values);
        list.AddRange(helperById.Values.Select(FromHelper));
        return list.OrderByDescending(h => h.CleanedAt).ToList();
    }

    public static M.HeldCleanup FromHelper(HoldingInfo h) => new(HeldRef.Make(null, h.RunId), h.HeldUtc, h.TotalBytes, h.ItemCount, h.ExpiresUtc);

    /// <summary>One row for a cleanup that held files on both sides.</summary>
    public static M.HeldCleanup Join(M.HeldCleanup local, HoldingInfo helper) => new(
        HeldRef.Make(local.Id, helper.RunId),
        local.CleanedAt < helper.HeldUtc ? local.CleanedAt : helper.HeldUtc,
        local.Bytes + helper.TotalBytes,
        local.ItemCount + helper.ItemCount,
        local.ExpiresAt < helper.ExpiresUtc ? local.ExpiresAt : helper.ExpiresUtc);

    /// <summary>Restored: files put back. Stuck: files that stay held (something is at their place again, or they are in use).</summary>
    public sealed record Outcome(int Restored, int Stuck);

    /// <summary>Puts back every file of a held cleanup, on both sides. A half that is already gone (restored before,
    /// expired) is skipped; when nothing at all is held any more this throws.</summary>
    public async Task<Outcome> RestoreAsync(string heldId, CancellationToken ct)
    {
        if (!HeldRef.TryParse(heldId, out var localId, out var helperRunId)) throw Gone();
        int restored = 0, stuck = 0;
        var found = false;
        if (localId is not null)
        {
            try
            {
                var r = await Task.Run(() => rt.Holding.Restore(localId), ct).ConfigureAwait(false);
                restored += r.Restored;
                stuck += r.Conflicts + r.Failed;
                found = true;
            }
            catch (InvalidOperationException) when (helperRunId is not null) { /* this half is gone; the helper's may not be */ }
        }
        if (helperRunId is not null)
        {
            try
            {
                var r = await rt.Helper.CallAsync((c, t) => c.RestoreHoldingAsync(helperRunId, null, null, t), ct).ConfigureAwait(false);
                restored += r.Restored;
                stuck += r.Occupied + r.Failed;
                found = true;
            }
            catch (InvalidOperationException e) when (e.InnerException is HelperException { Code: IpcErrorCode.NotFound })
            {
                if (!found) throw Gone();
            }
        }
        if (!found) throw Gone();
        return new Outcome(restored, stuck);
    }

    /// <summary>After a full restore: marks every history entry that held these files as undone.</summary>
    public void MarkRestored(string heldId)
    {
        if (!HeldRef.TryParse(heldId, out var l, out var h)) return;
        var changed = false;
        foreach (var rec in rt.History.All().Where(r => r.UndoKind == UndoKind.HeldCleanup && !r.Undone && r.UndoArg is not null))
        {
            if (!HeldRef.TryParse(rec.UndoArg!, out var rl, out var rh)) continue;
            if ((rl is not null && rl == l) || (rh is not null && rh == h))
            {
                rt.History.MarkUndone(rec.Id);
                changed = true;
            }
        }
        if (changed) rt.RaiseHistoryChanged();
    }

    public static string StuckMessage(Outcome r) =>
        $"Put back {Presentation.Infrastructure.Format.Plural(r.Restored, "file")}. {Presentation.Infrastructure.Format.Plural(r.Stuck, "file")} couldn't go back because something new is in their place or they are in use; they stay held.";

    private static InvalidOperationException Gone() => new("That cleanup is no longer held.");
}
