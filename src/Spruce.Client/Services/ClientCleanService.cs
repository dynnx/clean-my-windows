using Spruce.Presentation.Infrastructure;
using Spruce.Presentation.Models;
using Spruce.Presentation.Services;

namespace Spruce.Client.Services;

/// <summary>Cleaning outside the module flow, and the 7-day "Undo cleanup" hold.</summary>
public sealed class ClientCleanService(ClientRuntime rt) : ICleanService
{
    /// <summary>Cleans rows of the latest Cleanup scan (item ids from <see cref="ClientScanService"/>).</summary>
    public async Task<CleanResult> CleanAsync(IReadOnlyCollection<string> itemIds, IProgress<RunProgress>? progress, CancellationToken ct)
    {
        var snap = rt.Cleanup.Last ?? throw new InvalidOperationException("Scan first, then clean.");
        var r = await rt.Cleanup.CleanAsync(snap, itemIds, e => CleanupEngine.CardFor(e.Rule), progress, ModuleId.Cleanup, ct).ConfigureAwait(false);
        return new CleanResult(r.FreedBytes, r.ItemsCleaned, r.Held is null ? 0 : rt.Options.HoldDays, r.HistoryId);
    }

    public Task<IReadOnlyList<HeldCleanup>> GetHeldAsync(CancellationToken ct) =>
        Task.Run(() => rt.Holding.List(rt.Time.GetUtcNow()), ct);

    public async Task RestoreAsync(string heldId, CancellationToken ct)
    {
        var r = await Task.Run(() => rt.Holding.Restore(heldId), ct).ConfigureAwait(false);
        var entry = rt.History.All().FirstOrDefault(h => h.UndoKind == State.UndoKind.HeldCleanup && h.UndoArg == heldId);
        if (entry is not null && r.Conflicts == 0 && r.Failed == 0)
        {
            rt.History.MarkUndone(entry.Id);
            rt.RaiseHistoryChanged();
        }
        if (r.Conflicts > 0 || r.Failed > 0)
            throw new InvalidOperationException(
                $"Put back {Format.Plural(r.Restored, "file")}. {Format.Plural(r.Conflicts + r.Failed, "file")} couldn't go back because something new is in their place or they are in use; they stay held.");
    }
}
