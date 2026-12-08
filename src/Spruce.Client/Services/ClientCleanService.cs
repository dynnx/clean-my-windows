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
        var snap = rt.Cleanup.Last ?? throw new InvalidOperationException(L.T("ScanFirstClean"));
        var r = await rt.Cleanup.CleanAsync(snap, itemIds, e => CleanupEngine.CardFor(e.Rule), progress, ModuleId.Cleanup, ct).ConfigureAwait(false);
        return new CleanResult(r.FreedBytes, r.ItemsCleaned, r.Held is null ? 0 : rt.Options.HoldDays, r.HistoryId, r.HeldBytes, r.HeldUntil);
    }

    /// <summary>Held cleanups on both sides (the user's own hold and the helper's), one row per cleanup.</summary>
    public Task<IReadOnlyList<HeldCleanup>> GetHeldAsync(CancellationToken ct) => rt.Holds.ListAsync(ct);

    /// <summary>Puts back the files of one held cleanup (<see cref="State.HeldRef"/> id), wherever they are held.</summary>
    public async Task RestoreAsync(string heldId, CancellationToken ct)
    {
        var r = await rt.Holds.RestoreAsync(heldId, ct).ConfigureAwait(false);
        if (r.Stuck > 0) throw new InvalidOperationException(CleanupHolds.StuckMessage(r));
        rt.Holds.MarkRestored(heldId);
    }
}
