using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Spruce.App.Infrastructure;
using Windows.Foundation;

namespace Spruce.App.Controls;

/// <summary>
/// A module screen's stage: the <see cref="FlowLayout"/> (landing two columns ↔ scan/results column), the soft light
/// behind the art, the art inside a Viewbox (so it scales with the room) and a 3D tilt card (<see cref="ArtTilt"/>),
/// and the pointer handling for the tilt over the whole content area. Moving between the two arrangements is a
/// FLIP: art and button are measured before and after, then spring from their old place and size to the new one.
/// </summary>
public sealed partial class FlowStage : Grid
{
    private readonly ArtView _art;
    private readonly Grid _card = new();

    public FlowStage(ArtView art, FrameworkElement? overArt, FrameworkElement? columnTexts, FrameworkElement? middle,
        FrameworkElement button, FrameworkElement? ticker, FrameworkElement landingTexts)
    {
        _art = art;
        Background = Ui.Transparent; // the tilt follows the pointer anywhere on the content area
        SetGlow(Microsoft.UI.Colors.White);

        _card.Children.Add(art);
        ArtArea.Children.Add(_card);
        if (overArt is not null) ArtArea.Children.Add(overArt);
        ArtBox.Child = ArtArea;

        Layout.Glow = Glow;
        Layout.Art = ArtBox;
        Layout.ColumnTexts = columnTexts;
        Layout.Middle = middle;
        Layout.Button = button;
        Layout.Ticker = ticker;
        Layout.LandingTexts = landingTexts;
        Layout.Children.Add(Glow);
        Layout.Children.Add(ArtBox);
        if (columnTexts is not null) Layout.Children.Add(columnTexts);
        if (middle is not null) Layout.Children.Add(middle);
        Layout.Children.Add(button);
        if (ticker is not null) Layout.Children.Add(ticker);
        Layout.Children.Add(landingTexts);
        Children.Add(Layout);

        Tilt = new ArtTilt(_card);
        art.AttachSheen(Tilt.Properties);
        Tilt.Parallax(Glow, -14);

        // The round button sits partly below the bottom edge on the landing: clip to the content area.
        SizeChanged += (_, e) => Clip = new RectangleGeometry { Rect = new Rect(0, 0, e.NewSize.Width, e.NewSize.Height) };
        PointerMoved += OnPointerMoved;
        PointerExited += (_, _) => Tilt.Rest();
        PointerCanceled += (_, _) => Tilt.Rest();
        PointerPressed += OnPointerPressed;
        EventHandler onContrast = (_, _) => SetGlow(_glowColor);
        Loaded += (_, _) => { HighContrast.Changed -= onContrast; HighContrast.Changed += onContrast; };
        Unloaded += (_, _) => HighContrast.Changed -= onContrast;
    }

    /// <summary>The soft light behind the art in the module's glow colour (mockup .glow: 42% → 14% at 55% → 0). In high
    /// contrast it is the solid system window colour instead (no gradient: it disappears into the backdrop), and it
    /// follows high contrast being turned on or off.</summary>
    public void SetGlow(global::Windows.UI.Color color)
    {
        _glowColor = color;
        Glow.Fill = HighContrast.IsOn ? HighContrast.Window : new RadialGradientBrush
        {
            GradientStops =
            {
                new GradientStop { Color = Ui.WithAlpha(color, 0.42), Offset = 0 },
                new GradientStop { Color = Ui.WithAlpha(color, 0.14), Offset = 0.55 },
                new GradientStop { Color = Ui.WithAlpha(color, 0), Offset = 1 },
            },
        };
    }

    private global::Windows.UI.Color _glowColor = Microsoft.UI.Colors.White;

    public FlowLayout Layout { get; } = new();
    public Ellipse Glow { get; } = new() { Width = 620, Height = 520, IsHitTestVisible = false };
    public Viewbox ArtBox { get; } = new() { Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly, HorizontalAlignment = HorizontalAlignment.Center, IsHitTestVisible = false };
    /// <summary>The art (in its tilt card) plus anything drawn over it (the done check).</summary>
    public Grid ArtArea { get; } = new();
    public ArtTilt Tilt { get; }
    public bool IsLanding => Layout.IsLanding;

    /// <summary>
    /// Switches between the landing and the column. <paramref name="change"/> applies the new visibilities; when
    /// <paramref name="animate"/>, the art and the button spring from where they were.
    /// </summary>
    public void SetLanding(bool landing, bool animate, Action change)
    {
        if (landing == Layout.IsLanding)
        {
            change();
            return;
        }
        var button = Layout.Button;
        bool flip = animate && !Motion.Reduced && IsLoaded && ArtBox.ActualWidth > 0;
        Rect a0 = flip ? Bounds(ArtBox) : default, b0 = flip && button is not null ? Bounds(button) : default;
        change();
        Layout.SetLanding(landing);
        if (!landing) Tilt.Rest(instant: !flip);
        if (!flip) return;
        UpdateLayout();
        Motion.FlipFrom(ArtBox, a0, Bounds(ArtBox));
        if (button is not null && button.Visibility == Visibility.Visible && b0.Width > 0) Motion.FlipFrom(button, b0, Bounds(button));
    }

    private Rect Bounds(FrameworkElement e)
    {
        try { return e.TransformToVisual(this).TransformBounds(new Rect(0, 0, e.ActualWidth, e.ActualHeight)); }
        catch (ArgumentException) { return default; }
    }

    private Rect ArtBounds() => ArtBox.ActualWidth > 0 ? Bounds(ArtBox) : default;

    private void OnPointerMoved(object sender, PointerRoutedEventArgs e)
    {
        if (!Layout.IsLanding || Motion.Reduced) return;
        var a = ArtBounds();
        if (a.Width <= 0) return;
        var p = e.GetCurrentPoint(this).Position;
        double cx = a.X + a.Width / 2, cy = a.Y + a.Height / 2;
        // The whole content area steers it: the far edges are ±1.
        double rx = Math.Max(cx, ActualWidth - cx), ry = Math.Max(cy, ActualHeight - cy);
        Tilt.PointTo((p.X - cx) / Math.Max(1, rx), (p.Y - cy) / Math.Max(1, ry));
    }

    private void OnPointerPressed(object sender, PointerRoutedEventArgs e)
    {
        if (!Layout.IsLanding) return;
        var a = ArtBounds();
        var p = e.GetCurrentPoint(this).Position;
        if (a.Contains(p)) Tilt.Press();
    }

    public ArtView Art => _art;
}
