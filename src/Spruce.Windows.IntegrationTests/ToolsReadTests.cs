using Spruce.Core.Tools;

namespace Spruce.Windows.IntegrationTests;

/// <summary>
/// Read-only checks of the My Tools readers on real Windows. Nothing is changed.
/// Proves: NtQueryTimerResolution answers in milliseconds, DNS adapters read without throwing, powercfg /qh parses the
/// core parking settings of the active plan (by position, so a localized Windows works), and live console output from
/// a System32 program arrives as decoded lines.
/// Can't prove: setDns / setCoreParking / writeHosts themselves (they would change the machine; the Core tests cover
/// their journal and undo with fakes).
/// </summary>
public sealed class ToolsReadTests
{
    [WindowsFact]
    public void Timer_resolution_reads_in_milliseconds()
    {
        var t = WinTimer.Query();
        Assert.NotNull(t);
        Assert.InRange(t.FinestMs, 0.01, 20);
        Assert.InRange(t.CoarsestMs, t.FinestMs, 100);
        Assert.InRange(t.CurrentMs, t.FinestMs, t.CoarsestMs);
    }

    [WindowsFact]
    public void Dns_adapters_read_without_throwing()
    {
        var adapters = new WinDnsSettings(new WinProcessRunner()).ActiveAdapters();
        Assert.All(adapters, a =>
        {
            Assert.False(string.IsNullOrWhiteSpace(a.AdapterId));
            Assert.All(a.V4Servers, s => Assert.True(HostsFile.IsValidAddress(s), s));
        });
    }

    [WindowsFact]
    public void Powercfg_reads_core_parking_on_the_active_plan()
    {
        var power = new PowercfgSettings(new WinProcessRunner());
        Assert.NotNull(power.ActiveScheme());
        // Hidden on some plans and virtual machines: then null, which the tool shows as "not supported".
        if (power.Query("SCHEME_CURRENT", PowercfgSettings.SubProcessor, PowercfgSettings.CpMinCores) is { } min)
            Assert.InRange(min.Ac, 0u, 100u);
    }

    [WindowsFact]
    public async Task Console_output_streams_as_lines()
    {
        var lines = new List<string>();
        var ipconfig = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "ipconfig.exe");
        var r = await new WinProcessRunner().RunStreamingAsync(ipconfig, [], TimeSpan.FromSeconds(30), (l, _) => { lock (lines) lines.Add(l); }, default);
        Assert.Equal(0, r.ExitCode);
        Assert.Contains(lines, l => l.Contains("Windows IP", StringComparison.OrdinalIgnoreCase) || l.Trim().Length > 0);
        Assert.DoesNotContain(lines, l => l.Contains('\0'));
    }
}
