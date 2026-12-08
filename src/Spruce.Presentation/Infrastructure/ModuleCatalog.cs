using System.Globalization;
using Spruce.Presentation.Models;

namespace Spruce.Presentation.Infrastructure;

/// <summary>
/// One module's colours, in the structure of the CleanMyMac 2024 Smart Care backdrop (sampled from the reference): one
/// continuous field behind the sidebar and the content, bright and saturated at the top centre (<see cref="Top"/>), a
/// slightly bluer base down the left (<see cref="Left"/>), a darker top-left corner (<see cref="Corner"/>), falling off
/// fast toward a very deep tone at the bottom right (<see cref="Deep"/>). <see cref="Glow"/> is the soft light behind
/// the art, <see cref="Button1"/>/<see cref="Button2"/> the Scan button's rim light and centre, <see cref="Tile1"/>/
/// <see cref="Tile2"/> the feature tiles' top and bottom. All "#RRGGBB". The prototype (mockup/core.js PAL) has the
/// same values; keep the two in step.
/// </summary>
public sealed record ModulePalette(string Top, string Left, string Deep, string Corner, string Glow, string Button1, string Button2, string Tile1, string Tile2)
{
    /// <summary>The three main stops of the field, bright → base → deep.</summary>
    public string From => Top;
    public string Mid => Left;
    public string To => Deep;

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
    /// <summary>CleanMyMac's Christmas edition keeps each module's own colours and dresses only the art, so the holiday
    /// theme does too (owner 2026-12-07: copy it 1:1). <see cref="Holiday"/> is kept for a possible opt-in later.</summary>
    public ModulePalette PaletteFor(bool holiday) => Normal;

    /// <summary>Landing sentence; the holiday copy ends "…ready for the holidays." (DESIGN.md §7.1).</summary>
    public string SubFor(bool holiday) =>
        holiday && Id == ModuleId.Smart ? L.T("ModuleSmartSubHoliday") : Sub;
}

public static class ModuleCatalog
{
    // Title = the module name (CleanMyMac 2024 landing); Sub = one plain sentence. Palettes: see ModulePalette; each
    // sidebar module has its own hue (DESIGN.md §3, owner 2026-12-08). Space Lens shows inside My Clutter and Tweaks
    // inside My Tools, so each carries its host's palette. The order here is the enum's (Get indexes by it).
    public static readonly IReadOnlyList<ModuleDescriptor> All =
    [
        new(ModuleId.Smart, L.T("ModuleSmart"), "", "smart", "smart",
            L.T("ModuleSmart"), L.T("ModuleSmartSub"), L.T("Scan"), L.T("ModuleSmartRun"),
            new("#612091", "#4A1B8A", "#10033D", "#260E58", "#8A3FC0", "#BE2EDA", "#5C1886", "#B98AF4", "#7440D2"),
            new("#8E2335", "#871E3F", "#0A2A1F", "#0C2A20", "#BD4256", "#D64232", "#831B28", "#F18DAB", "#CE4479")),
        new(ModuleId.Cleanup, L.T("ModuleCleanup"), "Care", "cleanup", "cleanup",
            L.T("ModuleCleanup"), L.T("ModuleCleanupSub"), L.T("Scan"), L.T("ModuleCleanupRun"),
            new("#186340", "#155E31", "#043C0E", "#105624", "#42BD84", "#32D6B4", "#1B8357", "#8DF1B5", "#44CE6F"),
            new("#287B51", "#23753F", "#08330E", "#144A21", "#46A576", "#36BD9D", "#20714C", "#7BE4A2", "#40BC63")),
        new(ModuleId.Protection, L.T("ModuleProtection"), "Care", "protection", "protection",
            L.T("ModuleProtection"), L.T("ModuleProtectionSub"), L.T("Scan"), L.T("ModuleProtectionRun"),
            new("#912062", "#8A1B6D", "#3D0339", "#580E4C", "#C03F89", "#DA2E65", "#861853", "#F48AD6", "#D240B5"),
            new("#912062", "#8A1B6D", "#3D0339", "#580E4C", "#C03F89", "#DA2E65", "#861853", "#F48AD6", "#D240B5")),
        new(ModuleId.Performance, L.T("ModulePerformance"), "Care", "performance", "performance",
            L.T("ModulePerformance"), L.T("ModulePerformanceSub"), L.T("Scan"), L.T("ModulePerformanceRun"),
            new("#81401D", "#7B2C18", "#400303", "#5C170F", "#C37449", "#DC9D39", "#8D4719", "#F6B09B", "#D55E4B"),
            new("#81401D", "#7B2C18", "#400303", "#5C170F", "#C37449", "#DC9D39", "#8D4719", "#F6B09B", "#D55E4B")),
        new(ModuleId.Applications, L.T("ModuleApplications"), "Care", "applications", "applications",
            L.T("ModuleApplications"), L.T("ModuleApplicationsSub"), L.T("Scan"), L.T("ModuleApplicationsRun"),
            new("#202D91", "#1B398A", "#031E3D", "#0E2958", "#3F4DC0", "#472EDA", "#182086", "#8AA4F4", "#4071D2"),
            new("#202D91", "#1B398A", "#031E3D", "#0E2958", "#3F4DC0", "#472EDA", "#182086", "#8AA4F4", "#4071D2")),
        new(ModuleId.Clutter, L.T("ModuleClutter"), "Care", "clutter", "clutter",
            L.T("ModuleClutter"), L.T("ModuleClutterSub"), L.T("Scan"), L.T("ModuleClutterRun"),
            new("#186161", "#145C51", "#043C28", "#105645", "#42BCBD", "#32ABD6", "#1B7F83", "#8DF1E4", "#44CEB0"),
            new("#2A766C", "#25705A", "#09301D", "#154734", "#479E93", "#39A5B5", "#226C66", "#78E0C4", "#42B58C")),
        new(ModuleId.Lens, L.T("ModuleLens"), "Care", "lens", "lens",
            L.T("ModuleLens"), L.T("ModuleLensSub"), L.T("Scan"), L.T("ModuleLensRun"),
            new("#186161", "#145C51", "#043C28", "#105645", "#42BCBD", "#32ABD6", "#1B7F83", "#8DF1E4", "#44CEB0"),
            new("#186161", "#145C51", "#043C28", "#105645", "#42BCBD", "#32ABD6", "#1B7F83", "#8DF1E4", "#44CEB0")),
        new(ModuleId.Tweaks, L.T("ModuleTweaks"), "Tools", "tweaks", "tweaks",
            L.T("ModuleTweaks"), L.T("ModuleTweaksSub"), L.T("Scan"), L.T("ModuleTweaksRun"),
            new("#43357C", "#333075", "#0E1332", "#1C1E4A", "#6858A7", "#804FB9", "#3D2D71", "#A39EE0", "#5C5DB6"),
            new("#43357C", "#333075", "#0E1332", "#1C1E4A", "#6858A7", "#804FB9", "#3D2D71", "#A39EE0", "#5C5DB6")),
        new(ModuleId.Tools, L.T("ModuleTools"), "Tools", "tools", "tools",
            L.T("ModuleTools"), L.T("ModuleToolsSub"), L.T("Open"), L.T("Open"),
            new("#43357C", "#333075", "#0E1332", "#1C1E4A", "#6858A7", "#804FB9", "#3D2D71", "#A39EE0", "#5C5DB6"),
            new("#43357C", "#333075", "#0E1332", "#1C1E4A", "#6858A7", "#804FB9", "#3D2D71", "#A39EE0", "#5C5DB6")),
        new(ModuleId.Installer, L.T("ModuleInstaller"), "Tools", "installer", "installer",
            L.T("ModuleInstaller"), L.T("ModuleInstallerSub"), L.T("Install"), L.T("Install"),
            new("#205591", "#1B608A", "#03323D", "#0E4358", "#3F7AC0", "#2E51DA", "#184786", "#8AC9F4", "#40A4D2"),
            new("#205591", "#1B608A", "#03323D", "#0E4358", "#3F7AC0", "#2E51DA", "#184786", "#8AC9F4", "#40A4D2")),
        new(ModuleId.Activity, L.T("ModuleActivity"), "Tools", "activity", "activity",
            L.T("ModuleActivity"), L.T("ModuleActivitySub"), L.T("Open"), L.T("Open"),
            new("#3E2F5E", "#372A55", "#120C22", "#221839", "#6B58A0", "#8B6BD6", "#2E2350", "#BBA8EC", "#7C66C2"),
            new("#3E2F5E", "#372A55", "#120C22", "#221839", "#6B58A0", "#8B6BD6", "#2E2350", "#BBA8EC", "#7C66C2")),
    ];

    public static ModuleDescriptor Get(ModuleId id) => All[(int)id];

    /// <summary>The sidebar rows, top to bottom (owner 2026-12-08): Ctrl+1…Ctrl+8 follow this order. Space Lens is a
    /// tab of My Clutter and Tweaks a card in My Tools, so neither has a row of its own.</summary>
    public static readonly IReadOnlyList<ModuleId> Sidebar =
    [
        ModuleId.Smart, ModuleId.Cleanup, ModuleId.Protection, ModuleId.Performance, ModuleId.Applications,
        ModuleId.Clutter, ModuleId.Tools, ModuleId.Installer,
    ];

    /// <summary>The sidebar row that stands for <paramref name="id"/>: itself, or the row of the module that hosts it
    /// (Space Lens → My Clutter, Tweaks → My Tools).</summary>
    public static ModuleId SidebarRowFor(ModuleId id) => id switch
    {
        ModuleId.Lens => ModuleId.Clutter,
        ModuleId.Tweaks => ModuleId.Tools,
        _ => id,
    };
}
