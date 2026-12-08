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
using Windows.UI;

namespace Spruce.App.Controls;

/// <summary>
/// The one round button (DESIGN.md §1.4, §2; the owner's brief 2): an 86 px circle with a semi-transparent glowing fill
/// in the tab's colour (<see cref="ModulePalette.Button1"/> → <see cref="ModulePalette.Button2"/>), a crisp 1.5 px
/// rgba(255,255,255,0.65) ring, a wide soft radial halo in the tab's colour around it, and centred white "Scan" text.
/// A faint ring breathes at rest; a ring fills clockwise just outside the circle while busy (Stop), and the label
/// follows the flow (Scan / Stop / Clean / Run). Press squashes it to 0.94 and springs back. It is a real Button
/// underneath (keyboard, Narrator, Command/CanExecute).
/// </summary>
public sealed partial class ScanButton : UserControl
{
    /// <summary>The control's box: the ring area plus room for the halo around it.</summary>
    public const double Box = 260;
    /// <summary>The ring area (circle + progress ring): what the column layout reserves.</summary>
    public const double Wrap = 112;
    /// <summary>The circle's diameter (brief 2: 86 px).</summary>
    public const double Core = 86;
    private const double RingRadius = 51;
    private const double Halo = 100;

    private readonly Button _button = new();
    private readonly Grid _face = new() { Width = Core, Height = Core };
    private readonly Ellipse _body = new() { Width = Core, Height = Core, StrokeThickness = 1.5 };
    private readonly Ellipse _sheen = new() { Width = Core, Height = Core, IsHitTestVisible = false };
    // The full box, and the halo's gradient ends inside it (a radial brush is cut off at its rectangle, which showed as
    // a hard-edged box around the glow on Windows).
    private readonly Grid _light = new() { Width = Box, Height = Box, IsHitTestVisible = false };
    private readonly Ellipse _breath = new() { Width = Halo, Height = Halo, Stroke = Ui.White(0.5), StrokeThickness = 1, IsHitTestVisible = false };
    private readonly Ellipse _rim = new() { Width = Wrap, Height = Wrap, Stroke = Ui.White(0.10), StrokeThickness = 1, IsHitTestVisible = false };
    private readonly Ellipse _track = new() { Width = RingRadius * 2, Height = RingRadius * 2, Stroke = Ui.White(0.14), StrokeThickness = 3.5, IsHitTestVisible = false };
    private readonly Path _arc = new() { Stroke = Ui.White(0.98), StrokeThickness = 3.5, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, IsHitTestVisible = false };
    private readonly TextBlock _label = new() { FontSize = 16, FontWeight = FontWeights.SemiBold, Foreground = Ui.White(1), HorizontalAlignment = HorizontalAlignment.Center, FontFamily = Ui.Display };
    private readonly TextBlock _sub = new() { FontSize = 10.5, FontWeight = FontWeights.SemiBold, Foreground = Ui.White(0.8), HorizontalAlignment = HorizontalAlignment.Center, Visibility = Visibility.Collapsed };
    private readonly Grid _capHost = new() { Width = Core, Height = Core, IsHitTestVisible = false };
    private Brush _rimBrush = Ui.White(0.65);
    private ModulePalette? _palette;
    private bool _busy;
    private bool _landing;
    private double _progress;

    public ScanButton()
    {
        var root = new Grid { Width = Box, Height = Box };
        root.Children.Add(_light);
        root.Children.Add(_rim);
        root.Children.Add(_breath);
        root.Children.Add(_track);
        var arcCanvas = new Canvas { Width = Box, Height = Box, IsHitTestVisible = false };
        arcCanvas.Children.Add(_arc);
        root.Children.Add(arcCanvas);

        _face.Children.Add(_body);
        _face.Children.Add(_sheen);
        var labels = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Spacing = 2 };
        labels.Children.Add(_label);
        labels.Children.Add(_sub);
        _face.Children.Add(labels);
        _face.Children.Add(_capHost);

        _button.Content = _face;
        _button.Width = Core;
        _button.Height = Core;
        // WinUI's Button style defaults to HorizontalAlignment=Left: without this the face sat left of its ring and
        // light, which are centred in the box.
        _button.HorizontalAlignment = HorizontalAlignment.Center;
        _button.VerticalAlignment = VerticalAlignment.Center;
        _button.Padding = new Thickness(0);
        _button.CornerRadius = new CornerRadius(Core / 2);
        _button.BorderThickness = new Thickness(0);
        Ui.Style(_button, Ui.Transparent, Ui.Transparent, Ui.Transparent, Ui.White(1), Ui.Transparent);
        _button.AddHandler(PointerPressedEvent, new PointerEventHandler((_, _) => Motion.Squash(_face, Core / 2, Core / 2)), true);
        _button.PointerEntered += (_, _) => _body.Stroke = HighContrast.IsOn ? HighContrast.Highlight : Ui.White(1);
        _button.PointerExited += (_, _) => _body.Stroke = _rimBrush;
        root.Children.Add(_button);

        Content = root;
        HorizontalAlignment = HorizontalAlignment.Center;
        Loaded += (_, _) => UpdateRing();
        SetPalette(ModuleCatalog.Get(Spruce.Presentation.Models.ModuleId.Smart).Normal);
        SetProgress(0);
        Label = Loc.T("Scan");
        EventHandler onContrast = (_, _) => { if (_palette is { } p) SetPalette(p); };
        Loaded += (_, _) => { HighContrast.Changed -= onContrast; HighContrast.Changed += onContrast; };
        Unloaded += (_, _) => HighContrast.Changed -= onContrast;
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
        set { if (_busy == value) return; _busy = value; _label.FontSize = value ? 14.5 : 16; UpdateRing(); }
    }

    /// <summary>On the landing the halo is at full strength, the breathing ring fainter and the static rim hidden.</summary>
    public bool IsLanding
    {
        get => _landing;
        set
        {
            _landing = value;
            _light.Opacity = value ? 1 : 0.7;
            _breath.Stroke = HighContrast.IsOn ? HighContrast.ButtonText : Ui.White(value ? 0.28 : 0.5);
            _rim.Visibility = Ui.Show(!value);
        }
    }

    public void SetProgress(double fraction)
    {
        _progress = Math.Clamp(fraction, 0, 1);
        _arc.Data = ArcGeometry(Box / 2, Box / 2, RingRadius, _progress);
    }

    /// <summary>Paints the button in the module palette: a semi-transparent glowing fill (Button1 at 78% in the upper
    /// middle → Button2 at 55% at the edge), a soft white sheen over the top, the 1.5 px white 65% ring, and the wide
    /// soft halo (Button1 46% → 16% at 45% → 0 at the box edge).</summary>
    public void SetPalette(ModulePalette palette)
    {
        _palette = palette;
        if (HighContrast.IsOn)
        {
            // Solid system colours, no gradients and no light around it: a button face with a text-coloured rim.
            _body.Fill = HighContrast.ButtonFace;
            _sheen.Fill = null;
            _rimBrush = HighContrast.ButtonText;
            _body.Stroke = _rimBrush;
            _label.Foreground = HighContrast.ButtonText;
            _sub.Foreground = HighContrast.ButtonText;
            _arc.Stroke = HighContrast.Highlight;
            _track.Stroke = HighContrast.ButtonText;
            _light.Children.Clear();
            return;
        }
        _label.Foreground = Ui.White(1);
        _sub.Foreground = Ui.White(0.8);
        _arc.Stroke = Ui.White(0.98);
        _track.Stroke = Ui.White(0.14);
        Color b1 = Ui.Hex(palette.Button1), b2 = Ui.Hex(palette.Button2);
        _body.Fill = new RadialGradientBrush
        {
            MappingMode = BrushMappingMode.RelativeToBoundingBox,
            Center = new Point(0.5, 0.42),
            GradientOrigin = new Point(0.5, 0.42),
            RadiusX = 0.62,
            RadiusY = 0.62,
            GradientStops =
            {
                new GradientStop { Color = Ui.WithAlpha(b1, 0.78), Offset = 0 },
                new GradientStop { Color = Ui.WithAlpha(Ui.Mix(b1, b2, 0.5), 0.64), Offset = 0.6 },
                new GradientStop { Color = Ui.WithAlpha(b2, 0.55), Offset = 1 },
            },
        };
        _sheen.Fill = new LinearGradientBrush
        {
            StartPoint = new Point(0.5, 0),
            EndPoint = new Point(0.5, 1),
            GradientStops =
            {
                new GradientStop { Color = Ui.WithAlpha(Colors.White, 0.22), Offset = 0 },
                new GradientStop { Color = Ui.WithAlpha(Colors.White, 0.04), Offset = 0.45 },
                new GradientStop { Color = Ui.WithAlpha(Colors.White, 0), Offset = 0.6 },
            },
        };
        _rimBrush = Ui.White(0.65);
        _body.Stroke = _rimBrush;

        _light.Children.Clear();
        _light.Children.Add(new Rectangle
        {
            Fill = new RadialGradientBrush
            {
                MappingMode = BrushMappingMode.RelativeToBoundingBox,
                Center = new Point(0.5, 0.5),
                GradientOrigin = new Point(0.5, 0.5),
                RadiusX = 0.5,
                RadiusY = 0.5,
                GradientStops =
                {
                    new GradientStop { Color = Ui.WithAlpha(b1, 0.46), Offset = 0 },
                    new GradientStop { Color = Ui.WithAlpha(b1, 0.30), Offset = 0.3 },
                    new GradientStop { Color = Ui.WithAlpha(b1, 0.16), Offset = 0.45 },
                    new GradientStop { Color = Ui.WithAlpha(b1, 0.05), Offset = 0.72 },
                    new GradientStop { Color = Ui.WithAlpha(b1, 0), Offset = 1 },
                },
            },
        });
    }

    public void RefreshMotion() => UpdateRing();

    /// <summary>Keyboard focus on the round button (the flow's main control in most states).</summary>
    public bool FocusButton() => _button.Focus(FocusState.Programmatic);

    private void UpdateRing()
    {
        _track.Visibility = Ui.Show(_busy);
        _arc.Visibility = Ui.Show(_busy);
        if (!IsLoaded) return;
        if (_busy) Motion.StopBreathe(_breath);
        else Motion.Breathe(_breath, Halo);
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
