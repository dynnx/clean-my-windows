using System.Runtime.InteropServices;
using Microsoft.UI;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Spruce.App.Controls;
using Spruce.App.Infrastructure;
using Spruce.App.Pages;
using Spruce.Presentation.Infrastructure;
using Spruce.Presentation.Models;
using Spruce.Presentation.Services;
using Spruce.Presentation.ViewModels;
using Windows.Graphics;
using Windows.System;

namespace Spruce.App.Shell;

/// <summary>
/// The one main window (DESIGN.md §1, §2): custom 48 px title bar over the gradient (drag area, then the small round
/// sound/snow tools left of the caption buttons), the 220 px sidebar (with the settings gear bottom left), the module page, and the overlays —
/// string of lights, snow, confetti, toasts and sheets.
/// Closing hides to the tray (or quits, Settings › General); the tray's Quit really closes (Quit → App.Quit → CloseForReal).
/// It is the <see cref="IShellUi"/> that pages, controls and the tray are given.
/// While the app runs on example data a strip across the top of the content says so (HelperStrip, POLISH_PLAN 0.13);
/// failures show in a persistent error bar under it (POLISH_PLAN 1.9). Size, position and maximised state are saved
/// and restored inside the work area, and the minimum size follows the DPI (POLISH_PLAN 1.11).
/// </summary>
public sealed partial class MainWindow : Window, IShellUi
{
    private const int DesignWidth = 1100, DesignHeight = 720, MinWidth = 960, MinHeight = 640;
    private const double SidebarWidth = Sidebar.SidebarWidth;
    /// <summary>Width kept clear for the caption buttons until AppWindow.TitleBar reports its real inset (3 × 46 px + a gap).</summary>
    private const double CaptionFallback = 146;

    private readonly ShellViewModel _shell;
    private readonly ShellServices _services;
    private readonly Binder _binder = new();
    private readonly Grid _root = new() { RequestedTheme = ElementTheme.Dark };
    private readonly Backdrop _backdrop = new();
    private readonly Grid _pageHost = new();
    private readonly Dictionary<ModuleId, ModulePage> _pages = [];
    // The lights hang across the title bar (DESIGN.md §7.1): left edge = the sidebar's right edge, right margin = the
    // caption buttons plus the title-bar tools (UpdateLightsInset).
    private readonly LightsStrip _lights = new() { VerticalAlignment = VerticalAlignment.Top, HorizontalAlignment = HorizontalAlignment.Stretch, IsHitTestVisible = false, Visibility = Visibility.Collapsed, Margin = new Thickness(SidebarWidth, 0, CaptionFallback, 0) };
    private readonly SnowLayer _snow = new() { IsHitTestVisible = false, Visibility = Visibility.Collapsed };
    private readonly Confetti _confetti = new() { IsHitTestVisible = false };
    private readonly ToastHost _toast = new() { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(SidebarWidth, 0, 0, 28) };
    private readonly ErrorBar _errorBar = new() { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(24, 6, 24, 0) };
    private readonly SheetHost _sheets;
    private readonly Grid _titleBar = Ui.Columns(Ui.Star(), Ui.Auto, Ui.Px(CaptionFallback));
    private TitleBarTools? _tools;
    private ModulePage? _current;
    private SettingsSheet? _settings;
    private bool _reallyClose;
    private readonly bool _fixedLayout;
    /// <summary>The last size and position while neither maximised nor minimised (physical pixels).</summary>
    private RectInt32? _normalRect;
    private bool _pendingMaximize;
    private double _minSizeScale;

    /// <param name="fixedLayout">Screenshot tour: the content is laid out at exactly 1100 × 720 whatever the screen
    /// (a CI desktop is 1024 × 768, and Windows will not make a window wider than the screen).</param>
    public MainWindow(ShellViewModel shell, ShellServices services, bool fixedLayout = false)
    {
        _shell = shell;
        _services = services;
        _sheets = new SheetHost(() => shell.CurrentPalette);
        _fixedLayout = fixedLayout;
        Title = Loc.T("AppName");
        Motion.Reduced = shell.EffectiveReduceMotion;

        // Layers, back to front.
        var dragRegion = new Grid { Background = Ui.Transparent };
        _root.Children.Add(_backdrop);

        var main = Ui.Columns(Ui.Px(SidebarWidth), Ui.Star());
        main.Children.Add(new Sidebar(shell, this).At(0, 0));
        // Content: the example-data strip (its own row, so pages move down rather than being covered), then the page,
        // with the error bar floating at the page's top.
        var content = Ui.Rows(Ui.Auto, Ui.Star());
        content.Margin = new Thickness(0, 48, 0, 0);
        content.Children.Add(new HelperStrip(shell.HelperNotice).At(0));
        content.Children.Add(_pageHost.At(1));
        content.Children.Add(_errorBar.At(1));
        main.Children.Add(content.At(0, 1));
        _root.Children.Add(main);

        // Title bar: the drag area, then the tools, then room for the caption buttons (UpdateLightsInset sizes it).
        _titleBar.Height = 48;
        _titleBar.VerticalAlignment = VerticalAlignment.Top;
        _titleBar.Children.Add(dragRegion.At(0, 0));
        _tools = new TitleBarTools(shell);
        _titleBar.Children.Add(_tools.At(0, 1));
        _root.Children.Add(_titleBar);

        _root.Children.Add(_lights);
        _root.Children.Add(_snow);
        _root.Children.Add(_confetti);
        _root.Children.Add(_toast);
        _root.Children.Add(_sheets);
        if (fixedLayout)
        {
            // A Canvas does not clip or shrink its child, so the root keeps the design size even in a smaller window.
            _root.Width = DesignWidth;
            _root.Height = DesignHeight;
            Content = new Canvas { Children = { _root } };
        }
        else
        {
            Content = _root;
        }
        _root.SizeChanged += (_, _) => UpdateLightsInset();
        _tools.SizeChanged += (_, _) => UpdateLightsInset();

        SetUpWindow(dragRegion);
        SetUpKeyboard();
        Bind();

        _root.Loaded += (_, _) =>
        {
            UpdateLightsInset();
            ShowModule(shell.SelectedModuleId, animate: false);
            if (_root.XamlRoot is { } xr)
            {
                // Moving to a screen with another scale: the minimum size is in DIPs, so recompute it in pixels.
                xr.Changed += (sender, _) => { if (Math.Abs(sender.RasterizationScale - _minSizeScale) > 0.001) UpdateMinSize(sender.RasterizationScale); };
            }
            if (_pendingMaximize && AppWindow.Presenter is OverlappedPresenter op)
            {
                _pendingMaximize = false;
                op.Maximize();
            }
        };

        AppWindow.Changed += OnAppWindowChanged;
        VisibilityChanged += (_, _) => UpdateSnowSuspension();
        AppWindow.Closing += (_, e) =>
        {
            if (_reallyClose) return;
            e.Cancel = true;
            SavePlacement();
            if (!_shell.CloseToTray && !_fixedLayout)
            {
                // Settings › General › "When I close the window: Quit". Not from inside Closing itself.
                DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Normal, () => _services.Quit());
                return;
            }
            AppWindow.Hide();
            UpdateSnowSuspension();
            if (!_shell.Preferences.TrayNoticeSeen)
            {
                _shell.Preferences.TrayNoticeSeen = true;
                _services.Notify(Loc.T("StillRunningTitle"), Loc.T("StillRunningBody"));
            }
        };
        Closed += (_, _) => _binder.Dispose();
    }

    // ---------------- window chrome ----------------

    private void SetUpWindow(UIElement dragRegion)
    {
        ExtendsContentIntoTitleBar = true;
        SetTitleBar(dragRegion);
        var tb = AppWindow.TitleBar;
        tb.PreferredHeightOption = TitleBarHeightOption.Tall;
        tb.ButtonBackgroundColor = Colors.Transparent;
        tb.ButtonInactiveBackgroundColor = Colors.Transparent;
        tb.ButtonForegroundColor = Colors.White;
        tb.ButtonInactiveForegroundColor = Ui.WithAlpha(Colors.White, 0.6);
        tb.ButtonHoverBackgroundColor = Ui.WithAlpha(Colors.White, 0.12);
        tb.ButtonHoverForegroundColor = Colors.White;
        tb.ButtonPressedBackgroundColor = Ui.WithAlpha(Colors.White, 0.2);
        tb.ButtonPressedForegroundColor = Colors.White;

        var icon = Path.Combine(AppContext.BaseDirectory, "Assets", "Spruce.ico");
        if (File.Exists(icon)) AppWindow.SetIcon(icon);

        double scale = Scale();
        var area = DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Nearest).WorkArea;
        if (!_fixedLayout && _shell.Preferences.Window is { Width: > 0, Height: > 0 } saved && RestorePlacement(saved, scale)) return;

        UpdateMinSize(scale);
        var size = new SizeInt32((int)(DesignWidth * scale), (int)(DesignHeight * scale));
        if (!_fixedLayout)
        {
            size.Width = Math.Min(size.Width, area.Width);
            size.Height = Math.Min(size.Height, area.Height);
        }
        AppWindow.MoveAndResize(new RectInt32(area.X + Math.Max(0, (area.Width - size.Width) / 2), area.Y + Math.Max(0, (area.Height - size.Height) / 2), size.Width, size.Height));
    }

    /// <summary>
    /// The minimum window size (960 × 640 DIPs) in physical pixels for <paramref name="scale"/>, but never more than the
    /// work area: 1366 × 768 at 125 % has about 1092 × 576 DIPs, so the window must be allowed to be smaller there.
    /// </summary>
    private void UpdateMinSize(double scale)
    {
        if (scale <= 0) scale = 1;
        _minSizeScale = scale;
        if (AppWindow.Presenter is not OverlappedPresenter p) return;
        int w = (int)(MinWidth * scale), h = (int)(MinHeight * scale);
        try
        {
            var area = DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Nearest).WorkArea;
            if (!_fixedLayout && area.Width > 0 && area.Height > 0)
            {
                w = Math.Min(w, area.Width);
                h = Math.Min(h, area.Height);
            }
        }
        catch (Exception e) { CrashLog.Write("min-size", e); }
        p.PreferredMinimumWidth = w;
        p.PreferredMinimumHeight = h;
    }

    /// <summary>Puts the window back where it was last time, clamped to the work area of the screen it was on (or the
    /// nearest one, when that screen is gone). Maximise waits until the window is shown.</summary>
    private bool RestorePlacement(WindowPlacement saved, double scale)
    {
        try
        {
            var rect = new RectInt32(saved.X, saved.Y, saved.Width, saved.Height);
            var area = DisplayArea.GetFromRect(rect, DisplayAreaFallback.Nearest).WorkArea;
            if (area.Width <= 0 || area.Height <= 0) return false;
            UpdateMinSize(scale);
            int minW = Math.Min((int)(MinWidth * scale), area.Width), minH = Math.Min((int)(MinHeight * scale), area.Height);
            int w = Math.Clamp(saved.Width, minW, area.Width);
            int h = Math.Clamp(saved.Height, minH, area.Height);
            int x = Math.Clamp(saved.X, area.X, area.X + area.Width - w);
            int y = Math.Clamp(saved.Y, area.Y, area.Y + area.Height - h);
            var placed = new RectInt32(x, y, w, h);
            AppWindow.MoveAndResize(placed);
            _normalRect = placed;
            _pendingMaximize = saved.Maximized;
            return true;
        }
        catch (Exception e)
        {
            CrashLog.Write("window-restore", e);
            return false;
        }
    }

    /// <summary>Saves the restored size and position and whether the window is maximised (Settings JSON).</summary>
    private void SavePlacement()
    {
        if (_fixedLayout) return;
        try
        {
            var state = (AppWindow.Presenter as OverlappedPresenter)?.State;
            var r = _normalRect;
            if (r is null && state == OverlappedPresenterState.Restored)
                r = new RectInt32(AppWindow.Position.X, AppWindow.Position.Y, AppWindow.Size.Width, AppWindow.Size.Height);
            if (r is not { Width: > 0, Height: > 0 } rect) return;
            _shell.Preferences.Window = new WindowPlacement(rect.X, rect.Y, rect.Width, rect.Height, state == OverlappedPresenterState.Maximized);
        }
        catch (Exception e) { CrashLog.Write("window-save", e); }
    }

    private void OnAppWindowChanged(AppWindow sender, AppWindowChangedEventArgs args)
    {
        if (args.DidPresenterChange || args.DidVisibilityChange) UpdateSnowSuspension();
        if ((args.DidPositionChange || args.DidSizeChange) && sender.Presenter is OverlappedPresenter { State: OverlappedPresenterState.Restored } && sender.IsVisible)
            _normalRect = new RectInt32(sender.Position.X, sender.Position.Y, sender.Size.Width, sender.Size.Height);
    }

    /// <summary>The snow's draw loop stops while the window is in the tray or minimised (POLISH_PLAN 1.11).</summary>
    private void UpdateSnowSuspension()
    {
        try
        {
            bool minimized = AppWindow.Presenter is OverlappedPresenter { State: OverlappedPresenterState.Minimized };
            _snow.Suspended = !AppWindow.IsVisible || minimized;
        }
        catch (Exception) { _snow.Suspended = false; }
    }

    /// <summary>Keeps the title-bar tools and the string of lights out from under the caption buttons (min / max /
    /// close). RightInset is in physical pixels; before the title bar reports it, a 3-button width is used.</summary>
    private void UpdateLightsInset()
    {
        double caption = CaptionFallback - 8;
        try
        {
            var scale = _root.XamlRoot?.RasterizationScale ?? Scale();
            var inset = AppWindow.TitleBar.RightInset;
            if (inset > 0 && scale > 0) caption = inset / scale;
        }
        catch (Exception) { caption = CaptionFallback - 8; }
        var col = _titleBar.ColumnDefinitions[2];
        if (Math.Abs(col.Width.Value - caption) > 0.5) col.Width = Ui.Px(caption);
        double right = caption + (_tools?.ActualWidth ?? 0) + (_tools?.Margin.Right ?? 0) + 8;
        var m = _lights.Margin;
        if (Math.Abs(m.Right - right) > 0.5) _lights.Margin = new Thickness(SidebarWidth, 0, right, 0);
    }

    private double Scale()
    {
        try
        {
            var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(this);
            var dpi = GetDpiForWindow(hwnd);
            return dpi > 0 ? dpi / 96.0 : 1;
        }
        catch (Exception) { return 1; }
    }

    [LibraryImport("user32.dll")]
    private static partial uint GetDpiForWindow(nint hwnd);

    // ---------------- keyboard ----------------

    private void SetUpKeyboard()
    {
        _root.KeyboardAcceleratorPlacementMode = KeyboardAcceleratorPlacementMode.Hidden;
        // Ctrl+1 … Ctrl+9, Ctrl+0 follow the ten sidebar rows (and the number pad's digits).
        int i = 0;
        foreach (var m in _shell.Modules.Take(10))
        {
            var id = m.Id;
            int digit = ++i % 10;
            Add(VirtualKey.Number0 + digit, VirtualKeyModifiers.Control, () => _shell.SelectModuleCommand.Execute(id));
            Add(VirtualKey.NumberPad0 + digit, VirtualKeyModifiers.Control, () => _shell.SelectModuleCommand.Execute(id));
        }
        Add((VirtualKey)188, VirtualKeyModifiers.Control, () => _shell.OpenSettingsCommand.Execute(null)); // Ctrl+,
        _root.KeyDown += (_, e) =>
        {
            if (e.Key == VirtualKey.Escape && _sheets.IsOpen)
                e.Handled = _sheets.DismissTop();
        };

        void Add(VirtualKey key, VirtualKeyModifiers mods, Action action)
        {
            var a = new KeyboardAccelerator { Key = key, Modifiers = mods };
            a.Invoked += (_, e) =>
            {
                if (_sheets.IsOpen) return;
                e.Handled = true;
                action();
            };
            _root.KeyboardAccelerators.Add(a);
        }
    }

    // ---------------- bindings ----------------

    private void Bind()
    {
        bool first = true;
        _binder.On(_shell, nameof(ShellViewModel.CurrentPalette), () =>
        {
            _backdrop.SetPalette(_shell.CurrentPalette, animate: !first && !Motion.Reduced);
            first = false;
        });
        _binder.On(_shell, nameof(ShellViewModel.SelectedModuleId), () => { if (_root.IsLoaded) ShowModule(_shell.SelectedModuleId, animate: true); });
        _binder.On(_shell, nameof(ShellViewModel.EffectiveReduceMotion), () =>
        {
            Motion.Reduced = _shell.EffectiveReduceMotion;
            _backdrop.RefreshMotion();
        });
        _binder.On(_shell, [nameof(ShellViewModel.ShowLights), nameof(ShellViewModel.LightsTwinkle)], () =>
        {
            _lights.Visibility = Ui.Show(_shell.ShowLights);
            _lights.Twinkle = _shell.LightsTwinkle;
        });
        _binder.On(_shell, nameof(ShellViewModel.IsHoliday), () => _backdrop.Holiday = _shell.IsHoliday);
        _binder.On(_shell, nameof(ShellViewModel.ShowSnow), () =>
        {
            _snow.Visibility = Ui.Show(_shell.ShowSnow);
            _snow.Running = _shell.ShowSnow;
        });

        _sheets.BindSheet(_binder, _shell, nameof(ShellViewModel.IsSettingsOpen), () => _shell.IsSettingsOpen,
            () => _settings ??= new SettingsSheet(_shell, this), () => _shell.CloseSettingsCommand.Execute(null));

        var notice = _shell.HelperNotice;
        _sheets.BindSheet(_binder, notice, nameof(HelperNoticeViewModel.IsExplainOpen), () => notice.IsExplainOpen,
            () => HelperSheet.Create(notice, _sheets), () => notice.CloseExplainCommand.Execute(null));

        FrameworkElement? onboarding = null;
        _binder.On(_shell, nameof(ShellViewModel.ShowOnboarding), () =>
        {
            if (_shell.ShowOnboarding)
            {
                onboarding ??= OnboardingSheet.Create(_shell.Onboarding, _shell, _sheets);
                _sheets.Open(onboarding, dismissable: false);
            }
            else if (onboarding is not null) _sheets.Close(onboarding);
        });

        FrameworkElement? greeting = null;
        _binder.On(_shell, nameof(ShellViewModel.ShowHolidayGreeting), () =>
        {
            if (_shell.ShowHolidayGreeting)
            {
                greeting ??= OnboardingSheet.Greeting(_shell, _sheets);
                Motion.After(600, () =>
                {
                    if (!_shell.ShowHolidayGreeting || _shell.ShowOnboarding) return;
                    _sheets.Open(greeting, true, () => _shell.DismissHolidayGreetingCommand.Execute(null));
                    Celebrate();
                });
            }
            else if (greeting is not null) _sheets.Close(greeting);
        });
    }

    // ---------------- pages ----------------

    private void ShowModule(ModuleId id, bool animate)
    {
        if (!_pages.TryGetValue(id, out var page))
        {
            page = ModulePage.Create(_shell, _shell.GetModule(id), this);
            _pages[id] = page;
            _pageHost.Children.Add(page);
        }
        if (_current == page) return;
        if (_current is not null) _current.Visibility = Visibility.Collapsed;
        _current = page;
        page.Visibility = Visibility.Visible;
        if (animate) Motion.SlideIn(page, 10, 320);
        page.OnShown();
    }

    // ---------------- API for the rest of the app ----------------

    public SheetHost Sheets => _sheets;

    public void PlaySound(SoundEvent sound) => _services.Sound?.Play(sound);

    public Task<string> ExportDiagnosticsAsync(CancellationToken ct) => _services.ExportDiagnostics(ct);

    public void Quit() => _services.Quit();

    /// <summary>The element the screenshot tour renders (everything inside the window).</summary>
    internal FrameworkElement CaptureRoot => _root;

    /// <summary>Win2D layers that RenderTargetBitmap cannot see (swap chains); the tour paints them on top.</summary>
    internal (FrameworkElement Element, ISnapshotPaint Paint)[] SnapshotLayers =>
        [(_snow, _snow), (_confetti, _confetti)];

    /// <summary>The page the tour is looking at (null before the first module is shown).</summary>
    internal ModulePage? CurrentPage => _current;

    /// <summary>Opens Settings at a section ("general", "appearance", "schedule", "undo", "about").</summary>
    public void OpenSettings(string section)
    {
        _shell.OpenSettingsCommand.Execute(null);
        _settings?.ShowSection(section);
    }

    /// <summary>Holiday confetti (done screen, greeting). Nothing when motion is reduced. With
    /// <paramref name="from"/> (the done check mark) the burst starts at that element's centre.</summary>
    public void Celebrate(FrameworkElement? from = null)
    {
        if (Motion.Reduced) return;
        global::Windows.Foundation.Point? origin = null;
        if (from is { ActualWidth: > 0 })
        {
            try { origin = from.TransformToVisual(_root).TransformPoint(new global::Windows.Foundation.Point(from.ActualWidth / 2, from.ActualHeight / 2)); }
            catch (ArgumentException) { origin = null; }
        }
        _confetti.Burst(origin);
    }

    /// <summary>
    /// A view-model message. Failures (UserMessages.Error / Failure) go to the error bar, which stays until dismissed;
    /// finished actions get the toast's green dot; anything else is a plain toast (POLISH_PLAN 1.9).
    /// </summary>
    public void ShowToast(string? text, string kind = "info")
    {
        if (string.IsNullOrWhiteSpace(text)) return;
        switch (UserMessages.KindOf(text))
        {
            case MessageKind.Error:
                _errorBar.Show(text);
                return;
            case MessageKind.Success:
                kind = "ok";
                break;
        }
        if (kind == "error") { _errorBar.Show(text); return; }
        _toast.Show(text, kind);
    }

    /// <summary>Shows a failure in the persistent error bar.</summary>
    public void ShowError(string text) => _errorBar.Show(text);

    /// <summary>The error bar (the tour's errors-state shot).</summary>
    internal ErrorBar ErrorBar => _errorBar;

    /// <summary>Tray "Open Clean My Windows": bring the window back and to the front.</summary>
    public void ShowFromTray()
    {
        AppWindow.Show();
        if (AppWindow.Presenter is OverlappedPresenter { State: OverlappedPresenterState.Minimized } p) p.Restore();
        Activate();
        UpdateSnowSuspension();
    }

    /// <summary>
    /// A second launch of the app (Program.OnActivated): show the window and take the foreground. The second process
    /// called AllowSetForegroundWindow for this one, so SetForegroundWindow is allowed here.
    /// </summary>
    public void BringToFront()
    {
        ShowFromTray();
        try { SetForegroundWindow(WinRT.Interop.WindowNative.GetWindowHandle(this)); }
        catch (Exception e) { CrashLog.Write("bring-to-front", e); }
    }

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetForegroundWindow(nint hwnd);

    public void CloseForReal()
    {
        if (!_reallyClose && AppWindow.IsVisible) SavePlacement();
        _reallyClose = true;
        _snow.Running = false;
        Close();
    }
}
