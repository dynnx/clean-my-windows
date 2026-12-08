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
/// The one big round button (DESIGN.md §1.4, §2), as in CleanMyMac 2024 and mockup app.css .orb: a 132 px solid
/// module-colour sphere (dark centre, bright rim light from <see cref="ModulePalette.Button1"/>, a thin pale rim), a
/// soft warm/cool light around it (orange lower left, blue upper right, the module colour in the middle) and a faint
/// ring that breathes at rest; a ring fills clockwise while busy. Press squashes it to 0.94 and springs back. It is a
/// real Button underneath (keyboard, Narrator, Command/CanExecute).
/// </summary>
public sealed partial class ScanButton : UserControl
{
    /// <summary>The control's box: the 156 px ring area plus room for the light around it (mockup inset -58px).</summary>
    public const double Box = 280;
    /// <summary>The ring area (mockup .fl-orbwrap): what the column layout reserves.</summary>
    public const double Wrap = 156;
    private const double Core = 132;
    private const double RingRadius = 76;
    private const double Halo = 148;

    private readonly Button _button = new();
    private readonly Grid _face = new() { Width = Core, Height = Core };
    private readonly Ellipse _body = new() { Width = Core, Height = Core, StrokeThickness = 1.5 };
    // The full box, and every gradient below ends inside it (centre ± radius within 0..1): a radial brush is cut off
    // at its rectangle, which showed as a hard-edged box around the glow on Windows.
    private readonly Grid _light = new() { Width = Box, Height = Box, IsHitTestVisible = false };
    private readonly Ellipse _breath = new() { Width = Halo, Height = Halo, Stroke = Ui.White(0.66), StrokeThickness = 1, IsHitTestVisible = false };
    private readonly Ellipse _rim = new() { Width = Wrap, Height = Wrap, Stroke = Ui.White(0.10), StrokeThickness = 1, IsHitTestVisible = false };
    private readonly Ellipse _track = new() { Width = RingRadius * 2, Height = RingRadius * 2, Stroke = Ui.White(0.14), StrokeThickness = 4.5, IsHitTestVisible = false };
    private readonly Path _arc = new() { Stroke = Ui.White(0.98), StrokeThickness = 4.5, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, IsHitTestVisible = false };
    private readonly TextBlock _label = new() { FontSize = 17, FontWeight = FontWeights.SemiBold, Foreground = Ui.White(1), HorizontalAlignment = HorizontalAlignment.Center, FontFamily = Ui.Display };
    private readonly TextBlock _sub = new() { FontSize = 12, FontWeight = FontWeights.SemiBold, Foreground = Ui.White(0.78), HorizontalAlignment = HorizontalAlignment.Center, Visibility = Visibility.Collapsed };
    private readonly Grid _capHost = new() { Width = Core, Height = Core, IsHitTestVisible = false };
    private Brush _rimBrush = Ui.White(0.8);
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
        var labels = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Spacing = 2 };
        labels.Children.Add(_label);
        labels.Children.Add(_sub);
        _face.Children.Add(labels);
        _face.Children.Add(_capHost);

        _button.Content = _face;
        _button.Width = Core;
        _button.Height = Core;
        // WinUI's Button style defaults to HorizontalAlignment=Left: without this the face sat 74 px left of its ring
        // and light, which are centred in the 280 px box.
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
        set { if (_busy == value) return; _busy = value; _label.FontSize = value ? 16 : 17; UpdateRing(); }
    }

    /// <summary>On the landing the light around the button is stronger, the breathing ring fainter and the static
    /// rim hidden (mockup .flow[data-state=landing] .fl-orbwrap::before / .halo / .ring-track).</summary>
    public bool IsLanding
    {
        get => _landing;
        set
        {
            _landing = value;
            _light.Opacity = value ? 0.8 : 0.55;
            _breath.Stroke = Ui.White(value ? 0.33 : 0.66);
            _rim.Visibility = Ui.Show(!value);
        }
    }

    public void SetProgress(double fraction)
    {
        _progress = Math.Clamp(fraction, 0, 1);
        _arc.Data = ArcGeometry(Box / 2, Box / 2, RingRadius, _progress);
    }

    /// <summary>Paints the button with the module palette (mockup .orb): radial-gradient(118% 118% at 50% 68%,
    /// Button2 0–20%, the mix 50%, Button1 84%), a 1.5 px rim of Tile1 lifted 30% toward white, and the light around it.</summary>
    public void SetPalette(ModulePalette palette)
    {
        _palette = palette;
        if (HighContrast.IsOn)
        {
            // Solid system colours, no gradients and no light around it: a button face with a text-coloured rim.
            _body.Fill = HighContrast.ButtonFace;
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
        _sub.Foreground = Ui.White(0.78);
        _arc.Stroke = Ui.White(0.98);
        _track.Stroke = Ui.White(0.14);
        Color b1 = Ui.Hex(palette.Button1), b2 = Ui.Hex(palette.Button2);
        _body.Fill = new RadialGradientBrush
        {
            MappingMode = BrushMappingMode.RelativeToBoundingBox,
            Center = new Point(0.5, 0.68),
            GradientOrigin = new Point(0.5, 0.68),
            RadiusX = 1.18,
            RadiusY = 1.18,
            GradientStops =
            {
                new GradientStop { Color = b2, Offset = 0 },
                new GradientStop { Color = b2, Offset = 0.20 },
                new GradientStop { Color = Ui.Mix(b2, b1, 0.5), Offset = 0.50 },
                new GradientStop { Color = b1, Offset = 0.84 },
            },
        };
        _rimBrush = new SolidColorBrush(Ui.Mix(Ui.Hex(palette.Tile1), Colors.White, 0.3));
        _body.Stroke = _rimBrush;

        _light.Children.Clear();
        _light.Children.Add(new Rectangle { Fill = Light(Color.FromArgb(255, 255, 128, 64), 0.42, 0.31, 0.62, 0.30, 0.30) });
        _light.Children.Add(new Rectangle { Fill = Light(Color.FromArgb(255, 70, 110, 255), 0.46, 0.69, 0.38, 0.30, 0.30) });
        _light.Children.Add(new Rectangle { Fill = Light(b1, 0.40, 0.5, 0.5, 0.5, 0.5) });
    }

    private static RadialGradientBrush Light(Color c, double alpha, double cx, double cy, double rx, double ry) => new()
    {
        MappingMode = BrushMappingMode.RelativeToBoundingBox,
        Center = new Point(cx, cy),
        GradientOrigin = new Point(cx, cy),
        RadiusX = rx,
        RadiusY = ry,
        GradientStops =
        {
            new GradientStop { Color = Ui.WithAlpha(c, alpha), Offset = 0 },
            new GradientStop { Color = Ui.WithAlpha(c, 0), Offset = 1 },
        },
    };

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
