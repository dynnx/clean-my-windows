using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Spruce.App.Infrastructure;
using Spruce.Presentation.Models;
using Windows.Foundation;

namespace Spruce.App.Controls;

/// <summary>
/// A module screen's stage, shared by the standard module flow (<see cref="ModuleFlowControl"/>) and Space Lens: the
/// landing (brief 2: tilting art on the left; big title, sentence, three feature badges and Configure Scan on the
/// right; the 86 px round button floating wholly on screen at the bottom centre) and the one-column arrangement used while scanning and after.
/// It builds the shared parts — the art, the <see cref="LandingBlock"/>, the column title and sentence, the round
/// <see cref="ScanButton"/> and the path ticker — and lays them out with <see cref="FlowLayout"/>, the soft light
/// behind the art, the art inside a Viewbox (so it scales with the room) and a 3D tilt card (<see cref="ArtTilt"/>),
/// with the pointer handling for the tilt over the whole content area. Moving between the two arrangements is a
/// FLIP: art and button are measured before and after, then spring from their old place and size to the new one.
/// The owner fills in texts, commands and visibilities.
/// </summary>
public sealed partial class LandingStage : Grid
{
    /// <summary>The art's size on the landing (and while scanning).</summary>
    public const double ArtLarge = 312;

    private readonly Grid _card = new();

    /// <param name="module">Picks the landing's three feature rows.</param>
    /// <param name="overArt">Drawn over the art (the done check).</param>
    /// <param name="middle">Between the column texts and the button (result cards, done stats).</param>
    public LandingStage(ModuleId module, FrameworkElement? overArt = null, FrameworkElement? middle = null)
    {
        Art.HorizontalAlignment = HorizontalAlignment.Center;
        Art.Margin = new Thickness(0, -20, 0, -28);
        ColumnTexts.Children.Add(ColumnTitle);
        ColumnTexts.Children.Add(ColumnSub);
        Landing = new LandingBlock(module);
        ButtonHost.Children.Add(Button);

        Background = Ui.Transparent; // the tilt follows the pointer anywhere on the content area
        SetGlow(Microsoft.UI.Colors.White);

        _card.Children.Add(Art);
        ArtArea.Children.Add(_card);
        if (overArt is not null) ArtArea.Children.Add(overArt);
        ArtBox.Child = ArtArea;

        Layout.Glow = Glow;
        Layout.Art = ArtBox;
        Layout.ColumnTexts = ColumnTexts;
        Layout.Middle = middle;
        Layout.Button = ButtonHost;
        Layout.Ticker = Ticker;
        Layout.LandingTexts = Landing.Root;
        Layout.Children.Add(Glow);
        Layout.Children.Add(ArtBox);
        Layout.Children.Add(ColumnTexts);
        if (middle is not null) Layout.Children.Add(middle);
        Layout.Children.Add(ButtonHost);
        Layout.Children.Add(Ticker);
        Layout.Children.Add(Landing.Root);
        Children.Add(Layout);

        Tilt = new ArtTilt(_card);
        Art.AttachSheen(Tilt.Properties);
        Tilt.Parallax(Glow, -14);

        // The button's halo may fade past the bottom edge: clip to the content area. At the top the clip reaches up
        // through the title bar when the stage starts right under it, so the light behind the art doesn't stop in a
        // hard line 48 px down (with the example-data strip above the stage, it stops at the stage as before).
        SizeChanged += (_, _) => UpdateClip();
        Loaded += (_, _) => UpdateClip();
        PointerMoved += OnPointerMoved;
        PointerExited += (_, _) => Tilt.Rest();
        PointerCanceled += (_, _) => Tilt.Rest();
        PointerPressed += OnPointerPressed;
        EventHandler onContrast = (_, _) => SetGlow(_glowColor);
        Loaded += (_, _) => { HighContrast.Changed -= onContrast; HighContrast.Changed += onContrast; };
        Unloaded += (_, _) => HighContrast.Changed -= onContrast;
        // Type steps down on small windows.
        SizeChanged += (_, e) => Landing.Fit(e.NewSize.Width, e.NewSize.Height);
    }

    /// <summary>The illustration (in the tilt card).</summary>
    public ArtView Art { get; } = new(ArtLarge);

    /// <summary>The landing's right-hand column: title, sentence, feature rows, extras.</summary>
    public LandingBlock Landing { get; }

    /// <summary>The one-column arrangement's title and sentence (scanning, results, done).</summary>
    public TextBlock ColumnTitle { get; } = Ui.Title("");
    public TextBlock ColumnSub { get; } = Ui.Sentence("");
    public StackPanel ColumnTexts { get; } = new() { Spacing = 6, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(24, 0, 24, 0) };

    /// <summary>The round Scan / Stop / Clean button and its host (the host's visibility is the owner's).</summary>
    public ScanButton Button { get; } = new();
    public Grid ButtonHost { get; } = new() { HorizontalAlignment = HorizontalAlignment.Center };

    /// <summary>The path being scanned, under the button.</summary>
    public TextBlock Ticker { get; } = new() { FontSize = 12.5, Foreground = Ui.White(0.72), HorizontalAlignment = HorizontalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 560, Height = 18, Margin = new Thickness(0, 2, 0, 0), FontFamily = new FontFamily("Cascadia Mono, Consolas") };

    /// <summary>The module became visible: pop the art in (scale 0.92 → 1, spring).</summary>
    public void PopInArt() => Motion.SpringFrom(Art, 0.92f, 0, Art.ArtSize / 2, Art.ArtSize / 2, 0.8f, 60);

    /// <summary>The soft light behind the art in the module's glow colour (mockup .glow: 42% → 14% at 55% → 0). In high
    /// contrast it is the solid system window colour instead (no gradient: it disappears into the backdrop), and it
    /// follows high contrast being turned on or off.</summary>
    /// <summary>The title bar's height (MainWindow keeps the content this far down).</summary>
    private const double TitleBarHeight = 48;

    private void UpdateClip()
    {
        double w = ActualWidth, h = ActualHeight;
        if (w <= 0 || h <= 0) return;
        double up = 0;
        if (XamlRoot?.Content is UIElement root)
        {
            try
            {
                double top = TransformToVisual(root).TransformPoint(new Point(0, 0)).Y;
                if (top > 0 && top <= TitleBarHeight + 0.5) up = top;
            }
            catch (ArgumentException) { } // not in the same tree yet
        }
        Clip = new RectangleGeometry { Rect = new Rect(0, -up, w, h + up) };
    }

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
}
