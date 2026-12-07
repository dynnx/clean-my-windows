using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Spruce.App.Infrastructure;

namespace Spruce.App.Controls;

/// <summary>
/// One module illustration from assets\art with idle / scanning / done swaps (DESIGN.md §4, assets/README.md).
/// Order of preference for a picture: the shaded 512 px PNG for that exact state, the shaded PNG of the idle state,
/// then the SVG through SvgImageSource. Direct2D's SVG renderer has no filters or SMIL, so an SVG draws flat; the
/// shaded idle PNG plus a code-driven scanning motion reads closer to the prototype. Files have a 32-unit margin
/// on every side, so the art box is 1.2 × the design size (260 → 312, 140 → 168).
/// </summary>
public sealed partial class ArtView : UserControl
{
    private static readonly string ArtDir = Path.Combine(AppContext.BaseDirectory, "assets", "art");
    private readonly Image _image = new() { Stretch = Stretch.Uniform };
    private readonly Grid _host = new();
    private string _current = "";
    private string _state = "idle";
    private int _loadId;

    public ArtView(double size = 312)
    {
        _host.Children.Add(_image);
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

    public static string? Resolve(string key, string? state, bool holiday)
    {
        var h = holiday ? "-holiday" : "";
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
                var bmp = new BitmapImage { DecodePixelWidth = 512 };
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
