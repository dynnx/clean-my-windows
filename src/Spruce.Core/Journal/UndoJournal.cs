using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Spruce.Core.Abstractions;
using Spruce.Core.Engine;

namespace Spruce.Core.Journal;

/// <summary>
/// Append-only journal of tweak runs. One JSON-lines file per run ("run-&lt;id&gt;.jsonl") in the journal folder
/// (%ProgramData%\Clean My Windows\journal on Windows). Lines are only ever added: each record is appended to the end of its run
/// file and written through to the disk (FileOptions.WriteThrough, then Flush(true)) before the call returns, so a step's
/// prior state is on the disk before the step is applied. A crash part-way through a write can leave a torn last line;
/// reading skips it, and the next record written to that file starts on a new line so it is never glued to the torn one.
/// Lookups by tweak step and by target (<see cref="FindPriorForTurningOff"/>, <see cref="HeldByOtherTweak"/>,
/// <see cref="SpruceChanged"/>, <see cref="LatestCommandOn"/>) use an index of which runs touch what, and each run's
/// read model is cached until a record is added to it. Old runs are removed by <see cref="Prune"/> (see
/// <see cref="JournalRetention"/>), which <see cref="BeginRun"/> calls. Thread-safe.
/// </summary>
public sealed class UndoJournal
{
    public static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase, allowIntegerValues: false) },
        WriteIndented = false,
    };

    private static readonly UTF8Encoding Utf8 = new(false);

    private readonly string _dir;
    private readonly TimeProvider _clock;
    private readonly Lock _gate = new();
    private readonly Dictionary<string, List<JournalRecord>> _runs = new(StringComparer.Ordinal);
    /// <summary>Runs begun by this instance that haven't ended yet: running now, so not interrupted.</summary>
    private readonly HashSet<string> _open = new(StringComparer.Ordinal);
    /// <summary>Runs whose file may end part-way through a line (read that way, or a write to it failed): the next
    /// record starts with a line break.</summary>
    private readonly HashSet<string> _torn = new(StringComparer.Ordinal);
    private readonly Dictionary<string, int> _lastEntryId = new(StringComparer.Ordinal);
    /// <summary>Read model of each run, dropped when a record is added to the run (or its open state changes).</summary>
    private readonly Dictionary<string, BuiltRun> _built = new(StringComparer.Ordinal);
    /// <summary>Which runs have a step for (tweak, step index), and which have a step on a target (<see cref="TargetKey"/>).
    /// A step record never changes once written, so these only grow (until a reload or prune).</summary>
    private readonly Dictionary<(string TweakId, int Step), HashSet<string>> _runsByStep = new();
    private readonly Dictionary<string, HashSet<string>> _runsByTarget = new(StringComparer.Ordinal);
    /// <summary>Run ids newest first (null = sort again); a run's place depends only on its header.</summary>
    private List<string>? _order;
    private Dictionary<string, int>? _rank;

    private sealed record BuiltRun(JournalRun Run,
        Dictionary<(string TweakId, int Step), List<JournalEntry>> ByStep,
        Dictionary<string, List<JournalEntry>> ByTarget);

    public string Directory => _dir;

    /// <summary>Why an entry may not be acted on (null = it may). Entries it refuses are never undone, never used as the
    /// prior for turning a toggle off, and never count as another tweak holding a setting. The client sets it
    /// (<see cref="JournalTrust"/>): its journal is in a folder the user's programs can write.</summary>
    public Func<JournalEntry, string?>? EntryRefusal { get; init; }

    /// <summary>How long runs are kept (see <see cref="JournalRetention"/>).</summary>
    public JournalRetention Retention { get; init; } = JournalRetention.Default;

    private bool Refused(JournalEntry e) => EntryRefusal?.Invoke(e) is not null;

    public UndoJournal(string directory, TimeProvider? clock = null)
    {
        _dir = directory;
        _clock = clock ?? TimeProvider.System;
        System.IO.Directory.CreateDirectory(_dir);
        Reload();
    }

    /// <summary>Re-reads every run file from disk. Unreadable lines (a torn last line, a damaged one) are skipped, not fatal.</summary>
    public void Reload()
    {
        lock (_gate)
        {
            _runs.Clear(); // _open is kept: a run this process began is still running
            _torn.Clear();
            _lastEntryId.Clear();
            InvalidateAllLocked();
            foreach (var tmp in System.IO.Directory.EnumerateFiles(_dir, "*.tmp")) TryDelete(tmp); // left by older versions
            foreach (var file in System.IO.Directory.EnumerateFiles(_dir, "run-*.jsonl"))
            {
                var text = File.ReadAllText(file, Encoding.UTF8);
                var records = new List<JournalRecord>();
                foreach (var raw in text.Split('\n'))
                {
                    var line = raw.TrimEnd('\r');
                    if (string.IsNullOrWhiteSpace(line)) continue;
                    JournalRecord? rec;
                    try { rec = JsonSerializer.Deserialize<JournalRecord>(line, Json); }
                    catch (JsonException) { continue; }
                    if (rec is null) continue;
                    records.Add(rec);
                }
                if (records.FirstOrDefault() is RunHeaderRecord header)
                {
                    _runs[header.RunId] = records;
                    if (text.Length > 0 && text[^1] != '\n') _torn.Add(header.RunId);
                    _lastEntryId[header.RunId] = records.OfType<StepRecord>().Select(r => r.EntryId).DefaultIfEmpty(0).Max();
                    foreach (var step in records.OfType<StepRecord>()) IndexLocked(header.RunId, step);
                }
            }
        }
    }

    public string BeginRun(string title, string? ownerSid = null)
    {
        var now = _clock.GetUtcNow();
        var id = now.UtcDateTime.ToString("yyyyMMdd-HHmmss", System.Globalization.CultureInfo.InvariantCulture)
                 + "-" + Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(3));
        lock (_gate)
        {
            PruneLocked();
            var seq = _runs.Values.Select(r => r.FirstOrDefault() is RunHeaderRecord h ? h.Seq : 0).DefaultIfEmpty(0).Max() + 1;
            _runs[id] = [];
            _lastEntryId[id] = 0;
            try { AppendLocked(id, new RunHeaderRecord(id, now, title, seq, ownerSid, TracksEnd: true)); }
            catch
            {
                _runs.Remove(id);
                _lastEntryId.Remove(id);
                _torn.Remove(id);
                throw;
            }
            _open.Add(id);
            InvalidateRunLocked(id);
            _order = null;
        }
        return id;
    }

    /// <summary>Writes the run's end record (polish plan 0.8). A run without one is shown as interrupted once this process
    /// is gone. <paramref name="interrupted"/>: the run ended on an unexpected error rather than finishing.</summary>
    public void EndRun(string runId, bool interrupted = false)
    {
        lock (_gate)
        {
            if (!_runs.ContainsKey(runId) || HasEndLocked(runId)) { if (_open.Remove(runId)) InvalidateRunLocked(runId); return; }
            AppendLocked(runId, new RunEndRecord(_clock.GetUtcNow(), interrupted));
            _open.Remove(runId);
            InvalidateRunLocked(runId);
        }
    }

    /// <summary>At start (the helper's, or the app's for its own journal): every run that tracks its end, has none and
    /// isn't running in this process was cut short. Each gets an end record saying so, so it stays marked even if the
    /// journal is later read by another process. Returns their ids.</summary>
    public IReadOnlyList<string> MarkInterruptedRuns()
    {
        lock (_gate)
        {
            var found = new List<string>();
            foreach (var (id, records) in _runs)
            {
                if (_open.Contains(id) || records.FirstOrDefault() is not RunHeaderRecord { TracksEnd: true } || HasEndLocked(id)) continue;
                found.Add(id);
            }
            foreach (var id in found)
            {
                try { AppendLocked(id, new RunEndRecord(_clock.GetUtcNow(), Interrupted: true)); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } // still read as interrupted
            }
            return found;
        }
    }

    private bool HasEndLocked(string runId) => _runs.TryGetValue(runId, out var r) && r.OfType<RunEndRecord>().Any();

    /// <summary>Records a step's prior state. Call BEFORE making the change. Returns the entry id. <paramref name="onState"/>:
    /// what the step is about to write, when known (see <see cref="StepRecord.OnState"/>).</summary>
    public int AppendStep(string runId, string tweakId, string tweakName, int stepIndex, bool turnOn, StepState prior, string description,
        StepState? onState = null)
    {
        lock (_gate)
        {
            RunRecords(runId);
            var entryId = _lastEntryId.GetValueOrDefault(runId) + 1;
            AppendLocked(runId, new StepRecord(entryId, tweakId, tweakName, stepIndex, turnOn, prior, description, _clock.GetUtcNow(), onState));
            return entryId;
        }
    }

    public void AppendResult(string runId, int entryId, bool ok, string? error, StepState? after)
    {
        lock (_gate) AppendLocked(runId, new StepResultRecord(entryId, ok, error, after));
    }

    /// <summary>The step was cut off part-way (stopped, or its program timed out and was killed): outcome unknown.</summary>
    public void AppendInterrupted(string runId, int entryId, string error)
    {
        lock (_gate) AppendLocked(runId, new StepResultRecord(entryId, false, error, null, Interrupted: true));
    }

    public void MarkUndone(string runId, int entryId, bool ok, string? error)
    {
        lock (_gate) AppendLocked(runId, new UndoneRecord(entryId, _clock.GetUtcNow(), ok, error));
    }

    /// <summary>All runs, newest first. Ordered by Seq (it only ever grows), not by the clock: the clock can go back
    /// (a dead CMOS battery, a manual change, RealTimeIsUniversal) and an older run must never sort as newer.
    /// Journals written before Seq existed (Seq 0) fall back to their time.</summary>
    public IReadOnlyList<JournalRun> ListRuns()
    {
        lock (_gate)
            return OrderLocked().Select(id => BuiltLocked(id)?.Run).OfType<JournalRun>().ToList();
    }

    public JournalRun? GetRun(string runId)
    {
        lock (_gate) return BuiltLocked(runId)?.Run;
    }

    /// <summary>
    /// The prior state Clean My Windows recorded the last time it turned this step ON, skipping records whose prior was
    /// already the ON state (re-applying). Null when Clean My Windows never changed it.
    /// A failed step still counts when it is not a command: a service step can change the startup type and then fail
    /// to stop the service, and its prior is the only record of what the startup type was.
    /// Per-user (HKCU) priors only count for the same account (<paramref name="ownerSid"/>): one user's settings are
    /// never written into another user's hive.
    /// </summary>
    public StepState? FindPriorForTurningOff(string tweakId, int stepIndex, Func<StepState, bool> isOnState, string? ownerSid = null)
    {
        foreach (var (run, e) in NewestFirst(tweakId, stepIndex))
        {
            if (e.TweakId != tweakId || e.StepIndex != stepIndex || e.Undone || Refused(e)) continue;
            if (e.Ok == false && e.Prior is CommandState) continue;
            if (IsPerUser(e.Prior) && !string.Equals(run.OwnerSid, ownerSid, StringComparison.OrdinalIgnoreCase)) continue;
            if (!e.TurnOn) return null; // a later OFF already happened; anything older is stale
            if (!isOnState(e.Prior)) return e.Prior;
        }
        return null;
    }

    /// <summary>The newest record that decides whether Clean My Windows' own run of this command step still stands: an ON
    /// (not undone, not refused, not one that failed outright), or an OFF that never finished (Ok null). Null when there
    /// is none or a finished OFF came later: the state, if any, was set outside Clean My Windows. Commands act on the
    /// machine, so the run's account doesn't matter.</summary>
    public JournalEntry? LatestCommandOn(string tweakId, int stepIndex)
    {
        foreach (var (_, e) in NewestFirst(tweakId, stepIndex))
        {
            if (e.TweakId != tweakId || e.StepIndex != stepIndex || e.Undone || Refused(e) || e.Prior is not CommandState) continue;
            if (e.Ok == false) continue;     // failed outright: changed nothing, look further back
            // An ON decides; so does an OFF that never finished (returned, so the caller can say so). An OFF that
            // finished means nothing of ours is on now.
            return e.TurnOn || e.Ok is null ? e : null;
        }
        return null;
    }

    /// <summary>
    /// Whether another tweak Clean My Windows turned ON (and that is still on: its newest record for this target is an ON that
    /// wasn't undone) changed the same thing <paramref name="target"/> describes (the same registry value or key,
    /// service, task or Store app). Turning this tweak off then leaves it alone: privacy.copilot and privacy.windows-ai
    /// both set TurnOffWindowsCopilot, and turning one off must not switch Copilot back on under the other.
    /// </summary>
    public string? HeldByOtherTweak(string tweakId, StepState target, string? ownerSid = null)
    {
        var key = TargetKey(target);
        if (key is null) return null;
        var seen = new HashSet<string>(StringComparer.Ordinal) { tweakId };
        foreach (var (run, e) in NewestFirst(key))
        {
            if (seen.Contains(e.TweakId) || TargetKey(e.Prior) != key || Refused(e)) continue;
            if (IsPerUser(e.Prior) && !string.Equals(run.OwnerSid, ownerSid, StringComparison.OrdinalIgnoreCase)) continue;
            seen.Add(e.TweakId);
            // Only while the value is still what that tweak left: if this tweak overwrote it later (prefer-ipv4 on,
            // then ipv6-off on), turning this one off must put the other tweak's value back.
            if (e.TurnOn && !e.Undone && e.Ok != false && e.After is { } left && SameTargetState(left, target)) return e.TweakName;
        }
        return null;
    }

    /// <summary>Whether a Clean My Windows run (any tweak, not undone) really changed the target <paramref name="target"/> describes:
    /// an ON whose after-state differs from its prior. A value that was already there when Clean My Windows "applied" it (set by
    /// Group Policy or Intune) doesn't count, so turning a policy off never deletes what the organisation set.</summary>
    public bool SpruceChanged(StepState target, string? ownerSid = null)
    {
        var key = TargetKey(target);
        if (key is null) return false;
        foreach (var (run, e) in NewestFirst(key))
        {
            if (!e.TurnOn || e.Undone || e.Ok == false || TargetKey(e.Prior) != key || Refused(e)) continue;
            if (IsPerUser(e.Prior) && !string.Equals(run.OwnerSid, ownerSid, StringComparison.OrdinalIgnoreCase)) continue;
            if (e.After is { } after && !SameTargetState(e.Prior, after)) return true;
        }
        return false;
    }

    /// <summary>Before and after are the same in every way undo could restore (keys excluded: their trees can differ).</summary>
    private static bool NothingChanged(StepState prior, StepState after) => (prior, after) switch
    {
        (RegistryValueState x, RegistryValueState y) => SameTargetState(x, y) && x.MissingKeyFrom == y.MissingKeyFrom,
        (ServiceState x, ServiceState y) => x.Startup == y.Startup && x.Running == y.Running,
        (TaskState x, TaskState y) => x.Enabled == y.Enabled,
        (AppxState x, AppxState y) => x.Present == y.Present,
        _ => false,
    };

    private static bool SameTargetState(StepState a, StepState b) => (a, b) switch
    {
        (RegistryValueState x, RegistryValueState y) => x.Value is null ? y.Value is null : x.Value.SameAs(y.Value),
        (RegistryKeyState x, RegistryKeyState y) => x.Exists == y.Exists,
        (ServiceState x, ServiceState y) => x.Startup == y.Startup,
        (TaskState x, TaskState y) => x.Enabled == y.Enabled,
        (AppxState x, AppxState y) => x.Present == y.Present,
        _ => false,
    };

    private static string? TargetKey(StepState s) => s switch
    {
        RegistryValueState v => $"v|{v.Hive}|{v.Path.Trim('\\')}|{v.Name}".ToUpperInvariant(),
        RegistryKeyState k => $"k|{k.Hive}|{k.Path.Trim('\\')}".ToUpperInvariant(),
        ServiceState svc => $"s|{svc.Name}".ToUpperInvariant(),
        TaskState t => $"t|{t.Path}".ToUpperInvariant(),
        AppxState a => $"a|{a.Package}".ToUpperInvariant(),
        _ => null,
    };

    /// <summary>True for state that lives in one account's hive (HKCU), as opposed to the machine.</summary>
    public static bool IsPerUser(StepState s) => s switch
    {
        RegistryValueState v => v.Hive == RegHive.HKCU,
        RegistryKeyState k => k.Hive == RegHive.HKCU,
        _ => false,
    };

    // ── Undo ──

    /// <summary>Undoes every not-yet-undone entry of a run, newest first.</summary>
    public Task<UndoResult> UndoRunAsync(string runId, SystemAccess sys, IProgress<double>? progress = null, CancellationToken ct = default) =>
        UndoAsync(runId, null, sys, progress, ct);

    /// <summary>Undoes one tweak's entries in a run, newest first.</summary>
    public Task<UndoResult> UndoTweakAsync(string runId, string tweakId, SystemAccess sys, IProgress<double>? progress = null, CancellationToken ct = default) =>
        UndoAsync(runId, tweakId, sys, progress, ct);

    private async Task<UndoResult> UndoAsync(string runId, string? tweakId, SystemAccess sys, IProgress<double>? progress, CancellationToken ct)
    {
        var run = GetRun(runId) ?? throw new KeyNotFoundException($"No journal run {runId}");
        var todo = run.Entries.Where(e => tweakId is null || e.TweakId == tweakId).OrderByDescending(e => e.EntryId).ToList();
        var failures = new List<UndoFailure>();
        int restored = 0, skipped = 0, done = 0;
        foreach (var e in todo)
        {
            ct.ThrowIfCancellationRequested();
            if (e.Undone) { skipped++; continue; }
            if (EntryRefusal?.Invoke(e) is { } refusal)
            {
                failures.Add(new UndoFailure(e.EntryId, e.TweakId, refusal));
                progress?.Report(++done / (double)todo.Count);
                continue;
            }
            if (e.After is { } same && NothingChanged(e.Prior, same))
            {
                // The step left things exactly as it found them (an OFF that left a value another tweak still holds):
                // nothing to put back, and a later change by the user is not this run's to report.
                MarkUndone(runId, e.EntryId, true, null);
                restored++;
                progress?.Report(++done / (double)todo.Count);
                continue;
            }
            try
            {
                // A step with no recorded result (the helper or the PC stopped while it ran) may or may not have changed
                // anything (polish plan 0.8). It is put back only while the target still holds exactly what the step was
                // writing; when it still holds the old state, nothing happened and there is nothing to put back.
                // Anything else may be someone else's change since, so it is left alone and reported. Commands keep their
                // own rule in StepOps (never reversed blindly).
                if (e.Ok is null && e.Prior is not CommandState)
                {
                    if (StepOps.Holds(e.Prior, sys) == true)
                    {
                        MarkUndone(runId, e.EntryId, true, null);
                        restored++;
                        progress?.Report(++done / (double)todo.Count);
                        continue;
                    }
                    if (!(e.TurnOn && e.OnState is { } on && StepOps.Holds(on, sys) == true))
                        throw new UnfinishedStepException($"{e.Description}: this step didn't finish (Clean My Windows or the PC stopped while it ran), "
                            + "and the setting no longer holds the value it was writing, so it was left as it is. Use the restore point made before the run if something looks wrong.");
                }
                // Undo never overwrites a change made after this run: if the setting no longer looks the way this run
                // left it, it is left alone and reported (the user can still use System Restore).
                if (e.After is { } left && StepOps.StillAsLeft(left, sys) == false)
                    throw new InvalidOperationException($"{e.Description}: changed since this run (by you, Windows or another program), so it was left as it is.");
                // Another tweak that is still on set the same thing to the same value (copilot / windows-ai both set
                // TurnOffWindowsCopilot): undoing this run must not switch it back under that tweak.
                if (e.TurnOn && e.After is { } held && HeldByOtherTweak(e.TweakId, held, run.OwnerSid) is { } other)
                    throw new InvalidOperationException($"{e.Description}: left as it is, because \"{other}\" is still on and uses the same setting. Turn that off first.");
                await StepOps.RestoreAsync(e.Prior, e.Ok, sys, ct, after: e.After).ConfigureAwait(false);
                MarkUndone(runId, e.EntryId, true, null);
                restored++;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                failures.Add(new UndoFailure(e.EntryId, e.TweakId, ex.Message, Unfinished: ex is UnfinishedStepException));
                MarkUndone(runId, e.EntryId, false, ex.Message);
            }
            progress?.Report(++done / (double)todo.Count);
        }
        return new UndoResult(runId, restored, skipped, failures);
    }

    // ── internals ──

    private List<JournalRecord> RunRecords(string runId) =>
        _runs.TryGetValue(runId, out var r) ? r : throw new KeyNotFoundException($"No journal run {runId}");

    private void AppendLocked(string runId, JournalRecord rec)
    {
        var records = RunRecords(runId);
        var line = JsonSerializer.Serialize(rec, Json);
        var path = Path.Combine(_dir, $"run-{runId}.jsonl");
        // A torn last line (a crash part-way through a write) must not swallow this record: start on a new line.
        var bytes = Utf8.GetBytes((_torn.Contains(runId) ? "\n" : "") + line + "\n");
        try
        {
            using var fs = new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.Read, 4096, FileOptions.WriteThrough);
            fs.Write(bytes);
            fs.Flush(true); // on the disk before the step it records is applied
        }
        catch
        {
            _torn.Add(runId); // some of it may have been written
            throw;
        }
        _torn.Remove(runId);
        records.Add(rec);
        if (rec is StepRecord step)
        {
            _lastEntryId[runId] = Math.Max(_lastEntryId.GetValueOrDefault(runId), step.EntryId);
            IndexLocked(runId, step);
        }
        InvalidateRunLocked(runId);
    }

    private void IndexLocked(string runId, StepRecord step)
    {
        var byStep = (step.TweakId, step.StepIndex);
        if (!_runsByStep.TryGetValue(byStep, out var runs)) _runsByStep[byStep] = runs = new(StringComparer.Ordinal);
        runs.Add(runId);
        if (TargetKey(step.Prior) is not { } key) return;
        if (!_runsByTarget.TryGetValue(key, out var byTarget)) _runsByTarget[key] = byTarget = new(StringComparer.Ordinal);
        byTarget.Add(runId);
    }

    private void InvalidateRunLocked(string runId) => _built.Remove(runId);

    private void InvalidateAllLocked()
    {
        _built.Clear();
        _runsByStep.Clear();
        _runsByTarget.Clear();
        _order = null;
        _rank = null;
    }

    /// <summary>Run ids newest first, as <see cref="ListRuns"/> orders them.</summary>
    private List<string> OrderLocked()
    {
        if (_order is not null) return _order;
        _order = _runs
            .Select(kv => (Id: kv.Key, Header: kv.Value.FirstOrDefault() as RunHeaderRecord))
            .Where(x => x.Header is not null)
            .OrderByDescending(x => x.Header!.Seq).ThenByDescending(x => x.Header!.TimeUtc)
            .Select(x => x.Id).ToList();
        _rank = new Dictionary<string, int>(_order.Count, StringComparer.Ordinal);
        for (var i = 0; i < _order.Count; i++) _rank[_order[i]] = i;
        return _order;
    }

    /// <summary>Every entry for this tweak step, newest run first and newest entry first within a run (the order a walk
    /// over <see cref="ListRuns"/> with each run's entries reversed gives). Taken under the lock, walked outside it.</summary>
    private List<(JournalRun Run, JournalEntry Entry)> NewestFirst(string tweakId, int stepIndex)
    {
        lock (_gate)
            return Collect(_runsByStep.GetValueOrDefault((tweakId, stepIndex)), b => b.ByStep.GetValueOrDefault((tweakId, stepIndex)));
    }

    /// <summary>Every entry whose prior is on this target (<see cref="TargetKey"/>), in the same order.</summary>
    private List<(JournalRun Run, JournalEntry Entry)> NewestFirst(string targetKey)
    {
        lock (_gate)
            return Collect(_runsByTarget.GetValueOrDefault(targetKey), b => b.ByTarget.GetValueOrDefault(targetKey));
    }

    private List<(JournalRun, JournalEntry)> Collect(HashSet<string>? runIds, Func<BuiltRun, List<JournalEntry>?> pick)
    {
        var found = new List<(JournalRun, JournalEntry)>();
        if (runIds is null || runIds.Count == 0) return found;
        OrderLocked();
        foreach (var id in runIds.Where(_rank!.ContainsKey).OrderBy(id => _rank![id]))
            if (BuiltLocked(id) is { } built && pick(built) is { } entries)
                foreach (var e in entries) found.Add((built.Run, e));
        return found;
    }

    private BuiltRun? BuiltLocked(string runId)
    {
        if (_built.TryGetValue(runId, out var cached)) return cached;
        if (BuildLocked(runId) is not { } run) return null;
        var byStep = new Dictionary<(string, int), List<JournalEntry>>();
        var byTarget = new Dictionary<string, List<JournalEntry>>(StringComparer.Ordinal);
        for (var i = run.Entries.Count - 1; i >= 0; i--) // newest entry first
        {
            var e = run.Entries[i];
            if (!byStep.TryGetValue((e.TweakId, e.StepIndex), out var s)) byStep[(e.TweakId, e.StepIndex)] = s = [];
            s.Add(e);
            if (TargetKey(e.Prior) is not { } key) continue;
            if (!byTarget.TryGetValue(key, out var t)) byTarget[key] = t = [];
            t.Add(e);
        }
        return _built[runId] = new BuiltRun(run, byStep, byTarget);
    }

    private JournalRun? BuildLocked(string runId)
    {
        if (!_runs.TryGetValue(runId, out var records) || records.FirstOrDefault() is not RunHeaderRecord header) return null;
        var results = new Dictionary<int, StepResultRecord>();
        var undone = new Dictionary<int, UndoneRecord>();
        RunEndRecord? end = null;
        foreach (var r in records)
        {
            if (r is RunEndRecord e) end ??= e;
            else if (r is StepResultRecord res) results[res.EntryId] = res;
            else if (r is UndoneRecord u && (u.Ok || !undone.ContainsKey(u.EntryId) || !undone[u.EntryId].Ok)) undone[u.EntryId] = u;
        }
        var entries = records.OfType<StepRecord>().Select(s =>
        {
            results.TryGetValue(s.EntryId, out var res);
            undone.TryGetValue(s.EntryId, out var u);
            return new JournalEntry(s.EntryId, s.TweakId, s.TweakName, s.StepIndex, s.TurnOn, s.Prior, s.Description, s.TimeUtc,
                res is { Interrupted: true } ? null : res?.Ok, res?.Error, res?.After, u?.Ok == true, u?.Ok == true ? u.TimeUtc : null, u is { Ok: false } ? u.Error : null,
                s.OnState);
        }).OrderBy(e => e.EntryId).ToList();
        var interrupted = header.TracksEnd && (end is null ? !_open.Contains(runId) : end.Interrupted);
        return new JournalRun(header.RunId, header.TimeUtc, header.Title, entries, header.Seq, header.OwnerSid, interrupted);
    }

    // ── Retention ──

    /// <summary>Deletes the run files <see cref="Retention"/> no longer keeps and returns their ids. Called by
    /// <see cref="BeginRun"/>; a file that can't be deleted now is kept and tried again next time.</summary>
    public IReadOnlyList<string> Prune()
    {
        lock (_gate) return PruneLocked();
    }

    private List<string> PruneLocked()
    {
        var now = _clock.GetUtcNow();
        var order = OrderLocked();
        var pruned = new List<string>();
        for (var i = 0; i < order.Count; i++)
        {
            var id = order[i];
            if (_open.Contains(id) || BuiltLocked(id) is not { } built) continue;
            var run = built.Run;
            var expired = now - run.TimeUtc > Retention.MaxAge;
            var beyondNewest = i >= Retention.KeepRuns;
            var undoable = run.Entries.Any(e => !e.Undone);
            if (!(expired || (beyondNewest && !undoable))) continue;
            var path = Path.Combine(_dir, $"run-{id}.jsonl");
            try { File.Delete(path); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { continue; }
            pruned.Add(id);
        }
        if (pruned.Count == 0) return pruned;
        foreach (var id in pruned)
        {
            _runs.Remove(id);
            _torn.Remove(id);
            _lastEntryId.Remove(id);
        }
        // Rebuild the indexes from what is left (rare: at most once per run begun).
        InvalidateAllLocked();
        foreach (var (id, records) in _runs)
            foreach (var step in records.OfType<StepRecord>()) IndexLocked(id, step);
        return pruned;
    }

    private static void TryDelete(string path)
    {
        try { File.Delete(path); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }
}

/// <summary>Undo left a step alone: it never recorded a result and the target no longer holds what it was writing.</summary>
public sealed class UnfinishedStepException(string message) : InvalidOperationException(message);
