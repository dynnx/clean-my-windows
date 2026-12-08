using System.Collections.Concurrent;
using System.Reflection;
using System.Runtime.CompilerServices;

namespace Spruce.Presentation.Infrastructure;

/// <summary>What a view-model message is: a plain note, a finished action, or a failure the user should see until they
/// dismiss it.</summary>
public enum MessageKind { Info, Success, Error }

/// <summary>
/// Plain sentences for the messages the view-models show (POLISH_PLAN 1.9). A failure never shows raw exception text:
/// <see cref="Error"/> logs the exception (through <see cref="Log"/>) and returns a short sentence that says what
/// happened and what to do. The text also remembers its kind, so the app can show errors in the persistent error bar
/// and successes as a short toast even where a page only hands it the string (<see cref="KindOf"/>).
/// </summary>
public static class UserMessages
{
    private const int MaxRemembered = 256;
    private static readonly ConcurrentDictionary<string, MessageKind> Kinds = new(StringComparer.Ordinal);

    /// <summary>Where failures are logged (the app writes them to %LocalAppData%\Clean My Windows\logs\app.log). Must not throw.</summary>
    public static Action<string, Exception>? Log { get; set; }

    public const string Generic = "Something went wrong, and that step didn't finish. The details are in the log.";

    /// <summary>Logs <paramref name="e"/> and returns the plain sentence to show. The caller's name goes into the log.</summary>
    public static string Error(Exception e, [CallerMemberName] string member = "", [CallerFilePath] string file = "")
    {
        try { Log?.Invoke($"{Path.GetFileNameWithoutExtension(file)}.{member}", e); }
        catch (Exception) { /* logging must never break the UI */ }
        return Remember(Describe(e), MessageKind.Error);
    }

    /// <summary>Marks a finished-action message (shown with the green dot).</summary>
    public static string Success(string text) => Remember(text, MessageKind.Success);

    /// <summary>Marks a failure that has no exception behind it (e.g. "Applied 3, 1 could not be changed").</summary>
    public static string Failure(string text) => Remember(text, MessageKind.Error);

    /// <summary>The kind a message was made with; anything not made here is <see cref="MessageKind.Info"/>.</summary>
    public static MessageKind KindOf(string? text) =>
        text is not null && Kinds.TryGetValue(text, out var kind) ? kind : MessageKind.Info;

    private static string Remember(string text, MessageKind kind)
    {
        if (Kinds.Count >= MaxRemembered) Kinds.Clear();
        Kinds[text] = kind;
        return text;
    }

    /// <summary>The sentence for a failure. Known Windows and helper failures get their own; the rest a generic one.</summary>
    public static string Describe(Exception e)
    {
        if (e is AggregateException { InnerExceptions.Count: 1 } agg) e = agg.InnerExceptions[0];
        if (e is TargetInvocationException { InnerException: { } inner }) e = inner;

        // Helper (Spruce.Ipc / Spruce.Client) failures. Presentation doesn't reference those projects, so they are
        // recognised by name and their IpcErrorCode read from the Code property.
        for (var x = e; x is not null; x = x.InnerException)
        {
            switch (x.GetType().Name)
            {
                case "HelperUnavailableException":
                    return "Clean My Windows couldn't reach its helper. Make sure the helper is running, then try again.";
                case "RestorePointFailedException":
                    return "Windows couldn't make a restore point, so nothing was changed.";
                case "HelperException":
                case "IpcProtocolException":
                    return FromHelperCode(x.GetType().GetProperty("Code")?.GetValue(x)?.ToString());
            }
        }

        return e switch
        {
            OperationCanceledException => "Stopped before it finished. Nothing more was changed.",
            TimeoutException => "Windows took too long to answer. Try again in a moment.",
            UnauthorizedAccessException => "Windows didn't allow that. The item may be protected or in use by another app.",
            FileNotFoundException or DirectoryNotFoundException => "An item was moved or removed while Clean My Windows was working. Scan again to refresh the list.",
            PathTooLongException => "A path is too long for Windows to handle, so that item was skipped.",
            IOException io => (io.HResult & 0xFFFF) switch
            {
                0x70 or 0x27 => "The drive is full. Free some space, then try again.",          // ERROR_DISK_FULL, ERROR_HANDLE_DISK_FULL
                0x20 or 0x21 => "A file is in use by another app. Close that app, then try again.", // sharing / lock violation
                0x15 => "The drive isn't ready. Check that it's connected, then try again.",       // ERROR_NOT_READY
                _ => "Windows couldn't read or change a file. Try again.",
            },
            _ when e.GetType().Name == "Win32Exception" => "Windows reported a problem, so that step didn't finish. The details are in the log.",
            _ => Generic,
        };
    }

    private static string FromHelperCode(string? code) => code switch
    {
        "Busy" => "Another task is still running. Wait for it to finish, then try again.",
        "RateLimited" or "TooManyInFlight" => "Too many requests at once. Try again in a moment.",
        "NotFound" => "That item isn't there any more. Scan again to refresh the list.",
        "Expired" => "These results are out of date. Scan again, then try once more.",
        "NotAllowed" => "Clean My Windows leaves that item alone to keep Windows safe.",
        "Unauthorized" => "The helper didn't accept this copy of Clean My Windows. Reinstall Clean My Windows to fix this.",
        "VersionMismatch" => "The helper is a different version. Reinstall Clean My Windows to fix this.",
        "Unsupported" => "This version of the helper can't do that yet. Update Clean My Windows.",
        "Cancelled" => "Stopped before it finished. Nothing more was changed.",
        "RestorePointFailed" => "Windows couldn't make a restore point, so nothing was changed.",
        "Disconnected" => "The connection to the helper closed. Try again.",
        "Failed" => "Windows reported a problem, so that step didn't finish. The details are in the log.",
        _ => Generic,
    };
}
