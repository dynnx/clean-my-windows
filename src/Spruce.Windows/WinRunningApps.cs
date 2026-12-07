using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.Versioning;
using Spruce.Core.Abstractions;

namespace Spruce.Windows;

/// <summary>
/// Running processes. CPU% comes from two samples of TotalProcessorTime about 400 ms apart, divided by the number of
/// logical processors (so 100% = the whole machine, like Task Manager). Processes the account cannot open count as 0%.
/// </summary>
[SupportedOSPlatform("windows10.0.19041.0")]
public sealed class WinRunningApps : IRunningApps
{
    private static readonly TimeSpan SampleInterval = TimeSpan.FromMilliseconds(400);

    public bool IsRunning(string processName)
    {
        if (string.IsNullOrWhiteSpace(processName)) return false;
        var name = processName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? processName[..^4] : processName;
        var procs = Process.GetProcessesByName(name);
        try { return procs.Length > 0; }
        finally { foreach (var p in procs) p.Dispose(); }
    }

    public IReadOnlyList<RunningApp> TopByUsage(int count)
    {
        if (count <= 0) return [];
        var self = Environment.ProcessId;
        var procs = Process.GetProcesses().Where(p => p.Id > 4 && p.Id != self).ToArray(); // skip Idle (0), System (4), us
        try
        {
            var first = new Dictionary<int, TimeSpan>();
            foreach (var p in procs)
                if (TryCpu(p) is { } t) first[p.Id] = t;
            var sw = Stopwatch.StartNew();
            Thread.Sleep(SampleInterval);
            var elapsed = sw.Elapsed.TotalMilliseconds * Environment.ProcessorCount;

            var list = new List<RunningApp>(procs.Length);
            foreach (var p in procs)
            {
                double cpu = 0;
                if (first.TryGetValue(p.Id, out var t0) && TryCpu(p) is { } t1 && elapsed > 0)
                    cpu = Math.Clamp((t1 - t0).TotalMilliseconds / elapsed * 100.0, 0, 100);
                long ws;
                string? title;
                try
                {
                    p.Refresh();
                    if (p.HasExited) continue;
                    ws = p.WorkingSet64;
                    title = string.IsNullOrWhiteSpace(p.MainWindowTitle) ? null : p.MainWindowTitle;
                }
                catch (InvalidOperationException) { continue; } // exited between samples
                catch (Win32Exception) { ws = 0; title = null; }
                catch (NotSupportedException) { continue; }
                list.Add(new RunningApp(p.Id, p.ProcessName, title, cpu, ws));
            }
            return list.OrderByDescending(a => a.CpuPercent).ThenByDescending(a => a.WorkingSetBytes).Take(count).ToList();
        }
        finally { foreach (var p in procs) p.Dispose(); }
    }

    /// <summary>Asks the app to close its main window (WM_CLOSE), as if the user clicked X. Never kills.</summary>
    public bool TryQuit(int processId)
    {
        if (processId <= 4 || processId == Environment.ProcessId) return false;
        try
        {
            using var p = Process.GetProcessById(processId);
            return p.CloseMainWindow();
        }
        catch (ArgumentException) { return false; }        // not running
        catch (InvalidOperationException) { return false; } // exited
        catch (Win32Exception) { return false; }
    }

    private static TimeSpan? TryCpu(Process p)
    {
        try { return p.TotalProcessorTime; }
        catch (Win32Exception) { return null; }            // access denied (protected / other session)
        catch (InvalidOperationException) { return null; } // exited
        catch (NotSupportedException) { return null; }
    }
}
