using System.Runtime.InteropServices;
using Microsoft.Windows.AppNotifications;
using Microsoft.Windows.AppNotifications.Builder;
using Spruce.App.Infrastructure;

namespace Spruce.App.Tray;

/// <summary>What a notification is about, which decides its buttons.</summary>
public enum NotificationKind
{
    /// <summary>Plain information (the "still running in the tray" note): clicking it opens the window.</summary>
    Info,
    /// <summary>Scheduled care is due: Open, Scan now, Later. Nothing is cleaned from here (the scan only finds).</summary>
    ScheduledCare,
    /// <summary>A newer version is out: View update, Later.</summary>
    Update,
}

/// <summary>
/// Windows notifications through the Windows App SDK (<see cref="AppNotificationManager"/>), with action buttons
/// (docs/APP.md, notifications). The app is unpackaged, so it registers itself at start-up under its AppUserModelID
/// (<see cref="Aumid"/>, set on the process by Program.Main and on the Start-menu shortcut by the installer), with its
/// name and mark. Clicks arrive two ways: <see cref="AppNotificationManager.NotificationInvoked"/> while the app runs,
/// or, when it was not running, as the launch's own activation (App reads it at start-up). Both end in
/// <see cref="Invoked"/> / <see cref="ActionOf"/> with the same arguments.
///
/// Where Windows App SDK notifications aren't available (or registration fails) the tray's legacy balloon is used,
/// without buttons.
/// </summary>
public sealed partial class AppNotifier
{
    /// <summary>The app's AppUserModelID: the process (Program.Main), the Start-menu shortcut (installer) and the
    /// notification registration all use it, so notifications, the taskbar button and the shortcut are one app.</summary>
    public const string Aumid = "dynnx.CleanMyWindows";

    /// <summary>Notification argument names and the button actions.</summary>
    public const string ActionKey = "action";
    public const string ActionOpen = "open", ActionScan = "scan", ActionLater = "later", ActionUpdate = "update";

    private bool _registered;

    /// <summary>True once registered: <see cref="Show"/> uses Windows notifications.</summary>
    public bool IsRegistered => _registered;

    /// <summary>A notification (or one of its buttons) was clicked while the app runs. Raised on a pool thread with
    /// the action ("open", "scan", "later", "update").</summary>
    public event Action<string>? Invoked;

    /// <summary>Registers for clicks. Call once, early, before reading the launch's activation.</summary>
    public bool TryRegister()
    {
        if (_registered) return true;
        try
        {
            if (!AppNotificationManager.IsSupported()) return false;
            var manager = AppNotificationManager.Default;
            manager.NotificationInvoked += OnInvoked;
            var icon = Path.Combine(AppContext.BaseDirectory, "assets", "art", "brand", "mark.png");
            if (File.Exists(icon)) manager.Register(Loc.T("AppName"), new Uri(icon));
            else manager.Register();
            _registered = true;
        }
        catch (Exception e) when (e is COMException or InvalidOperationException or UnauthorizedAccessException or ArgumentException)
        {
            CrashLog.Write("notifications-register", e);
        }
        return _registered;
    }

    /// <summary>Shows a notification. False when Windows notifications aren't available (the caller falls back).</summary>
    public bool Show(string title, string body, NotificationKind kind)
    {
        if (!_registered) return false;
        try
        {
            var builder = new AppNotificationBuilder()
                .AddArgument(ActionKey, kind == NotificationKind.Update ? ActionUpdate : ActionOpen)
                .AddText(title)
                .AddText(body)
                .SetTag(kind.ToString());
            switch (kind)
            {
                case NotificationKind.ScheduledCare:
                    builder.AddButton(Button(Loc.T("NotifyOpen"), ActionOpen));
                    builder.AddButton(Button(Loc.T("NotifyScanNow"), ActionScan));
                    builder.AddButton(Button(Loc.T("NotifyLater"), ActionLater));
                    break;
                case NotificationKind.Update:
                    builder.AddButton(Button(Loc.T("NotifyViewUpdate"), ActionUpdate));
                    builder.AddButton(Button(Loc.T("NotifyLater"), ActionLater));
                    break;
            }
            var notification = builder.BuildNotification();
            AppNotificationManager.Default.Show(notification);
            return notification.Id != 0;
        }
        catch (Exception e) when (e is COMException or InvalidOperationException or UnauthorizedAccessException or ArgumentException)
        {
            CrashLog.Write("notifications-show", e);
            return false;
        }
    }

    private static AppNotificationButton Button(string label, string action) => new AppNotificationButton(label).AddArgument(ActionKey, action);

    /// <summary>The action in a notification's arguments ("open" when none is given).</summary>
    public static string ActionOf(IDictionary<string, string>? arguments) =>
        arguments is not null && arguments.TryGetValue(ActionKey, out var a) && !string.IsNullOrEmpty(a) ? a : ActionOpen;

    private void OnInvoked(AppNotificationManager sender, AppNotificationActivatedEventArgs args)
    {
        try { Invoked?.Invoke(ActionOf(args.Arguments)); }
        catch (Exception e) { CrashLog.Write("notifications-invoked", e); }
    }

    /// <summary>On quit: a later click starts a new copy instead of calling into this one (Windows App SDK guidance for
    /// unpackaged apps). The registration itself stays, so notifications in Action Center keep working.</summary>
    public void Unregister()
    {
        if (!_registered) return;
        _registered = false;
        try
        {
            AppNotificationManager.Default.NotificationInvoked -= OnInvoked;
            AppNotificationManager.Default.Unregister();
        }
        catch (Exception e) when (e is COMException or InvalidOperationException)
        {
            CrashLog.Write("notifications-unregister", e);
        }
    }

    /// <summary>Program.Main: gives the process the app's AppUserModelID before any window exists.</summary>
    public static void SetProcessAumid()
    {
        try { _ = SetCurrentProcessExplicitAppUserModelID(Aumid); }
        catch (Exception e) { CrashLog.Write("aumid", e); }
    }

    [LibraryImport("shell32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int SetCurrentProcessExplicitAppUserModelID(string appId);
}
