using System.Diagnostics;
using System.Runtime.Versioning;
using Microsoft.Win32;
using Spruce.Core.Abstractions;

namespace Spruce.Windows;

/// <summary>
/// Microsoft Defender. Status and threats are read from WMI (root\Microsoft\Windows\Defender: MSFT_MpComputerStatus,
/// MSFT_MpThreat, MSFT_MpThreatDetection). Scans and signature updates run MpCmdRun.exe (documented, stable switches).
/// Threat removal runs the Remove-MpThreat cmdlet (fixed command line, no input). When a third-party antivirus has
/// taken over, the namespace is missing or AntivirusEnabled is false and Available reports false.
/// </summary>
[SupportedOSPlatform("windows10.0.19041.0")]
public sealed class WinDefender(IProcessRunner runner) : IDefender
{
    private const string Scope = @"\\.\root\Microsoft\Windows\Defender";

    // Typical durations, used only to move the progress ring: MpCmdRun reports no progress.
    private static readonly TimeSpan QuickEstimate = TimeSpan.FromMinutes(3);
    private static readonly TimeSpan FullEstimate = TimeSpan.FromMinutes(60);

    public Task<DefenderStatus> GetStatusAsync(CancellationToken ct) => Task.Run(() =>
    {
        var rows = Wmi.Query(Scope, "SELECT * FROM MSFT_MpComputerStatus");
        try
        {
            var s = rows.FirstOrDefault();
            if (s is null) return new DefenderStatus(false, false, null, null, null);
            return new DefenderStatus(
                Available: Wmi.Bool(Wmi.Prop(s, "AntivirusEnabled")),
                RealTimeOn: Wmi.Bool(Wmi.Prop(s, "RealTimeProtectionEnabled")),
                SignaturesUpdatedUtc: Wmi.CimDate(Wmi.Prop(s, "AntivirusSignatureLastUpdated")),
                EngineVersion: Wmi.Prop(s, "AMEngineVersion") as string,
                LastQuickScanUtc: Wmi.CimDate(Wmi.Prop(s, "QuickScanEndTime")));
        }
        finally { Wmi.DisposeAll(rows); }
    }, ct);

    public async Task ScanAsync(DefenderScanKind kind, IProgress<double>? progress, CancellationToken ct)
    {
        var exe = MpCmdRun() ?? throw new InvalidOperationException("Microsoft Defender (MpCmdRun.exe) was not found.");
        var estimate = kind == DefenderScanKind.Full ? FullEstimate : QuickEstimate;
        var limit = kind == DefenderScanKind.Full ? TimeSpan.FromHours(24) : TimeSpan.FromHours(2);
        progress?.Report(0);

        using var ticker = new CancellationTokenSource();
        var sw = Stopwatch.StartNew();
        var tick = progress is null ? Task.CompletedTask : Task.Run(async () =>
        {
            try
            {
                while (!ticker.Token.IsCancellationRequested)
                {
                    await Task.Delay(1000, ticker.Token).ConfigureAwait(false);
                    // Approaches 95% asymptotically; the real end reports 100%.
                    var x = sw.Elapsed.TotalSeconds / estimate.TotalSeconds;
                    progress.Report(0.95 * (1 - Math.Exp(-2 * x)));
                }
            }
            catch (OperationCanceledException) { }
        }, CancellationToken.None);

        try
        {
            var args = new[] { "-Scan", "-ScanType", kind == DefenderScanKind.Full ? "2" : "1" };
            var r = await runner.RunAsync(exe, args, limit, ct).ConfigureAwait(false);
            // 0 = clean, 2 = threats found (they show up in GetThreatsAsync). Anything else is a failed scan.
            if (r.ExitCode is not (0 or 2))
                throw new InvalidOperationException($"Defender scan failed (exit {r.ExitCode}): {FirstLine(r.StdOut + r.StdErr)}");
        }
        catch (OperationCanceledException)
        {
            // Killing MpCmdRun does not stop the scan inside the Defender service; ask it to cancel.
            try { await runner.RunAsync(exe, ["-Scan", "-Cancel"], TimeSpan.FromSeconds(30), CancellationToken.None).ConfigureAwait(false); }
            catch (Exception ex) when (ex is IOException or InvalidOperationException) { }
            throw;
        }
        finally
        {
            await ticker.CancelAsync().ConfigureAwait(false);
            await tick.ConfigureAwait(false);
        }
        progress?.Report(1);
    }

    public Task<IReadOnlyList<DefenderThreat>> GetThreatsAsync(CancellationToken ct) => Task.Run<IReadOnlyList<DefenderThreat>>(() =>
    {
        // Detections tell us whether a threat is still active and which files it touched.
        var detections = Wmi.Query(Scope, "SELECT ThreatID, Resources, ThreatStatusID FROM MSFT_MpThreatDetection");
        var threats = Wmi.Query(Scope, "SELECT ThreatID, ThreatName, SeverityID, IsActive, Resources FROM MSFT_MpThreat");
        try
        {
            var resourcesById = new Dictionary<long, HashSet<string>>();
            foreach (var d in detections)
            {
                if (ToLong(Wmi.Prop(d, "ThreatID")) is not { } id) continue;
                if (!resourcesById.TryGetValue(id, out var set)) resourcesById[id] = set = new(StringComparer.OrdinalIgnoreCase);
                if (Wmi.Prop(d, "Resources") is string[] res) set.UnionWith(res.Where(r => !string.IsNullOrWhiteSpace(r)));
            }

            var list = new List<DefenderThreat>();
            foreach (var t in threats)
            {
                if (ToLong(Wmi.Prop(t, "ThreatID")) is not { } id) continue;
                var resources = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                if (Wmi.Prop(t, "Resources") is string[] res) resources.UnionWith(res.Where(r => !string.IsNullOrWhiteSpace(r)));
                if (resourcesById.TryGetValue(id, out var more)) resources.UnionWith(more);
                list.Add(new DefenderThreat(
                    id,
                    Wmi.Prop(t, "ThreatName") as string ?? $"Threat {id}",
                    Severity(Wmi.Prop(t, "SeverityID")),
                    resources.ToList(),
                    Wmi.Bool(Wmi.Prop(t, "IsActive"))));
            }
            return list;
        }
        finally
        {
            Wmi.DisposeAll(detections);
            Wmi.DisposeAll(threats);
        }
    }, ct);

    public async Task<bool> RemoveThreatsAsync(CancellationToken ct)
    {
        var r = await runner.RunAsync(WinPaths.PowerShell,
            ["-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-Command", "$ErrorActionPreference='Stop'; Remove-MpThreat"],
            TimeSpan.FromMinutes(10), ct).ConfigureAwait(false);
        if (r.ExitCode != 0) return false;
        var left = await GetThreatsAsync(ct).ConfigureAwait(false);
        return !left.Any(t => t.Active);
    }

    public async Task<bool> UpdateSignaturesAsync(CancellationToken ct)
    {
        var exe = MpCmdRun();
        if (exe is null) return false;
        var r = await runner.RunAsync(exe, ["-SignatureUpdate"], TimeSpan.FromMinutes(15), ct).ConfigureAwait(false);
        return r.ExitCode == 0;
    }

    // ---------- helpers ----------

    /// <summary>The current platform's MpCmdRun.exe (InstallLocation points at ...\Platform\&lt;version&gt;\), else the
    /// inbox copy in Program Files.</summary>
    internal static string? MpCmdRun()
    {
        using var hklm = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
        using var key = hklm.OpenSubKey(@"SOFTWARE\Microsoft\Windows Defender", writable: false);
        if (key?.GetValue("InstallLocation") is string dir && !string.IsNullOrWhiteSpace(dir))
        {
            var p = Path.Combine(Environment.ExpandEnvironmentVariables(dir), "MpCmdRun.exe");
            if (Path.IsPathFullyQualified(p) && File.Exists(p)) return p;
        }
        var inbox = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Windows Defender", "MpCmdRun.exe");
        return File.Exists(inbox) ? inbox : null;
    }

    private static string Severity(object? id) => ToLong(id) switch
    {
        1 => "Low",
        2 => "Moderate",
        4 => "High",
        5 => "Severe",
        _ => "Unknown",
    };

    private static long? ToLong(object? v) => v switch
    {
        long l => l,
        ulong ul => unchecked((long)ul),
        int i => i,
        uint u => u,
        short s => s,
        ushort us => us,
        byte b => b,
        sbyte sb => sb,
        string str when long.TryParse(str, out var parsed) => parsed,
        _ => null,
    };

    private static string FirstLine(string s) => s.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).FirstOrDefault() ?? "";
}
