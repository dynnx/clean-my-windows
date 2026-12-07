using Spruce.Core.Abstractions;
using Spruce.Core.Catalog;

namespace Spruce.Client.Helper;

/// <summary>Where a catalog tweak runs.</summary>
internal enum TweakRoute
{
    /// <summary>Everything in the SYSTEM helper (machine-wide registry, services, tasks, DISM…).</summary>
    Helper,
    /// <summary>Everything here, as the signed-in user, through Spruce.Core's TweakEngine and the user's own journal.</summary>
    Local,
    /// <summary>The Store-app steps here as the user; the rest in the helper (privacy.copilot, privacy.windows-ai).</summary>
    Split,
}

/// <summary>
/// Which side runs a tweak. Store apps belong to one account and the helper (LocalSystem) would see SYSTEM's packages,
/// so every <see cref="AppxStep"/> runs in the user's own process. Tweaks the catalog marks <c>needsAdmin: false</c> whose
/// steps all act on the user's own account (HKCU registry, a per-user command, a Store app) run here too: from SYSTEM,
/// a command's "current user" would be SYSTEM and the helper refuses them.
/// </summary>
internal static class TweakRouting
{
    public static TweakRoute Route(TweakDefinition t)
    {
        if (t.Steps.Count == 0) return TweakRoute.Helper;
        if (t.Steps.All(s => s is AppxStep)) return TweakRoute.Local;
        if (!t.NeedsAdmin && t.Steps.All(RunsAsUser)) return TweakRoute.Local;
        return t.Steps.Any(s => s is AppxStep) ? TweakRoute.Split : TweakRoute.Helper;
    }

    private static bool RunsAsUser(TweakStep s) =>
        s is RegistryStep { Hive: RegHive.HKCU } or RegistryKeyStep { Hive: RegHive.HKCU } or CommandStep or AppxStep;

    /// <summary>What runs here: the whole tweak for <see cref="TweakRoute.Local"/>, only its Store-app steps for
    /// <see cref="TweakRoute.Split"/> (the same id, so the user's journal keeps one history per tweak; step indexes
    /// count within this slice, which never changes for a given catalog).</summary>
    public static TweakDefinition UserPart(TweakDefinition t) =>
        Route(t) == TweakRoute.Split ? t with { Steps = t.Steps.Where(s => s is AppxStep).ToList() } : t;

    /// <summary>The helper's refusal for a Store-app step (Spruce.Helper NotInServiceAppx.Reason, behind "Couldn't read
    /// the current state: "). A split tweak's helper outcome fails with exactly this for its Store-app steps; those
    /// steps are the ones that run here instead. A drift test in Spruce.Client.Tests checks the helper still says it.</summary>
    internal const string HelperAppxRefusal =
        "Store apps belong to your account; the Clean My Windows helper (which runs as SYSTEM) can't see or remove them.";

    /// <summary>True when the helper's error for a split tweak names nothing but its Store-app steps, so the helper's
    /// part (registry, services) went through. Anything else, or a message cut short, counts as a real failure.</summary>
    public static bool OnlyAppxRefused(string? error)
    {
        if (string.IsNullOrWhiteSpace(error) || !error.Contains(HelperAppxRefusal, StringComparison.Ordinal)) return false;
        var rest = error.Replace("Couldn't read the current state: " + HelperAppxRefusal, "", StringComparison.Ordinal)
            .Replace(HelperAppxRefusal, "", StringComparison.Ordinal)
            .Replace(";", "", StringComparison.Ordinal);
        return rest.Trim().Length == 0;
    }
}
