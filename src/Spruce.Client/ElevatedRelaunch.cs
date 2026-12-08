using System.ComponentModel;
using System.Diagnostics;
using Spruce.Presentation.Infrastructure;
using Spruce.Presentation.Models;

namespace Spruce.Client;

/// <summary>
/// "Restart Clean My Windows as administrator" (HelperNoticeViewModel.ElevatedRestartHandler): starts this exe again
/// through a UAC prompt, on the same page (<c>--page</c>, LaunchOptions.ElevatedRestartArguments). The caller closes
/// this process only when it returns true; before calling it the app must release its single-instance key, or the new
/// copy hands itself straight back to this one.
/// </summary>
public static class ElevatedRelaunch
{
    private const int ErrorCancelled = 1223; // the user answered No (or closed) the UAC prompt

    /// <summary>The command line for the elevated copy.</summary>
    public static string Arguments(ModuleId? page, HolidayMode? holiday = null) =>
        string.Join(' ', LaunchOptions.ElevatedRestartArguments(page, holiday).Select(Quote));

    /// <summary>True when Windows started the elevated copy; false when the UAC prompt was declined or there is no exe
    /// path. Other failures throw.</summary>
    public static bool Start(ModuleId? page, HolidayMode? holiday = null, string? exePath = null)
    {
        var exe = exePath ?? Environment.ProcessPath;
        if (string.IsNullOrEmpty(exe)) return false;
        try
        {
            using var p = Process.Start(new ProcessStartInfo(exe, Arguments(page, holiday))
            {
                UseShellExecute = true,
                Verb = "runas",
                WorkingDirectory = Path.GetDirectoryName(exe) ?? "",
            });
            return p is not null;
        }
        catch (Win32Exception e) when (e.NativeErrorCode == ErrorCancelled)
        {
            return false;
        }
    }

    private static string Quote(string arg) =>
        arg.Length > 0 && !arg.Any(c => char.IsWhiteSpace(c) || c == '"') ? arg : "\"" + arg.Replace("\"", "\\\"", StringComparison.Ordinal) + "\"";
}
