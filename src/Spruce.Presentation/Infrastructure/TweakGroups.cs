namespace Spruce.Presentation.Infrastructure;

/// <summary>One result-card area of a Tweaks scan: a few catalogue groups shown together ("Taskbar and Start").</summary>
public sealed record TweakArea(string Key, string Label, string IconKey);

/// <summary>How a catalogue group looks in Tweaks: its line icon, its tile hue, a short subtitle and its area.</summary>
public sealed record TweakGroupStyle(string IconKey, string Hue, string Subtitle, string AreaKey);

/// <summary>
/// Presentation data for the Tweaks groups (the catalogue's "group" field). Groups the table doesn't know still get
/// a tile, a hue and the "System" area, so a new catalogue group never breaks the page.
/// </summary>
public static class TweakGroups
{
    public static readonly IReadOnlyList<TweakArea> Areas =
    [
        new("layout", L.T("TweakAreaLayout"), "taskbar"),
        new("explorer", L.T("TweakAreaExplorer"), "folder"),
        new("look", L.T("TweakAreaLook"), "palette"),
        new("system", L.T("TweakAreaSystem"), "gear"),
    ];

    private static readonly Dictionary<string, TweakGroupStyle> Styles = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Taskbar"] = new("taskbar", "#3D7BF0", L.T("TweakGroupSubTaskbar"), "layout"),
        ["Start"] = new("start", "#4F63E6", L.T("TweakGroupSubStart"), "layout"),
        ["Snap"] = new("snap", "#2F9BD6", L.T("TweakGroupSubSnap"), "layout"),
        ["Multitasking"] = new("windows", "#2E8FB8", L.T("TweakGroupSubMultitasking"), "layout"),
        ["File Explorer"] = new("folder", "#E2A23B", L.T("TweakGroupSubFileExplorer"), "explorer"),
        ["Explorer"] = new("folder", "#E2A23B", L.T("TweakGroupSubFileExplorer"), "explorer"),
        ["Right-click menu"] = new("pointer", "#D9793A", L.T("TweakGroupSubRightClickMenu"), "explorer"),
        ["Look"] = new("palette", "#B65FD6", L.T("TweakGroupSubLook"), "look"),
        ["Notifications"] = new("bell", "#E2574C", L.T("TweakGroupSubNotifications"), "look"),
        ["Sound"] = new("speaker", "#D64A86", L.T("TweakGroupSubSound"), "look"),
        ["Input"] = new("keyboard", "#6C7A8C", L.T("TweakGroupSubInput"), "system"),
        ["Region"] = new("globe", "#2FA37A", L.T("TweakGroupSubRegion"), "system"),
        ["Windows Update"] = new("refresh", "#2E9E6B", L.T("TweakGroupSubWindowsUpdate"), "system"),
        ["Security"] = new("shield", "#C94452", L.T("TweakGroupSubSecurity"), "system"),
        ["Other"] = new("more", "#7A7F8E", L.T("TweakGroupSubOther"), "system"),
    };

    public static TweakGroupStyle StyleFor(string group) =>
        Styles.TryGetValue(group, out var s) ? s : new("sliders", "#7A7F8E", L.T("TweakGroupSubMore"), "system");

    public static TweakArea AreaFor(string group)
    {
        var key = StyleFor(group).AreaKey;
        return Areas.First(a => a.Key == key);
    }

    /// <summary>Area order, then the catalogue's own group order inside an area.</summary>
    public static int AreaIndex(string group)
    {
        var key = StyleFor(group).AreaKey;
        for (int i = 0; i < Areas.Count; i++) if (Areas[i].Key == key) return i;
        return Areas.Count - 1;
    }
}
