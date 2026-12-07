using System.Numerics;
using Microsoft.UI.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Spruce.App.Infrastructure;

namespace Spruce.App.Controls;

/// <summary>
/// One module illustration from assets\art with idle / scanning / done swaps (DESIGN.md §4, assets/README.md).
/// Order of preference for a picture: the Blender render in assets\art\3d (1024 px, idle and scanning, the module
/// art with no state; tools/render-art.sh), then the shaded 512 px PNG for that exact state, the shaded PNG of the
/// idle state, then the SVG through SvgImageSource. The scanning state reuses the 3D render and the code-driven
/// drift/pulse animates it. "done" and the named pictures (gift, tree…) have no render and keep their PNG/SVG.
/// Direct2D's SVG renderer has no filters or SMIL, so an SVG draws flat. Files have a margin on every side (32 of
/// 384 units in the SVGs, about 10% in the renders), so the art box is 1.2 × the design size (260 → 312, 140 → 168).
/// </summary>
public sealed partial class ArtView : UserControl
{
    private static readonly string ArtDir = Path.Combine(AppContext.BaseDirectory, "assets", "art");
    private readonly Image _image = new() { Stretch = Stretch.Uniform };
    private readonly Grid _host = new();
    private readonly Grid _sheenHost = new() { IsHitTestVisible = false };
    private SpriteVisual? _sheen;
    private CompositionMaskBrush? _sheenBrush;
    private LoadedImageSurface? _sheenSurface;
    private string _current = "";
    private string _state = "idle";
    private int _loadId;

    public ArtView(double size = 312)
    {
        _host.Children.Add(_image);
        _host.Children.Add(_sheenHost);
        Content = _host;
        ArtSize = size;
        IsHitTestVisible = false;
        Loaded += (_, _) => ApplyMotion();
    }

    public double ArtSize
    {
        get => _host.Width;
        set { _host.Width = value; _host.Height = value; }
    }

    /// <summary>Shows <paramref name="key"/> (module id or named picture) in <paramref name="state"/>.</summary>
    public void SetArt(string key, string? state, bool holiday)
    {
        _state = state ?? "idle";
        var file = Resolve(key, state, holiday);
        if (file != _current)
        {
            _current = file ?? "";
            _ = LoadAsync(file);
            LoadSheenMask(file);
        }
        ApplyMotion();
    }

    public void ApplyMotion()
    {
        if (!IsLoaded) return;
        Motion.Drift(_host, _state == "scanning" ? 4 : 6, _state == "scanning" ? 2.4 : 6);
        if (_state == "scanning") Motion.Pulse(_host, _host.Width / 2, _host.Height / 2);
        else Motion.StopScale(_host);
    }

    /// <summary>
    /// A specular sheen that follows the pointer (landing tilt, see ArtTilt): a white radial highlight masked to the
    /// picture's own pixels, so only the art lights up. Its centre and opacity are expressions over the tilt property
    /// set (Tilt.x/y move it ±32%, Tilt.z = pointer present fades it in). PNG art only; SVG has no mask.
    /// </summary>
    public void AttachSheen(CompositionPropertySet tilt)
    {
        if (_sheen is not null) return;
        var c = ElementCompositionPreview.GetElementVisual(_sheenHost).Compositor;
        var gradient = c.CreateRadialGradientBrush();
        gradient.ColorStops.Add(c.CreateColorGradientStop(0f, global::Windows.UI.Color.FromArgb(150, 255, 255, 255)));
        gradient.ColorStops.Add(c.CreateColorGradientStop(0.55f, global::Windows.UI.Color.FromArgb(40, 255, 255, 255)));
        gradient.ColorStops.Add(c.CreateColorGradientStop(1f, global::Windows.UI.Color.FromArgb(0, 255, 255, 255)));
        gradient.EllipseRadius = new Vector2(0.42f, 0.42f);
        var center = c.CreateExpressionAnimation("Vector2(0.5 + p.Tilt.X * 0.32, 0.42 + p.Tilt.Y * 0.32)");
        center.SetReferenceParameter("p", tilt);
        gradient.StartAnimation("EllipseCenter", center);
        _sheenBrush = c.CreateMaskBrush();
        _sheenBrush.Source = gradient;
        _sheen = c.CreateSpriteVisual();
        _sheen.Brush = _sheenBrush;
        var opacity = c.CreateExpressionAnimation("p.Tilt.Z * 0.55");
        opacity.SetReferenceParameter("p", tilt);
        _sheen.StartAnimation("Opacity", opacity);
        _sheenHost.SizeChanged += (_, e) => { if (_sheen is not null) _sheen.Size = new Vector2((float)e.NewSize.Width, (float)e.NewSize.Height); };
        ElementCompositionPreview.SetElementChildVisual(_sheenHost, _sheen);
        LoadSheenMask(_current);
    }

    private void LoadSheenMask(string? file)
    {
        if (_sheenBrush is null || _sheen is null) return;
        _sheenSurface?.Dispose();
        _sheenSurface = null;
        if (file is null || !file.EndsWith(".png", StringComparison.OrdinalIgnoreCase) || !File.Exists(file))
        {
            _sheen.IsVisible = false;
            return;
        }
        try
        {
            var stream = File.OpenRead(file).AsRandomAccessStream();
            var surface = LoadedImageSurface.StartLoadFromStream(stream);
            surface.LoadCompleted += (_, _) => stream.Dispose();
            _sheenSurface = surface;
            var mask = _sheen.Compositor.CreateSurfaceBrush(surface);
            mask.Stretch = CompositionStretch.Uniform;
            _sheenBrush.Mask = mask;
            _sheen.IsVisible = true;
        }
        catch (Exception)
        {
            _sheen.IsVisible = false;
        }
    }

    public static string? Resolve(string key, string? state, bool holiday)
    {
        var h = holiday ? "-holiday" : "";
        if (state is null or "idle" or "scanning")
        {
            var render = Path.Combine(ArtDir, "3d", $"{key}{h}.png");
            if (File.Exists(render)) return render;
            render = Path.Combine(ArtDir, "3d", $"{key}.png");
            if (File.Exists(render)) return render;
        }
        var png = Path.Combine(ArtDir, "png");
        // No state: a named picture (gift, tree…) or a module's idle art. The onboarding sheet and the holiday
        // greeting ask for module keys ("smart") with no state; those files only exist as "<key>-idle".
        string[] candidates = state is null
            ? [
                Path.Combine(png, $"{key}{h}.png"),
                Path.Combine(png, $"{key}-idle{h}.png"),
                Path.Combine(ArtDir, $"{key}{h}.svg"),
                Path.Combine(ArtDir, $"{key}-idle{h}.svg"),
                Path.Combine(png, $"{key}.png"),
                Path.Combine(png, $"{key}-idle.png"),
                Path.Combine(ArtDir, $"{key}.svg"),
                Path.Combine(ArtDir, $"{key}-idle.svg"),
            ]
            : [
                Path.Combine(png, $"{key}-{state}{h}.png"),
                Path.Combine(png, $"{key}-idle{h}.png"),
                Path.Combine(ArtDir, $"{key}-{state}{h}.svg"),
                Path.Combine(png, $"{key}{h}.png"),
                Path.Combine(ArtDir, $"{key}{h}.svg"),
                Path.Combine(png, $"{key}-idle.png"),
            ];
        foreach (var c in candidates) if (File.Exists(c)) return c;
        return null;
    }

    private async Task LoadAsync(string? file)
    {
        var id = ++_loadId;
        if (file is null) { _image.Source = null; return; }
        try
        {
            using var fs = File.OpenRead(file);
            var stream = fs.AsRandomAccessStream();
            if (file.EndsWith(".svg", StringComparison.OrdinalIgnoreCase))
            {
                var svg = new SvgImageSource { RasterizePixelWidth = 640, RasterizePixelHeight = 640 };
                await svg.SetSourceAsync(stream);
                if (id == _loadId) _image.Source = svg;
            }
            else
            {
                // Decode at the size it is drawn (renders are 1024 px): art box × display scale, at least 512.
                var scale = XamlRoot?.RasterizationScale ?? 2.0;
                var bmp = new BitmapImage { DecodePixelWidth = (int)Math.Clamp(Math.Ceiling(ArtSize * scale), 512, 1024) };
                await bmp.SetSourceAsync(stream);
                if (id == _loadId) _image.Source = bmp;
            }
        }
        catch (Exception)
        {
            if (id == _loadId) _image.Source = null;
        }
    }
}
