using Spruce.Core.Abstractions;
using Spruce.Core.Catalog;

namespace Spruce.Core.Journal;

/// <summary>
/// Checks a journal entry against the catalogue before Spruce acts on it. The client's journal lives in the user's own
/// %LocalAppData%, which any program the user runs can write; when Spruce runs as administrator, acting on a planted
/// record would hand that program admin rights (run its exe as an "undo", write its values to HKLM). So every entry
/// used for undo, turning a toggle off, or deciding what another tweak holds must describe exactly the catalogue step
/// it claims to be: the same tweak and step, the same registry value or key, service, task or Store app, and for a
/// command the catalogue's own program and arguments. With <c>perUserOnly</c> (the client) it must also act on the
/// account's own settings only: HKCU, a Store app, or a catalogue command; never HKLM, a service or a task.
/// The helper's journal is SYSTEM/Administrators-only and needs no such check.
/// </summary>
public static class JournalTrust
{
    public const string Mismatch =
        "This history entry doesn't match the Clean My Windows catalogue (it may have been changed outside Clean My Windows, or it is from an older catalogue), so it was not used.";

    /// <summary>A refusal function for <see cref="UndoJournal.EntryRefusal"/>: <paramref name="tweak"/> gives the
    /// catalogue's definition of a tweak id as this journal runs it (null = not run from here).</summary>
    public static Func<JournalEntry, string?> MatchCatalog(Func<string, TweakDefinition?> tweak, bool perUserOnly) =>
        e => Refusal(e, tweak(e.TweakId), perUserOnly);

    public static string? Refusal(JournalEntry e, TweakDefinition? t, bool perUserOnly)
    {
        if (t is null || e.StepIndex < 0 || e.StepIndex >= t.Steps.Count) return Mismatch;
        var step = t.Steps[e.StepIndex];
        if (!Matches(step, e.Prior)) return Mismatch;
        if (e.After is { } after && !Matches(step, after, afterState: true)) return Mismatch;
        if (perUserOnly && e.Prior is ServiceState or TaskState) return Mismatch;
        if (perUserOnly && e.Prior is RegistryValueState { Hive: not RegHive.HKCU } or RegistryKeyState { Hive: not RegHive.HKCU }) return Mismatch;
        return null;
    }

    private static bool Matches(TweakStep step, StepState s, bool afterState = false) => (step, s) switch
    {
        (RegistryStep r, RegistryValueState v) => r.Hive == v.Hive && SamePath(r.Path, v.Path) && string.Equals(r.Name, v.Name, StringComparison.OrdinalIgnoreCase),
        (RegistryKeyStep k, RegistryKeyState v) => k.Hive == v.Hive && SamePath(k.Path, v.Path),
        (ServiceStep x, ServiceState v) => string.Equals(x.Name, v.Name, StringComparison.OrdinalIgnoreCase),
        (ScheduledTaskStep x, TaskState v) => string.Equals(x.Path, v.Path, StringComparison.OrdinalIgnoreCase),
        (AppxStep x, AppxState v) => string.Equals(x.Package, v.Package, StringComparison.OrdinalIgnoreCase),
        // ON records ran Args with UndoArgs as the reverse; OFF records the other way round.
        (CommandStep c, CommandState v) => !afterState && string.Equals(c.File, v.File, StringComparison.Ordinal) && c.TimeoutSeconds == v.TimeoutSeconds
            && ((Same(v.RanArgs, c.Args) && Same(v.ReverseArgs, c.UndoArgs)) || (Same(v.RanArgs, c.UndoArgs ?? []) && Same(v.ReverseArgs, c.Args))),
        _ => false,
    };

    private static bool SamePath(string a, string b) =>
        string.Equals(a.Replace('/', '\\').Trim('\\'), b.Replace('/', '\\').Trim('\\'), StringComparison.OrdinalIgnoreCase);

    private static bool Same(IReadOnlyList<string>? a, IReadOnlyList<string>? b) =>
        a is null ? b is null : b is not null && a.SequenceEqual(b, StringComparer.Ordinal);
}
