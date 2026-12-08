using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Foundation;

namespace Spruce.App.Controls;

/// <summary>
/// One line of text that, when it is a path and too long, is shortened in the middle so the start of the path and
/// the file or folder name stay visible ("C:\Users\Alex\…\Temp\NV_Cache"). Other text ends in an ellipsis as usual.
/// </summary>
public sealed partial class MiddleTrimText : Panel
{
    private const string Ellipsis = "…";
    private readonly TextBlock _shown = new() { TextTrimming = TextTrimming.CharacterEllipsis, TextWrapping = TextWrapping.NoWrap };
    private readonly TextBlock _probe = new() { TextWrapping = TextWrapping.NoWrap };
    private string _text = "";
    private double _fittedWidth = -1;

    public MiddleTrimText(double size, double opacity, bool semibold = false)
    {
        foreach (var t in new[] { _shown, _probe })
        {
            t.FontSize = size;
            t.FontFamily = Infrastructure.Ui.Body;
            t.FontWeight = semibold ? FontWeights.SemiBold : FontWeights.Normal;
        }
        _shown.Foreground = Infrastructure.Ui.White(Infrastructure.Ui.TextOpacity(size, opacity));
        Children.Add(_shown);
    }

    public string Text
    {
        get => _text;
        set
        {
            if (_text == value) return;
            _text = value ?? "";
            _shown.Text = _text;
            _fittedWidth = -1;
            ToolTipService.SetToolTip(this, _text.Length > 0 ? _text : null);
            InvalidateMeasure();
        }
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        double width = availableSize.Width;
        if (!double.IsInfinity(width) && Math.Abs(width - _fittedWidth) > 0.5)
        {
            _fittedWidth = width;
            _shown.Text = Fit(width);
        }
        _shown.Measure(availableSize);
        return _shown.DesiredSize;
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        _shown.Arrange(new Rect(0, 0, finalSize.Width, finalSize.Height));
        return finalSize;
    }

    private double WidthOf(string s)
    {
        _probe.Text = s;
        _probe.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        return _probe.DesiredSize.Width;
    }

    private string Fit(double width)
    {
        var s = _text;
        if (s.Length < 8 || (s.IndexOf('\\') < 0 && s.IndexOf('/') < 0) || WidthOf(s) <= width) return s;
        // Keep the last path segment whole when possible, the rest from the start.
        int lastSep = Math.Max(s.TrimEnd('\\', '/').LastIndexOf('\\'), s.TrimEnd('\\', '/').LastIndexOf('/'));
        int tailMin = lastSep >= 0 ? s.Length - lastSep : Math.Min(s.Length, 12);
        int lo = 1, hi = s.Length - 1, best = 0;
        while (lo <= hi)
        {
            int n = (lo + hi) / 2;
            if (WidthOf(Cut(s, n, tailMin)) <= width) { best = n; lo = n + 1; }
            else hi = n - 1;
        }
        // Even the name alone does not fit: show its end ("…\verylongname.mp4" → end trimmed by the TextBlock).
        return best > 0 ? Cut(s, best, tailMin) : Ellipsis + s[^Math.Min(s.Length, tailMin)..];
    }

    /// <summary>n characters kept: the tail (at least the name, up to 60% of n), the rest from the start.</summary>
    private static string Cut(string s, int n, int tailMin)
    {
        int tail = Math.Min(n, Math.Max(tailMin, (int)(n * 0.6)));
        int head = Math.Max(0, n - tail);
        return s[..head] + Ellipsis + s[^tail..];
    }
}
