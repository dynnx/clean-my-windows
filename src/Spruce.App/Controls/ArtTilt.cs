using System.Numerics;
using Microsoft.UI.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Hosting;
using Spruce.App.Infrastructure;

namespace Spruce.App.Controls;

/// <summary>
/// The landing illustration turns toward the pointer in 3D (CleanMyMac 2024 Smart Care), all on the compositor so it
/// stays smooth at 60 fps whatever the UI thread does:
/// <list type="bullet">
/// <item>One property set, <c>Tilt</c> (Vector3): x and y are the pointer's position around the art in −1…1, z is
/// 0…1 "pointer present". Pointer moves re-target it with a 140 ms ease-out key frame (throttled to ~120 Hz); leaving
/// eases it back to rest with a slight overshoot (650 ms), which reads as a spring.</item>
/// <item>An ExpressionAnimation drives the card's <c>TransformMatrix</c>: move the centre to the origin, rotate about
/// X by −y·11° and about Y by x·11°, apply a perspective matrix (M34 = −1/d, d = 2.4 × the art's size), then move back
/// and add a small parallax shift (x, y)·10 px. Rotation and projection sit in the one matrix, so nothing depends on
/// the XAML parents keeping 3D.</item>
/// <item>Other layers read the same property set at other depths: the specular sheen inside ArtView (its highlight
/// centre travels ±32% across the picture, masked to the picture's own pixels, opacity = z) and the soft light behind
/// the art (moves −14 px the other way).</item>
/// </list>
/// Reduce motion: no tilt (the matrix stays at rest).
/// </summary>
public sealed class ArtTilt
{
    private const float MaxDegrees = 11f;
    private const float Shift = 10f;
    private readonly FrameworkElement _card;
    private readonly Compositor _c;
    private readonly CompositionPropertySet _p;
    private readonly CompositionEasingFunction _follow;
    private readonly CompositionEasingFunction _settle;
    private long _lastMove;
    private bool _atRest = true;

    public ArtTilt(FrameworkElement card)
    {
        _card = card;
        var visual = ElementCompositionPreview.GetElementVisual(card);
        _c = visual.Compositor;
        _p = _c.CreatePropertySet();
        _p.InsertVector3("Tilt", Vector3.Zero);
        _p.InsertVector3("Center", Vector3.Zero);
        _p.InsertMatrix4x4("Persp", Matrix4x4.Identity);
        _follow = _c.CreateCubicBezierEasingFunction(new Vector2(0.2f, 0.8f), new Vector2(0.3f, 1f));
        _settle = _c.CreateCubicBezierEasingFunction(new Vector2(0.34f, 1.4f), new Vector2(0.64f, 1f));

        var matrix = _c.CreateExpressionAnimation(
            "Matrix4x4.CreateTranslation(p.Center * -1)"
            + " * Matrix4x4.CreateFromAxisAngle(Vector3(1, 0, 0), p.Tilt.Y * -k)"
            + " * Matrix4x4.CreateFromAxisAngle(Vector3(0, 1, 0), p.Tilt.X * k)"
            + " * p.Persp"
            + " * Matrix4x4.CreateTranslation(p.Center + Vector3(p.Tilt.X * s, p.Tilt.Y * s, 0))");
        matrix.SetReferenceParameter("p", _p);
        matrix.SetScalarParameter("k", MaxDegrees * MathF.PI / 180f);
        matrix.SetScalarParameter("s", Shift);
        visual.StartAnimation("TransformMatrix", matrix);

        card.SizeChanged += (_, e) =>
        {
            var w = (float)e.NewSize.Width;
            var h = (float)e.NewSize.Height;
            _p.InsertVector3("Center", new Vector3(w / 2, h / 2, 0));
            var d = Math.Max(200f, Math.Max(w, h) * 2.4f);
            var persp = Matrix4x4.Identity;
            persp.M34 = -1f / d;
            _p.InsertMatrix4x4("Persp", persp);
        };
    }

    /// <summary>Shared with the layers that move at other depths (sheen, glow).</summary>
    public CompositionPropertySet Properties => _p;

    /// <summary>Points the art at a pointer position, both axes in −1…1 around the art's centre.</summary>
    public void PointTo(double x, double y)
    {
        if (Motion.Reduced) return;
        var now = Environment.TickCount64;
        if (!_atRest && now - _lastMove < 8) return;
        _lastMove = now;
        _atRest = false;
        var a = _c.CreateVector3KeyFrameAnimation();
        a.InsertKeyFrame(1, new Vector3((float)Math.Clamp(x, -1, 1), (float)Math.Clamp(y, -1, 1), 1), _follow);
        a.Duration = TimeSpan.FromMilliseconds(140);
        _p.StartAnimation("Tilt", a);
    }

    /// <summary>Pointer left: ease back to rest with a small overshoot. <paramref name="instant"/>: no animation.</summary>
    public void Rest(bool instant = false)
    {
        _atRest = true;
        if (instant || Motion.Reduced)
        {
            _p.StopAnimation("Tilt");
            _p.InsertVector3("Tilt", Vector3.Zero);
            return;
        }
        var a = _c.CreateVector3KeyFrameAnimation();
        a.InsertKeyFrame(1, Vector3.Zero, _settle);
        a.Duration = TimeSpan.FromMilliseconds(650);
        _p.StartAnimation("Tilt", a);
    }

    /// <summary>Drives an element's Translation from the tilt at another depth (negative = moves the other way).</summary>
    public void Parallax(UIElement layer, float depth)
    {
        ElementCompositionPreview.SetIsTranslationEnabled(layer, true);
        var e = _c.CreateExpressionAnimation("Vector3(p.Tilt.X * d, p.Tilt.Y * d, 0)");
        e.SetReferenceParameter("p", _p);
        e.SetScalarParameter("d", depth);
        ElementCompositionPreview.GetElementVisual(layer).StartAnimation("Translation", e);
    }

    /// <summary>Press on the art: a small squash.</summary>
    public void Press() => Motion.Squash(_card, _card.ActualWidth / 2, _card.ActualHeight / 2);
}
