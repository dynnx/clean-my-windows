using Spruce.Presentation.Models;
using Spruce.Presentation.Services;

namespace Spruce.Presentation.Infrastructure;

/// <summary>
/// Command-line switches of CleanMyWindows.exe (docs/APP.md):
/// <c>--demo</c> (example data), <c>--tour &lt;outDir&gt;</c> (the screenshot tour, implies --demo) and
/// <c>--holiday on|off|auto</c> (force the theme for this run) and <c>--page &lt;module&gt;</c> (open on that module:
/// smart, cleanup, protection, performance, applications, clutter, tools, installer, plus lens (My Clutter's Space
/// Lens tab) and tweaks (opened from My Tools); used when Clean My Windows restarts
/// itself as administrator, <see cref="ElevatedRestartArguments"/>). Unknown arguments are ignored.
/// </summary>
public sealed record LaunchOptions(bool Demo, string? TourDir, HolidayMode? Holiday, ModuleId? Page = null)
{
    /// <summary>Output folder used when <c>--tour</c> is given without one.</summary>
    public const string DefaultTourDir = "shots";

    public bool IsTour => TourDir is not null;

    public static LaunchOptions Parse(IReadOnlyList<string> args)
    {
        bool demo = false;
        string? tour = null;
        HolidayMode? holiday = null;
        ModuleId? page = null;
        for (int i = 0; i < args.Count; i++)
        {
            var (name, inline) = Split(args[i]);
            switch (name)
            {
                case "--demo":
                    demo = true;
                    break;
                case "--tour":
                    tour = inline ?? (i + 1 < args.Count && !args[i + 1].StartsWith("--", StringComparison.Ordinal) ? args[++i] : DefaultTourDir);
                    if (string.IsNullOrWhiteSpace(tour)) tour = DefaultTourDir;
                    break;
                case "--holiday":
                    var value = inline ?? (i + 1 < args.Count && !args[i + 1].StartsWith("--", StringComparison.Ordinal) ? args[++i] : null);
                    holiday = ParseHoliday(value) ?? holiday;
                    break;
                case "--page":
                    var slug = inline ?? (i + 1 < args.Count && !args[i + 1].StartsWith("--", StringComparison.Ordinal) ? args[++i] : null);
                    page = ParsePage(slug) ?? page;
                    break;
            }
        }
        return new LaunchOptions(demo || tour is not null, tour, holiday, page);
    }

    /// <summary>A module from its slug ("cleanup"), or null.</summary>
    public static ModuleId? ParsePage(string? slug)
    {
        if (string.IsNullOrWhiteSpace(slug)) return null;
        foreach (var id in Enum.GetValues<ModuleId>())
            if (string.Equals(TourPlan.Slug(id), slug.Trim(), StringComparison.OrdinalIgnoreCase)) return id;
        return null;
    }

    /// <summary>Arguments for the copy started by "Restart Clean My Windows as administrator": the same page, and the
    /// same forced theme. Never --demo or --tour (an elevated restart is always the real app).</summary>
    public static IReadOnlyList<string> ElevatedRestartArguments(ModuleId? page, HolidayMode? holiday = null)
    {
        var args = new List<string>();
        if (page is { } p) { args.Add("--page"); args.Add(TourPlan.Slug(p)); }
        if (holiday is { } h) { args.Add("--holiday"); args.Add(h.ToString().ToLowerInvariant()); }
        return args;
    }

    public static HolidayMode? ParseHoliday(string? value) => value?.Trim().ToLowerInvariant() switch
    {
        "on" or "true" or "1" => HolidayMode.On,
        "off" or "false" or "0" => HolidayMode.Off,
        "auto" => HolidayMode.Auto,
        _ => null,
    };

    private static (string Name, string? Inline) Split(string arg)
    {
        var eq = arg.IndexOf('=', StringComparison.Ordinal);
        return eq > 0 && arg.StartsWith("--", StringComparison.Ordinal)
            ? (arg[..eq].ToLowerInvariant(), arg[(eq + 1)..])
            : (arg.ToLowerInvariant(), null);
    }
}

/// <summary>
/// <c>--holiday</c> outside the tour: the theme is forced for this run without being written to the user's
/// settings. Saves keep the stored mode, until the user picks a mode in Settings: from then on the store is a plain
/// pass-through and that choice is saved.
/// </summary>
public sealed class HolidayOverrideSettingsStore(ISettingsStore inner, HolidayMode forced) : ISettingsStore
{
    private bool _released;

    public AppSettings Load()
    {
        var s = inner.Load();
        return _released ? s : s with { HolidayMode = forced };
    }

    public void Save(AppSettings settings)
    {
        if (!_released && settings.HolidayMode != forced) _released = true;
        inner.Save(_released ? settings : settings with { HolidayMode = inner.Load().HolidayMode });
    }
}

/// <summary>
/// What the screenshot tour (<c>--tour</c>) captures, in order: every module in sidebar order (<see cref="Modules"/>:
/// Tweaks right after My Tools, which opens it; Space Lens is a shot of My Clutter), then the shell's own
/// screens (<see cref="ShellShots"/>: Recommendations), each Settings section, each onboarding page and (when it can
/// be shown) the tray flyout. Files are <c>&lt;nn&gt;-&lt;module&gt;-&lt;state&gt;.png</c>.
/// </summary>
public static class TourPlan
{
    public static readonly string[] SettingsSections = ["general", "appearance", "schedule", "undo", "about"];

    /// <summary>
    /// Shots of the shell between the modules and Settings, as (area, state): the Recommendations list opened from the
    /// sidebar, and the "helper missing" strip (example data). Add a new shell state here and give it a case in
    /// <c>TourRunner.ShellShotAsync</c>; the numbering and the required count follow.
    /// </summary>
    public static readonly (string Area, string State)[] ShellShots =
    [
        ("recommendations", "list"),
        ("helper", "missing"),
    ];

    /// <summary>The modules the tour walks, in order: the sidebar rows, with Tweaks after My Tools (its card opens it).
    /// Space Lens has no entry: it is My Clutter's "lens" shot.</summary>
    public static readonly IReadOnlyList<ModuleId> Modules =
    [
        ModuleId.Smart, ModuleId.Cleanup, ModuleId.Protection, ModuleId.Performance, ModuleId.Applications,
        ModuleId.Clutter, ModuleId.Tools, ModuleId.Tweaks, ModuleId.Installer,
    ];

    /// <summary>Shots per module. "review" is the review pane (My Clutter: its review tab; Tweaks: its own review with
    /// the staged changes); "done" only where the run is part of the tour (Tweaks: the recommended changes applied to
    /// the demo data). My Clutter's "lens" is the Space Lens tab with the scanned map. My Tools: the grid ("landing")
    /// and one tool open ("tool"); App Installer: the grid and three apps ticked ("selected").</summary>
    public static IReadOnlyList<string> StatesFor(ModuleId id) => id switch
    {
        ModuleId.Smart or ModuleId.Cleanup or ModuleId.Tweaks => ["landing", "scanning", "results", "review", "done"],
        ModuleId.Clutter => ["landing", "scanning", "results", "review", "lens"],
        ModuleId.Protection or ModuleId.Performance or ModuleId.Applications => ["landing", "scanning", "results", "review"],
        ModuleId.Tools => ["landing", "tool"],
        ModuleId.Installer => ["landing", "selected"],
        ModuleId.Lens => [],
        _ => throw new ArgumentOutOfRangeException(nameof(id)),
    };

    /// <summary>The module name in file names ("smart", "cleanup", …, "tweaks").</summary>
    public static string Slug(ModuleId id) => id.ToString().ToLowerInvariant();

    public static string FileName(int number, string area, string state) => $"{number:00}-{area}-{state}.png";

    /// <summary>Shots that must exist for the tour to pass (the tray flyout is extra: it needs a desktop session).</summary>
    public static int RequiredShots(int onboardingPages) =>
        Modules.Sum(m => StatesFor(m).Count) + ShellShots.Length + SettingsSections.Length + onboardingPages;
}
