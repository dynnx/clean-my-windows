using System.Numerics;
using Microsoft.UI.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Hosting;

namespace Spruce.App.Infrastructure;

/// <summary>
/// Composition animations on XAML elements (DESIGN.md §5). Springs where things move in space, ease curves for fades.
/// When <see cref="Reduced"/> is on (app switch or Windows animation effects off) everything becomes a short
/// cross-fade: no drift, no springs, no movement.
/// </summary>
public static class Motion
{
    /// <summary>Set by the shell from ShellViewModel.EffectiveReduceMotion.</summary>
    public static bool Reduced { get; set; }

    public static Visual V(UIElement e) => ElementCompositionPreview.GetElementVisual(e);
    private static Compositor C(UIElement e) => V(e).Compositor;

    private static CubicBezierEasingFunction EaseOut(Compositor c) => c.CreateCubicBezierEasingFunction(new Vector2(0.2f, 0.8f), new Vector2(0.2f, 1f));
    private static CubicBezierEasingFunction EaseInOut(Compositor c) => c.CreateCubicBezierEasingFunction(new Vector2(0.45f, 0f), new Vector2(0.55f, 1f));

    /// <summary>Opacity fade on the element's visual.</summary>
    public static void Fade(UIElement e, float from, float to, int ms = 220, int delayMs = 0)
    {
        var c = C(e);
        var a = c.CreateScalarKeyFrameAnimation();
        a.InsertKeyFrame(0, from);
        a.InsertKeyFrame(1, to, EaseOut(c));
        a.Duration = TimeSpan.FromMilliseconds(Math.Max(1, ms));
        if (delayMs > 0)
        {
            a.DelayTime = TimeSpan.FromMilliseconds(delayMs);
            a.DelayBehavior = AnimationDelayBehavior.SetInitialValueBeforeDelay;
        }
        V(e).StartAnimation("Opacity", a);
    }

    /// <summary>Slides up by <paramref name="dy"/> px and fades in (result cards, headlines). Reduce motion: fade only.</summary>
    public static void SlideIn(UIElement e, float dy = 24, int ms = 450, int delayMs = 0)
    {
        Fade(e, 0, 1, Reduced ? 200 : Math.Min(ms, 320), delayMs);
        if (Reduced) return;
        ElementCompositionPreview.SetIsTranslationEnabled(e, true);
        var c = C(e);
        var a = c.CreateVector3KeyFrameAnimation();
        a.InsertKeyFrame(0, new Vector3(0, dy, 0));
        a.InsertKeyFrame(1, Vector3.Zero, EaseOut(c));
        a.Duration = TimeSpan.FromMilliseconds(ms);
        if (delayMs > 0)
        {
            a.DelayTime = TimeSpan.FromMilliseconds(delayMs);
            a.DelayBehavior = AnimationDelayBehavior.SetInitialValueBeforeDelay;
        }
        V(e).StartAnimation("Translation", a);
    }

    /// <summary>Spring from a scale and an offset back to rest (art shrinking/growing, module change).</summary>
    public static void SpringFrom(UIElement e, float fromScale, float fromDy, double centerX, double centerY, float damping = 0.8f, int periodMs = 70)
    {
        var v = V(e);
        v.CenterPoint = new Vector3((float)centerX, (float)centerY, 0);
        if (Reduced)
        {
            v.Scale = Vector3.One;
            Fade(e, 0.4f, 1, 200);
            return;
        }
        var c = v.Compositor;
        ElementCompositionPreview.SetIsTranslationEnabled(e, true);
        v.Scale = new Vector3(fromScale, fromScale, 1);
        v.Properties.InsertVector3("Translation", new Vector3(0, fromDy, 0));
        var s = c.CreateSpringVector3Animation();
        s.FinalValue = Vector3.One;
        s.DampingRatio = damping;
        s.Period = TimeSpan.FromMilliseconds(periodMs);
        v.StartAnimation("Scale", s);
        var t = c.CreateSpringVector3Animation();
        t.FinalValue = Vector3.Zero;
        t.DampingRatio = damping;
        t.Period = TimeSpan.FromMilliseconds(periodMs);
        v.StartAnimation("Translation", t);
    }

    /// <summary>
    /// "FLIP" move after a layout change: the element is already at its new place (<paramref name="to"/>, in some
    /// shared parent's coordinates); it starts drawn at <paramref name="from"/> (offset and scale) and springs home.
    /// </summary>
    public static void FlipFrom(FrameworkElement e, global::Windows.Foundation.Rect from, global::Windows.Foundation.Rect to, float damping = 0.8f, int periodMs = 75)
    {
        if (Reduced || to.Width <= 0 || from.Width <= 0) return;
        var v = V(e);
        var c = v.Compositor;
        ElementCompositionPreview.SetIsTranslationEnabled(e, true);
        v.CenterPoint = new Vector3((float)e.ActualWidth / 2, (float)e.ActualHeight / 2, 0);
        float s = (float)Math.Clamp(from.Width / to.Width, 0.2, 5);
        var d = new Vector3((float)(from.X + from.Width / 2 - (to.X + to.Width / 2)), (float)(from.Y + from.Height / 2 - (to.Y + to.Height / 2)), 0);
        v.Scale = new Vector3(s, s, 1);
        v.Properties.InsertVector3("Translation", d);
        var sc = c.CreateSpringVector3Animation();
        sc.FinalValue = Vector3.One;
        sc.DampingRatio = damping;
        sc.Period = TimeSpan.FromMilliseconds(periodMs);
        v.StartAnimation("Scale", sc);
        var t = c.CreateSpringVector3Animation();
        t.FinalValue = Vector3.Zero;
        t.DampingRatio = damping;
        t.Period = TimeSpan.FromMilliseconds(periodMs);
        v.StartAnimation("Translation", t);
    }

    /// <summary>Button press: squash to 0.94 for 90 ms, then spring back.</summary>
    public static void Squash(UIElement e, double centerX, double centerY)
    {
        if (Reduced) return;
        var v = V(e);
        var c = v.Compositor;
        v.CenterPoint = new Vector3((float)centerX, (float)centerY, 0);
        var down = c.CreateVector3KeyFrameAnimation();
        down.InsertKeyFrame(1, new Vector3(0.94f, 0.94f, 1), EaseOut(c));
        down.Duration = TimeSpan.FromMilliseconds(90);
        var batch = c.CreateScopedBatch(CompositionBatchTypes.Animation);
        v.StartAnimation("Scale", down);
        batch.End();
        batch.Completed += (_, _) =>
        {
            var up = c.CreateSpringVector3Animation();
            up.FinalValue = Vector3.One;
            up.DampingRatio = 0.45f;
            up.Period = TimeSpan.FromMilliseconds(55);
            v.StartAnimation("Scale", up);
        };
    }

    /// <summary>Idle drift: ±<paramref name="amplitude"/> px vertically on a sine loop (6 s). Off under reduce motion.</summary>
    public static void Drift(UIElement e, float amplitude = 6, double seconds = 6)
    {
        var v = V(e);
        ElementCompositionPreview.SetIsTranslationEnabled(e, true);
        if (Reduced) { v.StopAnimation("Translation"); v.Properties.InsertVector3("Translation", Vector3.Zero); return; }
        var c = v.Compositor;
        var ease = EaseInOut(c);
        var a = c.CreateVector3KeyFrameAnimation();
        a.InsertKeyFrame(0, new Vector3(0, -amplitude, 0));
        a.InsertKeyFrame(0.5f, new Vector3(0, amplitude, 0), ease);
        a.InsertKeyFrame(1, new Vector3(0, -amplitude, 0), ease);
        a.Duration = TimeSpan.FromSeconds(seconds);
        a.IterationBehavior = AnimationIterationBehavior.Forever;
        v.StartAnimation("Translation", a);
    }

    /// <summary>Gentle scale pulse for "scanning" art when the renderer has no animated frames.</summary>
    public static void Pulse(UIElement e, double centerX, double centerY, float amount = 0.035f, double seconds = 1.2)
    {
        var v = V(e);
        v.CenterPoint = new Vector3((float)centerX, (float)centerY, 0);
        if (Reduced) { v.StopAnimation("Scale"); v.Scale = Vector3.One; return; }
        var c = v.Compositor;
        var ease = EaseInOut(c);
        var a = c.CreateVector3KeyFrameAnimation();
        a.InsertKeyFrame(0, Vector3.One);
        a.InsertKeyFrame(0.5f, new Vector3(1 + amount, 1 + amount, 1), ease);
        a.InsertKeyFrame(1, Vector3.One, ease);
        a.Duration = TimeSpan.FromSeconds(seconds);
        a.IterationBehavior = AnimationIterationBehavior.Forever;
        v.StartAnimation("Scale", a);
    }

    public static void StopScale(UIElement e)
    {
        var v = V(e);
        v.StopAnimation("Scale");
        v.Scale = Vector3.One;
    }

    /// <summary>The scan button's breathing ring: 152 → 164 px, 30% → 0% opacity, 2.4 s ease-in-out (DESIGN.md §2).</summary>
    public static void Breathe(UIElement ring, double size)
    {
        var v = V(ring);
        var c = v.Compositor;
        v.CenterPoint = new Vector3((float)size / 2, (float)size / 2, 0);
        if (Reduced)
        {
            v.StopAnimation("Scale");
            v.StopAnimation("Opacity");
            v.Scale = Vector3.One;
            v.Opacity = 0.25f;
            return;
        }
        var ease = EaseInOut(c);
        var s = c.CreateVector3KeyFrameAnimation();
        s.InsertKeyFrame(0, Vector3.One);
        s.InsertKeyFrame(1, new Vector3(164f / 152f, 164f / 152f, 1), ease);
        s.Duration = TimeSpan.FromSeconds(2.4);
        s.IterationBehavior = AnimationIterationBehavior.Forever;
        var o = c.CreateScalarKeyFrameAnimation();
        o.InsertKeyFrame(0, 0.3f);
        o.InsertKeyFrame(1, 0f, ease);
        o.Duration = TimeSpan.FromSeconds(2.4);
        o.IterationBehavior = AnimationIterationBehavior.Forever;
        v.StartAnimation("Scale", s);
        v.StartAnimation("Opacity", o);
    }

    public static void StopBreathe(UIElement ring)
    {
        var v = V(ring);
        v.StopAnimation("Scale");
        v.StopAnimation("Opacity");
        v.Scale = Vector3.One;
        v.Opacity = 0;
    }

    /// <summary>Endless opacity twinkle between <paramref name="low"/> and 1 (lights strip bulbs).</summary>
    public static void Twinkle(UIElement e, double seconds, float low = 0.7f, double delaySeconds = 0)
    {
        var v = V(e);
        var c = v.Compositor;
        var ease = EaseInOut(c);
        var a = c.CreateScalarKeyFrameAnimation();
        a.InsertKeyFrame(0, 1f);
        a.InsertKeyFrame(0.5f, low, ease);
        a.InsertKeyFrame(1, 1f, ease);
        a.Duration = TimeSpan.FromSeconds(seconds);
        a.DelayTime = TimeSpan.FromSeconds(delaySeconds);
        a.IterationBehavior = AnimationIterationBehavior.Forever;
        v.StartAnimation("Opacity", a);
    }

    public static void StopOpacity(UIElement e, float value = 1)
    {
        var v = V(e);
        v.StopAnimation("Opacity");
        v.Opacity = value;
    }

    /// <summary>Runs an action after a delay on the UI thread (stagger helpers, toasts).</summary>
    public static void After(int ms, Action action)
    {
        var q = Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread();
        if (q is null) { action(); return; }
        var t = q.CreateTimer();
        t.Interval = TimeSpan.FromMilliseconds(Math.Max(1, ms));
        t.IsRepeating = false;
        t.Tick += (s, _) => { s.Stop(); action(); };
        t.Start();
    }
}
