using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Spruce.App.Infrastructure;
using Spruce.Presentation.Infrastructure;
using Spruce.Presentation.Models;
using Windows.Foundation;
using Windows.UI;

namespace Spruce.App.Controls;

/// <summary>
/// The full-window colour (DESIGN.md §1.1, §3), built like the CleanMyMac 2024 Smart Care backdrop: one continuous
/// field behind the sidebar and the content (the sidebar has no panel of its own), bright and saturated at the top
/// centre, a slightly bluer base down the left, a darker top-left corner, falling off fast to a very deep tone at the
/// bottom right, and a few tiny white stars along the empty title bar. Same recipe and numbers as mockup/core.js bgCss:
/// <list type="bullet">
/// <item>base: a 135° gradient in pixel space, s = (x + y) / (width + height); Left up to s = .30, then
/// Left→Deep mixes .06 @ .46, .22 @ .53, .45 @ .59, .70 @ .66, .90 @ .73, Deep from .80;</item>
/// <item>a slight darkening along the bottom edge (Deep at 0 → 14% over the last 16%);</item>
/// <item>the corner: an ellipse 24% × 62% of the window at the top-left corner, Corner 95% → 60% @ .45 → 0;</item>
/// <item>the lift: an ellipse 34% × 44% at (47%, 3%), Top 95% → 55% @ .45 → 0.</item>
/// </list>
/// Plain XAML brushes, so the screenshot tour's RenderTargetBitmap sees exactly what the screen shows. A module or
/// holiday change cross-fades a new layer over the old one in 400 ms. With Windows high contrast on, the field is the
/// system window colour, flat, with no stars (and it follows high contrast turning on or off).
/// </summary>
public sealed partial class Backdrop : Grid
{
    private readonly Grid _layers = new();
    private readonly Canvas _stars = new() { IsHitTestVisible = false };
    private readonly List<(Ellipse Dot, double X, double Y, double Size)> _starDots = [];
    private Grid? _top;
    private LinearGradientBrush? _base;
    private ModulePalette? _palette;

    /// <summary>
    /// The stars of the reference: x as a fraction of the window, y in px, size in px, opacity. They live only in the
    /// empty middle of the 48 px title bar (right of the sidebar, left of the title-bar tools at the smallest window),
    /// so no star ever lands on a heading, a tab or a list row; behind the content, quieter than before.
    /// </summary>
    private static readonly (double X, double Y, double Size, double Opacity)[] Stars =
    [
        (0.455, 20, 3.5, 0.6), (0.60, 31, 2, 0.5), (0.31, 13, 2, 0.4), (0.52, 38, 1.5, 0.35), (0.37, 33, 1.5, 0.3),
    ];

    public Backdrop()
    {
        IsHitTestVisible = false;
        Children.Add(_layers);
        foreach (var (x, y, size, opacity) in Stars)
        {
            var dot = new Ellipse { Width = size, Height = size, Fill = Ui.White(1), Opacity = opacity };
            _stars.Children.Add(dot);
            _starDots.Add((dot, x, y, size));
        }
        Children.Add(_stars);
        SizeChanged += (_, e) => Resize(e.NewSize);
        SetPalette(ModuleCatalog.Get(ModuleId.Smart).Normal, animate: false);
        EventHandler onContrast = (_, _) => Repaint();
        Loaded += (_, _) => { HighContrast.Changed -= onContrast; HighContrast.Changed += onContrast; };
        Unloaded += (_, _) => HighContrast.Changed -= onContrast;
    }

    /// <summary>High contrast turned on or off: paint the current palette again in the right style.</summary>
    private void Repaint()
    {
        if (_palette is not { } p) return;
        _palette = null;
        _layers.Children.Clear();
        _top = null;
        SetPalette(p, animate: false);
    }

    /// <summary>Holiday: the stars step back behind the snow.</summary>
    public bool Holiday
    {
        set => _stars.Opacity = value ? 0.6 : 1;
    }

    /// <summary>Paints <paramref name="palette"/>; when <paramref name="animate"/>, the new field fades in over 400 ms.</summary>
    public void SetPalette(ModulePalette palette, bool animate = true)
    {
        if (palette == _palette) return;
        _palette = palette;
        var layer = Field(palette, out var baseBrush);
        var old = _top;
        _top = layer;
        _base = baseBrush;
        _layers.Children.Add(layer);
        Resize(new Size(ActualWidth, ActualHeight));
        if (old is null) return;
        if (!animate || Motion.Reduced)
        {
            _layers.Children.Remove(old);
            return;
        }
        Motion.Fade(layer, 0, 1, 400);
        Motion.After(420, () => _layers.Children.Remove(old));
    }

    /// <summary>Kept for the shell: the field has no moving parts.</summary>
    public void RefreshMotion() { }

    private void Resize(Size size)
    {
        double w = size.Width, h = size.Height;
        if (w <= 0 || h <= 0) return;
        if (_base is not null)
        {
            // s = (x + y) / (w + h): the gradient line runs along (1, 1) and ends at ((w + h) / 2, (w + h) / 2).
            _base.StartPoint = new Point(0, 0);
            _base.EndPoint = new Point((w + h) / 2, (w + h) / 2);
        }
        foreach (var (dot, x, y, s) in _starDots)
        {
            Canvas.SetLeft(dot, x * w - s / 2);
            Canvas.SetTop(dot, y - s / 2);
        }
    }

    private Grid Field(ModulePalette p, out LinearGradientBrush? baseBrush)
    {
        _stars.Visibility = Ui.Show(!HighContrast.IsOn);
        if (HighContrast.IsOn)
        {
            baseBrush = null;
            var flat = new Grid { IsHitTestVisible = false };
            flat.Children.Add(new Rectangle { Fill = HighContrast.Window });
            return flat;
        }
        Color left = Ui.Hex(p.Left), deep = Ui.Hex(p.Deep), corner = Ui.Hex(p.Corner), top = Ui.Hex(p.Top);
        Color M(double t) => Ui.Mix(left, deep, t);
        var gradient = new LinearGradientBrush { MappingMode = BrushMappingMode.Absolute };
        foreach (var (c, o) in new[] { (left, 0.0), (left, 0.30), (M(0.06), 0.46), (M(0.22), 0.53), (M(0.45), 0.59), (M(0.70), 0.66), (M(0.90), 0.73), (deep, 0.80), (deep, 1.0) })
            gradient.GradientStops.Add(new GradientStop { Color = c, Offset = o });
        baseBrush = gradient;

        var g = new Grid { IsHitTestVisible = false };
        g.Children.Add(new Rectangle { Fill = gradient });
        g.Children.Add(new Rectangle
        {
            Fill = new LinearGradientBrush
            {
                StartPoint = new Point(0.5, 0),
                EndPoint = new Point(0.5, 1),
                GradientStops =
                {
                    new GradientStop { Color = Ui.WithAlpha(deep, 0), Offset = 0.84 },
                    new GradientStop { Color = Ui.WithAlpha(deep, 0.14), Offset = 1 },
                },
            },
        });
        g.Children.Add(new Rectangle { Fill = Radial(corner, 0, 0, 0.24, 0.62) });
        g.Children.Add(new Rectangle { Fill = Radial(top, 0.47, 0.03, 0.34, 0.44) });
        return g;
    }

    /// <summary>An ellipse of light (or shade) at (cx, cy) with radii (rx, ry), all fractions of the window: colour at
    /// 95% in the middle, 55–60% at .45, gone at the rim (CSS radial-gradient(rx ry at cx cy, ...)).</summary>
    private static RadialGradientBrush Radial(Color c, double cx, double cy, double rx, double ry) => new()
    {
        MappingMode = BrushMappingMode.RelativeToBoundingBox,
        Center = new Point(cx, cy),
        GradientOrigin = new Point(cx, cy),
        RadiusX = rx,
        RadiusY = ry,
        GradientStops =
        {
            new GradientStop { Color = Ui.WithAlpha(c, 0.95), Offset = 0 },
            new GradientStop { Color = Ui.WithAlpha(c, cx == 0 ? 0.6 : 0.55), Offset = 0.45 },
            new GradientStop { Color = Ui.WithAlpha(c, 0), Offset = 1 },
        },
    };
}
