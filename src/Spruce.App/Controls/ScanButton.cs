using Path = Microsoft.UI.Xaml.Shapes.Path;
using System.Windows.Input;
using Microsoft.UI;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Spruce.App.Infrastructure;
using Spruce.Presentation.Infrastructure;
using Windows.Foundation;

namespace Spruce.App.Controls;

/// <summary>
/// The one big round button (DESIGN.md §1.4, §2): a 132 px glossy circle tinted by the module colour, a 1 px white
/// rim, a breathing ring at rest and a ring that fills clockwise while busy. Press squashes it to 0.94 and springs
/// back. It is a real Button underneath (keyboard, Narrator, Command/CanExecute).
/// </summary>
public sealed partial class ScanButton : UserControl
{
    private const double Box = 200;
    private const double Core = 132;
    private const double RingRadius = 80;

    private readonly Button _button = new();
    private readonly Grid _face = new() { Width = Core, Height = Core };
    private readonly Ellipse _body = new() { Width = Core, Height = Core };
    private readonly Ellipse _gloss = new() { Width = Core * 0.62, Height = Core * 0.34, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 10, 0, 0) };
    private readonly Ellipse _breath = new() { Width = 152, Height = 152, Stroke = Ui.White(0.9), StrokeThickness = 1.5, IsHitTestVisible = false };
    private readonly Ellipse _halo = new() { Width = 176, Height = 176, Stroke = Ui.White(0.18), StrokeThickness = 1, IsHitTestVisible = false };
    private readonly Ellipse _track = new() { Width = RingRadius * 2, Height = RingRadius * 2, Stroke = Ui.White(0.18), StrokeThickness = 4, IsHitTestVisible = false };
    private readonly Path _arc = new() { Stroke = Ui.White(0.95), StrokeThickness = 4, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, IsHitTestVisible = false };
    private readonly TextBlock _label = new() { FontSize = 19, FontWeight = FontWeights.SemiBold, Foreground = Ui.White(1), HorizontalAlignment = HorizontalAlignment.Center, FontFamily = Ui.Display };
    private readonly TextBlock _sub = new() { FontSize = 12.5, Foreground = Ui.White(0.85), HorizontalAlignment = HorizontalAlignment.Center, Visibility = Visibility.Collapsed };
    private readonly Grid _capHost = new() { Width = Core, Height = Core, IsHitTestVisible = false };
    private bool _busy;
    private double _progress;

    public ScanButton()
    {
        var root = new Grid { Width = Box, Height = Box };
        root.Children.Add(_halo);
        root.Children.Add(_breath);
        root.Children.Add(_track);
        var arcCanvas = new Canvas { Width = Box, Height = Box, IsHitTestVisible = false };
        arcCanvas.Children.Add(_arc);
        root.Children.Add(arcCanvas);

        _body.Stroke = Ui.White(0.4);
        _body.StrokeThickness = 1;
        _gloss.Fill = new LinearGradientBrush
        {
            StartPoint = new Point(0.5, 0),
            EndPoint = new Point(0.5, 1),
            GradientStops = { new GradientStop { Color = Ui.WithAlpha(Colors.White, 0.42), Offset = 0 }, new GradientStop { Color = Ui.WithAlpha(Colors.White, 0), Offset = 1 } },
        };
        _face.Children.Add(_body);
        _face.Children.Add(_gloss);
        var labels = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Spacing = 1 };
        labels.Children.Add(_label);
        labels.Children.Add(_sub);
        _face.Children.Add(labels);
        _face.Children.Add(_capHost);

        _button.Content = _face;
        _button.Width = Core;
        _button.Height = Core;
        _button.Padding = new Thickness(0);
        _button.CornerRadius = new CornerRadius(Core / 2);
        _button.BorderThickness = new Thickness(0);
        Ui.Style(_button, Ui.Transparent, Ui.Transparent, Ui.Transparent, Ui.White(1), Ui.Transparent);
        _button.AddHandler(PointerPressedEvent, new PointerEventHandler((_, _) => Motion.Squash(_face, Core / 2, Core / 2)), true);
        _button.PointerEntered += (_, _) => _body.Stroke = Ui.White(0.6);
        _button.PointerExited += (_, _) => _body.Stroke = Ui.White(0.4);
        root.Children.Add(_button);

        Content = root;
        HorizontalAlignment = HorizontalAlignment.Center;
        Loaded += (_, _) => UpdateRing();
        SetPalette(ModulePalette.Of("#3B1E8F", "#C2378B"));
        SetProgress(0);
        Label = "Scan";
    }

    /// <summary>The element the holiday snow cap sits on (top edge of the circle).</summary>
    public Grid CapHost => _capHost;

    public ICommand? Command
    {
        get => _button.Command;
        set => _button.Command = value;
    }

    public string Label
    {
        get => _label.Text;
        set
        {
            _label.Text = value;
            AutomationProperties.SetName(_button, value);
        }
    }

    /// <summary>Small line under the label ("16.75 GB", "5 tasks"). Empty hides it.</summary>
    public string SubLabel
    {
        get => _sub.Text;
        set { _sub.Text = value; _sub.Visibility = Ui.Show(!string.IsNullOrEmpty(value)); }
    }

    /// <summary>Breathing ring at rest; progress ring while busy.</summary>
    public bool IsBusy
    {
        get => _busy;
        set { if (_busy == value) return; _busy = value; UpdateRing(); }
    }

    public void SetProgress(double fraction)
    {
        _progress = Math.Clamp(fraction, 0, 1);
        _arc.Data = ArcGeometry(Box / 2, Box / 2, RingRadius, _progress);
    }

    /// <summary>Tints the button with the module palette: a lighter top, the palette's middle and end at the bottom.</summary>
    public void SetPalette(ModulePalette palette)
    {
        var mid = Ui.Hex(palette.Mid);
        var to = Ui.Hex(palette.To);
        var top = Ui.Mix(to, Colors.White, 0.28);
        _body.Fill = new LinearGradientBrush
        {
            StartPoint = new Point(0.5, 0),
            EndPoint = new Point(0.5, 1),
            GradientStops =
            {
                new GradientStop { Color = Ui.WithAlpha(top, 0.95), Offset = 0 },
                new GradientStop { Color = Ui.WithAlpha(Ui.Mix(mid, to, 0.6), 0.95), Offset = 0.62 },
                new GradientStop { Color = Ui.WithAlpha(Ui.Mix(mid, Colors.Black, 0.12), 0.95), Offset = 1 },
            },
        };
    }

    public void RefreshMotion() => UpdateRing();

    private void UpdateRing()
    {
        _track.Visibility = Ui.Show(_busy);
        _arc.Visibility = Ui.Show(_busy);
        if (!IsLoaded) return;
        if (_busy) Motion.StopBreathe(_breath);
        else Motion.Breathe(_breath, 152);
    }

    /// <summary>A clockwise arc from 12 o'clock covering <paramref name="fraction"/> of the circle.</summary>
    public static Geometry ArcGeometry(double cx, double cy, double r, double fraction)
    {
        fraction = Math.Clamp(fraction, 0, 1);
        if (fraction <= 0.0001) return new GeometryGroup();
        if (fraction >= 0.9999) return new EllipseGeometry { Center = new Point(cx, cy), RadiusX = r, RadiusY = r };
        double angle = fraction * 2 * Math.PI;
        var start = new Point(cx, cy - r);
        var end = new Point(cx + r * Math.Sin(angle), cy - r * Math.Cos(angle));
        var figure = new PathFigure { StartPoint = start, IsClosed = false, IsFilled = false };
        figure.Segments.Add(new ArcSegment
        {
            Point = end,
            Size = new Size(r, r),
            SweepDirection = SweepDirection.Clockwise,
            IsLargeArc = fraction > 0.5,
        });
        var geo = new PathGeometry();
        geo.Figures.Add(figure);
        return geo;
    }
}
