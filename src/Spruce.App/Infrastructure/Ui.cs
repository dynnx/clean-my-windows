using System.Globalization;
using System.Windows.Input;
using Microsoft.UI;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using Spruce.Presentation.Infrastructure;
using Windows.Foundation;
using Windows.UI;

namespace Spruce.App.Infrastructure;

public enum PillKind { Primary, Secondary, Ghost, Danger, White }

/// <summary>Small builders for the code-built views: colours, text, pills, cards (DESIGN.md §2).</summary>
public static class Ui
{
    public static readonly FontFamily Display = new("Segoe UI Variable Display, Segoe UI");
    public static readonly FontFamily Body = new("Segoe UI Variable Text, Segoe UI");

    // ---------- colour ----------

    public static Color Hex(string hex, double opacity = 1)
    {
        var h = hex.TrimStart('#');
        byte r = byte.Parse(h.AsSpan(0, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        byte g = byte.Parse(h.AsSpan(2, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        byte b = byte.Parse(h.AsSpan(4, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        return Color.FromArgb((byte)Math.Round(Math.Clamp(opacity, 0, 1) * 255), r, g, b);
    }

    public static Color WithAlpha(Color c, double opacity) => Color.FromArgb((byte)Math.Round(Math.Clamp(opacity, 0, 1) * 255), c.R, c.G, c.B);

    public static Color Mix(Color a, Color b, double t) => Color.FromArgb(
        (byte)(a.A + (b.A - a.A) * t), (byte)(a.R + (b.R - a.R) * t), (byte)(a.G + (b.G - a.G) * t), (byte)(a.B + (b.B - a.B) * t));

    public static SolidColorBrush Brush(string hex, double opacity = 1) => new(Hex(hex, opacity));
    public static SolidColorBrush Brush(Color c) => new(c);
    /// <summary>White at <paramref name="opacity"/>. In high contrast: text-strength white (0.5 and up) becomes the
    /// system's window text colour and the faint washes, rims and hovers (below 0.5) drop out.</summary>
    public static SolidColorBrush White(double opacity) => HighContrast.IsOn
        ? opacity >= 0.5 ? HighContrast.WindowText : new SolidColorBrush(Colors.Transparent)
        : new(WithAlpha(Colors.White, opacity));

    /// <summary>Black at <paramref name="opacity"/> (shades); nothing in high contrast.</summary>
    public static SolidColorBrush Black(double opacity) => HighContrast.IsOn ? new SolidColorBrush(Colors.Transparent) : new(WithAlpha(Colors.Black, opacity));
    public static readonly SolidColorBrush Transparent = new(Colors.Transparent);

    /// <summary>Status colours (warn / expert / safe), tuned to read on every module gradient.</summary>
    public static SolidColorBrush Warn => Brush("#FFD166");
    public static SolidColorBrush Danger => Brush("#FF6B7A");
    public static SolidColorBrush Safe => Brush("#7CF0B0");

    // ---------- text ----------

    /// <summary>The faintest white small text may use (POLISH_PLAN Phase 2): under 14 px, at least 0.72.</summary>
    public const double SmallTextMinOpacity = 0.72;

    /// <summary><paramref name="opacity"/> raised to <see cref="SmallTextMinOpacity"/> for text under 14 px.</summary>
    public static double TextOpacity(double size, double opacity) => size < 14 ? Math.Max(opacity, SmallTextMinOpacity) : opacity;

    public static TextBlock Text(string text, double size = 13, double opacity = 1, bool semibold = false, bool display = false)
    {
        opacity = TextOpacity(size, opacity);
        return new TextBlock
        {
            Text = text,
            FontSize = size,
            FontFamily = display ? Display : Body,
            FontWeight = semibold ? FontWeights.SemiBold : FontWeights.Normal,
            Foreground = White(opacity),
            TextTrimming = TextTrimming.CharacterEllipsis,
        };
    }

    public static TextBlock Title(string text, double size = 34) => new()
    {
        Text = text,
        FontSize = size,
        FontFamily = Display,
        FontWeight = FontWeights.SemiBold,
        Foreground = White(1),
        TextAlignment = TextAlignment.Center,
        HorizontalAlignment = HorizontalAlignment.Center,
        TextWrapping = TextWrapping.WrapWholeWords,
        CharacterSpacing = -10,
    };

    public static TextBlock Sentence(string text, double size = 15, double opacity = 0.8) => new()
    {
        Text = text,
        FontSize = size,
        FontFamily = Body,
        Foreground = White(opacity),
        TextAlignment = TextAlignment.Center,
        HorizontalAlignment = HorizontalAlignment.Center,
        TextWrapping = TextWrapping.WrapWholeWords,
        MaxWidth = 560,
    };

    // ---------- buttons ----------

    /// <summary>A pill button (999 px corners). Uses lightweight styling so hover and press stay in our colours.</summary>
    public static Button Pill(string label, PillKind kind = PillKind.Secondary, ICommand? command = null, string? icon = null, object? parameter = null, double height = 36)
    {
        var (bg, hover, press, fg) = kind switch
        {
            PillKind.Primary => (White(0.24), White(0.32), White(0.18), White(1)),
            PillKind.Ghost => (Transparent, White(0.10), White(0.06), White(0.92)),
            PillKind.Danger => (Brush("#E5484D", 0.9), Brush("#F0565B"), Brush("#C93C41"), White(1)),
            PillKind.White => (White(0.96), White(1), White(0.85), Brush("#1E1B2E")),
            _ => (White(0.14), White(0.2), White(0.1), White(0.95)),
        };
        if (HighContrast.IsOn) fg = HighContrast.ButtonText;
        var content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, VerticalAlignment = VerticalAlignment.Center };
        if (icon is not null) content.Children.Add(Icons.Create(icon, 16, fg));
        content.Children.Add(new TextBlock { Text = label, FontSize = 14, FontWeight = FontWeights.SemiBold, Foreground = fg, VerticalAlignment = VerticalAlignment.Center });
        var b = new Button
        {
            Content = content,
            Height = height,
            Padding = new Thickness(18, 0, 18, 0),
            CornerRadius = new CornerRadius(height / 2),
            BorderThickness = new Thickness(kind == PillKind.Secondary || kind == PillKind.Primary ? 1 : 0),
            Command = command,
            CommandParameter = parameter,
        };
        Style(b, bg, hover, press, fg, kind == PillKind.Ghost ? Transparent : White(0.14));
        DimContentWhenDisabled(b, content);
        AutomationProperties.SetName(b, label);
        return b;
    }

    /// <summary>Changes a pill's label text (the last TextBlock in its content).</summary>
    public static void SetPillLabel(Button pill, string label)
    {
        if (pill.Content is StackPanel sp && sp.Children.Count > 0 && sp.Children[^1] is TextBlock tb) tb.Text = label;
        AutomationProperties.SetName(pill, label);
    }

    /// <summary>A square-ish icon button (sidebar sound/snow switches, close X).</summary>
    public static Button IconButton(string icon, string label, ICommand? command = null, double size = 32, double iconSize = 16)
    {
        var b = new Button
        {
            Content = Icons.Create(icon, iconSize, White(0.85)),
            Width = size,
            Height = size,
            Padding = new Thickness(0),
            CornerRadius = new CornerRadius(size / 2),
            BorderThickness = new Thickness(0),
            Command = command,
        };
        Style(b, Transparent, White(0.12), White(0.08), White(0.9), Transparent);
        DimContentWhenDisabled(b, (UIElement)b.Content);
        AutomationProperties.SetName(b, label);
        ToolTipService.SetToolTip(b, label);
        return b;
    }

    /// <summary>A transparent button around arbitrary content (rows, cards, links).</summary>
    public static Button Plain(UIElement content, ICommand? command = null, object? parameter = null, double radius = 12)
    {
        var b = new Button
        {
            Content = content,
            Padding = new Thickness(0),
            BorderThickness = new Thickness(0),
            CornerRadius = new CornerRadius(radius),
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            VerticalContentAlignment = VerticalAlignment.Stretch,
            Command = command,
            CommandParameter = parameter,
        };
        Style(b, Transparent, White(0.08), White(0.05), White(1), Transparent);
        return b;
    }

    /// <summary>Opacity of a disabled button's fill, text and rim relative to the enabled look (POLISH_PLAN 0.12).</summary>
    public const double DisabledAlpha = 0.4;

    public static void Style(Button b, Brush bg, Brush hover, Brush press, Brush fg, Brush border)
    {
        if (HighContrast.IsOn)
        {
            // System colours: a face with a rim, the highlight colour on hover and press.
            bg = HighContrast.ButtonFace;
            hover = bg;
            press = bg;
            fg = HighContrast.ButtonText;
            border = HighContrast.ButtonText;
        }
        var r = b.Resources;
        r["ButtonBackground"] = bg;
        r["ButtonBackgroundPointerOver"] = hover;
        r["ButtonBackgroundPressed"] = press;
        r["ButtonBackgroundDisabled"] = Faded(bg);
        r["ButtonForeground"] = fg;
        r["ButtonForegroundPointerOver"] = fg;
        r["ButtonForegroundPressed"] = fg;
        r["ButtonForegroundDisabled"] = Faded(fg);
        r["ButtonBorderBrush"] = border;
        r["ButtonBorderBrushPointerOver"] = HighContrast.IsOn ? HighContrast.Highlight : border;
        r["ButtonBorderBrushPressed"] = HighContrast.IsOn ? HighContrast.Highlight : border;
        r["ButtonBorderBrushDisabled"] = HighContrast.IsOn ? HighContrast.GrayText : Faded(border);
        if (HighContrast.IsOn) r["ButtonForegroundDisabled"] = HighContrast.GrayText;
        b.Background = bg;
        b.Foreground = fg;
        b.BorderBrush = border;
    }

    /// <summary>
    /// <see cref="Style(Button, Brush, Brush, Brush, Brush, Brush)"/> for a ToggleButton: the same five brushes in
    /// every state, checked and mixed included, because the content draws the state (round checks, the title bar's
    /// sound and snow glyphs).
    /// </summary>
    public static void StyleToggle(ToggleButton b, Brush bg, Brush hover, Brush press, Brush fg, Brush border)
    {
        if (HighContrast.IsOn)
        {
            bg = HighContrast.ButtonFace;
            hover = bg;
            press = bg;
            fg = HighContrast.ButtonText;
            border = HighContrast.ButtonText;
        }
        var r = b.Resources;
        foreach (var state in new[] { "", "Checked", "Indeterminate" })
        {
            r["ToggleButtonBackground" + state] = bg;
            r["ToggleButtonBackground" + state + "PointerOver"] = hover;
            r["ToggleButtonBackground" + state + "Pressed"] = press;
            r["ToggleButtonBackground" + state + "Disabled"] = Faded(bg);
            r["ToggleButtonForeground" + state] = fg;
            r["ToggleButtonForeground" + state + "PointerOver"] = fg;
            r["ToggleButtonForeground" + state + "Pressed"] = fg;
            r["ToggleButtonForeground" + state + "Disabled"] = HighContrast.IsOn ? HighContrast.GrayText : Faded(fg);
            r["ToggleButtonBorderBrush" + state] = border;
            r["ToggleButtonBorderBrush" + state + "PointerOver"] = HighContrast.IsOn ? HighContrast.Highlight : border;
            r["ToggleButtonBorderBrush" + state + "Pressed"] = HighContrast.IsOn ? HighContrast.Highlight : border;
            r["ToggleButtonBorderBrush" + state + "Disabled"] = HighContrast.IsOn ? HighContrast.GrayText : Faded(border);
        }
        b.Background = bg;
        b.Foreground = fg;
        b.BorderBrush = border;
    }

    /// <summary>The disabled version of a brush: the same colour at <see cref="DisabledAlpha"/> of its alpha.</summary>
    public static Brush Faded(Brush brush) => brush switch
    {
        SolidColorBrush s => new SolidColorBrush(WithAlpha(s.Color, s.Color.A / 255.0 * s.Opacity * DisabledAlpha)),
        _ => brush,
    };

    /// <summary>
    /// Pill and icon-button content draws in fixed colours (the label's Foreground, the glyph's stroke), which the
    /// disabled brushes can't reach, so the content itself fades to <see cref="DisabledAlpha"/> while the button is off.
    /// </summary>
    public static void DimContentWhenDisabled(Button b, UIElement content)
    {
        content.Opacity = b.IsEnabled ? 1 : DisabledAlpha;
        b.IsEnabledChanged += (_, _) => content.Opacity = b.IsEnabled ? 1 : DisabledAlpha;
    }

    // ---------- surfaces ----------

    /// <summary>Glass card: white 12% fill, 1 px white 14% rim, radius 18 (DESIGN.md §2).</summary>
    public static Border Card(UIElement? child = null, double radius = 18, double fill = 0.12, Thickness? padding = null) => new()
    {
        Child = child,
        Background = HighContrast.IsOn ? HighContrast.Window : White(fill),
        BorderBrush = HighContrast.IsOn ? HighContrast.WindowText : White(0.14),
        BorderThickness = new Thickness(1),
        CornerRadius = new CornerRadius(radius),
        Padding = padding ?? new Thickness(16),
    };

    /// <summary>High contrast: a tile or badge loses its gradient and wash and gets a window-text rim instead.</summary>
    private static Border Flat(Border b)
    {
        if (!HighContrast.IsOn) return b;
        b.Background = HighContrast.Window;
        b.BorderBrush = HighContrast.WindowText;
        b.BorderThickness = new Thickness(1);
        if (b.Child is TextBlock t) t.Foreground = HighContrast.WindowText;
        return b;
    }

    /// <summary>Small rounded label: Safe / Moderate / Expert / Recommended…</summary>
    public static Border Badge(string text, string kind = "info")
    {
        var (fill, fg) = kind switch
        {
            "safe" => (Brush("#2FBF71", 0.28), Brush("#B6F5CF")),
            "moderate" => (Brush("#F5A524", 0.28), Brush("#FFE2A8")),
            "expert" => (Brush("#E5484D", 0.38), Brush("#FFD0D3")),
            "warn" => (Brush("#F5A524", 0.28), Brush("#FFE2A8")),
            _ => (White(0.16), White(0.9)),
        };
        return Flat(new Border
        {
            Background = fill,
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(8, 2, 8, 3),
            VerticalAlignment = VerticalAlignment.Center,
            Child = new TextBlock { Text = text, FontSize = 11.5, FontWeight = FontWeights.SemiBold, Foreground = fg },
        });
    }

    /// <summary>
    /// A glossy colour tile (sidebar module icons, landing feature rows): the module gradient lifted toward white at
    /// the top, a soft gloss over the upper half, a faint white rim and a white line glyph.
    /// </summary>
    public static Border GlossTile(string icon, double size, ModulePalette palette, double glyph = 0, double radius = 0)
    {
        var top = Mix(Hex(palette.To), Colors.White, 0.22);
        var bottom = Mix(Hex(palette.From), Hex(palette.To), 0.35);
        var g = new Grid();
        g.Children.Add(new Border
        {
            Height = size * 0.52,
            VerticalAlignment = VerticalAlignment.Top,
            CornerRadius = new CornerRadius(radius > 0 ? radius : size * 0.28, radius > 0 ? radius : size * 0.28, size * 0.2, size * 0.2),
            Background = new LinearGradientBrush
            {
                StartPoint = new Point(0.5, 0),
                EndPoint = new Point(0.5, 1),
                GradientStops =
                {
                    new GradientStop { Color = WithAlpha(Colors.White, 0.34), Offset = 0 },
                    new GradientStop { Color = WithAlpha(Colors.White, 0), Offset = 1 },
                },
            },
        });
        var mark = Icons.Create(icon, glyph > 0 ? glyph : size * 0.56, White(1), size >= 32 ? 1.8 : 1.7);
        mark.HorizontalAlignment = HorizontalAlignment.Center;
        mark.VerticalAlignment = VerticalAlignment.Center;
        g.Children.Add(mark);
        return Flat(new Border
        {
            Width = size,
            Height = size,
            CornerRadius = new CornerRadius(radius > 0 ? radius : size * 0.28),
            Background = new LinearGradientBrush
            {
                StartPoint = new Point(0.2, 0),
                EndPoint = new Point(0.8, 1),
                GradientStops = { new GradientStop { Color = top, Offset = 0 }, new GradientStop { Color = bottom, Offset = 1 } },
            },
            BorderBrush = White(0.28),
            BorderThickness = new Thickness(1),
            Child = g,
        });
    }

    /// <summary>
    /// A landing feature tile (mockup .fl-fi): the module's lavender Tile1 → Tile2 top-to-bottom, a 1 px light line
    /// along the top edge and a faint dark one along the bottom, and a white line glyph (stroke 2).
    /// </summary>
    public static Border FeatureTile(string icon, double size, ModulePalette palette, double glyph, double radius)
    {
        var mark = Icons.Create(icon, glyph, White(1), 2);
        mark.HorizontalAlignment = HorizontalAlignment.Center;
        mark.VerticalAlignment = VerticalAlignment.Center;
        var g = new Grid();
        g.Children.Add(new Border { Height = 1, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(radius * 0.6, 0, radius * 0.6, 0), Background = White(0.35) });
        g.Children.Add(new Border { Height = 1, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(radius * 0.6, 0, radius * 0.6, 0), Background = new SolidColorBrush(WithAlpha(Colors.Black, 0.12)) });
        g.Children.Add(mark);
        return Flat(new Border
        {
            Width = size,
            Height = size,
            CornerRadius = new CornerRadius(radius),
            Background = new LinearGradientBrush
            {
                StartPoint = new Point(0.5, 0),
                EndPoint = new Point(0.5, 1),
                GradientStops = { new GradientStop { Color = Hex(palette.Tile1), Offset = 0 }, new GradientStop { Color = Hex(palette.Tile2), Offset = 1 } },
            },
            Child = g,
        });
    }

    /// <summary>A plain glass tile with a white line glyph (review categories and items, mockup .rv-cat .ci / .ri).</summary>
    public static Border IconTile(string icon, double size, double glyph, double fill = 0.16, double radius = 8)
    {
        var mark = Icons.Create(icon, glyph, White(0.95), 1.7);
        mark.HorizontalAlignment = HorizontalAlignment.Center;
        mark.VerticalAlignment = VerticalAlignment.Center;
        return Flat(new Border
        {
            Width = size,
            Height = size,
            CornerRadius = new CornerRadius(radius),
            Background = new LinearGradientBrush
            {
                StartPoint = new Point(0.3, 0),
                EndPoint = new Point(0.7, 1),
                GradientStops =
                {
                    new GradientStop { Color = WithAlpha(Colors.White, fill + 0.14), Offset = 0 },
                    new GradientStop { Color = WithAlpha(Colors.White, Math.Max(0.06, fill - 0.04)), Offset = 1 },
                },
            },
            BorderBrush = White(0.14),
            BorderThickness = new Thickness(1),
            Child = mark,
        });
    }

    /// <summary>A 32 px rounded tile with a line icon, or the first letter of <paramref name="name"/> when no icon fits.</summary>
    public static Border Tile(string? iconKey, string name, double size = 32, string? hueSeed = null)
    {
        var icon = Icons.ForKey(iconKey);
        var seed = hueSeed ?? name;
        var hue = StableHash(seed) % 360;
        var c1 = Hsl(hue, 0.62, 0.55);
        var c2 = Hsl((hue + 28) % 360, 0.66, 0.40);
        UIElement inner = icon is not null
            ? Icons.Create(icon, size * 0.56, White(0.95))
            : new TextBlock
            {
                Text = name.Length > 0 ? char.ToUpperInvariant(name.TrimStart()[0]).ToString() : "?",
                FontSize = size * 0.48,
                FontWeight = FontWeights.SemiBold,
                Foreground = White(1),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            };
        if (inner is FrameworkElement fe)
        {
            fe.HorizontalAlignment = HorizontalAlignment.Center;
            fe.VerticalAlignment = VerticalAlignment.Center;
        }
        return Flat(new Border
        {
            Width = size,
            Height = size,
            CornerRadius = new CornerRadius(size * 0.28),
            Background = icon is not null ? White(0.16) : Gradient(c1, c2),
            BorderBrush = White(0.16),
            BorderThickness = new Thickness(1),
            Child = inner,
        });
    }

    /// <summary>FNV-1a: the same tile colour for the same name on every run (string.GetHashCode is randomised).</summary>
    public static uint StableHash(string s)
    {
        uint h = 2166136261;
        foreach (var ch in s) { h ^= ch; h *= 16777619; }
        return h;
    }

    /// <summary>Two-stop gradient; in high contrast a flat brush in the window colour (no gradients there).</summary>
    public static Brush Gradient(Color from, Color to, bool diagonal = true)
    {
        if (HighContrast.IsOn) return HighContrast.Window;
        var g = new LinearGradientBrush
        {
            StartPoint = new global::Windows.Foundation.Point(0, 0),
            EndPoint = diagonal ? new global::Windows.Foundation.Point(1, 1) : new global::Windows.Foundation.Point(0, 1),
        };
        g.GradientStops.Add(new GradientStop { Color = from, Offset = 0 });
        g.GradientStops.Add(new GradientStop { Color = to, Offset = 1 });
        return g;
    }

    public static Color Hsl(double h, double s, double l)
    {
        double c = (1 - Math.Abs(2 * l - 1)) * s;
        double x = c * (1 - Math.Abs(h / 60 % 2 - 1));
        double m = l - c / 2;
        (double r, double g, double b) = h switch
        {
            < 60 => (c, x, 0d),
            < 120 => (x, c, 0d),
            < 180 => (0d, c, x),
            < 240 => (0d, x, c),
            < 300 => (x, 0d, c),
            _ => (c, 0d, x),
        };
        return Color.FromArgb(255, (byte)((r + m) * 255), (byte)((g + m) * 255), (byte)((b + m) * 255));
    }

    /// <summary>A thin progress bar (white on white 18%).</summary>
    public static ProgressBar Meter(double width = double.NaN)
    {
        var p = new ProgressBar { Minimum = 0, Maximum = 1, Height = 4, MinHeight = 4, CornerRadius = new CornerRadius(2), Foreground = White(0.95), Background = White(0.18) };
        if (!double.IsNaN(width)) p.Width = width;
        return p;
    }

    public static Grid Row(params (UIElement Element, GridLength Width)[] cells)
    {
        var g = new Grid { ColumnSpacing = 12 };
        for (int i = 0; i < cells.Length; i++)
        {
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = cells[i].Width });
            Grid.SetColumn((FrameworkElement)cells[i].Element, i);
            g.Children.Add(cells[i].Element);
        }
        return g;
    }

    public static GridLength Star(double v = 1) => new(v, GridUnitType.Star);
    public static GridLength Auto => GridLength.Auto;
    public static GridLength Px(double v) => new(v);

    public static T At<T>(this T element, int row, int column = 0, int rowSpan = 1, int columnSpan = 1) where T : FrameworkElement
    {
        Grid.SetRow(element, row);
        Grid.SetColumn(element, column);
        if (rowSpan > 1) Grid.SetRowSpan(element, rowSpan);
        if (columnSpan > 1) Grid.SetColumnSpan(element, columnSpan);
        return element;
    }

    public static Grid Rows(params GridLength[] heights)
    {
        var g = new Grid();
        foreach (var h in heights) g.RowDefinitions.Add(new RowDefinition { Height = h });
        return g;
    }

    public static Grid Columns(params GridLength[] widths)
    {
        var g = new Grid();
        foreach (var w in widths) g.ColumnDefinitions.Add(new ColumnDefinition { Width = w });
        return g;
    }

    public static Visibility Show(bool visible) => visible ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>A search box in the glass style.</summary>
    public static TextBox SearchBox(string placeholder, double width = 220)
    {
        var tb = new TextBox
        {
            PlaceholderText = placeholder,
            Width = width,
            Height = 34,
            CornerRadius = new CornerRadius(10),
            Background = White(0.12),
            BorderBrush = White(0.14),
            Foreground = White(1),
            VerticalContentAlignment = VerticalAlignment.Center,
        };
        AutomationProperties.SetName(tb, placeholder);
        if (HighContrast.IsOn)
        {
            // The system's own text box colours.
            tb.ClearValue(Control.BackgroundProperty);
            tb.ClearValue(Control.BorderBrushProperty);
            tb.ClearValue(Control.ForegroundProperty);
            return tb;
        }
        tb.Resources["TextControlBackground"] = White(0.12);
        tb.Resources["TextControlBackgroundPointerOver"] = White(0.16);
        tb.Resources["TextControlBackgroundFocused"] = Black(0.25);
        tb.Resources["TextControlBorderBrush"] = White(0.14);
        tb.Resources["TextControlBorderBrushPointerOver"] = White(0.22);
        tb.Resources["TextControlBorderBrushFocused"] = White(0.4);
        tb.Resources["TextControlForeground"] = White(1);
        tb.Resources["TextControlForegroundFocused"] = White(1);
        tb.Resources["TextControlPlaceholderForeground"] = White(0.6);
        tb.Resources["TextControlPlaceholderForegroundFocused"] = White(0.5);
        AutomationProperties.SetName(tb, placeholder);
        return tb;
    }

    /// <summary>Two-way: TextBox → setter on every change; view-model → box via the returned updater.</summary>
    public static Action<string> TwoWay(TextBox box, Action<string> set)
    {
        bool sync = false;
        box.TextChanged += (_, _) => { if (!sync) set(box.Text); };
        return value =>
        {
            if (box.Text == value) return;
            sync = true;
            box.Text = value;
            sync = false;
        };
    }

    /// <summary>Two-way: ToggleSwitch ↔ a bool property. Returns the view-model → switch updater.</summary>
    public static Action<bool> TwoWay(ToggleSwitch sw, Action<bool> set)
    {
        bool sync = false;
        sw.Toggled += (_, _) => { if (!sync) set(sw.IsOn); };
        return value =>
        {
            if (sw.IsOn == value) return;
            sync = true;
            sw.IsOn = value;
            sync = false;
        };
    }

    public static ToggleSwitch Switch(string? name = null)
    {
        var s = new ToggleSwitch { OnContent = "", OffContent = "", MinWidth = 0, VerticalAlignment = VerticalAlignment.Center };
        if (name is not null) AutomationProperties.SetName(s, name);
        return s;
    }

    public static ScrollViewer Scroll(UIElement content, double padding = 0) => new()
    {
        Content = content,
        Padding = new Thickness(padding),
        HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
    };
}
