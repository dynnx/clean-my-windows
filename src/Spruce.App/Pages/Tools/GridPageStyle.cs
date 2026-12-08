using System.Numerics;
using Microsoft.UI.Composition;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Microsoft.UI.Xaml.Shapes;
using Path = Microsoft.UI.Xaml.Shapes.Path;
using Spruce.App.Infrastructure;
using Windows.Foundation;
using Windows.UI;

namespace Spruce.App.Pages;

/// <summary>
/// What the two grid pages (My Tools and App Installer) share, to the numbers of the owner's brief 2:
/// header: bold white title 32 px, its sentence under it, a rounded "Search..." box top right (white 7 % fill, 1 px
/// white 12 % rim in every state); cards: radius 16, white 4.5 % fill, 1 px white 9 % rim, a subtle highlight along the
/// inside top edge; card anatomy: a 36 px 3D badge (rounded hexagon or shield, light-to-deep gradient of the tool colour,
/// glossy top, white line glyph, soft drop shadow in the badge colour), an optional magenta "New" pill above it, a bold
/// white 15 px title, 2–3 lines of description at 13 px / 65 % white, the drive pill bottom left where the tool acts on a
/// drive, and a pure white rounded-rectangle button bottom right (radius 8, padding 6 × 18, #1A1625 semibold text).
/// Both pages build these pieces here so they cannot drift apart.
/// </summary>
internal static class GridPageStyle
{
    public const double HeaderSize = 32, SentenceSize = 14, SentenceOpacity = 0.78;
    public const double BadgeSize = 36;
    public const double CardTitleSize = 15, CardDescriptionSize = 13, CardDescriptionOpacity = 0.65, CardDescriptionLineHeight = 18;
    public const double CardRadius = 16, CardFill = 0.045, CardHover = 0.07, CardRim = 0.09;
    public const double SearchFill = 0.07, SearchRim = 0.12;

    /// <summary>The "New" pill's magenta.</summary>
    public const string Magenta = "#E0198F";
    /// <summary>The white button's text colour.</summary>
    public const string ButtonInk = "#1A1625";

    // ---------------- header ----------------

    /// <summary>The page title ("My Tools", "App Installer"): bold white 32 px.</summary>
    public static TextBlock HeaderTitle(string text) => new()
    {
        Text = text,
        FontSize = HeaderSize,
        FontWeight = FontWeights.Bold,
        FontFamily = Ui.Display,
        Foreground = Ui.White(1),
        CharacterSpacing = -10,
        TextWrapping = TextWrapping.WrapWholeWords,
    };

    /// <summary>The sentence under the title.</summary>
    public static TextBlock HeaderSentence(string text)
    {
        var t = Ui.Text(text, SentenceSize, SentenceOpacity);
        t.TextWrapping = TextWrapping.WrapWholeWords;
        t.TextTrimming = TextTrimming.None;
        return t;
    }

    /// <summary>The rounded search box top right: white 7 % fill and a 1 px white 12 % rim at rest, on hover and with
    /// focus (lightweight styling keys, so the system's focus underline and darker focused fill never show).</summary>
    public static TextBox SearchBox(string placeholder, double width = 240)
    {
        var tb = new TextBox
        {
            PlaceholderText = placeholder,
            Width = width,
            Height = 34,
            CornerRadius = new CornerRadius(17),
            Padding = new Thickness(14, 6, 12, 6),
            BorderThickness = new Thickness(1),
            VerticalAlignment = VerticalAlignment.Top,
            VerticalContentAlignment = VerticalAlignment.Center,
        };
        AutomationProperties.SetName(tb, placeholder);
        if (HighContrast.IsOn) return tb; // the system's own text box colours
        var fill = Ui.White(SearchFill);
        var rim = Ui.White(SearchRim);
        var r = tb.Resources;
        foreach (var state in new[] { "", "PointerOver", "Focused", "Disabled" })
        {
            r["TextControlBackground" + state] = fill;
            r["TextControlBorderBrush" + state] = rim;
        }
        r["TextControlForeground"] = Ui.White(1);
        r["TextControlForegroundPointerOver"] = Ui.White(1);
        r["TextControlForegroundFocused"] = Ui.White(1);
        r["TextControlForegroundDisabled"] = Ui.White(0.5);
        r["TextControlPlaceholderForeground"] = Ui.White(0.6);
        r["TextControlPlaceholderForegroundPointerOver"] = Ui.White(0.6);
        r["TextControlPlaceholderForegroundFocused"] = Ui.White(0.5);
        r["TextControlPlaceholderForegroundDisabled"] = Ui.White(0.4);
        r["TextControlButtonForeground"] = Ui.White(0.8);
        r["TextControlButtonForegroundPointerOver"] = Ui.White(1);
        r["TextControlButtonForegroundPressed"] = Ui.White(1);
        // WinUI 3 draws the focused rim as a gradient "elevation" border with a 2 px accent underline: the same rim.
        r["TextControlElevationBorderBrush"] = rim;
        r["TextControlElevationBorderFocusedBrush"] = rim;
        r["TextControlBorderThemeThicknessFocused"] = new Thickness(1);
        r["TextControlSelectionHighlightColor"] = Ui.White(0.3);
        tb.Background = fill;
        tb.BorderBrush = rim;
        tb.Foreground = Ui.White(1);
        return tb;
    }

    // ---------------- cards ----------------

    /// <summary>A card's bold white title (15 px).</summary>
    public static TextBlock CardTitle(string text) => new()
    {
        Text = text,
        FontSize = CardTitleSize,
        FontWeight = FontWeights.Bold,
        FontFamily = Ui.Display,
        Foreground = Ui.White(1),
        TextWrapping = TextWrapping.WrapWholeWords,
        Margin = new Thickness(0, 14, 0, 5),
    };

    /// <summary>A card's description: up to three lines at 13 px / 65 % white, the whole text in its tooltip.</summary>
    public static TextBlock CardDescription(string text)
    {
        var d = Ui.Text(text, CardDescriptionSize, 1);
        d.Foreground = HighContrast.IsOn ? HighContrast.WindowText : Ui.White(CardDescriptionOpacity);
        d.TextWrapping = TextWrapping.WrapWholeWords;
        d.MaxLines = 3;
        d.TextTrimming = TextTrimming.CharacterEllipsis;
        d.LineHeight = CardDescriptionLineHeight;
        ToolTipService.SetToolTip(d, text);
        return d;
    }

    /// <summary>The subtle highlight along a card's inside top edge: a 1 px white line (10 % in the middle, fading at the
    /// ends) over a soft white wash that is gone 28 px down. Put it first in a grid that fills the card.</summary>
    public static FrameworkElement TopHighlight(double radius = CardRadius)
    {
        var g = new Grid { IsHitTestVisible = false, VerticalAlignment = VerticalAlignment.Top };
        if (HighContrast.IsOn) return g;
        var wash = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
        wash.GradientStops.Add(new GradientStop { Color = Ui.Hex("#FFFFFF", 0.035), Offset = 0 });
        wash.GradientStops.Add(new GradientStop { Color = Ui.Hex("#FFFFFF", 0), Offset = 1 });
        g.Children.Add(new Border { Height = 28, Background = wash, CornerRadius = new CornerRadius(radius - 1, radius - 1, 0, 0) });
        var line = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 0) };
        line.GradientStops.Add(new GradientStop { Color = Ui.Hex("#FFFFFF", 0), Offset = 0 });
        line.GradientStops.Add(new GradientStop { Color = Ui.Hex("#FFFFFF", 0.10), Offset = 0.2 });
        line.GradientStops.Add(new GradientStop { Color = Ui.Hex("#FFFFFF", 0.10), Offset = 0.8 });
        line.GradientStops.Add(new GradientStop { Color = Ui.Hex("#FFFFFF", 0), Offset = 1 });
        g.Children.Add(new Border { Height = 1, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(radius * 0.6, 0, radius * 0.6, 0), Background = line });
        return g;
    }

    /// <summary>The card surface: radius 16, white 4.5 % fill, 1 px white 9 % rim, the top highlight, and
    /// <paramref name="content"/> inside its padding. Hover lifts the fill to 7 %.</summary>
    public static Border Card(UIElement content, Thickness padding, bool hover = true)
    {
        var inner = new Grid();
        inner.Children.Add(TopHighlight());
        var pad = new Border { Padding = padding, Child = content };
        inner.Children.Add(pad);
        var card = new Border
        {
            Child = inner,
            CornerRadius = new CornerRadius(CardRadius),
            BorderThickness = new Thickness(1),
            Background = HighContrast.IsOn ? HighContrast.Window : Ui.White(CardFill),
            BorderBrush = HighContrast.IsOn ? HighContrast.WindowText : Ui.White(CardRim),
        };
        if (hover && !HighContrast.IsOn)
        {
            card.PointerEntered += (_, _) => card.Background = Ui.White(CardHover);
            card.PointerExited += (_, _) => card.Background = Ui.White(CardFill);
            card.PointerCanceled += (_, _) => card.Background = Ui.White(CardFill);
        }
        return card;
    }

    // ---------------- the white button ----------------

    /// <summary>The card button: a pure white rounded rectangle (radius 8, padding 6 × 18) with #1A1625 semibold text.
    /// Hover and press only shade the white a little; disabled fades the whole button.</summary>
    public static Button WhiteButton(string label, double fontSize = 13.5)
    {
        var text = new TextBlock { Text = label, FontSize = fontSize, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
        var b = new Button
        {
            Content = text,
            Padding = new Thickness(18, 6, 18, 6),
            MinHeight = 0,
            CornerRadius = new CornerRadius(8),
            BorderThickness = new Thickness(0),
            VerticalAlignment = VerticalAlignment.Bottom,
        };
        Ui.Style(b, Ui.Brush("#FFFFFF"), Ui.Brush("#F1F0F5"), Ui.Brush("#DEDCE6"), Ui.Brush(ButtonInk), Ui.Transparent);
        if (!HighContrast.IsOn)
        {
            // Disabled keeps the white rectangle, faded as a whole (the label stays dark on it).
            b.Resources["ButtonBackgroundDisabled"] = Ui.Brush("#FFFFFF", 0.4);
            b.Resources["ButtonForegroundDisabled"] = Ui.Brush(ButtonInk, 0.7);
        }
        AutomationProperties.SetName(b, label);
        return b;
    }

    /// <summary>Changes a <see cref="WhiteButton"/>'s label.</summary>
    public static void SetLabel(Button b, string label)
    {
        if (b.Content is TextBlock t) t.Text = label;
        else if (b.Content is Panel p && p.Children.OfType<TextBlock>().LastOrDefault() is { } last) last.Text = label;
        AutomationProperties.SetName(b, label);
    }

    // ---------------- the "New" pill ----------------

    /// <summary>The small magenta "New" pill that sits above a card's badge.</summary>
    public static Border NewPill(string text) => new()
    {
        Background = HighContrast.IsOn ? HighContrast.Window : Ui.Brush(Magenta),
        BorderBrush = HighContrast.IsOn ? HighContrast.WindowText : Ui.Transparent,
        BorderThickness = new Thickness(HighContrast.IsOn ? 1 : 0),
        CornerRadius = new CornerRadius(8),
        Padding = new Thickness(7, 1, 7, 2),
        HorizontalAlignment = HorizontalAlignment.Left,
        Margin = new Thickness(0, 0, 0, 8),
        Child = new TextBlock
        {
            Text = text,
            FontSize = 10.5,
            FontWeight = FontWeights.Bold,
            Foreground = HighContrast.IsOn ? HighContrast.WindowText : Ui.White(1),
        },
    };

    // ---------------- the drive pill ----------------

    /// <summary>The subtle drive pill bottom left of a card: a tiny blue folder, "C:\" and a chevron. The caller fills
    /// its flyout and keeps the label up to date with <see cref="SetDriveLabel"/>.</summary>
    public static Button DrivePill(string label)
    {
        var content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, VerticalAlignment = VerticalAlignment.Center };
        var folder = new Path
        {
            Data = Icons.Parse("M1 2.6C1 1.9 1.5 1.4 2.2 1.4H5L6.3 2.8H11.8C12.5 2.8 13 3.3 13 4V9.8C13 10.5 12.5 11 11.8 11H2.2C1.5 11 1 10.5 1 9.8Z"),
            Fill = HighContrast.IsOn ? HighContrast.WindowText : Ui.Gradient(Ui.Hex("#7CC4FF"), Ui.Hex("#2F86F6"), diagonal: false),
            Width = 14,
            Height = 12,
            Stretch = Stretch.Uniform,
            VerticalAlignment = VerticalAlignment.Center,
        };
        content.Children.Add(folder);
        content.Children.Add(new TextBlock { Text = label, FontSize = 12.5, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center });
        var chev = Icons.Create("chevD", 11, Ui.White(0.7), 2);
        chev.VerticalAlignment = VerticalAlignment.Center;
        content.Children.Add(chev);
        var b = new Button
        {
            Content = content,
            Height = 26,
            MinHeight = 0,
            Padding = new Thickness(9, 0, 9, 0),
            CornerRadius = new CornerRadius(13),
            BorderThickness = new Thickness(1),
            VerticalAlignment = VerticalAlignment.Bottom,
        };
        Ui.Style(b, Ui.White(0.06), Ui.White(0.1), Ui.White(0.04), Ui.White(0.92), Ui.White(0.1));
        Ui.DimContentWhenDisabled(b, content);
        return b;
    }

    public static void SetDriveLabel(Button pill, string label, string a11yName)
    {
        if (pill.Content is StackPanel sp && sp.Children.OfType<TextBlock>().FirstOrDefault() is { } t) t.Text = label;
        AutomationProperties.SetName(pill, a11yName);
    }

    // ---------------- the 3D badge ----------------

    public enum BadgeShape { Hexagon, Shield }

    /// <summary>
    /// The 3D badge: a rounded hexagon (or shield) filled with a vertical gradient from a light to a deeper shade of
    /// <paramref name="hue"/>, a glossy highlight over its top half and a faint rim, a white line glyph on top, and a
    /// soft drop shadow in the badge colour under it. High contrast: a flat outline in the system colours.
    /// </summary>
    public static Grid Badge(string icon, string hue, double size = BadgeSize, BadgeShape shape = BadgeShape.Hexagon)
    {
        var c = Ui.Hex(hue);
        var g = new Grid { Width = size, Height = size, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
        var shadowHost = new Grid { IsHitTestVisible = false };
        g.Children.Add(shadowHost);

        var body = new Path { Data = BadgeGeometry(shape, size), Width = size, Height = size };
        if (HighContrast.IsOn)
        {
            body.Fill = HighContrast.Window;
            body.Stroke = HighContrast.WindowText;
            body.StrokeThickness = 1;
            g.Children.Add(body);
        }
        else
        {
            var fill = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
            fill.GradientStops.Add(new GradientStop { Color = Ui.Mix(c, Microsoft.UI.Colors.White, 0.38), Offset = 0 });
            fill.GradientStops.Add(new GradientStop { Color = c, Offset = 0.55 });
            fill.GradientStops.Add(new GradientStop { Color = Ui.Mix(c, Microsoft.UI.Colors.Black, 0.32), Offset = 1 });
            body.Fill = fill;
            g.Children.Add(body);

            // Gloss: bright at the top, gone by the middle, a little shade at the bottom; a faint light rim.
            var gloss = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
            gloss.GradientStops.Add(new GradientStop { Color = Ui.Hex("#FFFFFF", 0.5), Offset = 0 });
            gloss.GradientStops.Add(new GradientStop { Color = Ui.Hex("#FFFFFF", 0.14), Offset = 0.38 });
            gloss.GradientStops.Add(new GradientStop { Color = Ui.Hex("#FFFFFF", 0), Offset = 0.5 });
            gloss.GradientStops.Add(new GradientStop { Color = Ui.Hex("#000000", 0), Offset = 0.7 });
            gloss.GradientStops.Add(new GradientStop { Color = Ui.Hex("#000000", 0.16), Offset = 1 });
            var rim = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
            rim.GradientStops.Add(new GradientStop { Color = Ui.Hex("#FFFFFF", 0.55), Offset = 0 });
            rim.GradientStops.Add(new GradientStop { Color = Ui.Hex("#FFFFFF", 0.08), Offset = 1 });
            g.Children.Add(new Path { Data = BadgeGeometry(shape, size), Width = size, Height = size, Fill = gloss, Stroke = rim, StrokeThickness = 0.8, IsHitTestVisible = false });

            AttachShadow(shadowHost, body, Ui.Mix(c, Microsoft.UI.Colors.Black, 0.1), blur: (float)(size * 0.3), offsetY: (float)(size * 0.12), opacity: 0.6f);
        }

        var mark = Icons.Create(icon, size * 0.48, HighContrast.IsOn ? HighContrast.WindowText : Ui.White(1), 2);
        mark.HorizontalAlignment = HorizontalAlignment.Center;
        mark.VerticalAlignment = VerticalAlignment.Center;
        if (shape == BadgeShape.Shield) mark.Margin = new Thickness(0, 0, 0, size * 0.06);
        g.Children.Add(mark);
        return g;
    }

    /// <summary>A rounded pointy-top hexagon or a shield, fitted in a <paramref name="size"/> square.</summary>
    private static PathGeometry BadgeGeometry(BadgeShape shape, double size)
    {
        double s = size, r = size * 0.16;
        Point[] pts;
        if (shape == BadgeShape.Hexagon)
        {
            double h = s / 2, w = h * Math.Sqrt(3) / 2 * 1.06, cx = s / 2, cy = s / 2;
            pts = [new(cx, cy - h), new(cx + w, cy - h / 2), new(cx + w, cy + h / 2), new(cx, cy + h), new(cx - w, cy + h / 2), new(cx - w, cy - h / 2)];
            return Rounded(pts, r);
        }
        // Shield: flat top with rounded shoulders, straight sides, curving down to a rounded point.
        double l = s * 0.1, rt = s * 0.9;
        var fig = new PathFigure { StartPoint = new Point(s / 2, s * 0.02), IsClosed = true, IsFilled = true };
        fig.Segments.Add(new BezierSegment { Point1 = new Point(s * 0.62, s * 0.1), Point2 = new Point(s * 0.76, s * 0.14), Point3 = new Point(rt - r * 0.4, s * 0.15) });
        fig.Segments.Add(new QuadraticBezierSegment { Point1 = new Point(rt, s * 0.155), Point2 = new Point(rt, s * 0.15 + r) });
        fig.Segments.Add(new LineSegment { Point = new Point(rt, s * 0.46) });
        fig.Segments.Add(new BezierSegment { Point1 = new Point(rt, s * 0.72), Point2 = new Point(s * 0.68, s * 0.9), Point3 = new Point(s * 0.54, s * 0.97) });
        fig.Segments.Add(new QuadraticBezierSegment { Point1 = new Point(s / 2, s * 0.99), Point2 = new Point(s * 0.46, s * 0.97) });
        fig.Segments.Add(new BezierSegment { Point1 = new Point(s * 0.32, s * 0.9), Point2 = new Point(l, s * 0.72), Point3 = new Point(l, s * 0.46) });
        fig.Segments.Add(new LineSegment { Point = new Point(l, s * 0.15 + r) });
        fig.Segments.Add(new QuadraticBezierSegment { Point1 = new Point(l, s * 0.155), Point2 = new Point(l + r * 0.4, s * 0.15) });
        fig.Segments.Add(new BezierSegment { Point1 = new Point(s * 0.24, s * 0.14), Point2 = new Point(s * 0.38, s * 0.1), Point3 = new Point(s / 2, s * 0.02) });
        var geo = new PathGeometry();
        geo.Figures.Add(fig);
        return geo;
    }

    /// <summary>A closed polygon whose corners are rounded with quadratic curves of about <paramref name="radius"/>.</summary>
    private static PathGeometry Rounded(Point[] pts, double radius)
    {
        int n = pts.Length;
        Point Toward(Point from, Point to, double d)
        {
            double dx = to.X - from.X, dy = to.Y - from.Y, len = Math.Sqrt(dx * dx + dy * dy);
            double t = Math.Min(0.5, d / Math.Max(0.001, len));
            return new Point(from.X + dx * t, from.Y + dy * t);
        }
        var fig = new PathFigure { StartPoint = Toward(pts[0], pts[1], radius), IsClosed = true, IsFilled = true };
        for (int i = 1; i <= n; i++)
        {
            var p = pts[i % n];
            fig.Segments.Add(new LineSegment { Point = Toward(p, pts[i - 1], radius) });
            fig.Segments.Add(new QuadraticBezierSegment { Point1 = p, Point2 = Toward(p, pts[(i + 1) % n], radius) });
        }
        var geo = new PathGeometry();
        geo.Figures.Add(fig);
        return geo;
    }

    // ---------------- shadows ----------------

    /// <summary>
    /// A Composition drop shadow shaped like <paramref name="shape"/>, drawn into <paramref name="host"/> (an element
    /// that sits right behind the shape, the same size). Returns the shadow so the caller can change its colour or
    /// opacity. Nothing in high contrast.
    /// </summary>
    public static DropShadow? AttachShadow(FrameworkElement host, Shape shape, Color color, float blur, float offsetY, float opacity)
    {
        if (HighContrast.IsOn) return null;
        try
        {
            var compositor = ElementCompositionPreview.GetElementVisual(host).Compositor;
            var shadow = compositor.CreateDropShadow();
            shadow.Color = color;
            shadow.BlurRadius = blur;
            shadow.Offset = new Vector3(0, offsetY, 0);
            shadow.Opacity = opacity;
            var sprite = compositor.CreateSpriteVisual();
            sprite.Shadow = shadow;
            ElementCompositionPreview.SetElementChildVisual(host, sprite);
            void Size()
            {
                sprite.Size = new Vector2((float)shape.ActualWidth, (float)shape.ActualHeight);
                // The mask is the shape as drawn: taken again once it has a size (an empty mask casts nothing).
                if (shape.ActualWidth > 0) shadow.Mask = shape.GetAlphaMask();
            }
            shape.SizeChanged += (_, _) => Size();
            if (shape.ActualWidth > 0) Size();
            return shadow;
        }
        catch (Exception)
        {
            return null; // no compositor (tests, design time): no shadow
        }
    }

    // ---------------- app icons ----------------

    private static readonly string AppArtDir = System.IO.Path.Combine(AppContext.BaseDirectory, "assets", "art", "apps");

    /// <summary>The app's real icon from assets\art\apps\&lt;catalogId&gt;.png when the art set has it (decoded at the
    /// size it is drawn), else <paramref name="fallback"/>; a file that fails to load also falls back.</summary>
    public static FrameworkElement AppIcon(string catalogId, double size, Func<FrameworkElement> fallback)
    {
        string file;
        try { file = System.IO.Path.Combine(AppArtDir, catalogId + ".png"); }
        catch (ArgumentException) { return fallback(); }
        if (!File.Exists(file)) return fallback();
        var host = new Grid { Width = size, Height = size, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
        var bmp = new BitmapImage { DecodePixelWidth = (int)Math.Ceiling(size * 2.5) };
        var image = new Image { Width = size, Height = size, Stretch = Stretch.Uniform, Source = bmp };
        image.ImageFailed += (_, _) =>
        {
            host.Children.Clear();
            host.Children.Add(fallback());
        };
        bmp.UriSource = new Uri(file);
        host.Children.Add(image);
        return host;
    }
}
