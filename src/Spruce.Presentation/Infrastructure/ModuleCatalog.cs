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
    // Title = the module name (CleanMyMac 2024 landing); Sub = one plain sentence. Palettes: see ModulePalette.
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
            new("#91203A", "#8A1B46", "#3D0325", "#580E32", "#C03F5C", "#DA332E", "#86182D", "#F48AB1", "#D24082"),
            new("#801F2C", "#7A1B36", "#36041C", "#4E0E27", "#AA3C4A", "#C63C28", "#761821", "#ED6B8D", "#C43366")),
        new(ModuleId.Performance, L.T("ModulePerformance"), "Care", "performance", "performance",
            L.T("ModulePerformance"), L.T("ModulePerformanceSub"), L.T("Scan"), L.T("ModulePerformanceRun"),
            new("#202091", "#1B2C8A", "#03173D", "#0E2158", "#403FC0", "#5B2EDA", "#1D1886", "#8A98F4", "#4060D2"),
            new("#1F3C80", "#1B467A", "#042436", "#0E314E", "#3C5CAA", "#282EC6", "#183076", "#6BA3ED", "#337EC4")),
        new(ModuleId.Applications, L.T("ModuleApplications"), "Care", "applications", "applications",
            L.T("ModuleApplications"), L.T("ModuleApplicationsSub"), L.T("Scan"), L.T("ModuleApplicationsRun"),
            new("#205891", "#1B638A", "#03343D", "#0E4658", "#3F7FC0", "#2E57DA", "#184A86", "#8ACDF4", "#40A9D2"),
            new("#265D82", "#22657B", "#073436", "#13454E", "#4583AD", "#3365C8", "#1F5077", "#82CDE9", "#40ACC4")),
        new(ModuleId.Clutter, L.T("ModuleClutter"), "Care", "clutter", "clutter",
            L.T("ModuleClutter"), L.T("ModuleClutterSub"), L.T("Scan"), L.T("ModuleClutterRun"),
            new("#186161", "#145C51", "#043C28", "#105645", "#42BCBD", "#32ABD6", "#1B7F83", "#8DF1E4", "#44CEB0"),
            new("#2A766C", "#25705A", "#09301D", "#154734", "#479E93", "#39A5B5", "#226C66", "#78E0C4", "#42B58C")),
        new(ModuleId.Lens, L.T("ModuleLens"), "Tools", "lens", "lens",
            L.T("ModuleLens"), L.T("ModuleLensSub"), L.T("Scan"), L.T("ModuleLensRun"),
            new("#81481D", "#7B3418", "#400803", "#5C1D0F", "#C37E49", "#DCAA39", "#8D5019", "#F6B79B", "#D5694B"),
            new("#845424", "#7E401F", "#370D06", "#502111", "#B07A42", "#CCA72E", "#7A4F1C", "#ECA77F", "#C8643D")),
        new(ModuleId.Tweaks, L.T("ModuleTweaks"), "Tools", "tweaks", "tweaks",
            L.T("ModuleTweaks"), L.T("ModuleTweaksSub"), L.T("Scan"), L.T("ModuleTweaksRun"),
            new("#91207A", "#8A1B85", "#35033D", "#540E58", "#C03FA5", "#DA2E8B", "#86186B", "#F48AED", "#CF40D2"),
            new("#91207A", "#8A1B85", "#35033D", "#540E58", "#C03FA5", "#DA2E8B", "#86186B", "#F48AED", "#CF40D2")),
        new(ModuleId.Tools, L.T("ModuleTools"), "Tools", "tools", "tools",
            L.T("ModuleTools"), L.T("ModuleToolsSub"), L.T("Open"), L.T("Open"),
            new("#3E2F5E", "#372A55", "#120C22", "#221839", "#6B58A0", "#8B6BD6", "#2E2350", "#BBA8EC", "#7C66C2"),
            new("#3E2F5E", "#372A55", "#120C22", "#221839", "#6B58A0", "#8B6BD6", "#2E2350", "#BBA8EC", "#7C66C2")),
        new(ModuleId.Installer, L.T("ModuleInstaller"), "Tools", "installer", "installer",
            L.T("ModuleInstaller"), L.T("ModuleInstallerSub"), L.T("Install"), L.T("Install"),
            new("#1E3A8A", "#1B3480", "#0A1230", "#13234F", "#3F62C9", "#3B82F6", "#1A2F78", "#93B4F8", "#4F7BE0"),
            new("#1E3A8A", "#1B3480", "#0A1230", "#13234F", "#3F62C9", "#3B82F6", "#1A2F78", "#93B4F8", "#4F7BE0")),
    ];

    public static ModuleDescriptor Get(ModuleId id) => All[(int)id];
}
