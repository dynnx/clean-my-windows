using System.Numerics;
using Microsoft.Graphics.Canvas;
using Microsoft.Graphics.Canvas.UI.Xaml;
using Microsoft.UI;
using Microsoft.UI.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Media;
using Spruce.App.Infrastructure;
using Spruce.Presentation.Infrastructure;
using Windows.UI;

namespace Spruce.App.Controls;

/// <summary>
/// The full-window module colour (DESIGN.md §1.1, §3): a top-left → bottom-right three-stop gradient whose stops
/// cross-fade over 400 ms when the module or the holiday state changes, two large soft light fields that drift
/// slowly, a faint vignette toward the bottom right and a film grain on top. No Mica.
/// </summary>
public sealed partial class Backdrop : Grid
{
    private readonly Grid _gradientHost = new();
    private readonly CanvasControl _grain = new() { IsHitTestVisible = false, Opacity = 0.05, ClearColor = Colors.Transparent };
    private CompositionColorGradientStop? _s0, _s1, _s2;
    private readonly List<SpriteVisual> _lights = [];
    private ModulePalette? _pending;
    private CanvasBitmap? _noise;

    public Backdrop()
    {
        IsHitTestVisible = false;
        Children.Add(_gradientHost);
        Children.Add(Vignette());
        Children.Add(_grain);
        _grain.CreateResources += (s, e) => _noise = MakeNoise(s);
        _grain.Draw += OnDrawGrain;
        Loaded += (_, _) => Build();
    }

    /// <summary>A faint darkening toward the edges, strongest at the bottom right (mockup .bg-vignette, CleanMyMac
    /// 2024). Plain XAML, so the screenshot tour sees it too.</summary>
    private static Microsoft.UI.Xaml.Shapes.Rectangle Vignette() => new()
    {
        IsHitTestVisible = false,
        Fill = new RadialGradientBrush
        {
            Center = new global::Windows.Foundation.Point(0.42, 0.34),
            GradientOrigin = new global::Windows.Foundation.Point(0.42, 0.34),
            RadiusX = 0.85,
            RadiusY = 0.95,
            GradientStops =
            {
                new GradientStop { Color = Color.FromArgb(0, 0, 0, 0), Offset = 0.5 },
                new GradientStop { Color = Color.FromArgb(56, 0, 0, 0), Offset = 0.85 },
                new GradientStop { Color = Color.FromArgb(92, 0, 0, 0), Offset = 1 },
            },
        },
    };

    private void Build()
    {
        if (_s0 is not null) return;
        var visual = ElementCompositionPreview.GetElementVisual(_gradientHost);
        var c = visual.Compositor;
        var root = c.CreateContainerVisual();
        root.RelativeSizeAdjustment = Vector2.One;

        var brush = c.CreateLinearGradientBrush();
        brush.StartPoint = new Vector2(0, 0);
        brush.EndPoint = new Vector2(1, 1);
        _s0 = c.CreateColorGradientStop(0f, Colors.Black);
        _s1 = c.CreateColorGradientStop(0.5f, Colors.Black);
        _s2 = c.CreateColorGradientStop(1f, Colors.Black);
        brush.ColorStops.Add(_s0);
        brush.ColorStops.Add(_s1);
        brush.ColorStops.Add(_s2);
        var sprite = c.CreateSpriteVisual();
        sprite.Brush = brush;
        sprite.RelativeSizeAdjustment = Vector2.One;
        root.Children.InsertAtTop(sprite);

        // Light fields: soft white radial gradients (lit areas, not floating blobs). Large, faint, slow.
        (Vector2 size, Vector2 relOffset, float alpha)[] fields =
        [
            (new Vector2(900, 760), new Vector2(0.55f, -0.25f), 0.20f),
            (new Vector2(760, 680), new Vector2(-0.15f, 0.45f), 0.12f),
            (new Vector2(620, 620), new Vector2(0.35f, 0.25f), 0.08f),
        ];
        foreach (var (size, rel, alpha) in fields)
        {
            var rb = c.CreateRadialGradientBrush();
            rb.ColorStops.Add(c.CreateColorGradientStop(0f, Color.FromArgb((byte)(alpha * 255), 255, 255, 255)));
            rb.ColorStops.Add(c.CreateColorGradientStop(1f, Color.FromArgb(0, 255, 255, 255)));
            var light = c.CreateSpriteVisual();
            light.Brush = rb;
            light.Size = size;
            light.RelativeOffsetAdjustment = new Vector3(rel, 0);
            root.Children.InsertAtTop(light);
            _lights.Add(light);
        }
        ElementCompositionPreview.SetElementChildVisual(_gradientHost, root);
        ApplyPalette(_pending ?? ModulePalette.Of("#3B1E8F", "#C2378B"), animate: false);
        RefreshMotion();
    }

    /// <summary>Cross-fades the three gradient stops to <paramref name="palette"/> (400 ms; instant when not animated).</summary>
    public void SetPalette(ModulePalette palette, bool animate = true)
    {
        _pending = palette;
        // The same gradient as a plain XAML brush under the Composition sprite. On screen the opaque sprite covers it;
        // RenderTargetBitmap (the screenshot tour) may not draw hand-in Composition visuals, and then this shows.
        _gradientHost.Background = new LinearGradientBrush
        {
            StartPoint = new global::Windows.Foundation.Point(0, 0),
            EndPoint = new global::Windows.Foundation.Point(1, 1),
            GradientStops =
            {
                new GradientStop { Color = Ui.Hex(palette.From), Offset = 0 },
                new GradientStop { Color = Ui.Hex(palette.Mid), Offset = 0.5 },
                new GradientStop { Color = Ui.Hex(palette.To), Offset = 1 },
            },
        };
        if (_s0 is null) return;
        ApplyPalette(palette, animate);
    }

    private void ApplyPalette(ModulePalette p, bool animate)
    {
        var stops = new[] { (_s0!, Ui.Hex(p.From)), (_s1!, Ui.Hex(p.Mid)), (_s2!, Ui.Hex(p.To)) };
        foreach (var (stop, color) in stops)
        {
            if (!animate)
            {
                stop.StopAnimation("Color");
                stop.Color = color;
                continue;
            }
            var c = stop.Compositor;
            var a = c.CreateColorKeyFrameAnimation();
            a.InsertKeyFrame(1f, color, c.CreateCubicBezierEasingFunction(new Vector2(0.45f, 0f), new Vector2(0.55f, 1f)));
            a.Duration = TimeSpan.FromMilliseconds(400);
            stop.StartAnimation("Color", a);
        }
    }

    /// <summary>Starts or stops the slow drift of the light fields (stopped under reduce motion).</summary>
    public void RefreshMotion()
    {
        for (int i = 0; i < _lights.Count; i++)
        {
            var light = _lights[i];
            if (Motion.Reduced)
            {
                light.StopAnimation("Offset");
                light.Offset = Vector3.Zero;
                continue;
            }
            var c = light.Compositor;
            var a = c.CreateVector3KeyFrameAnimation();
            var ease = c.CreateCubicBezierEasingFunction(new Vector2(0.45f, 0f), new Vector2(0.55f, 1f));
            float dx = 60 + 25 * i, dy = 40 + 15 * i;
            a.InsertKeyFrame(0f, Vector3.Zero);
            a.InsertKeyFrame(0.33f, new Vector3(dx, -dy * 0.6f, 0), ease);
            a.InsertKeyFrame(0.66f, new Vector3(-dx * 0.5f, dy, 0), ease);
            a.InsertKeyFrame(1f, Vector3.Zero, ease);
            a.Duration = TimeSpan.FromSeconds(28 + 9 * i);
            a.IterationBehavior = AnimationIterationBehavior.Forever;
            light.StartAnimation("Offset", a);
        }
    }

    private static CanvasBitmap MakeNoise(CanvasControl sender)
    {
        const int n = 128;
        var rnd = new Random(7);
        var pixels = new Color[n * n];
        for (int i = 0; i < pixels.Length; i++)
        {
            var v = (byte)rnd.Next(0, 256);
            pixels[i] = Color.FromArgb((byte)rnd.Next(60, 200), v, v, v);
        }
        return CanvasBitmap.CreateFromColors(sender, pixels, n, n);
    }

    private void OnDrawGrain(CanvasControl sender, CanvasDrawEventArgs args)
    {
        if (_noise is null) return;
        var ds = args.DrawingSession;
        var w = sender.ActualWidth;
        var h = sender.ActualHeight;
        for (double y = 0; y < h; y += 128)
            for (double x = 0; x < w; x += 128)
                ds.DrawImage(_noise, (float)x, (float)y);
    }
}
