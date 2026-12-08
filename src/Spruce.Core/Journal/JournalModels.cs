using System.Text.Json.Serialization;
using Spruce.Core.Abstractions;

namespace Spruce.Core.Journal;

/// <summary>A registry value in journal-safe form. Exactly one payload field is set, matching Kind.</summary>
public sealed record RegValueData(RegValueKind Kind, ulong? Number = null, string? Text = null, IReadOnlyList<string>? Lines = null, string? Base64 = null)
{
    public static RegValueData From(RegValue v) => v.Kind switch
    {
        RegValueKind.DWord => new(v.Kind, Number: v.Data switch
        {
            uint u => u,
            int i => unchecked((uint)i),
            long l => unchecked((uint)l),
            ulong ul => unchecked((uint)ul),
            _ => Convert.ToUInt32(v.Data, System.Globalization.CultureInfo.InvariantCulture),
        }),
        RegValueKind.QWord => new(v.Kind, Number: v.Data switch
        {
            ulong ul => ul,
            long l => unchecked((ulong)l),
            uint u => u,
            int i => unchecked((ulong)i),
            _ => Convert.ToUInt64(v.Data, System.Globalization.CultureInfo.InvariantCulture),
        }),
        RegValueKind.String or RegValueKind.ExpandString => new(v.Kind, Text: (string)v.Data),
        RegValueKind.MultiString => new(v.Kind, Lines: ((IEnumerable<string>)v.Data).ToArray()),
        RegValueKind.Binary => new(v.Kind, Base64: Convert.ToBase64String((byte[])v.Data)),
        // REG_NONE, REG_LINK, REG_RESOURCE_LIST…: written back as REG_BINARY they would change type, so they are never
        // recorded, and the step that would have to record one fails before it changes anything.
        RegValueKind.Other => throw new NotSupportedException("It holds a registry value of a type Clean My Windows can't record exactly, so it was left as it is."),
        _ => throw new ArgumentOutOfRangeException(nameof(v)),
    };

    public RegValue ToRegValue() => Kind switch
    {
        RegValueKind.DWord => new RegValue(Kind, (uint)(Number ?? 0)),
        RegValueKind.QWord => new RegValue(Kind, Number ?? 0UL),
        RegValueKind.String or RegValueKind.ExpandString => new RegValue(Kind, Text ?? ""),
        RegValueKind.MultiString => new RegValue(Kind, (Lines ?? []).ToArray()),
        RegValueKind.Binary => new RegValue(Kind, Convert.FromBase64String(Base64 ?? "")),
        _ => throw new InvalidDataException($"Unknown registry kind {Kind}"),
    };

    public bool SameAs(RegValueData? other) =>
        other is not null && Kind == other.Kind && Number == other.Number && Text == other.Text && Base64 == other.Base64
        && (Lines ?? []).SequenceEqual(other.Lines ?? []);
}

/// <summary>The state of the one thing a step touches. Recorded before (prior) and after each change.</summary>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "kind")]
[JsonDerivedType(typeof(RegistryValueState), "registryValue")]
[JsonDerivedType(typeof(RegistryKeyState), "registryKey")]
[JsonDerivedType(typeof(ServiceState), "service")]
[JsonDerivedType(typeof(TaskState), "scheduledTask")]
[JsonDerivedType(typeof(AppxState), "appx")]
[JsonDerivedType(typeof(CommandState), "command")]
[JsonDerivedType(typeof(DnsState), "dns")]
[JsonDerivedType(typeof(PowerSettingState), "powerSetting")]
[JsonDerivedType(typeof(FileState), "file")]
public abstract record StepState;

/// <summary>Value null = the value was absent. MissingKeyFrom = the top-most key on the path that did not exist
/// (setting the value creates it, so undo deletes it again); null when the whole key path already existed.</summary>
public sealed record RegistryValueState(RegHive Hive, string Path, string Name, RegValueData? Value, string? MissingKeyFrom) : StepState;

/// <summary>Key existence and its (Default) value. Tree = the key and every key below it with all their values, so undoing a
/// key deletion brings back everything that was under it (null in journals written before trees were captured).</summary>
public sealed record RegistryKeyState(RegHive Hive, string Path, bool Exists, RegValueData? DefaultValue, string? MissingKeyFrom,
    IReadOnlyList<RegKeySnapshot>? Tree = null) : StepState;

/// <summary>One key of a captured tree. SubPath is relative to the step's key ("" = the key itself), parents before children.
/// Security: the key's owner, group and access list as SDDL (null when it couldn't be read, or in journals written
/// before 2026-12-07); undo of a key deletion puts it back (polish plan 0.10).</summary>
public sealed record RegKeySnapshot(string SubPath, IReadOnlyList<RegNamedValue> Values, string? Security = null);

public sealed record RegNamedValue(string Name, RegValueData Value);

/// <summary>Startup null = service not installed.</summary>
public sealed record ServiceState(string Name, ServiceStartup? Startup, bool Running) : StepState;

/// <summary>Enabled null = task not present.</summary>
public sealed record TaskState(string Path, bool? Enabled) : StepState;

public sealed record AppxState(string Package, bool Present, IReadOnlyList<AppxPackage>? Packages) : StepState;

/// <summary>What was run, and what would reverse it (null = irreversible: the restore point is the only way back).
/// AlreadyDone = the step's detect command said the target state already held, so nothing was run and undo has
/// nothing to reverse (a feature the user had enabled themselves is never disabled by undo).</summary>
/// <summary>My Tools (helper only): one adapter's DNS servers, by adapter id. Automatic = DHCP; the server lists are then
/// informational and never written back.</summary>
public sealed record DnsState(string AdapterId, string Name, bool V4Automatic, IReadOnlyList<string> V4Servers, bool V6Automatic,
    IReadOnlyList<string> V6Servers, bool HasV6 = true) : StepState
{
    public static DnsState From(DnsConfig c) => new(c.AdapterId, c.Name, c.V4Automatic, c.V4Servers.ToArray(), c.V6Automatic, c.V6Servers.ToArray(), c.HasV6);
    public DnsConfig ToConfig() => new(AdapterId, Name, V4Automatic, V4Servers, V6Automatic, V6Servers, HasV6);
}

/// <summary>My Tools (helper only): one power setting's plugged-in (AC) index on one scheme (a GUID).</summary>
public sealed record PowerSettingState(string Scheme, string Subgroup, string Setting, uint AcValue) : StepState;

/// <summary>My Tools (helper only): a whole file the helper rewrote (the hosts file). BackupPath: the helper's copy of
/// the content (in its SYSTEM/Administrators-only data folder); Sha256: of that content (hex). Undo writes the copy back.</summary>
public sealed record FileState(string Path, string? BackupPath, string Sha256) : StepState;

public sealed record CommandState(string File, IReadOnlyList<string> RanArgs, IReadOnlyList<string>? ReverseArgs, int TimeoutSeconds,
    bool AlreadyDone = false) : StepState;

// ── Journal lines ──

[JsonPolymorphic(TypeDiscriminatorPropertyName = "type")]
[JsonDerivedType(typeof(RunHeaderRecord), "run")]
[JsonDerivedType(typeof(StepRecord), "step")]
[JsonDerivedType(typeof(StepResultRecord), "result")]
[JsonDerivedType(typeof(UndoneRecord), "undone")]
[JsonDerivedType(typeof(RunEndRecord), "end")]
public abstract record JournalRecord;

/// <summary>Seq orders runs started within the same clock tick. OwnerSid: the account the run was for (null in journals
/// written before owners were recorded). TracksEnd: the run writes a <see cref="RunEndRecord"/> when it finishes, so a
/// run without one was cut short (false in journals written before 2026-12-07, which are never called interrupted).</summary>
public sealed record RunHeaderRecord(string RunId, DateTimeOffset TimeUtc, string Title, long Seq = 0, string? OwnerSid = null,
    bool TracksEnd = false) : JournalRecord;

/// <summary>The run's last line. Written when the engine finishes a run (completed, with errors, or stopped by the user);
/// a run that has none was cut off by a crash, a killed process or a power loss. Interrupted = written at the next start
/// for such a run (<see cref="UndoJournal.MarkInterruptedRuns"/>), or when the run ended on an unexpected error.</summary>
public sealed record RunEndRecord(DateTimeOffset TimeUtc, bool Interrupted = false) : JournalRecord;

/// <summary>Written BEFORE the change is made, so a crash mid-step still leaves the prior state on disk. OnState: the
/// state the step was about to write (turning a step ON: its ON value), when it can be said in advance. Undo of a step
/// that never recorded a result restores only while the target still holds it (null in older journals).</summary>
public sealed record StepRecord(int EntryId, string TweakId, string TweakName, int StepIndex, bool TurnOn,
    StepState Prior, string Description, DateTimeOffset TimeUtc, StepState? OnState = null) : JournalRecord;

/// <summary>Interrupted = the step was stopped or timed out part-way (a program killed, or Stop pressed while it ran): it
/// may have changed some, all or nothing. Read back as Ok = null, so undo never treats it as "failed, nothing to reverse".</summary>
public sealed record StepResultRecord(int EntryId, bool Ok, string? Error, StepState? After, bool Interrupted = false) : JournalRecord;

public sealed record UndoneRecord(int EntryId, DateTimeOffset TimeUtc, bool Ok, string? Error) : JournalRecord;

// ── Read models ──

public sealed record JournalEntry(
    int EntryId,
    string TweakId,
    string TweakName,
    int StepIndex,
    bool TurnOn,
    StepState Prior,
    string Description,
    DateTimeOffset TimeUtc,
    bool? Ok,            // null = no result line (the app stopped mid-step); undo still restores the prior state
    string? Error,
    StepState? After,
    bool Undone,
    DateTimeOffset? UndoneUtc,
    string? UndoError,
    StepState? OnState = null);   // what the step was about to write (see StepRecord.OnState)

/// <summary>Interrupted: the run never finished (no end record, and it isn't running in this process): the helper or
/// the PC stopped part-way. Its journaled steps can be undone like any run's.</summary>
public sealed record JournalRun(string RunId, DateTimeOffset TimeUtc, string Title, IReadOnlyList<JournalEntry> Entries, long Seq = 0, string? OwnerSid = null,
    bool Interrupted = false)
{
    public IEnumerable<string> TweakIds => Entries.Select(e => e.TweakId).Distinct();
    public bool FullyUndone => Entries.Count > 0 && Entries.All(e => e.Undone);
}

/// <summary>Unfinished: the step never recorded a result and the setting no longer holds what it was writing, so it was
/// left alone rather than restored blindly.</summary>
public sealed record UndoFailure(int EntryId, string TweakId, string Error, bool Unfinished = false);

public sealed record UndoResult(string RunId, int Restored, int Skipped, IReadOnlyList<UndoFailure> Failures)
{
    public bool Ok => Failures.Count == 0;
}

/// <summary>
/// How long the journal keeps runs (<see cref="UndoJournal.Prune"/>, run when a new run begins):
/// <list type="bullet">
/// <item>a run older than <see cref="MaxAge"/> (default one year) is removed, whatever it holds;</item>
/// <item>a run that is not one of the newest <see cref="KeepRuns"/> (default 200) is removed once it has nothing left to
/// undo (every step undone, or no steps);</item>
/// <item>every other run is kept: a run that still has a step that isn't undone is never removed before it is
/// <see cref="MaxAge"/> old, because undo, turning a toggle off (its prior state) and "another tweak holds this
/// setting" all read it;</item>
/// <item>a run still running in this process is never removed.</item>
/// </list>
/// </summary>
public sealed record JournalRetention(int KeepRuns, TimeSpan MaxAge)
{
    public static JournalRetention Default { get; } = new(200, TimeSpan.FromDays(365));
}
