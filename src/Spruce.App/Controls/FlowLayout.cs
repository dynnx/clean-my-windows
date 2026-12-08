using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;

namespace Spruce.App.Controls;

/// <summary>
/// Lays out a module screen in one of two arrangements (DESIGN.md §2, CleanMyMac 2024 Smart Care):
/// <list type="bullet">
/// <item><b>Landing</b> (same numbers as mockup app.css / core.js landingGeo): the illustration in a square of
/// min(52% of the width, 68% of the height), centred at 45% of the height and at 25% of the width (or just inside
/// the left edge); the title, sentence and feature rows left-aligned from 53% of the width (or just right of the art)
/// to 32 px from the right edge, centred on the area above the button. The round button (86 px, brief 2) floats at
/// the bottom centre, wholly on screen: its centre <see cref="ButtonCenterFromBottom"/> px above the bottom edge
/// (the circle's lower edge 25 px up; only the outer halo may fade past the edge).</item>
/// <item><b>Column</b> (scanning, results, done, error): art, title + sentence, the middle block (cards, stats…),
/// the button and the ticker stacked in one centred column. Only the art (a Viewbox) gives way when the height is
/// short, so the cards, the button and the ticker always fit; spare height first opens the gap above the button
/// (up to <see cref="MaxGap"/>), then centres the group.</item>
/// </list>
/// <see cref="Glow"/> never takes part in the layout: it is centred on the art, however large it is.
/// The owner collapses the slot elements the current arrangement does not use.
/// </summary>
public sealed partial class FlowLayout : Panel
{
    /// <summary>The landing button is the same 86 px circle as in the column (brief 2): no scaling.</summary>
    public const double LandingButtonScale = 1;
    /// <summary>The landing button's centre above the bottom edge: the ring area's half (56) plus 12 px.</summary>
    public const double ButtonCenterFromBottom = ScanButton.Wrap / 2 + 12;
    /// <summary>The height the landing keeps clear for the button at the bottom (the text column centres above it).</summary>
    private const double ButtonBand = ScanButton.Wrap + 12;
    /// <summary>The button box has room for the halo around the ring area; the column only reserves the ring.</summary>
    private const double ButtonTrim = (ScanButton.Box - ScanButton.Wrap) / 2;

    public FrameworkElement? Glow { get; set; }
    public Viewbox? Art { get; set; }
    public FrameworkElement? ColumnTexts { get; set; }
    public FrameworkElement? Middle { get; set; }
    public FrameworkElement? Button { get; set; }
    public FrameworkElement? Ticker { get; set; }
    public FrameworkElement? LandingTexts { get; set; }

    public double MinArt { get; set; } = 72;
    public double MaxGap { get; set; } = 40;
    public double InsetTop { get; set; } = 8;
    public double InsetBottom { get; set; } = 10;

    public bool IsLanding { get; private set; }

    /// <summary>Switches the arrangement (the owner animates the move, see LandingStage).</summary>
    public void SetLanding(bool landing)
    {
        IsLanding = landing;
        if (Art is not null) Art.StretchDirection = landing ? StretchDirection.Both : StretchDirection.DownOnly;
        if (Button is not null)
        {
            Button.RenderTransformOrigin = new Point(0.5, 0.5);
            double s = landing ? LandingButtonScale : 1;
            Button.RenderTransform = new ScaleTransform { ScaleX = s, ScaleY = s };
        }
        InvalidateMeasure();
    }

    // ---------------- geometry shared by measure and arrange ----------------

    private readonly record struct LandingGeometry(double Art, double ArtCX, double ArtCY, double TextX, double TextW, double TextCY, double ButtonCenterY);

    private static LandingGeometry Landing(Size size)
    {
        double w = size.Width, h = size.Height;
        // Same numbers as mockup core.js landingGeo(): art min(.52W, .68H), kept inside the left edge; the text column
        // from .53W or just right of the art, whichever is further right.
        double art = Math.Max(72, Math.Min(0.52 * w, 0.68 * h));
        double cx = Math.Max(0.25 * w, art / 2 + 4);
        double textX = Math.Max(0.53 * w, cx + art / 2 + 4);
        return new LandingGeometry(art, cx, 0.45 * h, textX, Math.Max(120, w - textX - 32), (h - ButtonBand) / 2, h - ButtonCenterFromBottom);
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        double width = double.IsInfinity(availableSize.Width) ? 900 : availableSize.Width;
        double height = double.IsInfinity(availableSize.Height) ? 680 : availableSize.Height;
        var open = new Size(width, double.PositiveInfinity);
        if (IsLanding && Glow is not null)
        {
            // The light behind the landing art grows with it (mockup: 620 x 520 x 1.05 at a 347 px art box).
            double k = 1.05 * Landing(new Size(width, height)).Art / 347;
            if (Math.Abs(Glow.Width - 620 * k) > 0.5) { Glow.Width = 620 * k; Glow.Height = 520 * k; }
        }
        Glow?.Measure(open);
        Button?.Measure(open);

        if (IsLanding)
        {
            var g = Landing(new Size(width, height));
            Art?.Measure(new Size(g.Art, g.Art));
            LandingTexts?.Measure(new Size(g.TextW, double.PositiveInfinity));
            ColumnTexts?.Measure(open);
            Middle?.Measure(open);
            Ticker?.Measure(open);
            return new Size(width, height);
        }

        double used = InsetTop + InsetBottom;
        foreach (var e in new[] { ColumnTexts, Middle, Ticker })
        {
            if (e is null) continue;
            e.Measure(open);
            used += e.DesiredSize.Height;
        }
        if (Button is { Visibility: Visibility.Visible }) used += Button.DesiredSize.Height - 2 * ButtonTrim;
        LandingTexts?.Measure(open);
        Art?.Measure(new Size(width, Math.Max(MinArt, height - used)));
        return new Size(width, height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        double w = finalSize.Width;
        var none = new Rect(0, 0, 0, 0);
        Rect artRect;

        if (IsLanding)
        {
            var g = Landing(finalSize);
            var art = Art?.DesiredSize ?? default;
            artRect = new Rect(g.ArtCX - art.Width / 2, g.ArtCY - art.Height / 2, art.Width, art.Height);
            Art?.Arrange(artRect);
            if (LandingTexts is not null)
            {
                double th = LandingTexts.DesiredSize.Height;
                LandingTexts.Arrange(new Rect(g.TextX, Math.Max(InsetTop, g.TextCY - th / 2), g.TextW, th));
            }
            if (Button is not null)
            {
                var b = Button.DesiredSize;
                Button.Arrange(new Rect((w - b.Width) / 2, g.ButtonCenterY - b.Height / 2, b.Width, b.Height));
            }
            ColumnTexts?.Arrange(none);
            Middle?.Arrange(none);
            Ticker?.Arrange(none);
        }
        else
        {
            bool button = Button is { Visibility: Visibility.Visible };
            double content = InsetTop + InsetBottom
                + (Art?.DesiredSize.Height ?? 0) + (ColumnTexts?.DesiredSize.Height ?? 0) + (Middle?.DesiredSize.Height ?? 0)
                + (Ticker?.DesiredSize.Height ?? 0) + (button ? Button!.DesiredSize.Height - 2 * ButtonTrim : 0);
            double extra = Math.Max(0, finalSize.Height - content);
            double gap = button ? Math.Min(extra, MaxGap) : 0;
            extra -= gap;
            double y = InsetTop + extra / 2;

            double ah = Art?.DesiredSize.Height ?? 0;
            artRect = new Rect((w - (Art?.DesiredSize.Width ?? 0)) / 2, y, Art?.DesiredSize.Width ?? 0, ah);
            Art?.Arrange(artRect);
            y += ah;
            y = Stack(ColumnTexts, y, w);
            y = Stack(Middle, y, w) + gap;
            if (Button is not null)
            {
                double bh = Button.DesiredSize.Height;
                Button.Arrange(new Rect((w - Button.DesiredSize.Width) / 2, y - ButtonTrim, Button.DesiredSize.Width, bh));
                if (button) y += bh - 2 * ButtonTrim;
            }
            Stack(Ticker, y, w);
            LandingTexts?.Arrange(none);
        }

        if (Glow is not null)
        {
            var size = Glow.DesiredSize;
            double cx = artRect.X + artRect.Width / 2, cy = artRect.Y + artRect.Height / 2;
            Glow.Arrange(new Rect(cx - size.Width / 2, cy - size.Height / 2, size.Width, size.Height));
        }
        return finalSize;
    }

    private static double Stack(FrameworkElement? e, double y, double width)
    {
        if (e is null) return y;
        double h = e.DesiredSize.Height;
        e.Arrange(new Rect(0, y, width, h));
        return y + h;
    }
}
