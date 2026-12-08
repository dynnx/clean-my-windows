using Microsoft.Win32;

namespace Spruce.App.Tray;

/// <summary>
/// Settings › General › "Start Clean My Windows when I sign in (in the tray)": a value under the user's own
/// HKCU\Software\Microsoft\Windows\CurrentVersion\Run that starts <c>CleanMyWindows.exe --tray</c> (no window, just the
/// tray icon). Per user, no administrator needed, and it shows in Task Manager › Startup apps, where the user can also
/// turn it off: <see cref="IsDisabledInTaskManager"/> reads that choice back so the setting follows it.
/// </summary>
public static class WindowsStartup
{
    public const string ValueName = "Clean My Windows";
    public const string TrayFlag = "--tray";
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ApprovedKey = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";

    /// <summary>The command line written to the Run value.</summary>
    public static string? Command => Environment.ProcessPath is { } exe ? $"\"{exe}\" {TrayFlag}" : null;

    /// <summary>Adds or removes the Run value (and, when adding, clears an old "disabled" mark from Task Manager, since the
    /// user just asked for it here). Never throws: failures are logged.</summary>
    public static void Apply(bool on)
    {
        try
        {
            using var run = Registry.CurrentUser.CreateSubKey(RunKey, writable: true);
            if (on)
            {
                if (Command is not { } command) return;
                if (!string.Equals(run.GetValue(ValueName) as string, command, StringComparison.OrdinalIgnoreCase))
                    run.SetValue(ValueName, command, RegistryValueKind.String);
                using var approved = Registry.CurrentUser.OpenSubKey(ApprovedKey, writable: true);
                if (IsDisabledMark(approved?.GetValue(ValueName))) approved!.DeleteValue(ValueName, throwOnMissingValue: false);
            }
            else
            {
                run.DeleteValue(ValueName, throwOnMissingValue: false);
            }
        }
        catch (Exception e) when (e is UnauthorizedAccessException or System.Security.SecurityException or IOException)
        {
            CrashLog.Write("start-with-windows", e);
        }
    }

    /// <summary>The user turned the entry off in Task Manager › Startup apps (StartupApproved, first byte odd).</summary>
    public static bool IsDisabledInTaskManager()
    {
        try
        {
            using var approved = Registry.CurrentUser.OpenSubKey(ApprovedKey);
            using var run = Registry.CurrentUser.OpenSubKey(RunKey);
            return run?.GetValue(ValueName) is not null && IsDisabledMark(approved?.GetValue(ValueName));
        }
        catch (Exception e) when (e is UnauthorizedAccessException or System.Security.SecurityException or IOException)
        {
            return false;
        }
    }

    private static bool IsDisabledMark(object? value) => value is byte[] { Length: > 0 } b && (b[0] & 1) == 1;
}
