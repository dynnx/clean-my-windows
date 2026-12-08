using System.Globalization;
using Spruce.Presentation.Models;

namespace Spruce.Presentation.Infrastructure;

/// <summary>How a module's full-window gradient is drawn (brief 2, 2026-12-08: the brief's CSS, 1:1).</summary>
public enum GradientKind { Radial, Linear }

/// <summary>One colour stop: "#RRGGBB" at <paramref name="Offset"/> (0..1).</summary>
public sealed record GradientStopHex(string Color, double Offset);

/// <summary>
/// A full-window gradient as the brief writes it in CSS. <see cref="GradientKind.Radial"/> is
/// <c>radial-gradient(circle at CenterX CenterY, …)</c>: a circle centred at (CenterX, CenterY) (fractions of the
/// window) whose radius is CSS's default <c>farthest-corner</c>, the distance from the centre to the window's farthest
/// corner (<see cref="RadiusFor"/>). <see cref="GradientKind.Linear"/> is <c>linear-gradient(180deg, …)</c>: top to
/// bottom.
/// </summary>
public sealed record ModuleGradient(GradientKind Kind, double CenterX, double CenterY, IReadOnlyList<GradientStopHex> Stops)
{
    public static ModuleGradient Radial(double cx, double cy, params (string Color, double Offset)[] stops) =>
        new(GradientKind.Radial, cx, cy, stops.Select(s => new GradientStopHex(s.Color, s.Offset)).ToArray());

    /// <summary>linear-gradient(180deg, …): top to bottom.</summary>
    public static ModuleGradient Vertical(params (string Color, double Offset)[] stops) =>
        new(GradientKind.Linear, 0.5, 0, stops.Select(s => new GradientStopHex(s.Color, s.Offset)).ToArray());

    /// <summary>CSS farthest-corner: the circle's radius, in the units of <paramref name="width"/> and <paramref name="height"/>.</summary>
    public double RadiusFor(double width, double height)
    {
        double dx = Math.Max(CenterX, 1 - CenterX) * width, dy = Math.Max(CenterY, 1 - CenterY) * height;
        return Math.Sqrt(dx * dx + dy * dy);
    }

    /// <summary>The CSS the brief wrote (for DESIGN.md and the tests).</summary>
    public string Css
    {
        get
        {
            static string P(double v) => (v * 100).ToString("0.##", CultureInfo.InvariantCulture) + "%";
            var stops = string.Join(", ", Stops.Select(s => $"{s.Color} {P(s.Offset)}"));
            return Kind == GradientKind.Linear
                ? $"linear-gradient(180deg, {stops})"
                : $"radial-gradient(circle at {P(CenterX)} {P(CenterY)}, {stops})";
        }
    }

    public bool Equals(ModuleGradient? other) =>
        other is not null && Kind == other.Kind && CenterX.Equals(other.CenterX) && CenterY.Equals(other.CenterY) && Stops.SequenceEqual(other.Stops);

    public override int GetHashCode() => HashCode.Combine(Kind, CenterX, CenterY, Stops.Count > 0 ? Stops[0] : null);
}

/// <summary>
/// One module's colours. <see cref="Field"/> is the full-window gradient, exactly the brief's (brief 2, 2026-12-08);
/// the nine named colours are derived from its hexes (<see cref="FromField"/>) so everything else on the
/// tab matches it: <see cref="Top"/> = the centre stop, <see cref="Left"/> = the middle stop, <see cref="Deep"/> = the
/// outer stop, <see cref="Corner"/> = halfway between the last two (sheets and the tray header paint these);
/// <see cref="Glow"/> (the light behind the art and the sidebar icon glow), <see cref="Button1"/>/<see cref="Button2"/>
/// (the Scan button's light and fill) and <see cref="Tile1"/>/<see cref="Tile2"/> (feature badges, top → bottom) are the
/// centre stop's hue at fixed lightness, with its saturation kept at least 50% so a dark, grey-ish gradient (My Tools)
/// still gets coloured accents. All "#RRGGBB".
/// </summary>
public sealed record ModulePalette(string Top, string Left, string Deep, string Corner, string Glow, string Button1, string Button2, string Tile1, string Tile2)
{
    /// <summary>The brief's full-window gradient (null only for a palette built by hand, e.g. in a test).</summary>
    public ModuleGradient? Field { get; init; }

    /// <summary>The three main stops of the field, bright → base → deep.</summary>
    public string From => Top;
    public string Mid => Left;
    public string To => Deep;

    public IReadOnlyList<string> Stops => [From, Mid, To];

    /// <summary>The palette for <paramref name="field"/> (see the type's summary for how each colour is derived).</summary>
    public static ModulePalette FromField(ModuleGradient field)
    {
        var stops = field.Stops;
        string first = stops[0].Color, last = stops[^1].Color;
        string mid = stops.Count > 2 ? stops[1].Color : Mix(first, last, 0.5);
        var (h, sat, _) = ToHsl(first);
        double s = Math.Max(sat, 0.5);
        return new ModulePalette(
            Top: first, Left: mid, Deep: last, Corner: Mix(mid, last, 0.5),
            Glow: Hsl(h, s, 0.50), Button1: Hsl(h, s, 0.62), Button2: Hsl(h, s, 0.36),
            Tile1: Hsl(h, Math.Min(1, s * 1.05), 0.76), Tile2: Hsl(h, s, 0.52))
        { Field = field };
    }

    public static string Mix(string a, string b, double t)
    {
        var (ar, ag, ab) = Parse(a);
        var (br, bg, bb) = Parse(b);
        int L(int x, int y) => (int)Math.Round(x + (y - x) * t, MidpointRounding.AwayFromZero);
        return $"#{L(ar, br):X2}{L(ag, bg):X2}{L(ab, bb):X2}";
    }

    /// <summary>Hue (degrees), saturation and lightness (0..1) of a "#RRGGBB" colour.</summary>
    public static (double H, double S, double L) ToHsl(string hex)
    {
        var (ri, gi, bi) = Parse(hex);
        double r = ri / 255.0, g = gi / 255.0, b = bi / 255.0;
        double max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b)), l = (max + min) / 2, d = max - min;
        if (d < 1e-9) return (0, 0, l);
        double s = l > 0.5 ? d / (2 - max - min) : d / (max + min);
        double h = max == r ? (g - b) / d + (g < b ? 6 : 0) : max == g ? (b - r) / d + 2 : (r - g) / d + 4;
        return (h * 60, s, l);
    }

    /// <summary>"#RRGGBB" for a hue (degrees), saturation and lightness (0..1).</summary>
    public static string Hsl(double h, double s, double l)
    {
        double c = (1 - Math.Abs(2 * l - 1)) * s, hp = ((h % 360) + 360) % 360 / 60, x = c * (1 - Math.Abs(hp % 2 - 1)), m = l - c / 2;
        var (r, g, b) = hp switch
        {
            < 1 => (c, x, 0.0),
            < 2 => (x, c, 0.0),
            < 3 => (0.0, c, x),
            < 4 => (0.0, x, c),
            < 5 => (x, 0.0, c),
            _ => (c, 0.0, x),
        };
        int B(double v) => (int)Math.Round(Math.Clamp(v + m, 0, 1) * 255, MidpointRounding.AwayFromZero);
        return $"#{B(r):X2}{B(g):X2}{B(b):X2}";
    }

    private static (int, int, int) Parse(string hex)
    {
        var h = hex.TrimStart('#');
        return (int.Parse(h[..2], NumberStyles.HexNumber, CultureInfo.InvariantCulture),
                int.Parse(h[2..4], NumberStyles.HexNumber, CultureInfo.InvariantCulture),
                int.Parse(h[4..6], NumberStyles.HexNumber, CultureInfo.InvariantCulture));
    }
}

/// <summary>Static facts about one module: names, copy, art id, palettes (DESIGN.md §3 and §7.1).</summary>
public sealed record ModuleDescriptor(
    ModuleId Id,
    string Name,
    string Group,
    string IconKey,
    string ArtKey,
    string Title,
    string Sub,
    string ScanLabel,
    string RunLabel,
    ModulePalette Normal,
    ModulePalette Holiday)
{
    /// <summary>CleanMyMac's Christmas edition keeps each module's own colours and dresses only the art, so the holiday
    /// theme does too (owner 2026-12-07: copy it 1:1). <see cref="Holiday"/> is kept for a possible opt-in later.</summary>
    public ModulePalette PaletteFor(bool holiday) => Normal;

    /// <summary>Landing sentence; the holiday copy ends "…ready for the holidays." (DESIGN.md §7.1).</summary>
    public string SubFor(bool holiday) =>
        holiday && Id == ModuleId.Smart ? L.T("ModuleSmartSubHoliday") : Sub;
}

public static class ModuleCatalog
{
    // The brief's full-window gradients (brief 2, 2026-12-08), 1:1. My Clutter and Space Lens share one; My Tools'
    // linear one also dresses Tweaks (opened from My Tools) and My Activity (the brief gives it none).
    public static readonly ModulePalette SmartPalette = ModulePalette.FromField(ModuleGradient.Radial(0.45, 0.45, ("#7B1FA2", 0), ("#3E126B", 0.55), ("#230A42", 1)));
    public static readonly ModulePalette CleanupPalette = ModulePalette.FromField(ModuleGradient.Radial(0.45, 0.45, ("#1E7E3E", 0), ("#0E4D23", 0.55), ("#072B13", 1)));
    public static readonly ModulePalette ProtectionPalette = ModulePalette.FromField(ModuleGradient.Radial(0.45, 0.45, ("#8E1B5E", 0), ("#520D36", 0.55), ("#2E061E", 1)));
    public static readonly ModulePalette PerformancePalette = ModulePalette.FromField(ModuleGradient.Radial(0.45, 0.45, ("#A6430F", 0), ("#5E2206", 0.55), ("#361202", 1)));
    public static readonly ModulePalette ApplicationsPalette = ModulePalette.FromField(ModuleGradient.Radial(0.45, 0.45, ("#243B9E", 0), ("#13205E", 0.55), ("#0A1138", 1)));
    public static readonly ModulePalette ClutterPalette = ModulePalette.FromField(ModuleGradient.Radial(0.45, 0.45, ("#117575", 0), ("#084747", 0.55), ("#042929", 1)));
    public static readonly ModulePalette ToolsPalette = ModulePalette.FromField(ModuleGradient.Vertical(("#241B35", 0), ("#191326", 1)));
    public static readonly ModulePalette InstallerPalette = ModulePalette.FromField(ModuleGradient.Radial(0.50, 0.20, ("#1D357A", 0), ("#0F172A", 1)));

    // Title = the module name (CleanMyMac 2024 landing); Sub = one plain sentence. The order here is the enum's (Get
    // indexes by it). The holiday palette is the normal one (CleanMyMac's Christmas edition keeps the colours).
    public static readonly IReadOnlyList<ModuleDescriptor> All =
    [
        new(ModuleId.Smart, L.T("ModuleSmart"), "", "smart", "smart",
            L.T("ModuleSmart"), L.T("ModuleSmartSub"), L.T("Scan"), L.T("ModuleSmartRun"), SmartPalette, SmartPalette),
        new(ModuleId.Cleanup, L.T("ModuleCleanup"), "Care", "cleanup", "cleanup",
            L.T("ModuleCleanup"), L.T("ModuleCleanupSub"), L.T("Scan"), L.T("ModuleCleanupRun"), CleanupPalette, CleanupPalette),
        new(ModuleId.Protection, L.T("ModuleProtection"), "Care", "protection", "protection",
            L.T("ModuleProtection"), L.T("ModuleProtectionSub"), L.T("Scan"), L.T("ModuleProtectionRun"), ProtectionPalette, ProtectionPalette),
        new(ModuleId.Performance, L.T("ModulePerformance"), "Care", "performance", "performance",
            L.T("ModulePerformance"), L.T("ModulePerformanceSub"), L.T("Scan"), L.T("ModulePerformanceRun"), PerformancePalette, PerformancePalette),
        new(ModuleId.Applications, L.T("ModuleApplications"), "Care", "applications", "applications",
            L.T("ModuleApplications"), L.T("ModuleApplicationsSub"), L.T("Scan"), L.T("ModuleApplicationsRun"), ApplicationsPalette, ApplicationsPalette),
        new(ModuleId.Clutter, L.T("ModuleClutter"), "Care", "clutter", "clutter",
            L.T("ModuleClutter"), L.T("ModuleClutterSub"), L.T("Scan"), L.T("ModuleClutterRun"), ClutterPalette, ClutterPalette),
        new(ModuleId.Lens, L.T("ModuleLens"), "Care", "lens", "lens",
            L.T("ModuleLens"), L.T("ModuleLensSub"), L.T("Scan"), L.T("ModuleLensRun"), ClutterPalette, ClutterPalette),
        new(ModuleId.Tweaks, L.T("ModuleTweaks"), "Tools", "tweaks", "tweaks",
            L.T("ModuleTweaks"), L.T("ModuleTweaksSub"), L.T("Scan"), L.T("ModuleTweaksRun"), ToolsPalette, ToolsPalette),
        new(ModuleId.Tools, L.T("ModuleTools"), "Tools", "tools", "tools",
            L.T("ModuleTools"), L.T("ModuleToolsSub"), L.T("Open"), L.T("Open"), ToolsPalette, ToolsPalette),
        new(ModuleId.Installer, L.T("ModuleInstaller"), "Care", "installer", "installer",
            L.T("ModuleInstaller"), L.T("ModuleInstallerSub"), L.T("Install"), L.T("Install"), InstallerPalette, InstallerPalette),
        new(ModuleId.Activity, L.T("ModuleActivity"), "Tools", "activity", "activity",
            L.T("ModuleActivity"), L.T("ModuleActivitySub"), L.T("Open"), L.T("Open"), ToolsPalette, ToolsPalette),
    ];

    public static ModuleDescriptor Get(ModuleId id) => All[(int)id];

    /// <summary>The sidebar's main group, top to bottom (brief 2, 2026-12-08).</summary>
    public static readonly IReadOnlyList<ModuleId> SidebarMain =
    [
        ModuleId.Smart, ModuleId.Cleanup, ModuleId.Protection, ModuleId.Performance, ModuleId.Applications,
        ModuleId.Clutter, ModuleId.Lens, ModuleId.Installer,
    ];

    /// <summary>The utilities under the spacer at the bottom of the sidebar.</summary>
    public static readonly IReadOnlyList<ModuleId> SidebarBottom = [ModuleId.Tools, ModuleId.Activity];

    /// <summary>Every sidebar row, top to bottom: Ctrl+1 … Ctrl+9, Ctrl+0 follow this order. Tweaks has no row (it opens
    /// from a My Tools card).</summary>
    public static readonly IReadOnlyList<ModuleId> Sidebar = [.. SidebarMain, .. SidebarBottom];

    /// <summary>The sidebar row that stands for <paramref name="id"/>: itself, or My Tools for Tweaks.</summary>
    public static ModuleId SidebarRowFor(ModuleId id) => id == ModuleId.Tweaks ? ModuleId.Tools : id;

    /// <summary>
    /// The parts Configure Scan offers for <paramref name="id"/>'s scan (brief 2), keyed by the result card each one
    /// produces. Smart Care: the five modules it checks; Cleanup: its junk groups; the others: their scan's parts.
    /// Modules without a standard scan (or with one part only) have none.
    /// </summary>
    public static IReadOnlyList<ScanPart> ScanParts(ModuleId id) => id switch
    {
        ModuleId.Smart =>
        [
            new("cleanup", L.T("ModuleCleanup")), new("protection", L.T("ModuleProtection")), new("performance", L.T("ModulePerformance")),
            new("applications", L.T("ModuleApplications")), new("clutter", L.T("ModuleClutter")),
        ],
        ModuleId.Cleanup => [new("junk", L.T("ScanCardSystemJunk")), new("browsers", L.T("ScanCardBrowserCaches")), new("recycle", L.T("ScanCardRecycleBin"))],
        ModuleId.Protection => [new("threats", L.T("ScanCardThreats")), new("privacy", L.T("ScanCardPrivacy"))],
        ModuleId.Performance => [new("maintenance", L.T("ScanCardMaintenance")), new("startup", L.T("ScanCardStartup"))],
        ModuleId.Applications => [new("updater", L.T("ScanCatUpdates")), new("uninstaller", L.T("ScanCatUnused")), new("builtin", L.T("ScanCatBuiltIn"))],
        ModuleId.Clutter =>
        [
            new("large", L.T("ScanCardLarge")), new("duplicates", L.T("ScanCardDuplicates")),
            new("photos", L.T("ScanCardPhotos")), new("downloads", L.T("ScanCardDownloads")),
        ],
        _ => [],
    };
}
