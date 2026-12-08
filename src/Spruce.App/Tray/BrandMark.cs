using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Spruce.App.Infrastructure;
using Spruce.Presentation.ViewModels;

namespace Spruce.App.Tray;

/// <summary>
/// The Clean My Windows mark (assets/art/brand/mark.png, rendered by tools/render-art.sh --brand): the magenta-to-violet
/// tile with the clean-window glyph, wearing a Santa hat in the holiday season (mark-holiday.png). Used by the tray
/// flyout header and Settings › About; the .ico files carry the same mark for the taskbar and the tray.
/// </summary>
public sealed partial class BrandMark : UserControl
{
    private static readonly string Dir = Path.Combine(AppContext.BaseDirectory, "assets", "art", "brand");
    private readonly Image _image = new() { Stretch = Stretch.Uniform };
    private readonly double _size;
    private readonly ShellViewModel? _shell;
    private Binder? _binder;
    private bool? _holiday;

    /// <param name="shell">Puts the Santa hat on in the holiday season (none: the plain mark).</param>
    public BrandMark(double size, ShellViewModel? shell)
    {
        _size = size;
        _shell = shell;
        Width = size;
        Height = size;
        IsTabStop = false;
        Content = _image;
        AutomationProperties.SetAccessibilityView(this, Microsoft.UI.Xaml.Automation.Peers.AccessibilityView.Raw);
        Loaded += (_, _) =>
        {
            _binder?.Dispose();
            _binder = new Binder();
            if (_shell is { } shell) _binder.On(shell, nameof(ShellViewModel.ShowSantaHat), () => Show(shell.ShowSantaHat));
            else Show(false);
        };
        Unloaded += (_, _) =>
        {
            _binder?.Dispose();
            _binder = null;
        };
    }

    private async void Show(bool holiday)
    {
        if (_holiday == holiday && _image.Source is not null) return;
        _holiday = holiday;
        var file = Path.Combine(Dir, holiday ? "mark-holiday.png" : "mark.png");
        if (!File.Exists(file)) file = Path.Combine(Dir, "mark.png");
        if (!File.Exists(file)) return;
        try
        {
            using var fs = File.OpenRead(file);
            var scale = XamlRoot?.RasterizationScale ?? 1.5;
            var bmp = new BitmapImage { DecodePixelWidth = (int)Math.Clamp(Math.Ceiling(_size * scale), 16, 512) };
            await bmp.SetSourceAsync(fs.AsRandomAccessStream());
            if (_holiday == holiday) _image.Source = bmp;
        }
        catch (Exception)
        {
            // a missing or unreadable mark leaves the space empty; nothing else depends on it
        }
    }
}
