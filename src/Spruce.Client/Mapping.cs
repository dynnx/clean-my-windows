using Spruce.Core.Catalog;
using M = Spruce.Presentation.Models;

namespace Spruce.Client;

/// <summary>Small conversions between Spruce.Core / Spruce.Ipc types and the Presentation models.</summary>
public static class Mapping
{
    public static M.Risk Risk(Risk r) => r switch
    {
        Core.Catalog.Risk.Expert => M.Risk.Expert,
        Core.Catalog.Risk.Moderate => M.Risk.Moderate,
        _ => M.Risk.Safe,
    };

    public static M.ModuleId Module(Module m) => m switch
    {
        Core.Catalog.Module.SmartCare => M.ModuleId.Smart,
        Core.Catalog.Module.Cleanup => M.ModuleId.Cleanup,
        Core.Catalog.Module.Protection => M.ModuleId.Protection,
        Core.Catalog.Module.Performance => M.ModuleId.Performance,
        Core.Catalog.Module.Applications => M.ModuleId.Applications,
        Core.Catalog.Module.Clutter => M.ModuleId.Clutter,
        Core.Catalog.Module.SpaceLens => M.ModuleId.Lens,
        _ => M.ModuleId.Tweaks,
    };

    /// <summary>Restart wording is the view-models' job; they only need "is one needed".</summary>
    public static bool NeedsRestart(Ipc.RestartKind k) => k is Ipc.RestartKind.Reboot or Ipc.RestartKind.SignOut or Ipc.RestartKind.Explorer;

    /// <summary>"Remove Clipchamp" → "Clipchamp", "Turn on Windows Sandbox" → "Windows Sandbox".</summary>
    public static string StripVerb(string name)
    {
        foreach (var verb in new[] { "Remove the ", "Remove ", "Turn on the ", "Turn on " })
            if (name.StartsWith(verb, StringComparison.Ordinal) && name.Length > verb.Length)
                return char.ToUpperInvariant(name[verb.Length]) + name[(verb.Length + 1)..];
        return name;
    }

    /// <summary>Lower-case slug for category ids: "Logs & crash reports" → "logs-crash-reports".</summary>
    public static string Slug(string s)
    {
        var sb = new System.Text.StringBuilder(s.Length);
        foreach (var ch in s.ToLowerInvariant())
        {
            if (char.IsAsciiLetterOrDigit(ch)) sb.Append(ch);
            else if (sb.Length > 0 && sb[^1] != '-') sb.Append('-');
        }
        return sb.ToString().Trim('-');
    }

    public static M.Recommendation Recommendation(Core.Recommendations.Recommendation r) =>
        new(r.Id, r.Title, r.Detail, Module(r.Target), r.Id switch
        {
            "downloads-large" => "downloads",
            "startup-many" => "optimization",
            "defender-signatures" or "defender-realtime-off" => "malware",
            _ => null,
        });
}
