using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;

namespace Spruce.App.Controls;

/// <summary>
/// Lays out a module screen in one of two arrangements (DESIGN.md §2, CleanMyMac 2024 Smart Care):
/// <list type="bullet">
/// <item><b>Landing</b>: two columns above the round button. The illustration on the left (about 55% of the width,
/// scaled up or down to the room there is), the big title, sentence and feature rows left-aligned on the right. The
/// round button sits at the bottom centre, <see cref="LandingButtonScale"/>× its normal size and partly below the
/// bottom edge by design (the top 60% of the circle shows).</item>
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
    /// <summary>The landing button is bigger (132 px → ~185 px circle, like the reference).</summary>
    public const double LandingButtonScale = 1.4;
    private const double CircleRadius = 66;   // ScanButton core 132
    private const double ButtonTrim = 12;     // the 200 px button box has transparent room around the 176 px halo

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

    /// <summary>Switches the arrangement (the owner animates the move, see FlowStage).</summary>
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

    private readonly record struct LandingGeometry(double LeftX, double LeftW, double RightX, double RightW, double Top, double Bottom, double ButtonCenterY);

    private LandingGeometry Landing(Size size)
    {
        double w = size.Width, h = size.Height;
        double r = CircleRadius * LandingButtonScale;
        double circleTop = h - 1.2 * r;               // 60% of the diameter shows
        double top = InsetTop + 8, bottom = Math.Max(top + 120, circleTop - 18);
        double side = Math.Clamp(w * 0.045, 20, 56), gutter = Math.Clamp(w * 0.03, 16, 36);
        double inner = Math.Max(200, w - 2 * side - gutter);
        double leftW = Math.Min(inner * 0.55, 600), rightW = Math.Min(inner - inner * 0.55, 460);
        double x0 = Math.Max(side, (w - (leftW + gutter + rightW)) / 2);
        return new LandingGeometry(x0, leftW, x0 + leftW + gutter, rightW, top, bottom, circleTop + r);
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        double width = double.IsInfinity(availableSize.Width) ? 900 : availableSize.Width;
        double height = double.IsInfinity(availableSize.Height) ? 680 : availableSize.Height;
        var open = new Size(width, double.PositiveInfinity);
        Glow?.Measure(open);
        Button?.Measure(open);

        if (IsLanding)
        {
            var g = Landing(new Size(width, height));
            double room = g.Bottom - g.Top;
            Art?.Measure(new Size(g.LeftW, Math.Max(MinArt, Math.Min(room, g.LeftW * 1.1))));
            LandingTexts?.Measure(new Size(g.RightW, double.PositiveInfinity));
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
            double mid = (g.Top + g.Bottom) / 2;
            var art = Art?.DesiredSize ?? default;
            artRect = new Rect(g.LeftX + (g.LeftW - art.Width) / 2, Math.Max(g.Top, mid - art.Height / 2), art.Width, art.Height);
            Art?.Arrange(artRect);
            if (LandingTexts is not null)
            {
                double th = LandingTexts.DesiredSize.Height;
                LandingTexts.Arrange(new Rect(g.RightX, Math.Max(g.Top, mid - th / 2), g.RightW, th));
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
