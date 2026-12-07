using System.Globalization;
using Spruce.Presentation.Models;

namespace Spruce.Presentation.Infrastructure;

/// <summary>Three gradient stops as "#RRGGBB", top-left → bottom-right. Mid is the even mix of From and To.</summary>
public sealed record ModulePalette(string From, string Mid, string To)
{
    public static ModulePalette Of(string from, string to) => new(from, Mix(from, to, 0.5), to);

    public IReadOnlyList<string> Stops => [From, Mid, To];

    public static string Mix(string a, string b, double t)
    {
        var (ar, ag, ab) = Parse(a);
        var (br, bg, bb) = Parse(b);
        int L(int x, int y) => (int)Math.Round(x + (y - x) * t, MidpointRounding.AwayFromZero);
        return $"#{L(ar, br):X2}{L(ag, bg):X2}{L(ab, bb):X2}";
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
    public ModulePalette PaletteFor(bool holiday) => holiday ? Holiday : Normal;

    /// <summary>Landing sentence; the holiday copy ends "…ready for the holidays." (DESIGN.md §7.1).</summary>
    public string SubFor(bool holiday) =>
        holiday && Id == ModuleId.Smart ? "Scan your PC and get it ready for the holidays." : Sub;
}

public static class ModuleCatalog
{
    public static readonly IReadOnlyList<ModuleDescriptor> All =
    [
        new(ModuleId.Smart, "Smart Care", "", "smart", "smart",
            "Welcome to Spruce", "Scan your PC for junk, threats, slowdowns and updates in one go.", "Scan", "Run",
            ModulePalette.Of("#3B1E8F", "#C2378B"), ModulePalette.Of("#0F3D2E", "#B3122E")),
        new(ModuleId.Cleanup, "Cleanup", "Cleanup", "cleanup", "cleanup",
            "Cleanup", "Clear system junk, caches, update leftovers and logs.", "Scan", "Clean",
            ModulePalette.Of("#0B6E4F", "#35C27E"), ModulePalette.Of("#0B4A36", "#2E9C6A")),
        new(ModuleId.Protection, "Protection", "Protection", "protection", "protection",
            "Protection", "Check for threats with Microsoft Defender and tighten privacy settings.", "Scan", "Protect",
            ModulePalette.Of("#7A1230", "#F0525E"), ModulePalette.Of("#5E0B1D", "#D7263D")),
        new(ModuleId.Performance, "Performance", "Speed", "performance", "performance",
            "Performance", "Trim startup items, run maintenance and pick a speed preset.", "Scan", "Run",
            ModulePalette.Of("#1A2A8C", "#7B5CFF"), ModulePalette.Of("#0D1B4C", "#3D63DD")),
        new(ModuleId.Applications, "Applications", "Applications", "applications", "applications",
            "Applications", "Uninstall apps completely, update them, and remove built-in extras.", "Scan", "Review",
            ModulePalette.Of("#0B4F9C", "#27B4E8"), ModulePalette.Of("#123A63", "#5AB6E6")),
        new(ModuleId.Clutter, "My Clutter", "Files", "clutter", "clutter",
            "My Clutter", "Find large and old files, duplicates, similar photos and forgotten downloads.", "Scan", "Review",
            ModulePalette.Of("#0E5A6B", "#3FD1C1"), ModulePalette.Of("#103F44", "#58C9B9")),
        new(ModuleId.Lens, "Space Lens", "Files", "lens", "lens",
            "Space Lens", "See what fills your disk, folder by folder.", "Scan", "Review",
            ModulePalette.Of("#8A3B0B", "#F5A524"), ModulePalette.Of("#6B2A06", "#E8A33D")),
        new(ModuleId.Tweaks, "Tweaks", "Customise", "tweaks", "tweaks",
            "Tweaks", "Taskbar, Start, Explorer and the rest of Windows, the way you like it.", "Scan", "Apply",
            ModulePalette.Of("#2B2F3A", "#5B6578"), ModulePalette.Of("#22262E", "#4A5160")),
    ];

    public static ModuleDescriptor Get(ModuleId id) => All[(int)id];
}
