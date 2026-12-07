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
using Spruce.Presentation.ViewModels;
using Windows.Graphics;
using Windows.System;

namespace Spruce.App.Shell;

/// <summary>
/// The one main window (DESIGN.md §1, §2): custom 48 px title bar over the gradient (drag area, then the demo note and
/// the small round tools left of the caption buttons), the 232 px sidebar, the module page, and the overlays —
/// string of lights, snow, confetti, toasts and sheets.
/// Closing hides to the tray; the tray's Quit really closes (App.Quit → CloseForReal).
/// </summary>
public sealed partial class MainWindow : Window
{
    private const int DesignWidth = 1100, DesignHeight = 720, MinWidth = 960, MinHeight = 640;
    private const double SidebarWidth = 232;
    /// <summary>Width kept clear for the caption buttons until AppWindow.TitleBar reports its real inset (3 × 46 px + a gap).</summary>
    private const double CaptionFallback = 146;

    private readonly ShellViewModel _shell;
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
    private readonly ToastHost _toast = new() { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(232, 0, 0, 28) };
    private readonly SheetHost _sheets = new();
    private readonly Grid _titleBar = Ui.Columns(Ui.Star(), Ui.Auto, Ui.Px(CaptionFallback));
    private TitleBarTools? _tools;
    private ModulePage? _current;
    private SettingsSheet? _settings;
    private bool _reallyClose;
    private bool _hiddenToastShown;
    private readonly bool _fixedLayout;

    /// <param name="fixedLayout">Screenshot tour: the content is laid out at exactly 1100 × 720 whatever the screen
    /// (a CI desktop is 1024 × 768, and Windows will not make a window wider than the screen).</param>
    public MainWindow(ShellViewModel shell, string? bannerText, bool fixedLayout = false)
    {
        _shell = shell;
        _fixedLayout = fixedLayout;
        Title = Loc.T("AppName");
        Motion.Reduced = shell.EffectiveReduceMotion;

        // Layers, back to front.
        var dragRegion = new Grid { Background = Ui.Transparent };
        _root.Children.Add(_backdrop);

        var main = Ui.Columns(Ui.Px(SidebarWidth), Ui.Star());
        main.Children.Add(new Sidebar(shell).At(0, 0));
        _pageHost.Margin = new Thickness(0, 48, 0, 0);
        main.Children.Add(_pageHost.At(0, 1));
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
            if (!string.IsNullOrWhiteSpace(bannerText))
                Motion.After(900, () => _toast.Show(bannerText, "info", 7000));
        };

        AppWindow.Closing += (_, e) =>
        {
            if (_reallyClose) return;
            e.Cancel = true;
            AppWindow.Hide();
            if (!_hiddenToastShown)
            {
                _hiddenToastShown = true;
                App.Tray?.ShowBalloon(Loc.T("StillRunningTitle"), Loc.T("StillRunningBody"));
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
        if (AppWindow.Presenter is OverlappedPresenter p)
        {
            p.PreferredMinimumWidth = (int)(MinWidth * scale);
            p.PreferredMinimumHeight = (int)(MinHeight * scale);
        }
        var size = new SizeInt32((int)(DesignWidth * scale), (int)(DesignHeight * scale));
        var area = DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Nearest).WorkArea;
        if (!_fixedLayout)
        {
            size.Width = Math.Min(size.Width, area.Width);
            size.Height = Math.Min(size.Height, area.Height);
        }
        AppWindow.MoveAndResize(new RectInt32(area.X + Math.Max(0, (area.Width - size.Width) / 2), area.Y + Math.Max(0, (area.Height - size.Height) / 2), size.Width, size.Height));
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
        int i = 0;
        foreach (var m in _shell.Modules.Take(9))
        {
            var id = m.Id;
            var key = VirtualKey.Number1 + i++;
            Add(key, VirtualKeyModifiers.Control, () => _shell.SelectModuleCommand.Execute(id));
            Add(VirtualKey.NumberPad1 + (i - 1), VirtualKeyModifiers.Control, () => _shell.SelectModuleCommand.Execute(id));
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

        FrameworkElement? onboarding = null;
        _binder.On(_shell, nameof(ShellViewModel.ShowOnboarding), () =>
        {
            if (_shell.ShowOnboarding)
            {
                onboarding ??= OnboardingSheet.Create(_shell.Onboarding);
                _sheets.Open(onboarding, dismissable: false);
            }
            else if (onboarding is not null) _sheets.Close(onboarding);
        });

        FrameworkElement? greeting = null;
        _binder.On(_shell, nameof(ShellViewModel.ShowHolidayGreeting), () =>
        {
            if (_shell.ShowHolidayGreeting)
            {
                greeting ??= OnboardingSheet.Greeting(_shell);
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
            page = ModulePage.Create(_shell, _shell.GetModule(id), _sheets);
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

    public void ShowToast(string? text, string kind = "info") => _toast.Show(text, kind);

    /// <summary>Tray "Open Clean My Windows": bring the window back and to the front.</summary>
    public void ShowFromTray()
    {
        AppWindow.Show();
        if (AppWindow.Presenter is OverlappedPresenter { State: OverlappedPresenterState.Minimized } p) p.Restore();
        Activate();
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
        _reallyClose = true;
        _snow.Running = false;
        Close();
    }
}
