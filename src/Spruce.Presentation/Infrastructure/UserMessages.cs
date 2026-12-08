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

    public static string Generic => L.T("MsgGeneric");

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

        // Failures the client services already put in plain words (they wrap helper errors, so they come first).
        if (e is Services.ElevationRequiredException elevation) return NeedsElevation(elevation.Reason);
        if (e is Services.UserMessageException plain) return plain.Message;

        // Helper (Spruce.Ipc / Spruce.Client) failures. Presentation doesn't reference those projects, so they are
        // recognised by name and their IpcErrorCode read from the Code property. A change that needs the helper
        // (HelperNeededException) already says why in a sentence for people ("This needs the Clean My Windows helper,
        // which isn't installed…"): it is kept as it is.
        for (var x = e; x is not null; x = x.InnerException)
        {
            if (x is Services.HelperNeededException needed && !string.IsNullOrWhiteSpace(needed.Message)) return needed.Message;
            switch (x.GetType().Name)
            {
                case "HelperUnavailableException":
                    return L.T("MsgHelperUnavailable");
                case "RestorePointFailedException":
                    return L.T("MsgRestorePointFailed");
                case "HelperException":
                case "IpcProtocolException":
                    return FromHelperCode(x.GetType().GetProperty("Code")?.GetValue(x)?.ToString());
            }
        }

        return e switch
        {
            OperationCanceledException => L.T("MsgCancelled"),
            TimeoutException => L.T("MsgTimeout"),
            UnauthorizedAccessException => L.T("MsgAccessDenied"),
            FileNotFoundException or DirectoryNotFoundException => L.T("MsgItemMoved"),
            PathTooLongException => L.T("MsgPathTooLong"),
            IOException io => (io.HResult & 0xFFFF) switch
            {
                0x70 or 0x27 => L.T("MsgDiskFull"),          // ERROR_DISK_FULL, ERROR_HANDLE_DISK_FULL
                0x20 or 0x21 => L.T("MsgFileInUse"), // sharing / lock violation
                0x15 => L.T("MsgDriveNotReady"),       // ERROR_NOT_READY
                _ => L.T("MsgIoFailed"),
            },
            _ when e.GetType().Name == "Win32Exception" => L.T("MsgWindowsFailed"),
            _ => Generic,
        };
    }

    // ---------- sentences the client services and view-models build ----------

    /// <summary>The helper wants an administrator's confirmation (docs/HELPER.md §3). <paramref name="reason"/> says
    /// why; the view-models also offer to restart as administrator.</summary>
    public static string NeedsElevation(string? reason) =>
        L.T("MsgNeedsElevation", string.IsNullOrWhiteSpace(reason) ? L.T("MsgNeedsElevationDefault") : reason.Trim());

    /// <summary>Turning a command setting off was refused: Clean My Windows has no record of turning it on, so it didn't
    /// run the command that reverses it (code <c>setOutside</c>).</summary>
    public static string SetOutside(IReadOnlyList<string> names)
    {
        if (names.Count == 0) return "";
        var list = names.Count <= 3
            ? string.Join(L.T("ListSeparator"), names)
            : L.T("ListAndMore", string.Join(L.T("ListSeparator"), names.Take(3)), Format.Num(names.Count - 3));
        return L.Plural("MsgSetOutside", names.Count, list);
    }

    /// <summary>An undo that put back only part of a change. <paramref name="unfinished"/> of the
    /// <paramref name="failed"/> steps were left alone because their run was cut off and the setting has changed since
    /// (code <c>notRestoredUnfinished</c>); <paramref name="otherReason"/> is the first other step's reason.</summary>
    public static string UndoIncomplete(int restored, int failed, int unfinished, string? otherReason = null)
    {
        var head = restored > 0 ? L.Plural("MsgUndoPutBack", restored) : "";
        var tail = L.T("MsgUndoUseRestore");
        if (unfinished > 0 && unfinished == failed)
            return head + L.Plural("MsgUndoLeftAsIs", unfinished) + tail;
        var reason = string.IsNullOrWhiteSpace(otherReason) ? "" : " " + otherReason.Trim().TrimEnd('.') + ".";
        var extra = unfinished > 0 ? L.Plural("MsgUndoMoreLeftAlone", unfinished) : "";
        return head + L.Plural("MsgUndoFailed", failed - unfinished) + reason + extra + tail;
    }

    /// <summary>The chip on an interrupted run in Settings › Undo history.</summary>
    public static string InterruptedChip => L.T("MsgInterruptedChip");

    /// <summary>The line under an interrupted run in Settings › Undo history.</summary>
    public static string InterruptedNote => L.T("MsgInterruptedNote");

    private static string FromHelperCode(string? code) => code switch
    {
        "Busy" => L.T("MsgBusy"),
        "RateLimited" or "TooManyInFlight" => L.T("MsgRateLimited"),
        "NotFound" => L.T("MsgNotFound"),
        "Expired" => L.T("MsgExpired"),
        "NotAllowed" => L.T("MsgNotAllowed"),
        "Unauthorized" => L.T("MsgUnauthorized"),
        "VersionMismatch" => L.T("MsgVersionMismatch"),
        "Unsupported" => L.T("MsgUnsupported"),
        "Cancelled" => L.T("MsgCancelled"),
        "RestorePointFailed" => L.T("MsgRestorePointFailed"),
        "Disconnected" => L.T("MsgDisconnected"),
        "Failed" => L.T("MsgWindowsFailed"),
        _ => Generic,
    };
}
