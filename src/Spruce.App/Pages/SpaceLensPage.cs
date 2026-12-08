using System.Numerics;
using Microsoft.Graphics.Canvas;
using Microsoft.Graphics.Canvas.Geometry;
using Microsoft.Graphics.Canvas.UI.Xaml;
using Microsoft.UI;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Spruce.App.Controls;
using Spruce.App.Infrastructure;
using Spruce.App.Shell;
using Spruce.Presentation.Infrastructure;
using Spruce.Presentation.Models;
using Spruce.Presentation.ViewModels;
using Windows.UI;

namespace Spruce.App.Pages;

/// <summary>
/// Space Lens (mockup 36–40): pick a drive and scan (landing), then a Win2D sunburst of the current folder —
/// hover names a segment, click a folder to zoom in, click the centre to zoom out — with a breadcrumb, a side list
/// of the folder's children with check boxes, and "Review and remove" (moves to the Recycle Bin after a confirmation).
/// </summary>
public sealed partial class SpaceLensPage(ShellViewModel shell, SpaceLensViewModel vm, SheetHost sheets) : ModulePage(shell, vm, sheets)
{
    private ArtView? _art;
    private Binder _rowBinder = new();

    protected override FrameworkElement CreateOverview()
    {
        var root = new Grid();
        var landing = Landing();
        var map = Map();
        root.Children.Add(landing);
        root.Children.Add(map);
        Binder.On(vm, nameof(SpaceLensViewModel.State), () =>
        {
            bool isMap = vm.State == LensState.Map;
            landing.Visibility = Ui.Show(!isMap);
            if (isMap && map.Visibility != Visibility.Visible) Motion.SlideIn(map, 12, 360);
            map.Visibility = Ui.Show(isMap);
            _art?.SetArt(vm.Descriptor.ArtKey, vm.State == LensState.Scanning ? "scanning" : null, Shell.IsHoliday);
        });
        BindConfirm(vm, nameof(SpaceLensViewModel.IsConfirmingRemove), () => vm.IsConfirmingRemove,
            () => SheetHost.Confirm(Loc.T("LensRemoveTitle"), Loc.F("LensRemoveBody", vm.SelectedText),
                vm.EffectiveSelection().Select(n => $"{n.Path}  ({n.SizeText})"), Loc.T("MoveToRecycleBin"),
                () => vm.RemoveSelectedCommand.Execute(null), () => vm.CancelRemoveCommand.Execute(null), danger: true, icon: "trash"),
            () => vm.CancelRemoveCommand.Execute(null));
        MessageText(vm, nameof(SpaceLensViewModel.Message), () => vm.Message);
        return root;
    }

    public override void OnShown()
    {
        if (_art is not null && vm.State == LensState.Idle) Motion.SpringFrom(_art, 0.92f, 0, _art.ArtSize / 2, _art.ArtSize / 2, 0.8f, 60);
    }

    // ---------------- landing / scanning ----------------

    /// <summary>
    /// Landing in the CleanMyMac 2024 layout (tilting art left; title, sentence, feature rows and the drive chips
    /// right; the round button half out of the bottom edge), then one column while scanning, like the other modules.
    /// </summary>
    private FlowStage Landing()
    {
        _art = new ArtView(312) { HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, -20, 0, -28) };
        _art.SetArt(vm.Descriptor.ArtKey, null, Shell.IsHoliday);

        var landing = new LandingBlock(vm.Descriptor.Id);
        landing.Title.Text = vm.Descriptor.Title;
        landing.Sub.Text = vm.Descriptor.Sub;
        var title = Ui.Title(vm.Descriptor.Title);
        var sub = Ui.Sentence(vm.Descriptor.Sub);
        var texts = new StackPanel { Spacing = 6, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(24, 0, 24, 0) };
        texts.Children.Add(title);
        texts.Children.Add(sub);

        var drives = new StackPanel { Spacing = 8, HorizontalAlignment = HorizontalAlignment.Left };
        Binder.OnCollection(vm.Drives, () =>
        {
            drives.Children.Clear();
            foreach (var d in vm.Drives) drives.Children.Add(DriveButton(d));
        });
        Binder.On(vm, nameof(SpaceLensViewModel.SelectedDrive), () =>
        {
            foreach (var b in drives.Children.OfType<Button>())
            {
                bool on = b.Tag is DriveSummary d && d == vm.SelectedDrive;
                Ui.Style(b, on ? Ui.White(0.2) : Ui.White(0.08), on ? Ui.White(0.24) : Ui.White(0.13), Ui.White(0.1), Ui.White(1), on ? Ui.White(0.6) : Ui.White(0.12));
            }
        });
        var usage = Ui.Text("", 13, 0.72);
        Binder.On(vm, nameof(SpaceLensViewModel.SelectedDrive), () => usage.Text = vm.DriveUsageText ?? "");
        var extra = new StackPanel { Spacing = 10 };
        extra.Children.Add(drives);
        extra.Children.Add(usage);
        landing.SetExtra(extra);

        var button = new ScanButton();
        var buttonHost = new Grid { HorizontalAlignment = HorizontalAlignment.Center };
        buttonHost.Children.Add(button);
        var ticker = Ui.Text("", 12.5, 0.72);
        ticker.HorizontalAlignment = HorizontalAlignment.Center;
        ticker.FontFamily = new Microsoft.UI.Xaml.Media.FontFamily("Cascadia Mono, Consolas");
        ticker.MaxWidth = 560;
        ticker.Height = 18;
        ticker.Margin = new Thickness(0, 2, 0, 0);

        var stage = new FlowStage(_art, null, texts, null, buttonHost, ticker, landing.Root);
        stage.SizeChanged += (_, e) => landing.Fit(e.NewSize.Width, e.NewSize.Height);
        Binder.On(Shell, nameof(ShellViewModel.IsHoliday), () =>
        {
            var palette = Module.Descriptor.PaletteFor(Shell.IsHoliday);
            button.SetPalette(palette);
            landing.SetPalette(palette);
            _art.SetArt(vm.Descriptor.ArtKey, vm.State == LensState.Scanning ? "scanning" : null, Shell.IsHoliday);
        });
        bool first = true;
        Binder.On(vm, [nameof(SpaceLensViewModel.State), nameof(SpaceLensViewModel.Progress), nameof(SpaceLensViewModel.Ticker)], () =>
        {
            bool scanning = vm.State == LensState.Scanning;
            button.Command = scanning ? vm.StopCommand : vm.ScanCommand;
            button.Label = scanning ? Loc.T("Stop") : Loc.T("Scan");
            button.IsBusy = scanning;
            button.SetProgress(scanning ? vm.Progress : 0);
            ticker.Text = scanning ? vm.Ticker : "";
            bool wasLanding = stage.IsLanding;
            stage.SetLanding(!scanning, animate: !first, () =>
            {
                landing.Root.Visibility = Ui.Show(!scanning);
                texts.Visibility = Ui.Show(scanning);
                ticker.Visibility = Ui.Show(scanning);
            });
            if (scanning && wasLanding && !first) Motion.SlideIn(texts, 12, 360, 80);
            first = false;
        });
        return stage;
    }

    /// <summary>"Windows (C:)": the label once. Drive labels from the service already end with the root.</summary>
    internal static string DriveText(DriveSummary d)
    {
        var root = d.Root.TrimEnd('\\');
        return string.IsNullOrWhiteSpace(d.Label) ? root
            : d.Label.Contains(root, StringComparison.OrdinalIgnoreCase) ? d.Label
            : $"{d.Label} ({root})";
    }

    private Button DriveButton(DriveSummary d)
    {
        var s = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Padding = new Thickness(12, 6, 14, 6) };
        s.Children.Add(Icons.Create("disk", 18, Ui.White(0.95)));
        s.Children.Add(Ui.Text(DriveText(d), 13.5, 1, semibold: true));
        s.Children.Add(Ui.Text(Loc.F("FreeOf", Format.Bytes(d.FreeBytes)), 12.5, 0.7));
        var b = Ui.Plain(s, radius: 18);
        b.HorizontalAlignment = HorizontalAlignment.Left;
        b.BorderThickness = new Thickness(1);
        b.Tag = d;
        AutomationProperties.SetName(b, DriveText(d));
        b.Click += (_, _) => vm.SelectedDrive = d;
        return b;
    }

    // ---------------- map ----------------

    private Grid Map()
    {
        var crumbs = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4 };
        Binder.OnCollection(vm.Breadcrumb, () =>
        {
            crumbs.Children.Clear();
            for (int i = 0; i < vm.Breadcrumb.Count; i++)
            {
                if (i > 0) crumbs.Children.Add(Icons.Create("chevR", 12, Ui.White(0.6)));
                var n = vm.Breadcrumb[i];
                var b = Ui.Plain(Ui.Text(n.Name, 13.5, i == vm.Breadcrumb.Count - 1 ? 1 : 0.75, semibold: i == vm.Breadcrumb.Count - 1), vm.NavigateToCommand, n, 8);
                b.Padding = new Thickness(8, 4, 8, 4);
                crumbs.Children.Add(b);
            }
        });
        var rescan = Ui.Pill(Loc.T("ScanAgain"), PillKind.Ghost, vm.ScanCommand, "refresh", height: 30);
        var head = Ui.Columns(Ui.Star(), Ui.Auto);
        head.Children.Add(crumbs.At(0, 0));
        head.Children.Add(rescan.At(0, 1));
        head.Margin = new Thickness(0, 0, 0, 10);

        var sunburst = new Sunburst(vm) { HorizontalAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Stretch };
        var hover = Ui.Text("", 13, 0.9);
        hover.HorizontalAlignment = HorizontalAlignment.Center;
        Binder.On(vm, [nameof(SpaceLensViewModel.Hovered), nameof(SpaceLensViewModel.Current)], () =>
        {
            var n = vm.Hovered ?? vm.Current;
            hover.Text = n is null ? "" : $"{n.Name} · {n.SizeText}";
            sunburst.Invalidate();
        });
        var left = Ui.Rows(Ui.Star(), Ui.Auto);
        left.Children.Add(sunburst.At(0));
        left.Children.Add(hover.At(1));

        // Side list: the current folder's children.
        var items = new StackPanel { Spacing = 4 };
        void Rebuild()
        {
            _rowBinder.Dispose();
            _rowBinder = new Binder();
            items.Children.Clear();
            if (vm.Current is null) return;
            int index = 0;
            foreach (var n in vm.Current.Children.Take(200)) items.Children.Add(NodeRow(n, sunburst.ColorFor(index++, 0, 0)));
            sunburst.Invalidate();
        }
        Binder? currentBinder = null;
        Binder.On(vm, nameof(SpaceLensViewModel.Current), () =>
        {
            currentBinder?.Dispose();
            currentBinder = new Binder();
            if (vm.Current is { } c) currentBinder.On(c, nameof(SpaceNodeViewModel.Children), Rebuild);
            else Rebuild();
        });
        Binder.Hook(() => { }, () => currentBinder?.Dispose());
        // The chart is tinted in the module's own palette (holiday too); the list's swatches follow it.
        Binder.On(Shell, nameof(ShellViewModel.IsHoliday), () =>
        {
            sunburst.Palette = Module.Descriptor.PaletteFor(Shell.IsHoliday);
            Rebuild();
        });
        var side = Ui.Card(Ui.Scroll(items), 18, 0.1, new Thickness(10));
        side.Width = 340;

        var body = Ui.Columns(Ui.Star(), Ui.Auto);
        body.ColumnSpacing = 18;
        body.Children.Add(left.At(0, 0));
        body.Children.Add(side.At(0, 1));

        var (bar, summary, _, buttons) = FooterBar();
        buttons.Children.Add(Ui.Pill(Loc.T("ReviewAndRemove"), PillKind.Danger, vm.RemoveSelectedCommand, "trash", height: 34));
        Binder.OnCollection(vm.SelectedItems, () =>
        {
            summary.Text = vm.SelectedItems.Count == 0 ? Loc.T("LensTickHint") : Loc.F("LensSelected", vm.SelectedText);
            sunburst.Invalidate();
        });

        var g = Ui.Rows(Ui.Auto, Ui.Star(), Ui.Auto);
        g.Padding = new Thickness(28, 0, 28, 20);
        g.Children.Add(head.At(0));
        g.Children.Add(body.At(1));
        g.Children.Add(bar.At(2));
        g.Visibility = Visibility.Collapsed;
        return g;
    }

    /// <summary>A side-list row: check, the segment's colour (as in the chart), icon, name, size.</summary>
    private Grid NodeRow(SpaceNodeViewModel n, Color tone)
    {
        var g = Ui.Columns(Ui.Auto, Ui.Auto, Ui.Auto, Ui.Star(), Ui.Auto);
        g.ColumnSpacing = 10;
        g.Padding = new Thickness(4, 4, 8, 4);
        g.Background = Ui.Transparent;
        var check = new RoundCheck();
        BindCheck(check, _rowBinder, n, nameof(SpaceNodeViewModel.IsSelected), () => n.IsSelected, v => n.IsSelected = v, n.Name);
        g.Children.Add(check.At(0, 0));
        var swatch = new Border { Width = 4, Height = 18, CornerRadius = new CornerRadius(2), Background = new Microsoft.UI.Xaml.Media.SolidColorBrush(tone), VerticalAlignment = VerticalAlignment.Center };
        g.Children.Add(swatch.At(0, 1));
        g.Children.Add(Icons.Create(n.IsFolder ? "folder" : "file", 18, Ui.White(0.85)).At(0, 2));
        var name = Ui.Plain(Ui.Text(n.Name, 13.5, 0.95), n.HasChildren ? vm.ZoomInCommand : null, n, 8);
        name.Padding = new Thickness(4, 3, 4, 3);
        name.HorizontalAlignment = HorizontalAlignment.Left;
        g.Children.Add(name.At(0, 3));
        var size = Ui.Text("", 12.5, 0.75);
        size.VerticalAlignment = VerticalAlignment.Center;
        _rowBinder.On(n, nameof(SpaceNodeViewModel.SizeBytes), () => size.Text = n.SizeText);
        g.Children.Add(size.At(0, 4));
        // A node the delete guard refuses (a profile, a Known Folder root): greyed, no check, the reason as tooltip
        // and description.
        RowState.Block(g, check, n.Model.NotRemovableReason);
        g.PointerEntered += (_, _) => vm.Hovered = n;
        g.PointerExited += (_, _) => { if (vm.Hovered == n) vm.Hovered = null; };
        return g;
    }
}

/// <summary>The Win2D sunburst: three rings around the current folder, hit-tested by angle and radius.</summary>
public sealed partial class Sunburst : UserControl
{
    private const int Rings = 3;
    private const float TwoPi = MathF.PI * 2;
    private readonly SpaceLensViewModel _vm;
    private readonly CanvasControl _canvas = new();
    private readonly List<(SpaceNodeViewModel Node, int Depth, float Start, float Sweep, Color Tone)> _segments = [];
    private double _hue = 24, _sat = 0.62;
    private ModulePalette? _palette;
    private float _cx, _cy, _r0, _ring;

    public Sunburst(SpaceLensViewModel vm)
    {
        _vm = vm;
        _canvas.Draw += OnDraw;
        _canvas.PointerMoved += OnMoved;
        _canvas.PointerExited += (_, _) => { if (_vm.Hovered is not null) _vm.Hovered = null; };
        _canvas.Tapped += OnTapped;
        _canvas.Unloaded += (_, _) => _canvas.RemoveFromVisualTree();
        AutomationProperties.SetName(this, Loc.T("SunburstName"));
        Content = _canvas;
    }

    public void Invalidate() => _canvas.Invalidate();

    /// <summary>The module palette the rings are tinted from (Space Lens: the orange family). Its glow colour sets the
    /// base hue; segments are tonal steps of it, like CleanMyMac's one-colour Space Lens.</summary>
    public ModulePalette? Palette
    {
        get => _palette;
        set
        {
            if (value == _palette) return;
            _palette = value;
            if (value is not null) (_hue, _sat) = HueSat(Ui.Hex(value.Glow));
            Invalidate();
        }
    }

    // Neighbouring top-level segments alternate light and dark and drift a few degrees either side of the base hue,
    // so they stay apart without leaving the palette.
    private static readonly double[] TopLight = [0.66, 0.50, 0.73, 0.57, 0.45, 0.62, 0.54, 0.69];
    private static readonly double[] TopHue = [0, -9, 7, -4, 12, -13, 4, -7];

    /// <summary>The tone of a segment: <paramref name="top"/> is the index of its top-level ancestor among the current
    /// folder's children, <paramref name="depth"/> its ring (0 = innermost), <paramref name="sibling"/> its index under
    /// its parent. Outer rings are lighter and a little less saturated; siblings alternate by a small step.</summary>
    public Color ColorFor(int top, int depth, int sibling)
    {
        double l = TopLight[top % TopLight.Length] + depth * 0.04 + (depth > 0 && sibling % 2 == 1 ? -0.08 : 0);
        double s = Math.Clamp(_sat + 0.12 - depth * 0.09, 0.25, 0.9);
        double h = (_hue + TopHue[top % TopHue.Length] + 360) % 360;
        return Ui.Hsl(h, s, Math.Clamp(l, 0.3, 0.86));
    }

    private static (double Hue, double Sat) HueSat(Color c)
    {
        double r = c.R / 255.0, g = c.G / 255.0, b = c.B / 255.0;
        double max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b)), d = max - min;
        if (d < 1e-6) return (24, 0.3);
        double l = (max + min) / 2;
        double s = d / (1 - Math.Abs(2 * l - 1));
        double h = max == r ? 60 * (((g - b) / d) % 6) : max == g ? 60 * ((b - r) / d + 2) : 60 * ((r - g) / d + 4);
        return ((h + 360) % 360, Math.Clamp(s, 0.35, 0.8));
    }

    private void OnDraw(CanvasControl sender, CanvasDrawEventArgs args)
    {
        var ds = args.DrawingSession;
        _segments.Clear();
        var current = _vm.Current;
        if (current is null) return;
        var w = (float)sender.ActualWidth;
        var h = (float)sender.ActualHeight;
        _cx = w / 2;
        _cy = h / 2;
        var radius = MathF.Min(w, h) / 2 - 6;
        _r0 = radius * 0.3f;
        _ring = (radius - _r0) / Rings;

        Collect(current, 0, -MathF.PI / 2, TwoPi, 0, 0);

        var selected = _vm.SelectedItems.ToHashSet();
        foreach (var (node, depth, start, sweep, tone) in _segments)
        {
            var inner = _r0 + depth * _ring + 1.5f;
            var outer = inner + _ring - 3f;
            var color = tone;
            if (node == _vm.Hovered) color = Ui.Mix(color, Colors.White, 0.35);
            using var geo = Segment(sender, inner, outer, start, sweep);
            ds.FillGeometry(geo, Ui.WithAlpha(color, 0.92));
            if (selected.Contains(node)) ds.DrawGeometry(geo, Colors.White, 2.5f);
        }

        // Centre: the current folder, click to go up.
        var centreColor = _vm.Hovered is null ? Ui.WithAlpha(Colors.White, 0.16) : Ui.WithAlpha(Colors.White, 0.12);
        ds.FillCircle(_cx, _cy, _r0 - 4, centreColor);
        ds.DrawCircle(_cx, _cy, _r0 - 4, Ui.WithAlpha(Colors.White, 0.3), 1);
        using var fmt = new Microsoft.Graphics.Canvas.Text.CanvasTextFormat
        {
            FontSize = 15,
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            HorizontalAlignment = Microsoft.Graphics.Canvas.Text.CanvasHorizontalAlignment.Center,
            VerticalAlignment = Microsoft.Graphics.Canvas.Text.CanvasVerticalAlignment.Center,
            WordWrapping = Microsoft.Graphics.Canvas.Text.CanvasWordWrapping.NoWrap,
        };
        ds.DrawText(current.SizeText, new System.Numerics.Vector2(_cx, _cy - 9), Colors.White, fmt);
        fmt.FontSize = 11.5f;
        fmt.FontWeight = Microsoft.UI.Text.FontWeights.Normal;
        ds.DrawText(current.Parent is null ? current.Name : Loc.T("ClickToGoUp"), new Vector2(_cx, _cy + 11), Ui.WithAlpha(Colors.White, 0.75), fmt);
    }

    /// <param name="top">Index of the top-level segment this branch belongs to (its tone family).</param>
    private void Collect(SpaceNodeViewModel node, int depth, float start, float sweep, int guard, int top)
    {
        if (depth >= Rings || guard > 4000) return;
        if (node.SizeBytes <= 0) return;
        float s = start;
        int i = 0;
        foreach (var child in node.Children)
        {
            var childSweep = sweep * (float)((double)child.SizeBytes / node.SizeBytes);
            if (childSweep < 0.006f) break; // children are sorted largest first: the rest are too thin to draw
            int family = depth == 0 ? i : top;
            _segments.Add((child, depth, s, childSweep, ColorFor(family, depth, i)));
            if (child.HasChildren) Collect(child, depth + 1, s, childSweep, guard + _segments.Count, family);
            s += childSweep;
            i++;
        }
    }

    private CanvasGeometry Segment(ICanvasResourceCreator rc, float inner, float outer, float start, float sweep)
    {
        sweep = MathF.Min(sweep, TwoPi - 0.0005f);
        var gap = sweep > 0.02f ? 0.004f : 0;
        var a0 = start + gap;
        var a1 = start + sweep - gap;
        var large = a1 - a0 > MathF.PI ? CanvasArcSize.Large : CanvasArcSize.Small;
        using var pb = new CanvasPathBuilder(rc);
        pb.BeginFigure(Point(outer, a0));
        pb.AddArc(Point(outer, a1), outer, outer, 0, CanvasSweepDirection.Clockwise, large);
        pb.AddLine(Point(inner, a1));
        pb.AddArc(Point(inner, a0), inner, inner, 0, CanvasSweepDirection.CounterClockwise, large);
        pb.EndFigure(CanvasFigureLoop.Closed);
        return CanvasGeometry.CreatePath(pb);
    }

    private Vector2 Point(float r, float a) => new(_cx + r * MathF.Cos(a), _cy + r * MathF.Sin(a));

    private (SpaceNodeViewModel? Node, bool Centre) HitTest(global::Windows.Foundation.Point p)
    {
        var dx = (float)p.X - _cx;
        var dy = (float)p.Y - _cy;
        var dist = MathF.Sqrt(dx * dx + dy * dy);
        if (dist < _r0) return (null, true);
        var depth = (int)((dist - _r0) / MathF.Max(_ring, 1));
        if (depth >= Rings) return (null, false);
        var angle = MathF.Atan2(dy, dx);
        foreach (var (node, d, start, sweep, _) in _segments)
        {
            if (d != depth) continue;
            var rel = angle - start;
            while (rel < 0) rel += TwoPi;
            while (rel >= TwoPi) rel -= TwoPi;
            if (rel <= sweep) return (node, false);
        }
        return (null, false);
    }

    private void OnMoved(object sender, PointerRoutedEventArgs e)
    {
        var (node, centre) = HitTest(e.GetCurrentPoint(_canvas).Position);
        if (_vm.Hovered != node) _vm.Hovered = node;
        ProtectedCursor = InputSystemCursor.Create(node?.HasChildren == true || (centre && _vm.Current?.Parent is not null) ? InputSystemCursorShape.Hand : InputSystemCursorShape.Arrow);
    }

    private void OnTapped(object sender, TappedRoutedEventArgs e)
    {
        var (node, centre) = HitTest(e.GetPosition(_canvas));
        if (centre)
        {
            if (_vm.ZoomOutCommand.CanExecute(null)) _vm.ZoomOutCommand.Execute(null);
        }
        else if (node is not null)
        {
            if (node.HasChildren) _vm.ZoomInCommand.Execute(node);
            else node.IsSelected = !node.IsSelected;
        }
    }
}
