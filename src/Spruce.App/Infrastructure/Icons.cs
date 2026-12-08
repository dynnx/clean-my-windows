using Path = Microsoft.UI.Xaml.Shapes.Path;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Markup;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;

namespace Spruce.App.Infrastructure;

/// <summary>
/// The prototype's 24 × 24 stroke icons (mockup/core.js ICONS), drawn as a stroked Path in a Viewbox.
/// Original line icons made for Clean My Windows; no third-party icon set.
/// </summary>
public static class Icons
{
    public static readonly IReadOnlyDictionary<string, string> Paths = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["smart"] = "M4 4.5h16A1.5 1.5 0 0 1 21.5 6v9a1.5 1.5 0 0 1-1.5 1.5H4A1.5 1.5 0 0 1 2.5 15V6A1.5 1.5 0 0 1 4 4.5z M8.5 20h7 M12 16.5V20 M8.8 10.6l2.2 2.1 4.2-4.3",
        ["cleanup"] = "M3.5 14a5.5 5.5 0 1 0 11 0a5.5 5.5 0 1 0-11 0 M13.8 7a3.2 3.2 0 1 0 6.4 0a3.2 3.2 0 1 0-6.4 0 M16 17a2.2 2.2 0 1 0 4.4 0a2.2 2.2 0 1 0-4.4 0 M6.4 12.4a3 3 0 0 1 2.2-1.9",
        ["protection"] = "M12 2.8l7.5 3v5.6c0 4.6-3.2 8.4-7.5 9.8-4.3-1.4-7.5-5.2-7.5-9.8V5.8z M8.8 12l2.3 2.3 4.2-4.4",
        ["performance"] = "M3.2 16.5a8.8 8.8 0 1 1 17.6 0 M12 16.5l4.2-5.2 M5.6 11.2l1.4.8 M12 7.4v1.6 M18.4 11.2l-1.4.8 M10.5 16.5a1.5 1.5 0 1 0 3 0a1.5 1.5 0 1 0-3 0",
        ["applications"] = "M5 3.5h4A1.5 1.5 0 0 1 10.5 5v4A1.5 1.5 0 0 1 9 10.5H5A1.5 1.5 0 0 1 3.5 9V5A1.5 1.5 0 0 1 5 3.5z M15 3.5h4A1.5 1.5 0 0 1 20.5 5v4a1.5 1.5 0 0 1-1.5 1.5h-4A1.5 1.5 0 0 1 13.5 9V5A1.5 1.5 0 0 1 15 3.5z M5 13.5h4a1.5 1.5 0 0 1 1.5 1.5v4A1.5 1.5 0 0 1 9 20.5H5A1.5 1.5 0 0 1 3.5 19v-4A1.5 1.5 0 0 1 5 13.5z M13.5 17a3.5 3.5 0 1 0 7 0a3.5 3.5 0 1 0-7 0",
        ["clutter"] = "M3 8V18.5A1.5 1.5 0 0 0 4.5 20h15a1.5 1.5 0 0 0 1.5-1.5V10a1.5 1.5 0 0 0-1.5-1.5h-7.7L9.6 6H4.5A1.5 1.5 0 0 0 3 7.5z M6 3.5h5.5 M3 12h18",
        ["lens"] = "M3.5 10.5a7 7 0 1 0 14 0a7 7 0 1 0-14 0 M15.6 15.6L20.8 20.8 M7 10.5a3.5 3.5 0 0 1 3.5-3.5",
        // My Tools: a toolbox (body, handle, latch). App Installer: an arrow down into an open tray.
        ["tools"] = "M3.5 9h17v10.5a1 1 0 0 1-1 1h-15a1 1 0 0 1-1-1z M8.5 9V6a1.5 1.5 0 0 1 1.5-1.5h4A1.5 1.5 0 0 1 15.5 6v3 M3.5 13.5h7 M13.5 13.5h7 M10.5 12h3v3h-3z",
        ["installer"] = "M12 3.5v10 M8 9.5l4 4 4-4 M3.5 14v4.5a1.5 1.5 0 0 0 1.5 1.5h14a1.5 1.5 0 0 0 1.5-1.5V14 M3.5 14h5l1 2h5l1-2h5",
        ["tweaks"] = "M4 7h9 M17 7h3 M4 17h3 M11 17h9 M13 7a2 2 0 1 0 4 0a2 2 0 1 0-4 0 M7 17a2 2 0 1 0 4 0a2 2 0 1 0-4 0 M4 12h5 M13 12h7 M9 12a2 2 0 1 0 4 0a2 2 0 1 0-4 0",
        ["check"] = "M5 12.5l4.5 4.5L19 7.5",
        ["chevR"] = "M9 5l7 7-7 7",
        ["chevL"] = "M15 5l-7 7 7 7",
        ["chevD"] = "M5 9l7 7 7-7",
        ["chevU"] = "M5 15l7-7 7 7",
        ["x"] = "M6 6l12 12 M18 6L6 18",
        ["plus"] = "M12 5v14 M5 12h14",
        ["minus"] = "M6 12h12",
        ["bulb"] = "M9 18h6 M10 21h4 M12 3a6 6 0 0 0-3.6 10.8c.7.6 1.1 1.3 1.1 2.2h5c0-.9.4-1.6 1.1-2.2A6 6 0 0 0 12 3z",
        ["speaker"] = "M4 9.5h3.5L12 5.5v13L7.5 14.5H4z M15.5 9a4.4 4.4 0 0 1 0 6 M18 6.6a8 8 0 0 1 0 10.8",
        ["mute"] = "M4 9.5h3.5L12 5.5v13L7.5 14.5H4z M16 9.5l5 5 M21 9.5l-5 5",
        ["snow"] = "M12 2.5v19 M3.8 7.25l16.4 9.5 M20.2 7.25L3.8 16.75 M9.5 4l2.5 2.5L14.5 4 M9.5 20l2.5-2.5 2.5 2.5 M4.2 10.6l3.4-.9-.9-3.4 M19.8 13.4l-3.4.9.9 3.4 M17.3 6.3l-.9 3.4 3.4.9 M6.7 17.7l.9-3.4-3.4-.9",
        ["gear"] = "M12 8.6a3.4 3.4 0 1 0 0 6.8a3.4 3.4 0 1 0 0-6.8z M19.4 13.5l1.6 1.2-1.8 3.1-1.9-.7a7.4 7.4 0 0 1-1.9 1.1l-.3 2h-3.6l-.3-2a7.4 7.4 0 0 1-1.9-1.1l-1.9.7-1.8-3.1 1.6-1.2a7.6 7.6 0 0 1 0-3l-1.6-1.2 1.8-3.1 1.9.7a7.4 7.4 0 0 1 1.9-1.1l.3-2h3.6l.3 2a7.4 7.4 0 0 1 1.9 1.1l1.9-.7 1.8 3.1-1.6 1.2a7.6 7.6 0 0 1 0 3z",
        ["cpu"] = "M7 7h10v10H7z M10 10h4v4h-4z M9.5 3.5V7 M14.5 3.5V7 M9.5 17v3.5 M14.5 17v3.5 M3.5 9.5H7 M3.5 14.5H7 M17 9.5h3.5 M17 14.5h3.5",
        ["memory"] = "M3.5 7.5h17v9h-17z M7 10.5v3 M10.5 10.5v3 M14 10.5v3 M17.5 10.5v3 M6 16.5v3 M18 16.5v3",
        ["disk"] = "M4 6.5C4 5 7.6 3.8 12 3.8S20 5 20 6.5v11c0 1.5-3.6 2.7-8 2.7S4 19 4 17.5z M4 6.5c0 1.5 3.6 2.7 8 2.7s8-1.2 8-2.7 M4 12c0 1.5 3.6 2.7 8 2.7s8-1.2 8-2.7",
        ["net"] = "M8 4v15 M4.5 7.5L8 4l3.5 3.5 M16 20V5 M12.5 16.5L16 20l3.5-3.5",
        ["battery"] = "M3 7.5h15v9H3z M21 10.5v3",
        ["folder"] = "M3 7.5V18a1.5 1.5 0 0 0 1.5 1.5h15A1.5 1.5 0 0 0 21 18V9.5A1.5 1.5 0 0 0 19.5 8h-7.7L9.6 5.5H4.5A1.5 1.5 0 0 0 3 7z",
        ["file"] = "M6.5 3h7.5l4.5 4.5V20a1 1 0 0 1-1 1h-11a1 1 0 0 1-1-1V4a1 1 0 0 1 1-1z M14 3v4.5h4.5",
        ["trash"] = "M4.5 6.5h15 M9.5 6.5V4.5h5v2 M6.5 6.5l1 13.5h9l1-13.5 M10 10.5v6 M14 10.5v6",
        ["shield"] = "M12 2.8l7.5 3v5.6c0 4.6-3.2 8.4-7.5 9.8-4.3-1.4-7.5-5.2-7.5-9.8V5.8z",
        ["clock"] = "M3.5 12a8.5 8.5 0 1 0 17 0a8.5 8.5 0 1 0-17 0 M12 7v5l3.5 2",
        ["undo"] = "M9 14L4 9l5-5 M4 9h10.5a5.5 5.5 0 0 1 0 11H11",
        ["download"] = "M12 3.5v12 M7 11l5 5 5-5 M4.5 20.5h15",
        ["bell"] = "M6.5 16.5V11a5.5 5.5 0 0 1 11 0v5.5l1.5 1.5H5z M10 20.5h4",
        ["info"] = "M3.5 12a8.5 8.5 0 1 0 17 0a8.5 8.5 0 1 0-17 0 M12 11v5.5 M12 7.6v.4",
        ["warn"] = "M12 3.5l9.5 16.5h-19z M12 10v4.5 M12 17.3v.3",
        ["lock"] = "M6 10.5h12v10H6z M8.5 10.5V7.5a3.5 3.5 0 0 1 7 0v3 M12 14.5v2.5",
        ["rocket"] = "M14.5 4.5c3-1.3 5-1 5-1s.3 2-1 5L13 14l-3-3z M10 11l-4 .5-2 2.5 4 1 M13 14l-.5 4-2.5 2-1-4",
        ["power"] = "M12 3v8 M7 5.8a8 8 0 1 0 10 0",
        ["startup"] = "M4 19.5h16 M12 16V4 M7.5 8.5L12 4l4.5 4.5",
        ["globe"] = "M3.5 12a8.5 8.5 0 1 0 17 0a8.5 8.5 0 1 0-17 0 M3.5 12h17 M12 3.5c2.5 2.6 3.5 5.4 3.5 8.5s-1 5.9-3.5 8.5c-2.5-2.6-3.5-5.4-3.5-8.5s1-5.9 3.5-8.5z",
        ["photo"] = "M4 5h16v14H4z M4 15.5l4.5-4.5 4 4 2.5-2.5L20 17 M14.5 9a1.5 1.5 0 1 0 3 0a1.5 1.5 0 1 0-3 0",
        ["music"] = "M9 18V5.5l11-2V16 M4 18a2.5 2.5 0 1 0 5 0a2.5 2.5 0 1 0-5 0 M15 16a2.5 2.5 0 1 0 5 0a2.5 2.5 0 1 0-5 0",
        ["video"] = "M3.5 6h12v12h-12z M15.5 10l5-3v10l-5-3",
        ["archive"] = "M3.5 4.5h17v4h-17z M5 8.5v11h14v-11 M10 12h4",
        ["code"] = "M8.5 7.5L4 12l4.5 4.5 M15.5 7.5L20 12l-4.5 4.5 M13.5 5l-3 14",
        ["game"] = "M7 8h10a4 4 0 0 1 4 4v1.5a3 3 0 0 1-5.4 1.8L14.5 14h-5l-1.1 1.3A3 3 0 0 1 3 13.5V12a4 4 0 0 1 4-4z M7.5 10.5v3 M6 12h3",
        ["user"] = "M12 3.5a4 4 0 1 0 0 8a4 4 0 1 0 0-8z M4.5 20.5c.8-3.8 3.8-6 7.5-6s6.7 2.2 7.5 6",
        ["eye"] = "M2.5 12S6 5.5 12 5.5 21.5 12 21.5 12 18 18.5 12 18.5 2.5 12 2.5 12z M9 12a3 3 0 1 0 6 0a3 3 0 1 0-6 0",
        ["refresh"] = "M20 5v5h-5 M4 19v-5h5 M5.6 9a7 7 0 0 1 12.6-1.6L20 10 M18.4 15a7 7 0 0 1-12.6 1.6L4 14",
        ["sliders"] = "M4 7h9 M17 7h3 M4 17h3 M11 17h9 M13 7a2 2 0 1 0 4 0a2 2 0 1 0-4 0 M7 17a2 2 0 1 0 4 0a2 2 0 1 0-4 0",
        ["calendar"] = "M4 6h16v14H4z M4 10h16 M8 3.5V7 M16 3.5V7",
        ["ban"] = "M3.5 12a8.5 8.5 0 1 0 17 0a8.5 8.5 0 1 0-17 0 M6 6l12 12",
        ["heart"] = "M12 20s-7.5-4.6-7.5-10A4.3 4.3 0 0 1 12 7.6 4.3 4.3 0 0 1 19.5 10c0 5.4-7.5 10-7.5 10z",
        ["share"] = "M12 3.5v11 M7.5 8L12 3.5 16.5 8 M5 12.5V19a1.5 1.5 0 0 0 1.5 1.5h11A1.5 1.5 0 0 0 19 19v-6.5",
        ["sort"] = "M7 4v16 M4 7l3-3 3 3 M17 20V4 M14 17l3 3 3-3",
        ["gift"] = "M4 9.5h16v4H4z M5.5 13.5v7h13v-7 M12 9.5v11 M12 9.5C10 9.5 7.5 8.5 7.5 6.5a2 2 0 0 1 4.5-.5c0 1.5 0 3.5 0 3.5z M12 9.5c2 0 4.5-1 4.5-3a2 2 0 0 0-4.5-.5",
        ["tree"] = "M12 2.5l5 6.5h-2.5l4 5.5h-3l4 5H4.5l4-5h-3l4-5.5H7z M12 20v2",
        ["search"] = "M4 10.5a6.5 6.5 0 1 0 13 0a6.5 6.5 0 1 0-13 0 M15.2 15.2L20 20",
        // Tweaks groups (TweakGroups): one glyph per settings group.
        ["taskbar"] = "M3.5 4.5h17v15h-17z M3.5 15.5h17 M10 17.5h4",
        ["start"] = "M4.5 4.5h6.5v6.5H4.5z M13 4.5h6.5v6.5H13z M4.5 13h6.5v6.5H4.5z M13 13h6.5v6.5H13z",
        ["snap"] = "M4 5h7v14H4z M13 5h7v6.5h-7z M13 13.5h7V19h-7z",
        ["windows"] = "M8 4.5h12v10H8z M4.5 8.5v11h12",
        ["pointer"] = "M5.5 3.5l11 8.4-5 .7 3 6-2.2 1.1-3-6-3.8 3.4z",
        ["palette"] = "M12 3.5a8.5 8.5 0 1 0 0 17c1.2 0 1.8-.8 1.8-1.7 0-1.3-1.2-1.6-1.2-2.8 0-1 .8-1.7 1.9-1.7h2.2a3.8 3.8 0 0 0 3.8-3.8C20.5 6.6 16.7 3.5 12 3.5z M6.8 11.5a1 1 0 1 0 2 0a1 1 0 1 0-2 0 M9 7.8a1 1 0 1 0 2 0a1 1 0 1 0-2 0 M13.5 7.3a1 1 0 1 0 2 0a1 1 0 1 0-2 0",
        ["keyboard"] = "M3 6.5h18v11H3z M6.5 10h1 M10 10h1 M13.5 10h1 M17 10h1 M8 14h8",
        ["more"] = "M4 12a1.5 1.5 0 1 0 3 0a1.5 1.5 0 1 0-3 0 M10.5 12a1.5 1.5 0 1 0 3 0a1.5 1.5 0 1 0-3 0 M17 12a1.5 1.5 0 1 0 3 0a1.5 1.5 0 1 0-3 0",
    };

    /// <summary>Maps review/category icon keys from the services to a line icon name.</summary>
    public static string? ForKey(string? key)
    {
        if (string.IsNullOrEmpty(key)) return null;
        if (Paths.ContainsKey(key)) return key;
        return key switch
        {
            "bin" or "recycle" => "trash",
            "browser" or "web" => "globe",
            "doc" or "document" or "pdf" => "file",
            "image" or "images" => "photo",
            "gpu" or "shader" => "cpu",
            "temp" or "system" => "gear",
            "update" or "updates" or "updater" => "refresh",
            "log" or "logs" => "file",
            "crash" or "dumps" => "warn",
            "downloads" => "download",
            "largeold" or "large" => "archive",
            "duplicates" => "file",
            "similarphotos" or "photos" => "photo",
            "uninstaller" or "app" or "apps" => "applications",
            "builtin" => "applications",
            "privacy" => "eye",
            "threats" or "malware" => "shield",
            "startup" => "startup",
            "layout" => "taskbar",
            "explorer" => "folder",
            "look" => "palette",
            "maintenance" or "tasks" or "task" => "gear",
            _ => null,
        };
    }

    /// <summary>A stroked icon in a square box of <paramref name="size"/> px.</summary>
    public static FrameworkElement Create(string name, double size, Brush? stroke = null, double thickness = 1.6)
    {
        var path = new Path
        {
            Stroke = stroke ?? Ui.White(0.95),
            StrokeThickness = thickness,
            StrokeLineJoin = PenLineJoin.Round,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            Width = 24,
            Height = 24,
            Data = Parse(Paths.TryGetValue(name, out var d) ? d : Paths["file"]),
        };
        var canvas = new Canvas { Width = 24, Height = 24 };
        canvas.Children.Add(path);
        return new Viewbox { Width = size, Height = size, Child = canvas, IsHitTestVisible = false };
    }

    /// <summary>Path mini-language → Geometry (a new instance each call: a Geometry belongs to one Path).</summary>
    public static Geometry? Parse(string data)
    {
        try { return (Geometry)XamlBindingHelper.ConvertValue(typeof(Geometry), data); }
        catch (Exception) { return null; }
    }
}
