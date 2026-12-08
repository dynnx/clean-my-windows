using Microsoft.Graphics.Canvas;
using Path = Microsoft.UI.Xaml.Shapes.Path;
using System.Numerics;
using Microsoft.Graphics.Canvas.Geometry;
using Microsoft.Graphics.Canvas.UI;
using Microsoft.Graphics.Canvas.UI.Xaml;
using Microsoft.UI;
using Microsoft.UI.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Spruce.App.Infrastructure;
using Spruce.App.Shell;
using Windows.Foundation;
using Windows.UI;

namespace Spruce.App.Controls;

/// <summary>
/// A Win2D layer drawn into a swap chain, which RenderTargetBitmap cannot capture. The screenshot tour asks it to
/// paint its current frame into a drawing session (in its own DIP coordinates; the caller sets the transform).
/// </summary>
public interface ISnapshotPaint
{
    /// <summary>True when there is something on screen to paint.</summary>
    bool HasSnapshot { get; }

    void PaintSnapshot(CanvasDrawingSession ds);
}

/// <summary>
/// Snow over the whole window (DESIGN.md §7.1), as sparse as CleanMyMac's: three layers of small, faint dots,
/// 10–38 px/s with a gentle sideways sway, about 30 flakes at 1100 px width, fewer on battery (mockup core.js snow).
/// Drawn with Win2D on its own thread; never takes input: the layer and its canvas are hit-test invisible, not
/// focusable and hidden from UI Automation, so clicks and the title-bar drag go to whatever is underneath.
/// </summary>
public sealed partial class SnowLayer : UserControl, ISnapshotPaint
{
    private readonly CanvasAnimatedControl _canvas = new() { ClearColor = Colors.Transparent, IsHitTestVisible = false };
    private readonly List<Flake> _flakes = [];
    private readonly Random _rnd = new();
    private float _w = 1100, _h = 720;
    private bool _onBattery;

    private struct Flake
    {
        public float X, Y, R, Speed, Phase, Sway, Alpha;
        public int Layer;
    }

    public SnowLayer(float density = 1f)
    {
        Loaded += (_, _) => HookContrast();
        Density = density;
        IsHitTestVisible = false;
        IsTabStop = false;
        AllowFocusOnInteraction = false;
        _canvas.IsTabStop = false;
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetAccessibilityView(this, Microsoft.UI.Xaml.Automation.Peers.AccessibilityView.Raw);
        Content = _canvas;
        _canvas.Update += OnUpdate;
        _canvas.Draw += OnDraw;
        _canvas.SizeChanged += (_, e) => { _w = (float)e.NewSize.Width; _h = (float)e.NewSize.Height; };
        try { _onBattery = Microsoft.Windows.System.Power.PowerManager.PowerSourceKind == Microsoft.Windows.System.Power.PowerSourceKind.DC; }
        catch (Exception) { _onBattery = false; }
    }

    /// <summary>1 = the window; the tray flyout header uses less.</summary>
    public float Density { get; }

    private bool _wanted = true; // a new canvas runs (CanvasAnimatedControl starts unpaused)
    private bool _suspended;

    /// <summary>Snow is wanted (holiday look, snow on, motion allowed). Shows the layer and runs it unless suspended.
    /// Never in Windows high contrast (no particles there).</summary>
    public bool Running
    {
        get => _wanted;
        set
        {
            _asked = value;
            _wanted = value && !HighContrast.IsOn;
            Visibility = Ui.Show(_wanted);
            Apply();
        }
    }

    private bool _asked = true;
    private bool _contrastHooked;

    /// <summary>Follows high contrast turning on or off while the window is open.</summary>
    private void HookContrast()
    {
        if (_contrastHooked) return;
        _contrastHooked = true;
        HighContrast.Changed += (_, _) => Running = _asked;
    }

    /// <summary>The window is hidden (in the tray) or minimised: stop the animation loop so it costs nothing, without
    /// changing whether snow is wanted (POLISH_PLAN 1.11).</summary>
    public bool Suspended
    {
        get => _suspended;
        set
        {
            if (_suspended == value) return;
            _suspended = value;
            Apply();
        }
    }

    private void Apply() => _canvas.Paused = !_wanted || _suspended;

    private void Seed()
    {
        var target = (int)(30 * Density * (_w / 1100f) * (_onBattery ? 0.6f : 1f));
        target = Math.Clamp(target, 4, 70);
        while (_flakes.Count < target) _flakes.Add(NewFlake(randomY: true));
        if (_flakes.Count > target) _flakes.RemoveRange(target, _flakes.Count - target);
    }

    private Flake NewFlake(bool randomY)
    {
        var layer = _rnd.Next(3); // 0 back, 1 middle, 2 front
        return new Flake
        {
            Layer = layer,
            X = (float)_rnd.NextDouble() * _w,
            Y = randomY ? (float)_rnd.NextDouble() * _h : -10,
            R = layer switch { 0 => 0.5f, 1 => 0.8f, _ => 1.1f } + (float)_rnd.NextDouble() * 0.6f,
            Speed = layer switch { 0 => 10f, 1 => 16f, _ => 22f } + (float)_rnd.NextDouble() * 10f,
            Phase = (float)(_rnd.NextDouble() * Math.PI * 2),
            Sway = 4 + (float)_rnd.NextDouble() * 8,
            Alpha = layer switch { 0 => 0.3f, 1 => 0.45f, _ => 0.55f } + (float)_rnd.NextDouble() * 0.08f,
        };
    }

    private void OnUpdate(ICanvasAnimatedControl sender, CanvasAnimatedUpdateEventArgs args)
    {
        var dt = (float)args.Timing.ElapsedTime.TotalSeconds;
        lock (_flakes)
        {
            Seed();
            for (int i = 0; i < _flakes.Count; i++)
            {
                var f = _flakes[i];
                f.Y += f.Speed * dt;
                f.Phase += dt * (0.6f + f.Layer * 0.25f);
                if (f.Y > _h + 8) f = NewFlake(randomY: false);
                _flakes[i] = f;
            }
        }
    }

    private void OnDraw(ICanvasAnimatedControl sender, CanvasAnimatedDrawEventArgs args) => Paint(args.DrawingSession);

    public bool HasSnapshot => Visibility == Visibility.Visible && !_canvas.Paused;

    public void PaintSnapshot(CanvasDrawingSession ds) => Paint(ds);

    private void Paint(CanvasDrawingSession ds)
    {
        lock (_flakes)
        {
            foreach (var f in _flakes)
            {
                var x = f.X + MathF.Sin(f.Phase) * f.Sway;
                var a = (byte)(f.Alpha * 255);
                if (f.Layer == 0)
                {
                    // Back layer: a soft halo instead of a real blur (cheap, reads the same at this size).
                    ds.FillCircle(x, f.Y, f.R * 2.2f, Color.FromArgb((byte)(a * 0.25f), 255, 255, 255));
                }
                ds.FillCircle(x, f.Y, f.R, Color.FromArgb(a, 255, 255, 255));
            }
        }
    }
}

/// <summary>
/// One-shot confetti on the holiday "All done" screen: snowflakes and stars, 1.5 s, once (DESIGN.md §7.1).
/// </summary>
public sealed partial class Confetti : UserControl, ISnapshotPaint
{
    private readonly CanvasAnimatedControl _canvas = new() { ClearColor = Colors.Transparent, IsHitTestVisible = false };
    private readonly List<Bit> _bits = [];
    private readonly Random _rnd = new();
    private float _w, _h;
    private double _age;
    private static readonly Color[] Palette = [Color.FromArgb(255, 255, 255, 255), Color.FromArgb(255, 255, 214, 102), Color.FromArgb(255, 232, 52, 78), Color.FromArgb(255, 47, 184, 105), Color.FromArgb(255, 190, 225, 255)];

    private struct Bit
    {
        public Vector2 P, V;
        public float Rot, Spin, Size;
        public bool Star;
        public Color Color;
    }

    public Confetti()
    {
        IsHitTestVisible = false;
        IsTabStop = false;
        Content = _canvas;
        Visibility = Visibility.Collapsed;
        _canvas.Paused = true;
        _canvas.Update += OnUpdate;
        _canvas.Draw += OnDraw;
        _canvas.SizeChanged += (_, e) => { _w = (float)e.NewSize.Width; _h = (float)e.NewSize.Height; };
    }

    /// <summary>
    /// With an <paramref name="origin"/> (window coordinates; the done check mark) the bits burst out of that point and
    /// fall; without one they rain from the top of the window. The size comes from the window when the canvas has
    /// never been shown (a collapsed canvas reports 0 × 0, which once sent the whole burst to the left edge).
    /// </summary>
    public void Burst(global::Windows.Foundation.Point? origin = null)
    {
        if (Motion.Reduced || HighContrast.IsOn) return;
        var host = Parent as FrameworkElement;
        float w = _w > 0 ? _w : (float)(host?.ActualWidth > 0 ? host.ActualWidth : XamlRoot?.Size.Width ?? 1100);
        lock (_bits)
        {
            _bits.Clear();
            _age = 0;
            for (int i = 0; i < 110; i++)
            {
                Vector2 p, v;
                if (origin is { } o)
                {
                    // Out of the check in every direction, a little more upward, then gravity takes over.
                    double angle = _rnd.NextDouble() * Math.PI * 2;
                    float speed = 160 + (float)_rnd.NextDouble() * 360;
                    p = new Vector2((float)o.X + (float)(_rnd.NextDouble() - 0.5) * 24, (float)o.Y + (float)(_rnd.NextDouble() - 0.5) * 24);
                    v = new Vector2((float)Math.Cos(angle) * speed, (float)Math.Sin(angle) * speed - 170);
                }
                else
                {
                    p = new Vector2(w * 0.5f + (float)(_rnd.NextDouble() - 0.5) * w * 0.7f, -20 - (float)_rnd.NextDouble() * 140);
                    v = new Vector2((float)(_rnd.NextDouble() - 0.5) * 160, 140 + (float)_rnd.NextDouble() * 220);
                }
                _bits.Add(new Bit
                {
                    P = p,
                    V = v,
                    Rot = (float)(_rnd.NextDouble() * Math.PI),
                    Spin = (float)(_rnd.NextDouble() - 0.5) * 6,
                    Size = 4 + (float)_rnd.NextDouble() * 5,
                    Star = _rnd.Next(2) == 0,
                    Color = Palette[_rnd.Next(Palette.Length)],
                });
            }
        }
        Visibility = Visibility.Visible;
        _canvas.Paused = false;
        Motion.After(1900, () => { _canvas.Paused = true; Visibility = Visibility.Collapsed; });
    }

    private void OnUpdate(ICanvasAnimatedControl sender, CanvasAnimatedUpdateEventArgs args)
    {
        var dt = (float)args.Timing.ElapsedTime.TotalSeconds;
        lock (_bits)
        {
            _age += dt;
            for (int i = 0; i < _bits.Count; i++)
            {
                var b = _bits[i];
                b.V.Y += 260 * dt;
                b.P += b.V * dt;
                b.Rot += b.Spin * dt;
                _bits[i] = b;
            }
        }
    }

    private void OnDraw(ICanvasAnimatedControl sender, CanvasAnimatedDrawEventArgs args) => Paint(args.DrawingSession);

    public bool HasSnapshot => Visibility == Visibility.Visible && !_canvas.Paused;

    public void PaintSnapshot(CanvasDrawingSession ds) => Paint(ds);

    /// <summary>Draws relative to the session's current transform (the tour scales and offsets it).</summary>
    private void Paint(CanvasDrawingSession ds)
    {
        var baseTransform = ds.Transform;
        lock (_bits)
        {
            var fade = (float)Math.Clamp(1.0 - Math.Max(0, _age - 1.2) / 0.5, 0, 1);
            foreach (var b in _bits)
            {
                var c = Color.FromArgb((byte)(b.Color.A * fade), b.Color.R, b.Color.G, b.Color.B);
                ds.Transform = Matrix3x2.CreateRotation(b.Rot) * Matrix3x2.CreateTranslation(b.P) * baseTransform;
                if (b.Star)
                {
                    using var star = Star(ds, b.Size);
                    ds.FillGeometry(star, c);
                }
                else
                {
                    for (int k = 0; k < 3; k++)
                    {
                        var a = k * MathF.PI / 3;
                        var d = new Vector2(MathF.Cos(a), MathF.Sin(a)) * b.Size;
                        ds.DrawLine(-d, d, c, 1.6f);
                    }
                }
            }
            ds.Transform = baseTransform;
        }
    }

    private static CanvasGeometry Star(ICanvasResourceCreator rc, float r)
    {
        var pts = new Vector2[10];
        for (int i = 0; i < 10; i++)
        {
            var a = -MathF.PI / 2 + i * MathF.PI / 5;
            var rr = i % 2 == 0 ? r : r * 0.45f;
            pts[i] = new Vector2(MathF.Cos(a) * rr, MathF.Sin(a) * rr);
        }
        return CanvasGeometry.CreatePolygon(rc, pts);
    }
}

/// <summary>
/// A string of lights along the top edge (DESIGN.md §7.1): small round bulbs on a thin dark wire, warm white, red,
/// green and gold, each fading 70% → 100% on its own 2–5 s cycle. Lit, not neon: no glow beyond 2 px.
/// </summary>
public sealed partial class LightsStrip : UserControl
{
    private readonly Canvas _canvas = new() { Height = 44, IsHitTestVisible = false };
    private readonly List<UIElement> _bulbs = [];
    private readonly Random _rnd = new(12);
    private bool _twinkle = true;
    private static readonly string[] BulbColors = ["#FFE9B0", "#E8344E", "#2FB869", "#F5B83D", "#9FD3FF"];

    public LightsStrip()
    {
        IsHitTestVisible = false;
        Height = 44;
        VerticalAlignment = VerticalAlignment.Top;
        Content = _canvas;
        SizeChanged += (_, e) => Build(e.NewSize.Width);
    }

    public bool Twinkle
    {
        get => _twinkle;
        set { _twinkle = value; ApplyTwinkle(); }
    }

    private void Build(double width)
    {
        _canvas.Children.Clear();
        _bulbs.Clear();
        if (width < 10 || HighContrast.IsOn) return; // decoration only: none in high contrast
        const double span = 176, sag = 14, top = 8;
        var wire = new PathGeometry();
        var fig = new PathFigure { StartPoint = new Point(0, top), IsClosed = false, IsFilled = false };
        for (double x = 0; x < width; x += span)
            fig.Segments.Add(new QuadraticBezierSegment { Point1 = new Point(x + span / 2, top + sag * 2), Point2 = new Point(x + span, top) });
        wire.Figures.Add(fig);
        _canvas.Children.Add(new Path { Data = wire, Stroke = Ui.Brush("#1B1F1A", 0.85), StrokeThickness = 1.4 });

        int idx = 0;
        for (double x = 18; x < width - 6; x += 36, idx++)
        {
            var t = x % span / span;
            var y = top + sag * 2 * 2 * t * (1 - t); // quadratic sag: peak at the middle of each span
            var color = BulbColors[idx % BulbColors.Length];
            var bulb = new Grid { Width = 10, Height = 16 };
            bulb.Children.Add(new Rectangle { Width = 5, Height = 4, RadiusX = 1, RadiusY = 1, Fill = Ui.Brush("#2A2E28"), VerticalAlignment = VerticalAlignment.Top, HorizontalAlignment = HorizontalAlignment.Center });
            bulb.Children.Add(new Ellipse
            {
                Width = 9,
                Height = 12,
                Margin = new Thickness(0, 3, 0, 0),
                VerticalAlignment = VerticalAlignment.Top,
                Fill = Ui.Gradient(Ui.Mix(Ui.Hex(color), Colors.White, 0.35), Ui.Hex(color), diagonal: false),
                Stroke = Ui.Brush(color, 0.35),
                StrokeThickness = 2, // the only glow: a 2 px halo in the bulb's own colour
            });
            Canvas.SetLeft(bulb, x - 5);
            Canvas.SetTop(bulb, y);
            _canvas.Children.Add(bulb);
            _bulbs.Add(bulb);
        }
        ApplyTwinkle();
    }

    private void ApplyTwinkle()
    {
        foreach (var b in _bulbs)
        {
            if (_twinkle && !Motion.Reduced) Motion.Twinkle(b, 2 + _rnd.NextDouble() * 3, 0.7f, _rnd.NextDouble() * 2);
            else Motion.StopOpacity(b);
        }
    }
}

/// <summary>
/// A soft white snow cap (a few rounded bumps) that builds up on top of the scan button and the result cards over
/// about 60 s. Hover slides it off in a little puff (Poof sound), then it starts again.
/// </summary>
public sealed partial class SnowCap : UserControl
{
    private readonly Path _cap = new() { Fill = Ui.Gradient(Colors.White, Ui.Hex("#DCE8F7"), diagonal: false), Stretch = Stretch.Fill };
    private readonly IShellUi? _ui;
    private bool _active;
    private bool _gone;

    /// <param name="ui">Plays the puff's Poof sound.</param>
    public SnowCap(double width, IShellUi? ui, double height = 14)
    {
        _ui = ui;
        _cap.Data = Icons.Parse("M0 14 C2 6 8 4 14 6 C18 1 28 0 34 5 C40 1 50 1 56 6 C62 2 72 3 76 8 C82 5 92 6 96 10 C99 11 100 13 100 14 Z");
        _cap.Width = width;
        _cap.Height = height;
        Content = _cap;
        Width = width;
        Height = height;
        IsHitTestVisible = false;
        VerticalAlignment = VerticalAlignment.Top;
        HorizontalAlignment = HorizontalAlignment.Center;
        Visibility = Visibility.Collapsed;
        ElementCompositionPreview.SetIsTranslationEnabled(_cap, true);
    }

    /// <summary>Follows its host's width (result cards change width with the window).</summary>
    public void SetWidth(double width)
    {
        Width = width;
        _cap.Width = width;
    }

    /// <summary>Holiday on: show and start growing. Off: hide.</summary>
    public void SetActive(bool active)
    {
        active &= !HighContrast.IsOn; // decoration only
        if (_active == active) return;
        _active = active;
        Visibility = Ui.Show(active);
        if (active) Grow();
    }

    private void Grow()
    {
        _gone = false;
        var v = ElementCompositionPreview.GetElementVisual(_cap);
        var c = v.Compositor;
        v.CenterPoint = new Vector3((float)Width / 2, (float)Height, 0);
        v.StopAnimation("Translation");
        v.Opacity = 1;
        if (Motion.Reduced) { v.Scale = Vector3.One; return; }
        var a = c.CreateVector3KeyFrameAnimation();
        a.InsertKeyFrame(0, new Vector3(0.9f, 0.15f, 1));
        a.InsertKeyFrame(1, Vector3.One);
        a.Duration = TimeSpan.FromSeconds(60);
        v.StartAnimation("Scale", a);
    }

    /// <summary>Hover on the host: the cap slides off with a puff, then builds again.</summary>
    public void Puff()
    {
        if (!_active || _gone) return;
        _gone = true;
        _ui?.PlaySound(Spruce.Presentation.Models.SoundEvent.Poof);
        var v = ElementCompositionPreview.GetElementVisual(_cap);
        var c = v.Compositor;
        var slide = c.CreateVector3KeyFrameAnimation();
        slide.InsertKeyFrame(1, new Vector3(28, -6, 0));
        slide.Duration = TimeSpan.FromMilliseconds(320);
        var fade = c.CreateScalarKeyFrameAnimation();
        fade.InsertKeyFrame(1, 0);
        fade.Duration = TimeSpan.FromMilliseconds(320);
        v.StartAnimation("Translation", slide);
        v.StartAnimation("Opacity", fade);
        Motion.After(4000, () =>
        {
            if (!_active) return;
            v.StopAnimation("Translation");
            v.StopAnimation("Opacity");
            v.Properties.InsertVector3("Translation", Vector3.Zero);
            Grow();
        });
    }

    /// <summary>Puts a cap on top of <paramref name="host"/> (a Grid) and wires the hover puff.</summary>
    public static SnowCap Attach(Grid host, IShellUi ui, double width, double topMargin = -7, UIElement? hoverSource = null)
    {
        var cap = new SnowCap(width, ui) { Margin = new Thickness(0, topMargin, 0, 0) };
        host.Children.Add(cap);
        (hoverSource ?? host).PointerEntered += (_, _) => cap.Puff();
        return cap;
    }
}
