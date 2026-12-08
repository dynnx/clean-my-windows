using System.Diagnostics;
using System.Security.Principal;
using System.Text;
using Spruce.Presentation.Models;
using Spruce.Presentation.ViewModels;

namespace Spruce.App.Tray;

/// <summary>
/// Keeps the per-user Windows scheduled task for Scheduled care in step with Settings
/// (<see cref="ScheduledCareTaskDefinition"/>): replaced whenever the schedule changes and once at each start, removed
/// when Scheduled care is off. Runs schtasks.exe as the signed-in user (no administrator prompt), off the UI thread, one
/// call at a time; quick setting changes are coalesced. Failures are logged and the start-up check still catches
/// missed runs.
/// </summary>
public sealed class ScheduledCareTask
{
    private readonly ScheduleSettingsViewModel _schedule;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private int _version;

    public ScheduledCareTask(ScheduleSettingsViewModel schedule) => _schedule = schedule;

    /// <summary>Brings the task in line with the settings after a short pause (the menus change several values in a row).</summary>
    public async void SyncSoon(TimeSpan? delay = null)
    {
        var mine = Interlocked.Increment(ref _version);
        try
        {
            await Task.Delay(delay ?? TimeSpan.FromSeconds(1.5));
            if (mine != Volatile.Read(ref _version)) return; // a newer change will sync
            var (frequency, day, hour, battery) = (_schedule.Frequency, _schedule.Day, _schedule.Hour, _schedule.OnBattery);
            await Task.Run(() => Sync(frequency, day, hour, battery));
        }
        catch (Exception e)
        {
            CrashLog.Write("scheduled-task", e);
        }
    }

    private async Task Sync(ScheduleFrequency frequency, DayOfWeek day, int hour, bool onBattery)
    {
        await _gate.WaitAsync();
        try
        {
            using var identity = WindowsIdentity.GetCurrent();
            var sid = identity.User?.Value ?? throw new InvalidOperationException("No user SID.");
            var name = ScheduledCareTaskDefinition.TaskName(sid);
            var exe = Environment.ProcessPath ?? throw new InvalidOperationException("No process path.");
            var xml = ScheduledCareTaskDefinition.Build(frequency, day, hour, onBattery, exe, sid, DateTimeOffset.Now);
            if (xml is null)
            {
                // Off: remove it (exit code 1 = there was none).
                Run($"/Delete /TN \"{name}\" /F", allowNotFound: true);
                return;
            }
            var file = Path.Combine(Path.GetTempPath(), $"CleanMyWindows-task-{Guid.NewGuid():N}.xml");
            try
            {
                File.WriteAllText(file, xml, Encoding.Unicode);
                Run($"/Create /TN \"{name}\" /XML \"{file}\" /F", allowNotFound: false);
            }
            finally
            {
                try { File.Delete(file); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    private static void Run(string arguments, bool allowNotFound)
    {
        var psi = new ProcessStartInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "schtasks.exe"), arguments)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        using var p = Process.Start(psi) ?? throw new InvalidOperationException("schtasks.exe did not start.");
        var stdout = p.StandardOutput.ReadToEndAsync();
        var stderr = p.StandardError.ReadToEnd();
        if (!p.WaitForExit(30_000))
        {
            try { p.Kill(); } catch (InvalidOperationException) { }
            throw new TimeoutException("schtasks.exe did not finish.");
        }
        _ = stdout.Result;
        if (p.ExitCode != 0 && !(allowNotFound && p.ExitCode == 1))
            CrashLog.Info("scheduled-task", $"schtasks {arguments.Split(' ')[0]} exited {p.ExitCode}: {stderr.Trim()}");
    }
}
