using Path = Microsoft.UI.Xaml.Shapes.Path;
using System.Globalization;
using System.Text.RegularExpressions;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Microsoft.UI.Xaml.Shapes;
using Spruce.App.Infrastructure;
using Spruce.App.Shell;
using Windows.Foundation;

namespace Spruce.App.Controls;

/// <summary>Small donut dial for result cards (DESIGN.md §1.6): track, white arc, value in the middle.</summary>
public sealed partial class RingDial : UserControl
{
    private readonly Path _arc = new() { Stroke = Ui.White(0.95), StrokeThickness = 3.5, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round };
    private readonly TextBlock _text = new() { FontSize = 13, FontWeight = FontWeights.SemiBold, Foreground = Ui.White(1), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
    private readonly double _size;

    public RingDial(double size = 46)
    {
        _size = size;
        _text.FontSize = size >= 44 ? 13 : 11;
        var g = new Grid { Width = size, Height = size };
        g.Children.Add(new Ellipse { Width = size, Height = size, Stroke = Ui.White(0.25), StrokeThickness = 3.5 });
        var c = new Canvas { Width = size, Height = size };
        c.Children.Add(_arc);
        g.Children.Add(c);
        g.Children.Add(_text);
        Content = g;
    }

    public void Set(double fraction, string? text = null)
    {
        var r = _size / 2 - 1.75;
        _arc.Data = ScanButton.ArcGeometry(_size / 2, _size / 2, r, fraction);
        _text.Text = text ?? Math.Round(Math.Clamp(fraction, 0, 1) * 100).ToString("0", CultureInfo.InvariantCulture) + "%";
    }
}

/// <summary>
/// Round check box, CleanMyMac style: ring when off, filled white with a dark tick when on, a dash when mixed. Built
/// on <see cref="CheckToggle"/> (a three-state ToggleButton), so Narrator reads "check box, checked / not checked /
/// partially checked" and Space toggles it.
/// </summary>
public sealed partial class RoundCheck : UserControl
{
    private readonly CheckToggle _button = new();
    private readonly Ellipse _ring = new() { Width = 22, Height = 22, StrokeThickness = 1.6 };
    private readonly Path _mark = new() { StrokeThickness = 2.4, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round, Width = 22, Height = 22 };
    private bool? _state = false;

    /// <param name="ui">Plays the check box click (the view-models don't play one for check boxes).</param>
    public RoundCheck(IShellUi ui, string? name = null)
    {
        var g = new Grid { Width = 22, Height = 22 };
        g.Children.Add(_ring);
        var c = new Canvas { Width = 22, Height = 22 };
        c.Children.Add(_mark);
        g.Children.Add(c);
        _button.Content = g;
        _button.Padding = new Thickness(5);
        _button.CornerRadius = new CornerRadius(16);
        _button.BorderThickness = new Thickness(0);
        _button.MinWidth = 0;
        _button.MinHeight = 0;
        _button.IsChecked = false;
        Ui.StyleToggle(_button, Ui.Transparent, Ui.White(0.08), Ui.White(0.04), Ui.White(1), Ui.Transparent);
        _button.ToggleRequested += (_, _) =>
        {
            ui.PlaySound(Spruce.Presentation.Models.SoundEvent.Select);
            Click?.Invoke(this, EventArgs.Empty);
        };
        if (name is not null) AutomationProperties.SetName(_button, name);
        Content = _button;
        VerticalAlignment = VerticalAlignment.Center;
        Apply();
    }

    /// <summary>Raised on click, Space or Narrator's Toggle. The owner decides the new state (tri-state rules live in
    /// the view-models).</summary>
    public event EventHandler? Click;

    /// <summary>The toggle itself (list rows hand Space to it and keep it out of the Tab order).</summary>
    public CheckToggle Toggle => _button;

    public bool? State
    {
        get => _state;
        set { if (_state == value) return; _state = value; Apply(); }
    }

    public void SetName(string name) => AutomationProperties.SetName(_button, name);

    private void Apply()
    {
        _button.IsEnabled = IsEnabled;
        _button.IsChecked = _state;
        bool hc = HighContrast.IsOn;
        if (_state == false)
        {
            _ring.Fill = Ui.Transparent;
            _ring.Stroke = hc ? (IsEnabled ? HighContrast.ButtonText : HighContrast.GrayText) : Ui.White(IsEnabled ? 0.7 : 0.3);
            _mark.Data = null;
        }
        else
        {
            _ring.Fill = hc ? (IsEnabled ? HighContrast.Highlight : HighContrast.GrayText) : Ui.White(IsEnabled ? 0.96 : 0.45);
            _ring.Stroke = hc ? _ring.Fill : Ui.White(0.96);
            _mark.Stroke = hc ? HighContrast.HighlightText : Ui.Brush("#1D1A2C");
            _mark.Data = Icons.Parse(_state == true ? "M6.5 11.5l3 3 6-6.5" : "M7 11h8");
        }
    }

    public void SetEnabled(bool enabled)
    {
        IsEnabled = enabled;
        Apply();
    }
}

/// <summary>
/// Segmented control (module tabs, sort, holiday mode): a pill row, the picked one on a white 18% pill. Narrator reads
/// it as a tab list ("Recommended, tab item, 1 of 3, selected"); it is one Tab stop, the arrows move between segments
/// and Space or Enter picks one.
/// </summary>
public sealed partial class Segmented : UserControl
{
    private readonly StackPanel _row = new() { Orientation = Orientation.Horizontal, Spacing = 2 };
    private readonly List<(string Key, SelectItemButton Button)> _items = [];
    private string _selected = "";

    public Segmented()
    {
        Content = new Border
        {
            Background = HighContrast.IsOn ? HighContrast.Window : Ui.Black(0.16),
            BorderBrush = HighContrast.IsOn ? HighContrast.WindowText : Ui.White(0.12),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(12),
            Padding = new Thickness(3),
            Child = _row,
        };
        HorizontalAlignment = HorizontalAlignment.Left;
        Roving.Attach(_row, Buttons, vertical: false);
    }

    private List<SelectItemButton> Buttons() => _items.ConvertAll(i => i.Button);

    protected override AutomationPeer OnCreateAutomationPeer() => new SelectGroupPeer(this, AutomationControlType.Tab, Buttons);

    public event EventHandler<string>? SelectionChanged;

    public void SetItems(IEnumerable<(string Key, string Label)> items)
    {
        _row.Children.Clear();
        _items.Clear();
        foreach (var (key, label) in items)
        {
            var b = new SelectItemButton(AutomationControlType.TabItem)
            {
                Content = new TextBlock { Text = label, FontSize = 13.5, FontWeight = FontWeights.SemiBold },
                Padding = new Thickness(14, 6, 14, 7),
                CornerRadius = new CornerRadius(9),
                BorderThickness = new Thickness(0),
                MinHeight = 0,
                Group = this,
            };
            AutomationProperties.SetName(b, label);
            var k = key;
            void Pick()
            {
                if (k == _selected) return;
                Select(k);
                SelectionChanged?.Invoke(this, k);
            }
            b.Click += (_, _) => Pick();
            b.SelectAction = Pick;
            _items.Add((key, b));
            _row.Children.Add(b);
        }
        for (int i = 0; i < _items.Count; i++)
        {
            AutomationProperties.SetPositionInSet(_items[i].Button, i + 1);
            AutomationProperties.SetSizeOfSet(_items[i].Button, _items.Count);
        }
        Select(_selected);
    }

    public string Selected => _selected;

    public void Select(string key)
    {
        _selected = key;
        bool hc = HighContrast.IsOn;
        foreach (var (k, b) in _items)
        {
            var on = k == key;
            Ui.Style(b, on ? Ui.White(0.2) : Ui.Transparent, on ? Ui.White(0.24) : Ui.White(0.08), Ui.White(0.14), Ui.White(on ? 1 : 0.78), Ui.Transparent);
            if (hc && on)
            {
                // The picked segment in the system's selection colours (the white pill drops out in high contrast).
                foreach (var state in new[] { "", "PointerOver", "Pressed" })
                {
                    b.Resources["ButtonBackground" + state] = HighContrast.Highlight;
                    b.Resources["ButtonForeground" + state] = HighContrast.HighlightText;
                }
                b.Background = HighContrast.Highlight;
                b.Foreground = HighContrast.HighlightText;
            }
            b.IsSelected = on;
        }
        // Only the picked segment is a Tab stop (unless focus is moving through the row right now).
        if (!_items.Exists(i => i.Button.FocusState != FocusState.Unfocused)) Roving.Reset(Buttons());
    }
}

/// <summary>The "done" mark: a circle and a check that draw themselves (stroke 500 ms, DESIGN.md §5).</summary>
public sealed partial class CheckDraw : UserControl
{
    private const double Size = 120;
    private readonly Ellipse _circle = new() { Width = Size, Height = Size, Stroke = Ui.White(0.95), StrokeThickness = 3.5, Fill = Ui.White(0.12) };
    private readonly Path _check = new() { Stroke = Ui.White(1), StrokeThickness = 7, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round };
    private const double CheckLength = 80; // px length of the tick path below

    public CheckDraw()
    {
        _check.Data = Icons.Parse("M34 62 L52 80 L88 42");
        _check.StrokeDashArray = [CheckLength / 7, 100];
        var g = new Grid { Width = Size, Height = Size };
        g.Children.Add(_circle);
        var c = new Canvas { Width = Size, Height = Size };
        c.Children.Add(_check);
        g.Children.Add(c);
        Content = g;
    }

    public void Play()
    {
        if (Motion.Reduced)
        {
            _check.StrokeDashOffset = 0;
            Motion.Fade(this, 0, 1, 200);
            return;
        }
        Motion.Fade(_circle, 0, 1, 260);
        var anim = new DoubleAnimation
        {
            From = CheckLength / 7,
            To = 0,
            Duration = new Duration(TimeSpan.FromMilliseconds(500)),
            BeginTime = TimeSpan.FromMilliseconds(120),
            EnableDependentAnimation = true,
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
        };
        _check.StrokeDashOffset = CheckLength / 7;
        Storyboard.SetTarget(anim, _check);
        Storyboard.SetTargetProperty(anim, "StrokeDashOffset");
        var sb = new Storyboard();
        sb.Children.Add(anim);
        sb.Begin();
    }
}

/// <summary>Counts a TextBlock up from 0 to the number in a text like "16.75 GB" or "1,204" (900 ms, ease-out).</summary>
public static partial class CountUp
{
    [GeneratedRegex(@"^(?<num>\d[\d,]*(?:\.\d+)?)(?<rest>.*)$")]
    private static partial Regex NumberPrefix();

    public static void Run(TextBlock target, string finalText, int ms = 900)
    {
        var m = NumberPrefix().Match(finalText);
        if (Motion.Reduced || !m.Success)
        {
            target.Text = finalText;
            return;
        }
        var numText = m.Groups["num"].Value;
        var rest = m.Groups["rest"].Value;
        var decimals = numText.Contains('.') ? numText.Length - numText.IndexOf('.') - 1 : 0;
        var grouped = numText.Contains(',');
        if (!double.TryParse(numText.Replace(",", ""), NumberStyles.Float, CultureInfo.InvariantCulture, out var to))
        {
            target.Text = finalText;
            return;
        }
        var q = Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread();
        var timer = q.CreateTimer();
        timer.Interval = TimeSpan.FromMilliseconds(16);
        var start = Environment.TickCount64;
        string Fmt(double v) => v.ToString((grouped ? "#,0" : "0") + (decimals > 0 ? "." + new string('0', decimals) : ""), CultureInfo.InvariantCulture) + rest;
        target.Text = Fmt(0);
        timer.Tick += (t, _) =>
        {
            var p = Math.Min(1, (Environment.TickCount64 - start) / (double)ms);
            var eased = 1 - Math.Pow(1 - p, 3);
            target.Text = p >= 1 ? finalText : Fmt(to * eased);
            if (p >= 1) t.Stop();
        };
        timer.Start();
    }
}

/// <summary>A small toast at the bottom of the content area (VM Message texts, demo banner).</summary>
public sealed partial class ToastHost : UserControl
{
    private readonly Border _card;
    private readonly TextBlock _text = new() { FontSize = 13.5, Foreground = Ui.White(1), TextWrapping = TextWrapping.WrapWholeWords, MaxWidth = 520, VerticalAlignment = VerticalAlignment.Center };
    private readonly Border _dot = new() { Width = 8, Height = 8, CornerRadius = new CornerRadius(4), VerticalAlignment = VerticalAlignment.Center };
    private int _generation;

    public ToastHost()
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
        row.Children.Add(_dot);
        row.Children.Add(_text);
        _card = new Border
        {
            Child = row,
            Background = HighContrast.IsOn ? HighContrast.Window : Ui.Brush("#1C1B22", 0.92),
            BorderBrush = HighContrast.IsOn ? HighContrast.WindowText : Ui.White(0.14),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(14),
            Padding = new Thickness(16, 11, 18, 12),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Bottom,
            Margin = new Thickness(0, 0, 0, 22),
        };
        Content = _card;
        Visibility = Visibility.Collapsed;
        IsHitTestVisible = false;
        AutomationProperties.SetLiveSetting(_text, Microsoft.UI.Xaml.Automation.Peers.AutomationLiveSetting.Polite);
    }

    public void Show(string? text, string kind = "info", int ms = 4600)
    {
        if (string.IsNullOrWhiteSpace(text)) return;
        var gen = ++_generation;
        _text.Text = text;
        _dot.Background = kind switch { "ok" => Ui.Safe, "warn" => Ui.Warn, "error" => Ui.Danger, _ => Ui.White(0.8) };
        Visibility = Visibility.Visible;
        // The live region alone is unreliable for text that changes while hidden: say it as well.
        Announce.Say(_text, text, important: kind is "warn" or "error");
        Motion.SlideIn(_card, 16, 320);
        Motion.After(ms, () =>
        {
            if (gen != _generation) return;
            Motion.Fade(_card, 1, 0, 220);
            Motion.After(240, () => { if (gen == _generation) Visibility = Visibility.Collapsed; });
        });
    }
}

/// <summary>
/// The error bar (POLISH_PLAN 1.9): a failure in a plain sentence that stays until the user closes it, at the top of
/// the content area. Dark glass like the toast, a small red tile with the warning glyph, the text, a close button.
/// A new error replaces the text (and briefly slides in again); nothing else times it out.
/// </summary>
public sealed partial class ErrorBar : UserControl
{
    private readonly Border _card;
    private readonly TextBlock _text = new() { FontSize = 13.5, Foreground = Ui.White(1), TextWrapping = TextWrapping.WrapWholeWords, VerticalAlignment = VerticalAlignment.Center };

    public ErrorBar()
    {
        var tile = new Border
        {
            Width = 26,
            Height = 26,
            CornerRadius = new CornerRadius(8),
            Background = Ui.Brush("#E5484D", 0.85),
            VerticalAlignment = VerticalAlignment.Top,
            Child = Icons.Create("warn", 15, Ui.White(1), 1.8),
        };
        if (tile.Child is FrameworkElement glyph)
        {
            glyph.HorizontalAlignment = HorizontalAlignment.Center;
            glyph.VerticalAlignment = VerticalAlignment.Center;
        }
        var close = Ui.IconButton("x", Spruce.App.Infrastructure.Loc.T("Dismiss"), size: 28, iconSize: 14);
        close.VerticalAlignment = VerticalAlignment.Top;
        close.Click += (_, _) => Dismiss();
        var row = Ui.Columns(Ui.Auto, Ui.Star(), Ui.Auto);
        row.ColumnSpacing = 12;
        row.Children.Add(tile.At(0, 0));
        _text.Margin = new Thickness(0, 3, 0, 0);
        row.Children.Add(_text.At(0, 1));
        row.Children.Add(close.At(0, 2));
        _card = new Border
        {
            Child = row,
            Background = HighContrast.IsOn ? HighContrast.Window : Ui.Brush("#1C1B22", 0.94),
            BorderBrush = HighContrast.IsOn ? HighContrast.WindowText : Ui.White(0.14),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(14),
            Padding = new Thickness(12, 10, 8, 10),
            MaxWidth = 600,
        };
        Content = _card;
        Visibility = Visibility.Collapsed;
        AutomationProperties.SetLiveSetting(_text, Microsoft.UI.Xaml.Automation.Peers.AutomationLiveSetting.Assertive);
        KeyDown += (_, e) =>
        {
            if (e.Key == global::Windows.System.VirtualKey.Escape && IsOpen) { Dismiss(); e.Handled = true; }
        };
    }

    public bool IsOpen => Visibility == Visibility.Visible;

    public string Text => _text.Text;

    public void Show(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return;
        _text.Text = text;
        AutomationProperties.SetName(this, text);
        Visibility = Visibility.Visible;
        Announce.Say(_text, text, important: true);
        Motion.SlideIn(_card, -10, 260);
    }

    public void Dismiss()
    {
        if (!IsOpen) return;
        Motion.Fade(_card, 1, 0, 180);
        var text = _text.Text;
        Motion.After(200, () => { if (_text.Text == text) Visibility = Visibility.Collapsed; Motion.StopOpacity(_card); });
    }
}
