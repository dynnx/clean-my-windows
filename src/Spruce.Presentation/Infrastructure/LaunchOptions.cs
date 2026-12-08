using Spruce.Presentation.Models;
using Spruce.Presentation.Services;

namespace Spruce.Presentation.Infrastructure;

/// <summary>
/// Command-line switches of CleanMyWindows.exe (docs/APP.md):
/// <c>--demo</c> (example data), <c>--tour &lt;outDir&gt;</c> (the screenshot tour, implies --demo) and
/// <c>--holiday on|off|auto</c> (force the theme for this run). Unknown arguments are ignored.
/// </summary>
public sealed record LaunchOptions(bool Demo, string? TourDir, HolidayMode? Holiday)
{
    /// <summary>Output folder used when <c>--tour</c> is given without one.</summary>
    public const string DefaultTourDir = "shots";

    public bool IsTour => TourDir is not null;

    public static LaunchOptions Parse(IReadOnlyList<string> args)
    {
        bool demo = false;
        string? tour = null;
        HolidayMode? holiday = null;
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
            }
        }
        return new LaunchOptions(demo || tour is not null, tour, holiday);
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
/// What the screenshot tour (<c>--tour</c>) captures, in order: every module in sidebar order, then the shell's own
/// screens (<see cref="ShellShots"/>: Recommendations), each Settings section, each onboarding page and (when it can
/// be shown) the tray flyout. Files are <c>&lt;nn&gt;-&lt;module&gt;-&lt;state&gt;.png</c>.
/// </summary>
public static class TourPlan
{
    public static readonly string[] SettingsSections = ["general", "appearance", "schedule", "undo", "about"];

    /// <summary>
    /// Shots of the shell between the modules and Settings, as (area, state): the Recommendations list opened from the
    /// sidebar. Add a new shell state here and give it a case in <c>TourRunner.ShellShotAsync</c>; the numbering and
    /// the required count follow. (The "helper missing" strip goes here as ("helper", "missing").)
    /// </summary>
    public static readonly (string Area, string State)[] ShellShots =
    [
        ("recommendations", "list"),
    ];

    /// <summary>Shots per module. "review" is the review pane (My Clutter: its review tab; Space Lens: the
    /// selection and the remove confirmation; Tweaks: its own review with the staged changes); "done" only where the
    /// run is part of the tour (Tweaks: the recommended changes applied to the demo data).</summary>
    public static IReadOnlyList<string> StatesFor(ModuleId id) => id switch
    {
        ModuleId.Smart or ModuleId.Cleanup or ModuleId.Tweaks => ["landing", "scanning", "results", "review", "done"],
        _ => ["landing", "scanning", "results", "review"],
    };

    /// <summary>The module name in file names ("smart", "cleanup", …, "tweaks").</summary>
    public static string Slug(ModuleId id) => id.ToString().ToLowerInvariant();

    public static string FileName(int number, string area, string state) => $"{number:00}-{area}-{state}.png";

    /// <summary>Shots that must exist for the tour to pass (the tray flyout is extra: it needs a desktop session).</summary>
    public static int RequiredShots(int onboardingPages) =>
        ModuleCatalog.All.Sum(m => StatesFor(m.Id).Count) + ShellShots.Length + SettingsSections.Length + onboardingPages;
}
