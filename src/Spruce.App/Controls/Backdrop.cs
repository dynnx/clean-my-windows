using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Spruce.App.Infrastructure;
using Spruce.Presentation.Infrastructure;
using Spruce.Presentation.Models;
using Windows.Foundation;

namespace Spruce.App.Controls;

/// <summary>
/// The full-window colour (DESIGN.md §1.1, §3): each tab's gradient exactly as the owner's brief 2 writes it in CSS,
/// over the whole window (behind the sidebar and the content; the sidebar has no panel of its own).
/// <list type="bullet">
/// <item><c>radial-gradient(circle at X Y, c0 0%, c1 55%, c2 100%)</c>: a circle centred at (X, Y) of the window whose
/// radius is CSS's default "farthest-corner", the distance from the centre to the window's farthest corner
/// (<see cref="ModuleGradient.RadiusFor"/>), recomputed whenever the window changes size; outside the circle the last
/// colour continues (CSS pads, as XAML's GradientSpreadMethod.Pad does).</item>
/// <item><c>linear-gradient(180deg, …)</c>: top to bottom.</item>
/// </list>
/// No stars or extra lights: the brief's gradients are the whole field. Plain XAML brushes, so the screenshot tour's
/// RenderTargetBitmap sees exactly what the screen shows. A tab or holiday change cross-fades a new layer over the old
/// one in 400 ms. With Windows high contrast on, the field is the system window colour, flat (and it follows high
/// contrast turning on or off).
/// </summary>
public sealed partial class Backdrop : Grid
{
    private readonly Grid _layers = new();
    private Grid? _top;
    private (RadialGradientBrush Brush, ModuleGradient Field)? _radial;
    private ModulePalette? _palette;

    public Backdrop()
    {
        IsHitTestVisible = false;
        Children.Add(_layers);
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

    /// <summary>Kept for the shell: the holiday theme does not change the field (the snow is its own layer).</summary>
    public bool Holiday { set { } }

    /// <summary>Paints <paramref name="palette"/>'s field; when <paramref name="animate"/>, it fades in over 400 ms.</summary>
    public void SetPalette(ModulePalette palette, bool animate = true)
    {
        if (palette == _palette) return;
        _palette = palette;
        var layer = Field(palette, out _radial);
        var old = _top;
        _top = layer;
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

    /// <summary>The circle's centre and farthest-corner radius follow the window size (absolute units, like CSS).</summary>
    private void Resize(Size size)
    {
        double w = size.Width, h = size.Height;
        if (w <= 0 || h <= 0 || _radial is not { } r) return;
        var c = new Point(r.Field.CenterX * w, r.Field.CenterY * h);
        double radius = r.Field.RadiusFor(w, h);
        r.Brush.Center = c;
        r.Brush.GradientOrigin = c;
        r.Brush.RadiusX = radius;
        r.Brush.RadiusY = radius;
    }

    private static Grid Field(ModulePalette p, out (RadialGradientBrush, ModuleGradient)? radial)
    {
        radial = null;
        var g = new Grid { IsHitTestVisible = false };
        if (HighContrast.IsOn)
        {
            g.Children.Add(new Rectangle { Fill = HighContrast.Window });
            return g;
        }
        // A palette without the brief's field (built by hand) falls back to a vertical top → deep gradient.
        var field = p.Field ?? ModuleGradient.Vertical((p.Top, 0), (p.Deep, 1));
        Brush brush;
        IList<GradientStop> stops;
        if (field.Kind == GradientKind.Radial)
        {
            // WinUI's RadialGradientBrush is a composition brush, not a GradientBrush: it has its own stop list.
            var rb = new RadialGradientBrush { MappingMode = BrushMappingMode.Absolute, SpreadMethod = GradientSpreadMethod.Pad };
            radial = (rb, field);
            brush = rb;
            stops = rb.GradientStops;
        }
        else
        {
            var lb = new LinearGradientBrush { StartPoint = new Point(0.5, 0), EndPoint = new Point(0.5, 1) };
            brush = lb;
            stops = lb.GradientStops;
        }
        foreach (var stop in field.Stops)
            stops.Add(new GradientStop { Color = Ui.Hex(stop.Color), Offset = stop.Offset });
        g.Children.Add(new Rectangle { Fill = brush });
        return g;
    }
}
