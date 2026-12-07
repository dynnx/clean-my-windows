using Microsoft.UI;
using Microsoft.UI.Composition.SystemBackdrops;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Spruce.App.Controls;
using Spruce.App.Infrastructure;
using Spruce.App.Shell;
using Spruce.Presentation.ViewModels;
using Windows.Graphics;

namespace Spruce.App.Tray;

/// <summary>
/// The tray flyout (mockup 49 / 61): a small Mica window above the notification area with four live tiles
/// (CPU, memory, disk, network) and their sparklines, battery when there is one, notices, and Free up RAM /
/// Smart Care / Open Spruce. Live data streams only while it is open. Holiday: light snow in the header.
/// </summary>
public sealed partial class TrayFlyout : Window
{
    private const int W = 360, H = 470;
    private readonly ShellViewModel _shell;
    private readonly MainWindow _main;
    private readonly TrayViewModel _vm;
    private readonly Binder _binder = new();
    private readonly SnowLayer _snow = new(0.25f) { IsHitTestVisible = false };
    private bool _reallyClose;

    public TrayFlyout(ShellViewModel shell, MainWindow main)
    {
        _shell = shell;
        _main = main;
        _vm = shell.Tray;
        Title = Loc.T("AppName");
        SystemBackdrop = new MicaBackdrop { Kind = MicaKind.BaseAlt };

        var presenter = OverlappedPresenter.Create();
        presenter.IsResizable = false;
        presenter.IsMaximizable = false;
        presenter.IsMinimizable = false;
        presenter.IsAlwaysOnTop = true;
        presenter.SetBorderAndTitleBar(true, false);
        AppWindow.SetPresenter(presenter);
        AppWindow.IsShownInSwitchers = false;

        Content = Build();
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
    internal FrameworkElement CaptureRoot => (FrameworkElement)Content;

    /// <summary>The header snow (a swap chain the tour paints on top of the capture).</summary>
    internal (FrameworkElement Element, ISnapshotPaint Paint)[] SnapshotLayers => [(_snow, _snow)];

    /// <summary>When the flyout last closed. A click on the tray icon first deactivates (closes) the flyout; the
    /// click itself must not then open it again.</summary>
    public DateTimeOffset LastHidden { get; private set; }

    private Grid Build()
    {
        var root = new Grid { RequestedTheme = ElementTheme.Dark, Background = Ui.Black(0.2), Padding = new Thickness(14) };
        var stack = new StackPanel { Spacing = 10 };

        // Header.
        var header = new Grid { Height = 40 };
        var title = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, VerticalAlignment = VerticalAlignment.Center };
        title.Children.Add(new MarkView(24));
        title.Children.Add(Ui.Text(Loc.T("AppName"), 15, 1, semibold: true));
        header.Children.Add(_snow);
        header.Children.Add(title);
        var defender = Ui.Text("", 12, 0.8);
        defender.HorizontalAlignment = HorizontalAlignment.Right;
        defender.VerticalAlignment = VerticalAlignment.Center;
        header.Children.Add(defender);
        _binder.On(_vm, nameof(TrayViewModel.DefenderOk), () =>
        {
            defender.Text = _vm.DefenderOk ? Loc.T("TrayProtected") : Loc.T("TrayCheckProtection");
            defender.Foreground = _vm.DefenderOk ? Ui.Safe : Ui.Warn;
        });
        _binder.On(_shell, nameof(ShellViewModel.ShowSnow), () =>
        {
            _snow.Visibility = Ui.Show(_shell.ShowSnow);
            _snow.Running = _shell.ShowSnow && IsShown;
        });
        stack.Children.Add(header);

        // 2 × 2 tiles.
        var tiles = new Grid { ColumnSpacing = 8, RowSpacing = 8 };
        tiles.ColumnDefinitions.Add(new ColumnDefinition { Width = Ui.Star() });
        tiles.ColumnDefinitions.Add(new ColumnDefinition { Width = Ui.Star() });
        tiles.RowDefinitions.Add(new RowDefinition { Height = Ui.Auto });
        tiles.RowDefinitions.Add(new RowDefinition { Height = Ui.Auto });
        tiles.Children.Add(Tile(_vm.Cpu).At(0, 0));
        tiles.Children.Add(Tile(_vm.Memory).At(0, 1));
        tiles.Children.Add(Tile(_vm.Disk).At(1, 0));
        tiles.Children.Add(Tile(_vm.Network).At(1, 1));
        stack.Children.Add(tiles);

        // Battery.
        var battery = Tile(_vm.Battery, sparkline: false);
        _binder.On(_vm.Battery, nameof(MetricTileViewModel.IsVisible), () => battery.Visibility = Ui.Show(_vm.Battery.IsVisible));
        stack.Children.Add(battery);

        // Notices and messages.
        var notices = new StackPanel { Spacing = 4 };
        _binder.OnCollection(_vm.Notices, () =>
        {
            notices.Children.Clear();
            foreach (var n in _vm.Notices.Take(3))
            {
                var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
                row.Children.Add(Icons.Create("bell", 14, Ui.Warn));
                var t = Ui.Text(n, 12.5, 0.9);
                t.TextWrapping = TextWrapping.WrapWholeWords;
                t.MaxWidth = 300;
                row.Children.Add(t);
                notices.Children.Add(row);
            }
        });
        stack.Children.Add(notices);
        var message = Ui.Text("", 12.5, 0.85);
        message.TextWrapping = TextWrapping.WrapWholeWords;
        _binder.On(_vm, nameof(TrayViewModel.Message), () =>
        {
            message.Text = _vm.Message ?? "";
            message.Visibility = Ui.Show(!string.IsNullOrEmpty(_vm.Message));
        });
        stack.Children.Add(message);

        // Buttons.
        var freeRam = Ui.Pill(Loc.T("FreeUpRam"), PillKind.Secondary, _vm.FreeRamCommand, "memory", height: 34);
        var smart = Ui.Pill(Loc.T("SmartCare"), PillKind.White, height: 34, icon: "smart");
        smart.Click += (_, _) => { HideFlyout(); _main.ShowFromTray(); _vm.SmartCareCommand.Execute(null); };
        _binder.On(_vm, nameof(TrayViewModel.IsFreeingRam), () => Ui.SetPillLabel(freeRam, _vm.IsFreeingRam ? Loc.T("Freeing") : Loc.T("FreeUpRam")));
        var buttons = Ui.Columns(Ui.Star(), Ui.Star());
        buttons.ColumnSpacing = 8;
        freeRam.HorizontalAlignment = HorizontalAlignment.Stretch;
        smart.HorizontalAlignment = HorizontalAlignment.Stretch;
        buttons.Children.Add(freeRam.At(0, 0));
        buttons.Children.Add(smart.At(0, 1));
        stack.Children.Add(buttons);
        var open = Ui.Pill(Loc.T("OpenSpruce"), PillKind.Ghost, height: 32);
        open.HorizontalAlignment = HorizontalAlignment.Stretch;
        open.Click += (_, _) => { HideFlyout(); _main.ShowFromTray(); _vm.OpenAppCommand.Execute(null); };
        stack.Children.Add(open);

        root.Children.Add(stack);
        return root;
    }

    /// <summary>One live tile: title, value, sub line, and a sparkline of the last minute.</summary>
    private Border Tile(MetricTileViewModel t, bool sparkline = true)
    {
        var title = Ui.Text(t.Title, 12, 0.7, semibold: true);
        var value = Ui.Text("", 20, 1, semibold: true, display: true);
        var sub = Ui.Text("", 11.5, 0.65);
        var s = new StackPanel { Spacing = 1 };
        s.Children.Add(title);
        s.Children.Add(value);
        s.Children.Add(sub);
        var spark = new Polyline { Stroke = Ui.White(0.85), StrokeThickness = 1.4, Height = 26, Stretch = Stretch.None, Margin = new Thickness(0, 6, 0, 0), StrokeLineJoin = PenLineJoin.Round };
        var spark2 = new Polyline { Stroke = Ui.Brush("#7CC8FF", 0.85), StrokeThickness = 1.2, Height = 26, Stretch = Stretch.None, Margin = new Thickness(0, 6, 0, 0) };
        var sparkHost = new Grid { Height = 32 };
        sparkHost.Children.Add(spark);
        sparkHost.Children.Add(spark2);
        if (sparkline) s.Children.Add(sparkHost);
        _binder.On(t, [nameof(MetricTileViewModel.ValueText), nameof(MetricTileViewModel.SubText)], () =>
        {
            value.Text = t.ValueText;
            sub.Text = t.SubText;
            AutomationProperties.SetName(s, $"{t.Title} {t.ValueText} {t.SubText}");
        });
        if (sparkline)
        {
            void Draw()
            {
                const double width = 140, height = 26;
                var max = Math.Max(t.HistoryMax, 1e-6);
                spark.Points = Points(t.History, width, height, max);
                spark2.Points = Points(t.SecondaryHistory, width, height, max);
            }
            _binder.OnCollection(t.History, Draw);
            _binder.OnCollection(t.SecondaryHistory, Draw);
        }
        return Ui.Card(s, 14, 0.09, new Thickness(12, 10, 12, 10));
    }

    private static PointCollection Points(IReadOnlyList<double> values, double width, double height, double max)
    {
        var pc = new PointCollection();
        int n = MetricTileViewModel.HistoryLength;
        int offset = n - values.Count;
        for (int i = 0; i < values.Count; i++)
            pc.Add(new global::Windows.Foundation.Point((offset + i) * width / (n - 1), height - Math.Clamp(values[i] / max, 0, 1) * height));
        return pc;
    }

    /// <summary>Shows the flyout just above the cursor (the notification area), inside the work area.</summary>
    public void ShowNearCursor()
    {
        double scale = 1;
        try
        {
            var dpi = GetDpiForWindow(WinRT.Interop.WindowNative.GetWindowHandle(this));
            if (dpi > 0) scale = dpi / 96.0;
        }
        catch (Exception) { scale = 1; }
        // The client area fits the content (tiles, battery, notices, buttons): a fixed outer size cut off the last
        // button once the border took its share.
        double height = H;
        if (Content is FrameworkElement content)
        {
            content.Measure(new global::Windows.Foundation.Size(W, double.PositiveInfinity));
            if (content.DesiredSize.Height > 100) height = Math.Clamp(content.DesiredSize.Height, 320, 720);
        }
        TrayHost.GetCursorPos(out var p);
        var area = DisplayArea.GetFromPoint(new PointInt32(p.X, p.Y), DisplayAreaFallback.Nearest).WorkArea;
        AppWindow.ResizeClient(new SizeInt32((int)(W * scale), (int)Math.Min(height * scale, area.Height - 16)));
        var size = AppWindow.Size;
        int x = Math.Clamp(p.X - size.Width / 2, area.X + 8, Math.Max(area.X + 8, area.X + area.Width - size.Width - 8));
        int y = p.Y > area.Y + area.Height / 2 ? area.Y + area.Height - size.Height - 8 : area.Y + 8;
        AppWindow.Move(new PointInt32(x, y));
        AppWindow.Show();
        Activate();
        IsShown = true;
        _snow.Running = _shell.ShowSnow;
        _ = _vm.StartAsync();
        if (Content is FrameworkElement root) Motion.SlideIn(root, 10, 240);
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

    [System.Runtime.InteropServices.LibraryImport("user32.dll")]
    private static partial uint GetDpiForWindow(nint hwnd);

    public void CloseForReal()
    {
        _reallyClose = true;
        _vm.Stop();
        _binder.Dispose();
        Close();
    }
}
