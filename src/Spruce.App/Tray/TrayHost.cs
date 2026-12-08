using System.Runtime.InteropServices;
using CommunityToolkit.Mvvm.Input;
using H.NotifyIcon;
using H.NotifyIcon.Core;
using Microsoft.UI.Xaml.Controls;
using Spruce.App.Infrastructure;
using Spruce.App.Shell;
using Spruce.Presentation.ViewModels;
using Windows.UI.ViewManagement;

namespace Spruce.App.Tray;

/// <summary>
/// The notification-area icon (DESIGN.md §2.8, mockup 49 / 61): left click opens the live flyout, right click a short
/// menu (Open Spruce, Smart Care, Quit). The icon is the Clean My Windows glyph (Assets\tray*.ico, made by
/// tools/render-art.sh --brand); it wears a Santa hat in the holiday season and follows the taskbar's light or dark
/// theme live (<see cref="UISettings.ColorValuesChanged"/>). It tells the user when Scheduled care is due: at the scheduled
/// time (the Windows scheduled task starts the app with --scheduled-care, <see cref="CheckScheduleNow"/>) and at start-up
/// for runs missed while the PC was off (<see cref="CheckScheduleSoon"/>). Notifications are Windows App SDK ones with
/// buttons (<see cref="AppNotifier"/>); the legacy balloon is only the fallback where those aren't available.
/// </summary>
public sealed partial class TrayHost : IDisposable
{
    private readonly ShellViewModel _shell;
    private readonly MainWindow _window;
    private readonly AppNotifier? _notifier;
    private readonly Binder _binder = new();
    private TaskbarIcon? _icon;
    private TrayFlyout? _flyout;
    private System.Drawing.Icon? _current;
    private string? _currentName;
    private readonly UISettings _ui = new();
    private readonly Microsoft.UI.Dispatching.DispatcherQueue? _queue = Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread();

    /// <param name="notifier">Windows App SDK notifications (null where they aren't registered: the balloon is used).</param>
    public TrayHost(ShellViewModel shell, MainWindow window, AppNotifier? notifier)
    {
        _shell = shell;
        _window = window;
        _notifier = notifier;
    }

    /// <summary>Creates the icon. Calling it again does nothing, so there is never a second icon.</summary>
    public void Create()
    {
        if (_icon is not null) return;
        var menu = new MenuFlyout();
        menu.Items.Add(Item(Loc.T("OpenSpruce"), _window.ShowFromTray));
        menu.Items.Add(Item(Loc.T("SmartCare"), () => { _window.ShowFromTray(); _ = _shell.StartSmartCareAsync(); }));
        menu.Items.Add(new MenuFlyoutSeparator());
        menu.Items.Add(Item(Loc.T("QuitSpruce"), _window.Quit));

        _icon = new TaskbarIcon
        {
            ToolTipText = Loc.T("AppName"),
            NoLeftClickDelay = true,
            ContextMenuMode = ContextMenuMode.SecondWindow,
            ContextFlyout = menu,
            LeftClickCommand = new RelayCommand(ToggleFlyout),
            DoubleClickCommand = new RelayCommand(_window.ShowFromTray),
        };
        _binder.On(_shell, nameof(ShellViewModel.ShowSantaHat), UpdateIcon);
        // A taskbar switch between light and dark raises ColorValuesChanged (off the UI thread): swap the glyph.
        _ui.ColorValuesChanged += OnColorValuesChanged;
        _icon.ForceCreate(false);
    }

    private static MenuFlyoutItem Item(string text, Action action)
    {
        var item = new MenuFlyoutItem { Text = text };
        item.Click += (_, _) => action();
        return item;
    }

    private void OnColorValuesChanged(UISettings sender, object args)
    {
        if (_queue is null || _queue.HasThreadAccess) UpdateIcon();
        else _queue.TryEnqueue(UpdateIcon);
    }

    private void UpdateIcon()
    {
        if (_icon is null) return;
        var name = (TaskbarIsLight() ? "tray-dark" : "tray") + (_shell.ShowSantaHat ? "-holiday" : "") + ".ico";
        if (name == _currentName && _current is not null) return;
        var path = Path.Combine(AppContext.BaseDirectory, "Assets", name);
        if (!File.Exists(path)) path = Path.Combine(AppContext.BaseDirectory, "Assets", "Spruce.ico");
        if (!File.Exists(path)) return;
        var old = _current;
        _currentName = name;
        // The small-icon size for the tray's DPI (16 px at 100 %, 20 at 125 %, 24 at 150 %…) from the multi-size file.
        var px = Math.Max(16, GetSystemMetrics(SM_CXSMICON));
        _current = new System.Drawing.Icon(path, px, px);
        if (_icon.IsCreated) _icon.UpdateIcon(_current);
        else _icon.Icon = _current;
        old?.Dispose();
    }

    /// <summary>The flyout opens above the icon, or closes when it is already open.</summary>
    private void ToggleFlyout()
    {
        _flyout ??= new TrayFlyout(_shell, _window);
        if (_flyout.IsShown) _flyout.HideFlyout();
        else if (DateTimeOffset.UtcNow - _flyout.LastHidden > TimeSpan.FromMilliseconds(350))
        {
            _window.PlaySound(Spruce.Presentation.Models.SoundEvent.Open);
            _flyout.ShowNearCursor();
        }
    }

    /// <summary>Screenshot tour: opens the flyout (as a left click on the icon would) and returns it.</summary>
    internal TrayFlyout ShowFlyoutForTour()
    {
        _flyout ??= new TrayFlyout(_shell, _window);
        if (!_flyout.IsShown) _flyout.ShowNearCursor();
        return _flyout;
    }

    /// <summary>
    /// A few seconds after start-up (the icon is in the notification area by then), asks Settings › Scheduled care
    /// whether a run was missed since the last check and, if so, shows a notification. Nothing is scanned or cleaned
    /// here, whatever the "only notify" switch says: the user opens Spruce and reviews.
    /// </summary>
    public async void CheckScheduleSoon(TimeSpan? delay = null)
    {
        try
        {
            await Task.Delay(delay ?? TimeSpan.FromSeconds(4));
            CheckScheduleNow();
        }
        catch (Exception e)
        {
            CrashLog.Write("schedule-check", e);
        }
    }

    /// <summary>The scheduled time came (the Windows task started or woke the app): remind if a run is due. Only a
    /// notification: Open, Scan now (scans, never cleans) or Later.</summary>
    public void CheckScheduleNow()
    {
        if (_icon is null) return;
        var schedule = _shell.Settings.Schedule;
        if (schedule.CheckDue()) Notify(schedule.DueTitle, schedule.DueMessage, NotificationKind.ScheduledCare);
    }

    /// <summary>A Windows notification (with the buttons <paramref name="kind"/> calls for), or the tray balloon where
    /// Windows App SDK notifications aren't available.</summary>
    public void Notify(string title, string message, NotificationKind kind = NotificationKind.Info)
    {
        if (_notifier?.Show(title, message, kind) == true) return;
        try { _icon?.ShowNotification(title, message, NotificationIcon.None); }
        catch (Exception e) { CrashLog.Write("tray-balloon", e); }
    }

    /// <summary>Windows "SystemUsesLightTheme" (the taskbar's own theme): light taskbar → the dark icon.</summary>
    private static bool TaskbarIsLight()
    {
        try
        {
            using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return key?.GetValue("SystemUsesLightTheme") is int v && v == 1;
        }
        catch (Exception) { return false; }
    }

    public void Dispose()
    {
        _ui.ColorValuesChanged -= OnColorValuesChanged;
        _binder.Dispose();
        _flyout?.CloseForReal();
        _icon?.Dispose();
        _current?.Dispose();
    }

    private const int SM_CXSMICON = 49;

    [LibraryImport("user32.dll")]
    private static partial int GetSystemMetrics(int index);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool GetCursorPos(out NativePoint point);

    [StructLayout(LayoutKind.Sequential)]
    internal struct NativePoint
    {
        public int X;
        public int Y;
    }
}
