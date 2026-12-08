using System.Runtime.CompilerServices;
using Spruce.Presentation.Infrastructure;
using Spruce.Presentation.Models;
using Spruce.Presentation.Services;

namespace Spruce.Client.Services;

/// <summary>The tray's live tiles, sampled in-process (no admin needed): CPU, memory, network and battery from the
/// machine; the system drive; the Recycle Bin size every 10th sample; Defender's state once a minute.
/// "Free up RAM" goes to the helper (emptying the standby list needs admin rights).</summary>
public sealed class ClientSystemStatusService(ClientRuntime rt) : ISystemStatusService
{
    public async IAsyncEnumerable<SystemMetrics> WatchAsync(TimeSpan interval, [EnumeratorCancellation] CancellationToken ct)
    {
        if (interval < TimeSpan.FromMilliseconds(250)) interval = TimeSpan.FromMilliseconds(250);
        long recycle = 0;
        var defenderOk = true;
        var lastDefender = DateTimeOffset.MinValue;
        var n = 0;
        while (!ct.IsCancellationRequested)
        {
            var now = rt.Time.GetUtcNow();
            if (now - lastDefender > TimeSpan.FromMinutes(1))
            {
                lastDefender = now;
                try
                {
                    var s = await rt.System.Defender.GetStatusAsync(ct).ConfigureAwait(false);
                    defenderOk = !s.Available || s.RealTimeOn;   // "Defender off" only when it is there and switched off
                }
                catch (Exception e) when (e is not OperationCanceledException) { }
            }

            var readBin = n++ % 10 == 0;
            var prev = recycle;
            var (sample, bin) = await Task.Run(() => Sample(readBin, prev), ct).ConfigureAwait(false);
            recycle = bin;
            yield return sample with { DefenderOk = defenderOk, Timestamp = rt.Now };

            try { await Task.Delay(interval, rt.Time, ct).ConfigureAwait(false); }
            catch (OperationCanceledException) { yield break; }
        }
    }

    private (SystemMetrics Metrics, long RecycleBytes) Sample(bool readRecycleBin, long recycle)
    {
        var m = rt.System.Machine.Sample();
        long free = 0, total = 0;
        try
        {
            var d = rt.System.Machine.Drives().FirstOrDefault(x => x.IsSystem);
            if (d is not null) { free = d.FreeBytes; total = d.TotalBytes; }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        if (readRecycleBin)
        {
            try { recycle = rt.System.RecycleBin.Query().SizeBytes; }
            catch (Exception e) when (e is not OperationCanceledException) { }
        }
        return (new SystemMetrics(rt.Now, Math.Round(m.CpuPercent, 1), m.MemoryUsedBytes, m.MemoryTotalBytes, free, total,
            m.NetUpBytesPerSec, m.NetDownBytesPerSec, m.BatteryPercent, m.OnBattery == false && m.BatteryPercent is not null, true, recycle), recycle);
    }

    public async Task<long> FreeRamAsync(CancellationToken ct)
    {
        var before = rt.Standby?.StandbyBytes();
        var r = await rt.Helper.CallAsync((c, t) => c.TrimStandbyMemoryAsync(t), ct).ConfigureAwait(false);
        if (!r.Ok) throw new InvalidOperationException(r.Detail ?? L.T("StatusFreeRamFailed"));
        var after = rt.Standby?.StandbyBytes();
        return before is { } b && after is { } a ? Math.Max(0, b - a) : 0;
    }
}
