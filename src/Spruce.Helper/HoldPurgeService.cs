namespace Spruce.Helper;

/// <summary>Purges expired holds when the helper starts and every <see cref="Interval"/> after that (polish plan 0.3).
/// Takes <see cref="HelperState.HoldGate"/>, the lock cleanJunk's purge and restoreHolding also take, so a hold is never
/// deleted while it is being restored.</summary>
internal sealed class HoldPurgeService(HelperState state, ILogger<HoldPurgeService> log) : BackgroundService
{
    public static readonly TimeSpan Interval = TimeSpan.FromDays(1);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await state.HoldGate.WaitAsync(stoppingToken).ConfigureAwait(false);
                try
                {
                    var n = HoldPurge.PurgeExpired(HelperPaths.HoldingDir, state.Time.GetUtcNow(), HelperPaths.PurgeClock);
                    if (n > 0) log.LogInformation("Purged {Count} expired hold folders", n);
                }
                finally
                {
                    state.HoldGate.Release();
                }
                await Task.Delay(Interval, state.Time, stoppingToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
        }
    }
}
