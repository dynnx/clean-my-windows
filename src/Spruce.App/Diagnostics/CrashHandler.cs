using System.Text;
using System.Text.RegularExpressions;
using Spruce.Ipc;

namespace Spruce.App.Diagnostics;

/// <summary>
/// The app's three exception sources (POLISH_PLAN Phase 3, crash handling):
/// <list type="bullet">
/// <item>XAML <c>Application.UnhandledException</c> (UI thread): logged. Known-recoverable failures
/// (<see cref="IsRecoverable"/>: a helper, file, network or cancellation problem) keep the app running with a short
/// error line; anything else is fatal: the window hides and <see cref="CrashWindow"/> offers Copy details, Open log,
/// Restart and Report. The process stays alive only to show that window.</item>
/// <item><c>TaskScheduler.UnobservedTaskException</c>: a fire-and-forget task failed after nobody waited for it. Logged
/// and marked observed; the task is already gone, so it never takes the app down.</item>
/// <item><c>AppDomain.UnhandledException</c> (any other thread): the runtime ends the process right after. Logged, and a
/// note is left so the next start shows <see cref="CrashWindow"/> ("closed unexpectedly last time").</item>
/// </list>
/// Nothing is sent anywhere: Report opens a prefilled GitHub issue in the browser after a consent click, with only the
/// version, Windows build and the error's type and message with paths and names removed (<see cref="Sanitize"/>).
/// </summary>
public static partial class CrashHandler
{
    /// <summary>Where Report opens a new issue.</summary>
    public const string IssuesUrl = "https://github.com/dynnx/clean-my-windows/issues/new";

    private static int _fatalShown;

    /// <summary>Set by App: the screenshot tour (no one to read a window: exit with a failure code instead).</summary>
    public static bool IsTour { get; set; }

    /// <summary>The note left by a crash the runtime ended (shown at the next start).</summary>
    public static string LastCrashPath => Path.Combine(CrashLog.Folder, "last-crash.txt");

    /// <summary>XAML UnhandledException. Returns the value for <c>Handled</c> (always true: a fatal one is handled by
    /// showing the crash window and then ending the app from there).</summary>
    public static bool OnUiException(Exception? e, string? message)
    {
        e ??= new InvalidOperationException(message ?? "Unknown UI error.");
        if (IsRecoverable(e))
        {
            CrashLog.Write("unhandled-recovered", e);
            try { App.Window?.ShowError(Infrastructure.Loc.T("RecoverableError")); }
            catch (Exception) { /* the error line is a courtesy */ }
            return true;
        }
        CrashLog.Write("unhandled-fatal", e);
        ShowFatal(e, "ui");
        return true;
    }

    public static void OnUnobservedTask(UnobservedTaskExceptionEventArgs e)
    {
        CrashLog.Write(IsRecoverable(e.Exception) ? "unobserved-task" : "unobserved-task-unexpected", e.Exception);
        e.SetObserved();
    }

    public static void OnDomainException(UnhandledExceptionEventArgs e)
    {
        var ex = e.ExceptionObject as Exception ?? new InvalidOperationException(Convert.ToString(e.ExceptionObject) ?? "Unknown error.");
        CrashLog.Write(e.IsTerminating ? "fatal-terminating" : "appdomain-unhandled", ex);
        if (!e.IsTerminating) return;
        try
        {
            Directory.CreateDirectory(CrashLog.Folder);
            File.WriteAllText(LastCrashPath, $"{ex.GetType().FullName}\n{FirstLine(ex.Message)}\n{DateTimeOffset.Now:O}\n{ex}");
        }
        catch (Exception) { /* nothing more can be done while the process ends */ }
    }

    /// <summary>At start-up: a crash the runtime ended last time is shown once (then its note is removed).</summary>
    public static void ShowPreviousCrashIfAny()
    {
        try
        {
            if (!File.Exists(LastCrashPath)) return;
            var lines = File.ReadAllText(LastCrashPath).Split('\n', 4);
            File.Delete(LastCrashPath);
            if (lines.Length < 4 || IsTour) return;
            new CrashWindow(new CrashReport(lines[0], lines[1], lines[3], "previous"), afterRestart: true).Activate();
        }
        catch (Exception e) { CrashLog.Write("previous-crash", e); }
    }

    private static void ShowFatal(Exception e, string kind)
    {
        // A second failure while the crash window is up is only logged.
        if (Interlocked.Exchange(ref _fatalShown, 1) != 0) return;
        if (IsTour)
        {
            App.ExitCode = 3;
            try { Microsoft.UI.Xaml.Application.Current.Exit(); } catch (Exception) { Environment.Exit(3); }
            return;
        }
        try { App.Window?.AppWindow.Hide(); } catch (Exception) { /* the window may be what broke */ }
        try
        {
            new CrashWindow(new CrashReport(e.GetType().FullName ?? e.GetType().Name, FirstLine(e.Message), e.ToString(), kind), afterRestart: false).Activate();
        }
        catch (Exception again)
        {
            CrashLog.Write("crash-window", again);
            Environment.Exit(1);
        }
    }

    /// <summary>
    /// Failures the app is built to survive: the operation that raised it failed, the rest of the app is intact.
    /// Helper errors (including "helper unavailable"), cancellation, time-outs, file and network errors, a refused
    /// update download and a program Windows wouldn't start. An AggregateException counts only when every inner one does.
    /// </summary>
    public static bool IsRecoverable(Exception e) => e switch
    {
        AggregateException a => a.InnerExceptions.Count > 0 && a.InnerExceptions.All(IsRecoverable),
        OperationCanceledException or TimeoutException or IOException or UnauthorizedAccessException => true,
        HelperException => true,
        Spruce.Client.Helper.HelperUnavailableException => true,
        System.Net.Http.HttpRequestException => true,
        Spruce.Presentation.Services.UpdateVerificationException => true,
        System.ComponentModel.Win32Exception => true,
        _ => false,
    };

    private static string FirstLine(string? s)
    {
        s ??= "";
        var nl = s.IndexOfAny(['\r', '\n']);
        return nl >= 0 ? s[..nl] : s;
    }

    /// <summary>Removes what could identify the person or PC from an error message: anything that looks like a path
    /// (drive, UNC, a token with a backslash, a file URL), e-mail addresses, the account and computer names.</summary>
    public static string Sanitize(string? text)
    {
        if (string.IsNullOrEmpty(text)) return "";
        var s = text;
        s = FileUrl().Replace(s, "<path>");
        s = DrivePath().Replace(s, "<path>");
        s = Backslashed().Replace(s, "<path>");
        s = Email().Replace(s, "<email>");
        foreach (var (name, mark) in new[] { (Environment.UserName, "<user>"), (Environment.MachineName, "<pc>"), (Environment.UserDomainName, "<domain>") })
            if (name is { Length: >= 3 }) s = Regex.Replace(s, Regex.Escape(name), mark, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        return s.Length <= 500 ? s : s[..500] + "…";
    }

    /// <summary>The prefilled "new issue" URL (title and body only; GitHub shows it to the user before anything is sent).</summary>
    public static Uri IssueUrl(CrashReport r)
    {
        var type = Sanitize(r.Type);
        var message = Sanitize(r.Message);
        var title = $"Crash: {type}";
        var body = new StringBuilder()
            .Append("**Version:** ").Append(AppInfo.Version).Append('\n')
            .Append("**Windows:** ").Append(AppInfo.WindowsVersion).Append(" (").Append(AppInfo.Architecture).Append(")\n")
            .Append("**Error:** `").Append(type).Append("`\n")
            .Append("**Message:** ").Append(message).Append("\n\n")
            .Append("**What were you doing when it happened?**\n\n")
            .ToString();
        return new Uri($"{IssuesUrl}?labels=crash&title={Uri.EscapeDataString(title)}&body={Uri.EscapeDataString(body)}");
    }

    /// <summary>What Report would send, shown on the consent step.</summary>
    public static string ReportPreview(CrashReport r) =>
        $"Version {AppInfo.Version}, Windows {AppInfo.WindowsVersion} ({AppInfo.Architecture})\n{Sanitize(r.Type)}: {Sanitize(r.Message)}";

    [GeneratedRegex(@"file:/{2,3}\S*", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex FileUrl();

    [GeneratedRegex(@"\b[A-Za-z]:[\\/]\S*", RegexOptions.CultureInvariant)]
    private static partial Regex DrivePath();

    [GeneratedRegex(@"\S*\\\S*", RegexOptions.CultureInvariant)]
    private static partial Regex Backslashed();

    [GeneratedRegex(@"[A-Za-z0-9._%+-]+@[A-Za-z0-9.-]+\.[A-Za-z]{2,}", RegexOptions.CultureInvariant)]
    private static partial Regex Email();
}

/// <summary>One failure as the crash window shows it. Details is the full text (stack included) for Copy details only.</summary>
public sealed record CrashReport(string Type, string Message, string Details, string Kind);
