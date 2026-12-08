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
        new("layout", "Taskbar and Start", "taskbar"),
        new("explorer", "File Explorer", "folder"),
        new("look", "Look and sound", "palette"),
        new("system", "System", "gear"),
    ];

    private static readonly Dictionary<string, TweakGroupStyle> Styles = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Taskbar"] = new("taskbar", "#3D7BF0", "Buttons and the clock", "layout"),
        ["Start"] = new("start", "#4F63E6", "Recommendations and search", "layout"),
        ["Snap"] = new("snap", "#2F9BD6", "Window layouts", "layout"),
        ["Multitasking"] = new("windows", "#2E8FB8", "Alt+Tab and desktops", "layout"),
        ["File Explorer"] = new("folder", "#E2A23B", "Files, panes and views", "explorer"),
        ["Explorer"] = new("folder", "#E2A23B", "Files, panes and views", "explorer"),
        ["Right-click menu"] = new("pointer", "#D9793A", "Menu entries and layout", "explorer"),
        ["Look"] = new("palette", "#B65FD6", "Theme, colour and effects", "look"),
        ["Notifications"] = new("bell", "#E2574C", "Tips, alerts and banners", "look"),
        ["Sound"] = new("speaker", "#D64A86", "System sounds and calls", "look"),
        ["Input"] = new("keyboard", "#6C7A8C", "Mouse, keyboard and typing", "system"),
        ["Region"] = new("globe", "#2FA37A", "Language, time and formats", "system"),
        ["Windows Update"] = new("refresh", "#2E9E6B", "When and how updates install", "system"),
        ["Security"] = new("shield", "#C94452", "Sign-in and protection", "system"),
        ["Other"] = new("more", "#7A7F8E", "Everything else", "system"),
    };

    public static TweakGroupStyle StyleFor(string group) =>
        Styles.TryGetValue(group, out var s) ? s : new("sliders", "#7A7F8E", "More settings", "system");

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
