using System.Runtime.InteropServices;
using Microsoft.UI;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Spruce.App.Controls;
using Spruce.App.Infrastructure;
using Spruce.App.Shell;
using Spruce.Presentation.Infrastructure;
using Spruce.Presentation.Models;
using Spruce.Presentation.ViewModels;
using Windows.Foundation;
using Windows.Graphics;
using Windows.System;
using Windows.UI;

namespace Spruce.App.Tray;

/// <summary>
/// The tray menu (CleanMyMac menu-bar style, mockup 49 / 61): a small window above the notification area, painted in
/// the app's own Smart Care field with glass cards. A header with the mark, the app name and the protection status;
/// live tiles for CPU, memory, disk and network (and battery on laptops), each in its module's colour with a mini graph
/// (disk and battery as meters); notices; Smart Care and Free up RAM; a footer with Open Clean My Windows and Quit.
/// Live data streams only while it is open. The window sizes itself to its content on the monitor it opens on, and
/// Esc or a click elsewhere closes it. Holiday: light snow in the header.
/// </summary>
public sealed partial class TrayFlyout : Window
{
    private const double W = 360;
    private readonly ShellViewModel _shell;
    private readonly MainWindow _main;
    private readonly TrayViewModel _vm;
    private readonly Binder _binder = new();
    private readonly SnowLayer _snow = new(0.25f) { IsHitTestVisible = false };
    private readonly Grid _root;
    private readonly StackPanel _content;
    private Button? _firstAction;
    private bool _reallyClose;

    // where the flyout opened: the monitor's work area (px), its scale, and the cursor (px)
    private RectInt32 _area;
    private double _scale = 1;
    private PointInt32 _cursor;

    public TrayFlyout(ShellViewModel shell, MainWindow main)
    {
        _shell = shell;
        _main = main;
        _vm = shell.Tray;
        Title = Loc.T("AppName");

        var presenter = OverlappedPresenter.Create();
        presenter.IsResizable = false;
        presenter.IsMaximizable = false;
        presenter.IsMinimizable = false;
        presenter.IsAlwaysOnTop = true;
        presenter.SetBorderAndTitleBar(true, false);
        AppWindow.SetPresenter(presenter);
        AppWindow.IsShownInSwitchers = false;

        _content = Build();
        _root = new Grid { RequestedTheme = ElementTheme.Dark, Background = Ui.Brush(ModuleCatalog.Get(ModuleId.Smart).Normal.Deep) };
        _root.Children.Add(Field(ModuleCatalog.Get(ModuleId.Smart).Normal));
        _root.Children.Add(_content);
        _root.PreviewKeyDown += OnKey;
        // the content's natural height decides the window's height (notices, battery and messages come and go)
        _content.SizeChanged += (_, _) => { if (IsShown) Fit(); };
        Content = _root;

        Activated += (_, e) =>
        {
            if (e.WindowActivationState == WindowActivationState.Deactivated) HideFlyout();
        };
        AppWindow.Closing += (_, e) =>
        {
            if (_reallyClose) return;
            e.Cancel = true;
            HideFlyout();
        };
    }

    public bool IsShown { get; private set; }

    /// <summary>The flyout's content, for the screenshot tour.</summary>
    internal FrameworkElement CaptureRoot => _root;

    /// <summary>The header snow (a swap chain the tour paints on top of the capture).</summary>
    internal (FrameworkElement Element, ISnapshotPaint Paint)[] SnapshotLayers => [(_snow, _snow)];

    /// <summary>When the flyout last closed. A click on the tray icon first deactivates (closes) the flyout; the
    /// click itself must not then open it again.</summary>
    public DateTimeOffset LastHidden { get; private set; }

    private void OnKey(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key != VirtualKey.Escape) return;
        e.Handled = true;
        HideFlyout();
    }

    // ---------------- layout ----------------

    private StackPanel Build()
    {
        var stack = new StackPanel { VerticalAlignment = VerticalAlignment.Top, Width = W };
        stack.Children.Add(Header());

        var body = new StackPanel { Spacing = 8, Padding = new Thickness(12, 2, 12, 12) };
        var tiles = new Grid { ColumnSpacing = 8, RowSpacing = 8 };
        tiles.ColumnDefinitions.Add(new ColumnDefinition { Width = Ui.Star() });
        tiles.ColumnDefinitions.Add(new ColumnDefinition { Width = Ui.Star() });
        tiles.RowDefinitions.Add(new RowDefinition { Height = Ui.Auto });
        tiles.RowDefinitions.Add(new RowDefinition { Height = Ui.Auto });
        tiles.Children.Add(Tile(_vm.Cpu, "cpu", ModuleId.Performance, Gauge.Graph, fixedMax: 100).At(0, 0));
        tiles.Children.Add(Tile(_vm.Memory, "memory", ModuleId.Smart, Gauge.Graph, fixedMax: 100).At(0, 1));
        tiles.Children.Add(Tile(_vm.Disk, "disk", ModuleId.Cleanup, Gauge.Meter).At(1, 0));
        tiles.Children.Add(Tile(_vm.Network, "net", ModuleId.Applications, Gauge.Graph, secondary: ModuleId.Clutter).At(1, 1));
        body.Children.Add(tiles);

        var battery = BatteryRow();
        _binder.On(_vm.Battery, nameof(MetricTileViewModel.IsVisible), () => battery.Visibility = Ui.Show(_vm.Battery.IsVisible));
        body.Children.Add(battery);

        // Notices and messages.
        var notices = new StackPanel { Spacing = 6 };
        _binder.OnCollection(_vm.Notices, () =>
        {
            notices.Children.Clear();
            foreach (var n in _vm.Notices.Take(3))
            {
                var row = Ui.Columns(Ui.Auto, Ui.Star());
                row.ColumnSpacing = 8;
                var bell = Icons.Create("bell", 14, Ui.Warn);
                bell.VerticalAlignment = VerticalAlignment.Top;
                bell.Margin = new Thickness(0, 2, 0, 0);
                row.Children.Add(bell.At(0, 0));
                row.Children.Add(Wrap(Ui.Text(n, 12.5, 0.88)).At(0, 1));
                notices.Children.Add(row);
            }
            notices.Visibility = Ui.Show(notices.Children.Count > 0);
        });
        body.Children.Add(notices);
        var message = Wrap(Ui.Text("", 12.5, 0.85));
        _binder.On(_vm, nameof(TrayViewModel.Message), () =>
        {
            message.Text = _vm.Message ?? "";
            message.Visibility = Ui.Show(!string.IsNullOrEmpty(_vm.Message));
        });
        body.Children.Add(message);
        // Free up RAM needs the helper: when it opens the helper sheet (or the restart-as-administrator offer), that sheet
        // is in the main window, so show the window rather than leave the sheet behind a hidden one.
        _binder.On(_shell.HelperNotice, nameof(HelperNoticeViewModel.IsExplainOpen), () =>
        {
            if (!_shell.HelperNotice.IsExplainOpen || !IsShown) return;
            HideFlyout();
            _main.ShowFromTray();
        });

        // Quick actions.
        var smart = Ui.Pill(Loc.T("SmartCare"), PillKind.White, height: 34, icon: "smart");
        smart.Click += (_, _) => { HideFlyout(); _main.ShowFromTray(); _vm.SmartCareCommand.Execute(null); };
        var freeRam = Ui.Pill(Loc.T("FreeUpRam"), PillKind.Secondary, _vm.FreeRamCommand, "memory", height: 34);
        _binder.On(_vm, nameof(TrayViewModel.IsFreeingRam), () => Ui.SetPillLabel(freeRam, _vm.IsFreeingRam ? Loc.T("Freeing") : Loc.T("FreeUpRam")));
        var actions = Ui.Columns(Ui.Star(), Ui.Star());
        actions.ColumnSpacing = 8;
        actions.Margin = new Thickness(0, 4, 0, 0);
        foreach (var b in new[] { smart, freeRam })
        {
            b.HorizontalAlignment = HorizontalAlignment.Stretch;
            b.Padding = new Thickness(10, 0, 10, 0);
            b.FontFamily = Ui.Body;
        }
        actions.Children.Add(smart.At(0, 0));
        actions.Children.Add(freeRam.At(0, 1));
        body.Children.Add(actions);
        _firstAction = smart;
        stack.Children.Add(body);

        stack.Children.Add(Footer());
        return stack;
    }

    /// <summary>The mark, the app name, the protection status and Settings; snow behind in the holiday season.</summary>
    private Grid Header()
    {
        var header = new Grid { Padding = new Thickness(16, 14, 10, 12) };
        var row = Ui.Columns(Ui.Auto, Ui.Star(), Ui.Auto);
        row.ColumnSpacing = 12;
        var mark = new BrandMark(38, _shell) { VerticalAlignment = VerticalAlignment.Center };
        row.Children.Add(mark.At(0, 0));

        var names = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Spacing = 3 };
        names.Children.Add(Ui.Text(Loc.T("AppName"), 15, 1, semibold: true, display: true));
        var status = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 7 };
        var dot = new Ellipse { Width = 7, Height = 7, VerticalAlignment = VerticalAlignment.Center };
        var statusText = Ui.Text("", 12, 0.82);
        status.Children.Add(dot);
        status.Children.Add(statusText);
        names.Children.Add(status);
        row.Children.Add(names.At(0, 1));
        _binder.On(_vm, nameof(TrayViewModel.DefenderOk), () =>
        {
            statusText.Text = _vm.DefenderOk ? Loc.T("TrayProtected") : Loc.T("TrayCheckProtection");
            dot.Fill = _vm.DefenderOk ? Ui.Safe : Ui.Warn;
            AutomationProperties.SetName(status, statusText.Text);
        });

        var settings = Ui.IconButton("gear", Loc.T("Settings"), size: 30, iconSize: 16);
        settings.VerticalAlignment = VerticalAlignment.Center;
        settings.Click += (_, _) => { HideFlyout(); _main.ShowFromTray(); _shell.OpenSettingsCommand.Execute(null); };
        row.Children.Add(settings.At(0, 2));

        _snow.Margin = new Thickness(-16, -14, -10, -12); // the whole header, not just inside its padding
        header.Children.Add(_snow);
        header.Children.Add(row);
        _binder.On(_shell, nameof(ShellViewModel.ShowSnow), () => _snow.Running = _shell.ShowSnow && IsShown);
        return header;
    }

    /// <summary>Open Clean My Windows on the left, Quit on the right, on a darker strip with a hairline above.</summary>
    private Border Footer()
    {
        var open = Ui.Pill(Loc.T("OpenSpruce"), PillKind.Ghost, height: 30);
        open.FontFamily = Ui.Body;
        open.Padding = new Thickness(10, 0, 10, 0);
        open.HorizontalAlignment = HorizontalAlignment.Left;
        open.Click += (_, _) => { HideFlyout(); _main.ShowFromTray(); _vm.OpenAppCommand.Execute(null); };
        var quit = Ui.IconButton("power", Loc.T("QuitSpruce"), size: 30, iconSize: 15);
        quit.Click += (_, _) => { HideFlyout(); _main.Quit(); };
        var row = Ui.Columns(Ui.Star(), Ui.Auto);
        row.Children.Add(open.At(0, 0));
        row.Children.Add(quit.At(0, 1));
        return new Border
        {
            Child = row,
            Padding = new Thickness(6, 6, 8, 7),
            Background = Ui.Black(0.2),
            BorderBrush = Ui.White(0.07),
            BorderThickness = new Thickness(0, 1, 0, 0),
        };
    }

    private enum Gauge { Graph, Meter }

    /// <summary>One live tile: module-coloured icon and title, value, sub line, and a mini graph of the last minute
    /// (or a meter for slow values).</summary>
    private Border Tile(MetricTileViewModel t, string icon, ModuleId module, Gauge gauge, double? fixedMax = null, ModuleId? secondary = null)
    {
        var palette = ModuleCatalog.Get(module).Normal;
        var accent = Ui.Hex(palette.Tile1);
        var head = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        head.Children.Add(Ui.FeatureTile(icon, 22, palette, 13, 6.5));
        var title = Ui.Text(t.Title, 12.5, 0.86, semibold: true);
        title.VerticalAlignment = VerticalAlignment.Center;
        head.Children.Add(title);
        var value = Ui.Text("", 20, 1, semibold: true, display: true);
        Typography.SetNumeralAlignment(value, FontNumeralAlignment.Tabular);
        value.Margin = new Thickness(0, 8, 0, 0);
        var sub = Ui.Text("", 11.5, 0.66);
        Typography.SetNumeralAlignment(sub, FontNumeralAlignment.Tabular);

        var s = new StackPanel();
        s.Children.Add(head);
        s.Children.Add(value);
        s.Children.Add(sub);
        FrameworkElement gaugeView = gauge == Gauge.Graph
            ? new MiniGraph(t, accent, secondary is { } m2 ? Ui.Hex(ModuleCatalog.Get(m2).Normal.Tile1) : null, fixedMax, _binder)
            : Meter(t, palette, 6);
        gaugeView.Margin = new Thickness(0, gauge == Gauge.Graph ? 6 : 12, 0, gauge == Gauge.Graph ? 0 : 6);
        s.Children.Add(gaugeView);
        _binder.On(t, [nameof(MetricTileViewModel.ValueText), nameof(MetricTileViewModel.SubText)], () =>
        {
            value.Text = t.ValueText;
            sub.Text = t.SubText;
            AutomationProperties.SetName(s, $"{t.Title} {t.ValueText} {t.SubText}");
        });
        return Ui.Card(s, 14, 0.09, new Thickness(11, 10, 11, 9));
    }

    /// <summary>A rounded track with a module-gradient fill at <see cref="MetricTileViewModel.Fraction"/>.</summary>
    private Grid Meter(MetricTileViewModel t, ModulePalette palette, double height)
    {
        var track = new Grid { Height = height, CornerRadius = new CornerRadius(height / 2), Background = Ui.White(0.12) };
        var fill = new Border
        {
            HorizontalAlignment = HorizontalAlignment.Left,
            CornerRadius = new CornerRadius(height / 2),
            Background = Ui.Gradient(Ui.Hex(palette.Tile1), Ui.Hex(palette.Tile2), diagonal: true),
        };
        track.Children.Add(fill);
        void Resize() => fill.Width = Math.Max(height, track.ActualWidth * Math.Clamp(t.Fraction, 0, 1));
        track.SizeChanged += (_, _) => Resize();
        _binder.On(t, nameof(MetricTileViewModel.Fraction), Resize);
        return track;
    }

    /// <summary>Battery: a battery glyph filled to the charge, the percentage, and the state on the right.</summary>
    private Border BatteryRow()
    {
        var b = _vm.Battery;
        var green = ModuleCatalog.Get(ModuleId.Cleanup).Normal;
        var body = new Grid { Width = 28, Height = 14, CornerRadius = new CornerRadius(4), BorderBrush = Ui.White(0.8), BorderThickness = new Thickness(1.4), Padding = new Thickness(2) };
        var level = new Border { HorizontalAlignment = HorizontalAlignment.Left, CornerRadius = new CornerRadius(1.6) };
        body.Children.Add(level);
        var nub = new Border { Width = 2.4, Height = 5.5, CornerRadius = new CornerRadius(0, 1.5, 1.5, 0), Background = Ui.White(0.8), VerticalAlignment = VerticalAlignment.Center };
        var glyph = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 1, VerticalAlignment = VerticalAlignment.Center };
        glyph.Children.Add(body);
        glyph.Children.Add(nub);

        var value = Ui.Text("", 13.5, 1, semibold: true);
        value.VerticalAlignment = VerticalAlignment.Center;
        Typography.SetNumeralAlignment(value, FontNumeralAlignment.Tabular);
        var title = Ui.Text(b.Title, 12.5, 0.86, semibold: true);
        title.VerticalAlignment = VerticalAlignment.Center;
        var state = Ui.Text("", 12, 0.66);
        state.VerticalAlignment = VerticalAlignment.Center;
        var row = Ui.Columns(Ui.Auto, Ui.Auto, Ui.Auto, Ui.Star());
        row.ColumnSpacing = 10;
        row.Children.Add(glyph.At(0, 0));
        row.Children.Add(title.At(0, 1));
        row.Children.Add(value.At(0, 2));
        state.HorizontalAlignment = HorizontalAlignment.Right;
        row.Children.Add(state.At(0, 3));
        _binder.On(b, [nameof(MetricTileViewModel.ValueText), nameof(MetricTileViewModel.SubText), nameof(MetricTileViewModel.Fraction)], () =>
        {
            value.Text = b.ValueText;
            state.Text = b.SubText;
            level.Width = Math.Max(2, 21.2 * Math.Clamp(b.Fraction, 0, 1));
            level.Background = b.Fraction < 0.2 ? Ui.Warn : Ui.Gradient(Ui.Hex(green.Tile1), Ui.Hex(green.Tile2), diagonal: true);
            AutomationProperties.SetName(row, $"{b.Title} {b.ValueText} {b.SubText}");
        });
        return Ui.Card(row, 12, 0.07, new Thickness(12, 9, 12, 9));
    }

    private static TextBlock Wrap(TextBlock t)
    {
        t.TextWrapping = TextWrapping.WrapWholeWords;
        t.TextTrimming = TextTrimming.None;
        return t;
    }

    /// <summary>The Smart Care field of the main window, fitted to the flyout: a diagonal Left → Deep base, the darker
    /// top-left corner and the bright lift at the top (same colours and stops as <see cref="Backdrop"/>, no stars).</summary>
    private static Grid Field(ModulePalette p)
    {
        Color left = Ui.Hex(p.Left), deep = Ui.Hex(p.Deep), corner = Ui.Hex(p.Corner), top = Ui.Hex(p.Top);
        var baseBrush = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 1) };
        foreach (var (c, o) in new[] { (left, 0.0), (left, 0.22), (Ui.Mix(left, deep, 0.35), 0.5), (Ui.Mix(left, deep, 0.75), 0.72), (deep, 0.92), (deep, 1.0) })
            baseBrush.GradientStops.Add(new GradientStop { Color = c, Offset = o });
        var g = new Grid { IsHitTestVisible = false };
        g.Children.Add(new Rectangle { Fill = baseBrush });
        g.Children.Add(new Rectangle { Fill = Radial(corner, 0, 0, 0.45, 0.35, 0.6) });
        g.Children.Add(new Rectangle { Fill = Radial(top, 0.55, 0.0, 0.75, 0.32, 0.55) });
        return g;
    }

    private static RadialGradientBrush Radial(Color c, double cx, double cy, double rx, double ry, double mid) => new()
    {
        MappingMode = BrushMappingMode.RelativeToBoundingBox,
        Center = new Point(cx, cy),
        GradientOrigin = new Point(cx, cy),
        RadiusX = rx,
        RadiusY = ry,
        GradientStops =
        {
            new GradientStop { Color = Ui.WithAlpha(c, 0.95), Offset = 0 },
            new GradientStop { Color = Ui.WithAlpha(c, mid), Offset = 0.45 },
            new GradientStop { Color = Ui.WithAlpha(c, 0), Offset = 1 },
        },
    };

    // ---------------- showing ----------------

    /// <summary>Shows the flyout just above the cursor (the notification area), inside the work area of the monitor
    /// under the cursor, sized with that monitor's scale.</summary>
    public void ShowNearCursor()
    {
        TrayHost.GetCursorPos(out var p);
        _cursor = new PointInt32(p.X, p.Y);
        _area = DisplayArea.GetFromPoint(_cursor, DisplayAreaFallback.Nearest).WorkArea;
        _scale = MonitorScale(p);
        // Move onto the target monitor first, so a DPI change on the way does not undo the size set next.
        AppWindow.Move(new PointInt32(_area.X + 8, _area.Y + 8));
        IsShown = true;
        Fit();
        AppWindow.Show();
        Activate();
        _snow.Running = _shell.ShowSnow;
        _ = _vm.StartAsync();
        Motion.SlideIn(_content, 10, 240);
        _firstAction?.Focus(FocusState.Programmatic);
    }

    /// <summary>Sizes the client area to the content's natural height (at the opening monitor's scale) and places
    /// the window above the cursor, or below it when the taskbar is at the top.</summary>
    private void Fit()
    {
        double height = 470;
        _content.Measure(new Size(W, double.PositiveInfinity));
        if (_content.DesiredSize.Height > 100) height = _content.DesiredSize.Height;
        int w = (int)Math.Ceiling(W * _scale);
        int h = (int)Math.Min(Math.Ceiling(height * _scale), _area.Height - 16);
        var client = AppWindow.ClientSize;
        if (Math.Abs(client.Width - w) > 1 || Math.Abs(client.Height - h) > 1) AppWindow.ResizeClient(new SizeInt32(w, h));
        var size = AppWindow.Size;
        int x = Math.Clamp(_cursor.X - size.Width / 2, _area.X + 8, Math.Max(_area.X + 8, _area.X + _area.Width - size.Width - 8));
        int y = _cursor.Y > _area.Y + _area.Height / 2 ? _area.Y + _area.Height - size.Height - 8 : _area.Y + 8;
        AppWindow.Move(new PointInt32(x, y));
    }

    public void HideFlyout()
    {
        if (!IsShown) return;
        IsShown = false;
        LastHidden = DateTimeOffset.UtcNow;
        _vm.Stop();
        _snow.Running = false;
        AppWindow.Hide();
    }

    public void CloseForReal()
    {
        _reallyClose = true;
        _vm.Stop();
        _binder.Dispose();
        Close();
    }

    /// <summary>The scale (DPI / 96) of the monitor at <paramref name="p"/>; 1 when Windows cannot say.</summary>
    private static double MonitorScale(TrayHost.NativePoint p)
    {
        try
        {
            var monitor = MonitorFromPoint(p, MONITOR_DEFAULTTONEAREST);
            if (monitor != 0 && GetDpiForMonitor(monitor, MDT_EFFECTIVE_DPI, out var dpi, out _) == 0 && dpi > 0) return dpi / 96.0;
        }
        catch (Exception) { }
        return 1;
    }

    private const uint MONITOR_DEFAULTTONEAREST = 2;
    private const int MDT_EFFECTIVE_DPI = 0;

    [LibraryImport("user32.dll")]
    private static partial nint MonitorFromPoint(TrayHost.NativePoint point, uint flags);

    [LibraryImport("shcore.dll")]
    private static partial int GetDpiForMonitor(nint monitor, int type, out uint dpiX, out uint dpiY);
}

/// <summary>
/// A live mini graph for one tray tile: the last minute as a line over a soft fill in the module colour, a dot on the
/// newest sample, and an optional second line (network upload). Samples are spread over the full width while fewer than
/// a minute's worth have arrived, so the graph draws from the first sample on. Percent tiles use a fixed 0–100 scale;
/// others scale to their recent peak. The history is copied before drawing: the real metrics stream fills it off the UI
/// thread.
/// </summary>
internal sealed partial class MiniGraph : Grid
{
    private const double GraphHeight = 32, Pad = 3;
    private readonly MetricTileViewModel _t;
    private readonly double? _fixedMax;
    private readonly Microsoft.UI.Xaml.Shapes.Path _area = new();
    private readonly Polyline _line;
    private readonly Polyline _line2;
    private readonly Ellipse _dot;

    public MiniGraph(MetricTileViewModel t, Color accent, Color? secondary, double? fixedMax, Binder binder)
    {
        _t = t;
        _fixedMax = fixedMax;
        Height = GraphHeight;
        IsHitTestVisible = false;
        _area.Fill = new LinearGradientBrush
        {
            StartPoint = new Point(0.5, 0),
            EndPoint = new Point(0.5, 1),
            GradientStops =
            {
                new GradientStop { Color = Ui.WithAlpha(accent, 0.42), Offset = 0 },
                new GradientStop { Color = Ui.WithAlpha(accent, 0.02), Offset = 1 },
            },
        };
        _line = new Polyline { Stroke = Ui.Brush(accent), StrokeThickness = 1.6, StrokeLineJoin = PenLineJoin.Round };
        _line2 = new Polyline { Stroke = Ui.Brush(secondary ?? accent), StrokeThickness = 1.2, StrokeLineJoin = PenLineJoin.Round, Opacity = 0.85 };
        _dot = new Ellipse { Width = 5, Height = 5, Fill = Ui.Brush(accent), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
        // a faint baseline so an idle graph still reads as a graph
        Children.Add(new Border { Height = 1, VerticalAlignment = VerticalAlignment.Bottom, Background = Ui.White(0.08) });
        Children.Add(_area);
        Children.Add(_line2);
        Children.Add(_line);
        Children.Add(_dot);
        SizeChanged += (_, _) => Draw();
        binder.OnCollection(t.History, Draw);
        binder.OnCollection(t.SecondaryHistory, Draw);
    }

    private static double[] Snapshot(IReadOnlyList<double> values)
    {
        for (int attempt = 0; attempt < 3; attempt++)
        {
            try { return values.ToArray(); }
            catch (Exception e) when (e is InvalidOperationException or ArgumentException) { }
        }
        return [];
    }

    private void Draw()
    {
        double width = ActualWidth;
        if (width <= 0) return;
        var a = Snapshot(_t.History);
        var b = Snapshot(_t.SecondaryHistory);
        double peak = Math.Max(a.DefaultIfEmpty(0).Max(), b.DefaultIfEmpty(0).Max());
        // percent tiles: 0..100; rates: their own peak with some headroom, never below 64 KB/s so idle noise stays low
        double max = _fixedMax ?? Math.Max(peak * 1.15, 64 * 1024);
        _line.Points = Points(a, width, max);
        _line2.Points = Points(b, width, max);
        _line2.Visibility = Ui.Show(b.Length > 0);
        if (a.Length == 0)
        {
            _area.Data = null;
            _dot.Visibility = Visibility.Collapsed;
            return;
        }
        var pts = _line.Points;
        var fig = new PathFigure { StartPoint = new Point(pts[0].X, GraphHeight), IsClosed = true, IsFilled = true };
        foreach (var pt in pts) fig.Segments.Add(new LineSegment { Point = pt });
        fig.Segments.Add(new LineSegment { Point = new Point(pts[^1].X, GraphHeight) });
        var geo = new PathGeometry();
        geo.Figures.Add(fig);
        _area.Data = geo;
        var last = pts[^1];
        _dot.Visibility = Visibility.Visible;
        _dot.Margin = new Thickness(Math.Min(last.X, width - 2.5) - 2.5, last.Y - 2.5, 0, 0);
    }

    private static PointCollection Points(double[] values, double width, double max)
    {
        var pc = new PointCollection();
        if (values.Length == 0) return pc;
        double usable = width - 3; // room for the end dot
        double Y(double v) => GraphHeight - Pad - Math.Clamp(v / max, 0, 1) * (GraphHeight - 2 * Pad);
        if (values.Length == 1)
        {
            pc.Add(new Point(0, Y(values[0])));
            pc.Add(new Point(usable, Y(values[0])));
            return pc;
        }
        int span = Math.Min(values.Length, MetricTileViewModel.HistoryLength) - 1;
        for (int i = 0; i < values.Length; i++)
            pc.Add(new Point(i * usable / span, Y(values[i])));
        return pc;
    }
}
