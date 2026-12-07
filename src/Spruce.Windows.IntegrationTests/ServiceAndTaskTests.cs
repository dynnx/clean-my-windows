using System.Diagnostics;
using System.ServiceProcess;
using Microsoft.Win32;
using Spruce.Core.Abstractions;
using Xunit.Abstractions;

namespace Spruce.Windows.IntegrationTests;

/// <summary>
/// WinServiceControl and WinScheduledTasks, READ-ONLY: nothing on the runner is started, stopped or reconfigured.
/// Proves: the startup type read from the registry agrees with what the Service Control Manager reports, drivers and
/// boot/system-start services are hidden, schtasks /XML parsing agrees with the Task Scheduler's own answer
/// (Get-ScheduledTask), and missing services/tasks read as "not installed".
/// Can't prove: SetStartup / Start / Stop / SetEnabled (they would change the runner; the engine's undo of those steps is
/// covered by the in-memory fakes in Spruce.Core.Tests).
/// </summary>
public sealed class ServiceAndTaskTests(ITestOutputHelper output)
{
    private readonly WinServiceControl _services = new();

    [WindowsTheory]
    [InlineData("Spooler")]
    [InlineData("EventLog")]
    [InlineData("W32Time")]
    [InlineData("Schedule")]
    public void Service_startup_matches_the_SCM(string name)
    {
        ServiceStartMode scmMode;
        ServiceControllerStatus scmStatus;
        try
        {
            using var sc = new ServiceController(name);
            scmMode = sc.StartType;
            scmStatus = sc.Status;
        }
        catch (InvalidOperationException)
        {
            output.WriteLine($"{name} is not installed on this image.");
            Assert.Null(_services.GetStartup(name));
            Assert.False(_services.IsRunning(name));
            return;
        }

        var startup = _services.GetStartup(name);
        output.WriteLine($"{name}: SCM {scmMode}/{scmStatus}, Clean My Windows {startup?.ToString() ?? "null"}");
        switch (scmMode)
        {
            case ServiceStartMode.Automatic:
                Assert.True(startup is ServiceStartup.Automatic or ServiceStartup.AutomaticDelayed);
                using (var key = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\" + name))
                {
                    var delayed = key?.GetValue("DelayedAutostart") is int d && d != 0;
                    Assert.Equal(delayed ? ServiceStartup.AutomaticDelayed : ServiceStartup.Automatic, startup);
                }
                break;
            case ServiceStartMode.Manual: Assert.Equal(ServiceStartup.Manual, startup); break;
            case ServiceStartMode.Disabled: Assert.Equal(ServiceStartup.Disabled, startup); break;
            default: Assert.Null(startup); break; // Boot / System: never Spruce's business
        }
        Assert.Equal(scmStatus is ServiceControllerStatus.Running or ServiceControllerStatus.StartPending or ServiceControllerStatus.ContinuePending,
            _services.IsRunning(name));
    }

    [WindowsFact]
    public void Drivers_and_missing_services_read_as_not_installed()
    {
        // Kernel / file-system drivers present on every Windows: never reported, so no step can rewrite their start type.
        foreach (var driver in new[] { "disk", "Tcpip", "Ntfs" })
        {
            using var key = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\" + driver);
            if (key is null) continue;
            Assert.Null(_services.GetStartup(driver));
        }
        Assert.Null(_services.GetStartup("SpruceNoSuchService" + Guid.NewGuid().ToString("N")[..8]));
        Assert.False(_services.IsRunning("SpruceNoSuchService"));
        Assert.Throws<ArgumentException>(() => _services.GetStartup(@"..\Tcpip"));
    }

    [WindowsFact]
    public void Scheduled_task_state_matches_the_task_scheduler()
    {
        var tasks = new WinScheduledTasks(new WinProcessRunner());
        var candidates = new[]
        {
            @"\Microsoft\Windows\Defrag\ScheduledDefrag",
            @"\Microsoft\Windows\Time Synchronization\SynchronizeTime",
            @"\Microsoft\Windows\Servicing\StartComponentCleanup",
            @"\Microsoft\Windows\Registry\RegIdleBackup",
            @"\Microsoft\Windows\Diagnosis\Scheduled",
        };
        var checkedCount = 0;
        foreach (var path in candidates)
        {
            var spruce = tasks.IsEnabled(path);
            var scheduler = TaskSchedulerSays(path);
            output.WriteLine($"{path}: Clean My Windows {spruce?.ToString() ?? "null"}, Task Scheduler {scheduler?.ToString() ?? "absent"}");
            Assert.Equal(scheduler, spruce);
            if (spruce is not null) checkedCount++;
        }
        Assert.True(checkedCount > 0, "none of the stock tasks exist on this image");

        Assert.Null(tasks.IsEnabled(@"\Spruce\NoSuchTask" + Guid.NewGuid().ToString("N")[..8]));
        Assert.Throws<ArgumentException>(() => tasks.IsEnabled("NoLeadingBackslash"));
    }

    /// <summary>Enabled as Get-ScheduledTask reports it (Settings.Enabled), or null when the task doesn't exist.</summary>
    private static bool? TaskSchedulerSays(string fullPath)
    {
        var cut = fullPath.LastIndexOf('\\');
        var taskPath = fullPath[..(cut + 1)];
        var name = fullPath[(cut + 1)..];
        var script = $"$t = Get-ScheduledTask -TaskPath '{taskPath.Replace("'", "''")}' -TaskName '{name.Replace("'", "''")}' -ErrorAction SilentlyContinue; " +
                     "if ($null -eq $t) { 'absent' } elseif ($t.Settings.Enabled) { 'true' } else { 'false' }";
        var psi = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe"))
        {
            RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true,
        };
        foreach (var a in new[] { "-NoProfile", "-NonInteractive", "-Command", script }) psi.ArgumentList.Add(a);
        using var p = Process.Start(psi)!;
        var stdout = p.StandardOutput.ReadToEnd();
        p.WaitForExit(60_000);
        return stdout.Trim() switch
        {
            "true" => true,
            "false" => false,
            "absent" => null,
            var other => throw new InvalidOperationException($"Get-ScheduledTask said '{other}' (exit {p.ExitCode}): {p.StandardError.ReadToEnd()}"),
        };
    }
}
