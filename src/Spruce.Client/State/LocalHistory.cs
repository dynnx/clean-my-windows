using Spruce.Presentation.Models;

namespace Spruce.Client.State;

/// <summary>How an entry is undone. JournalRun: a helper journal run, undone by the helper. LocalRun: a run in the
/// user's own journal (per-user tweaks, Store apps), undone here. SplitRun: one change made on both sides
/// ("&lt;helper run&gt;|&lt;local run&gt;"). HeldCleanup: held files moved back (the local hold, the helper's, or both; see
/// <see cref="HeldRef"/>). Startup: the item switched back.</summary>
public enum UndoKind { None, JournalRun, HeldCleanup, Startup, LocalRun, SplitRun }

/// <summary>One line of the user's undo history as stored on disk.</summary>
public sealed record LocalHistoryRecord(
    string Id,
    DateTimeOffset Timestamp,
    ModuleId Module,
    string Title,
    string Detail,
    UndoKind UndoKind = UndoKind.None,
    string? UndoArg = null,
    bool Undone = false)
{
    public bool CanUndo => UndoKind != UndoKind.None;

    public HistoryEntry ToEntry() => new(Id, Timestamp, Module, Title, Detail, CanUndo, Undone);
}

/// <summary>%LocalAppData%\Clean My Windows\history.json, newest first, at most <see cref="MaxEntries"/>.</summary>
public sealed class LocalHistory(string path)
{
    public const int MaxEntries = 500;
    private readonly Lock _gate = new();

    /// <summary>Id for an entry backed by a helper journal run.</summary>
    public static string RunEntryId(string runId) => "run:" + runId;

    /// <summary>Id for an entry backed only by a run in the user's own journal.</summary>
    public static string LocalRunEntryId(string runId) => "lrun:" + runId;

    public IReadOnlyList<LocalHistoryRecord> All()
    {
        lock (_gate) return Load();
    }

    public LocalHistoryRecord Add(LocalHistoryRecord record)
    {
        lock (_gate)
        {
            var list = Load();
            list.RemoveAll(r => r.Id == record.Id);
            list.Insert(0, record);
            if (list.Count > MaxEntries) list.RemoveRange(MaxEntries, list.Count - MaxEntries);
            JsonFile.Write(path, list);
            return record;
        }
    }

    public LocalHistoryRecord? Find(string id)
    {
        lock (_gate) return Load().FirstOrDefault(r => r.Id == id);
    }

    public void MarkUndone(string id)
    {
        lock (_gate)
        {
            var list = Load();
            var i = list.FindIndex(r => r.Id == id);
            if (i < 0) return;
            list[i] = list[i] with { Undone = true };
            JsonFile.Write(path, list);
        }
    }

    private List<LocalHistoryRecord> Load() => JsonFile.Read<List<LocalHistoryRecord>>(path, () => []);
}

/// <summary>When each maintenance task last ran (for "Last run 3 days ago").</summary>
public sealed class MaintenanceDates(string path)
{
    private readonly Lock _gate = new();

    public DateTimeOffset? Get(string id)
    {
        lock (_gate) return Load().TryGetValue(id, out var d) ? d : null;
    }

    public void Set(string id, DateTimeOffset when)
    {
        lock (_gate)
        {
            var map = Load();
            map[id] = when;
            JsonFile.Write(path, map);
        }
    }

    private Dictionary<string, DateTimeOffset> Load() => JsonFile.Read<Dictionary<string, DateTimeOffset>>(path, () => []);
}
