using System.Text.Json;
using System.Text.Json.Serialization;
using Spruce.Core.Abstractions;

namespace Spruce.Core.Catalog;

// The catalogue format. Files: catalog/tweaks/*.json (each file = JSON array of TweakDefinition)
// and catalog/junk/*.json (each file = JSON array of JunkRule). Property names are camelCase in JSON.
// Full description with examples: docs/CATALOG.md

public enum Module { SmartCare, Cleanup, Protection, Performance, Applications, Clutter, SpaceLens, Tweaks }
public enum Risk { Safe, Moderate, Expert }
/// <summary>Toggle: has an on/off state that can be read. Action: a one-off job (flush DNS, run SFC).</summary>
public enum TweakKind { Toggle, Action }
public enum RestartNeed { None, Explorer, SignOut, Reboot }

public sealed record SourceRef(string Repo, string? Id);   // repo: "vukilis" | "spruce". Never "winhance" for copied data.
/// <summary>DesktopOnly: not offered on laptops/tablets (hibernate is a laptop's safety net when the battery runs flat).</summary>
public sealed record OsRange(int? MinBuild, int? MaxBuild, bool? LaptopOnly, bool? DesktopOnly = null);

public sealed record TweakDefinition
{
    public required string Id { get; init; }                 // dotted, unique: "privacy.telemetry"
    public required Module Module { get; init; }
    public required string Group { get; init; }              // section heading in the UI: "Privacy", "Taskbar"
    public required string Name { get; init; }               // sentence case, says what turning it ON does
    public required string Description { get; init; }        // one or two plain sentences
    public required Risk Risk { get; init; }
    public required TweakKind Kind { get; init; }
    public RestartNeed Restart { get; init; } = RestartNeed.None;
    public bool NeedsAdmin { get; init; } = true;
    public OsRange? Os { get; init; }
    public SourceRef? Source { get; init; }
    public string? Warning { get; init; }                    // required when Risk = Expert
    public IReadOnlyList<string> Presets { get; init; } = []; // "gentle" | "balanced" | "thorough"
    public required IReadOnlyList<TweakStep> Steps { get; init; }
}

[JsonPolymorphic(TypeDiscriminatorPropertyName = "type")]
[JsonDerivedType(typeof(RegistryStep), "registry")]
[JsonDerivedType(typeof(RegistryKeyStep), "registryKey")]
[JsonDerivedType(typeof(ServiceStep), "service")]
[JsonDerivedType(typeof(ScheduledTaskStep), "scheduledTask")]
[JsonDerivedType(typeof(AppxStep), "appx")]
[JsonDerivedType(typeof(CommandStep), "command")]
public abstract record TweakStep;

/// <summary>Sets a value when ON. Undo restores whatever was there before (recorded in the journal).
/// If OffValue is given, turning OFF writes it; if OffDelete, turning OFF deletes the value; otherwise OFF = journal restore.</summary>
public sealed record RegistryStep(RegHive Hive, string Path, string Name, Abstractions.RegValueKind ValueKind, JsonElement Value,
    JsonElement? OffValue = null, bool OffDelete = false) : TweakStep;

/// <summary>Ensures a key exists (Present=true) or is absent (Present=false) when ON.</summary>
public sealed record RegistryKeyStep(RegHive Hive, string Path, bool Present, string? DefaultValue = null) : TweakStep;

public sealed record ServiceStep(string Name, Abstractions.ServiceStartup Startup, bool StopNow = false) : TweakStep;

public sealed record ScheduledTaskStep(string Path, bool Enabled) : TweakStep;

/// <summary>Removes a Store app when ON. Undo reinstalls it from the Store.</summary>
public sealed record AppxStep(string Package) : TweakStep;

/// <summary>Runs a fixed program with fixed arguments. Use only when no declarative step fits.
/// UndoArgs null = cannot be undone (the engine then requires a restore point first).
/// DetectArgs: exit code 0 = ON, 1 = OFF, anything else (or a timeout) = can't tell. Required on toggles.</summary>
public sealed record CommandStep(string File, IReadOnlyList<string> Args, IReadOnlyList<string>? UndoArgs = null,
    IReadOnlyList<string>? DetectArgs = null, int TimeoutSeconds = 120) : TweakStep;

public enum JunkHandler { Files, RecycleBin, ComponentStore, DeliveryOptimization, WindowsOld }

public sealed record JunkRule
{
    public required string Id { get; init; }                // "junk.windows-temp"
    public required string Name { get; init; }              // "Windows temporary files"
    public required string Group { get; init; }             // "System junk", "Browser caches", "App caches", "Logs & crash reports"
    public required string Description { get; init; }
    public required Risk Risk { get; init; }
    public JunkHandler Handler { get; init; } = JunkHandler.Files;
    public IReadOnlyList<string> Paths { get; init; } = [];  // env vars + '*' segments allowed (IFileSystem.ExpandDirectoryGlob)
    public string Pattern { get; init; } = "*";
    public bool Recursive { get; init; } = true;
    public int MinAgeHours { get; init; } = 0;              // skip files newer than this (in-use temp files)
    public bool NeedsAdmin { get; init; }
    public bool ClosesApp { get; init; }                    // app must be closed (browser caches)
    public string? AppProcess { get; init; }                // e.g. "chrome" — skip while running
    public bool DefaultSelected { get; init; } = true;
    /// <summary>Skipped while Windows waits for a restart (an update staged in SoftwareDistribution may still be needed).</summary>
    public bool WaitsForRestart { get; init; }
    /// <summary>Whether cleaned files go to the 7-day hold (true) or are deleted at once (false). Every catalog rule sets
    /// it (a catalog test checks); only <c>files</c> rules can be held. Null (a rule built in code without it) is
    /// treated as held for a files rule: the safer choice. See <see cref="Cleanup.JunkHolding"/>.</summary>
    public bool? Hold { get; init; }
    public SourceRef? Source { get; init; }
}
