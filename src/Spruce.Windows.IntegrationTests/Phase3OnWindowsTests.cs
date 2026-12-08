using System.Diagnostics;
using System.Text;
using Spruce.Presentation.Models;
using Spruce.Presentation.ViewModels;
using Xunit.Abstractions;

namespace Spruce.Windows.IntegrationTests;

/// <summary>
/// The Scheduled care task definition (polish plan Phase 3) against the real Task Scheduler: every schedule the
/// Settings menus can produce is registered with schtasks.exe /XML exactly as Tray/ScheduledCareTask does, read back,
/// and removed. Proves: Windows accepts the XML (triggers, battery conditions, the per-user principal) and runs it for
/// the signed-in user without elevation flags. Can't prove: that the reminder toast shows when it fires.
/// </summary>
public sealed class Phase3OnWindowsTests(ITestOutputHelper output)
{
    [WindowsTheory]
    [InlineData(ScheduleFrequency.Weekly, DayOfWeek.Monday, 9, false)]
    [InlineData(ScheduleFrequency.Weekly, DayOfWeek.Sunday, 23, true)]
    [InlineData(ScheduleFrequency.Monthly, DayOfWeek.Friday, 0, false)]
    [InlineData(ScheduleFrequency.Monthly, DayOfWeek.Wednesday, 14, true)]
    public void Every_schedule_registers_with_Task_Scheduler_and_reads_back(ScheduleFrequency frequency, DayOfWeek day, int hour, bool onBattery)
    {
        var sid = TestEnv.CurrentUserSid;
        var name = "Clean My Windows test " + Guid.NewGuid().ToString("N")[..8];
        var exe = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Clean My Windows", "CleanMyWindows.exe");
        var xml = ScheduledCareTaskDefinition.Build(frequency, day, hour, onBattery, exe, sid, DateTimeOffset.Now);
        Assert.NotNull(xml);

        using var dir = new TempDir();
        var file = Path.Combine(dir.Path, "task.xml");
        File.WriteAllText(file, xml, Encoding.Unicode);
        try
        {
            var (code, stdout, stderr) = Schtasks($"/Create /TN \"{name}\" /XML \"{file}\" /F");
            Assert.True(code == 0, $"schtasks /Create exited {code}: {stderr}{stdout}\n{xml}");

            var (qcode, back, qerr) = Schtasks($"/Query /TN \"{name}\" /XML");
            Assert.True(qcode == 0, $"schtasks /Query exited {qcode}: {qerr}");
            output.WriteLine(back);
            Assert.Contains(ScheduledCareTaskDefinition.Arguments, back);
            Assert.Contains(frequency == ScheduleFrequency.Weekly ? "ScheduleByWeek" : "ScheduleByMonthDayOfWeek", back);
            Assert.Contains(day.ToString(), back);
            Assert.Contains($"T{hour:00}:00:00", back);
            // Task Scheduler leaves out settings at their default (true here), so "off battery" shows as no "false".
            if (onBattery) Assert.Contains("<DisallowStartIfOnBatteries>false", back);
            else Assert.DoesNotContain("<DisallowStartIfOnBatteries>false", back);
            Assert.DoesNotContain("HighestAvailable", back);
        }
        finally
        {
            Schtasks($"/Delete /TN \"{name}\" /F");
        }
        Assert.NotEqual(0, Schtasks($"/Query /TN \"{name}\"").Code);
    }

    [WindowsFact]
    public void Off_builds_no_task() =>
        Assert.Null(ScheduledCareTaskDefinition.Build(ScheduleFrequency.Off, DayOfWeek.Monday, 9, false, @"C:\x.exe", TestEnv.CurrentUserSid, DateTimeOffset.Now));

    private static (int Code, string Stdout, string Stderr) Schtasks(string arguments)
    {
        var psi = new ProcessStartInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "schtasks.exe"), arguments)
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true,
        };
        using var p = Process.Start(psi)!;
        var stdout = p.StandardOutput.ReadToEndAsync();
        var stderr = p.StandardError.ReadToEnd();
        p.WaitForExit(30_000);
        return (p.ExitCode, stdout.Result, stderr);
    }
}
