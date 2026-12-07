using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Spruce.Core.Abstractions;
using Spruce.Core.Engine;

namespace Spruce.Core.Journal;

/// <summary>
/// Append-only journal of tweak runs. One JSON-lines file per run ("run-&lt;id&gt;.jsonl") in the journal folder
/// (%ProgramData%\Spruce\journal on Windows). Lines are only ever added; every write replaces the file atomically
/// (write a temp file beside it, then rename over it, the rename written through to disk: DurableFile), so a crash leaves either the old or the new file, never half a line.
/// Thread-safe.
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

    private readonly string _dir;
    private readonly TimeProvider _clock;
    private readonly Lock _gate = new();
    private readonly Dictionary<string, List<JournalRecord>> _runs = new(StringComparer.Ordinal);
    private readonly Dictionary<string, List<string>> _lines = new(StringComparer.Ordinal);

    public string Directory => _dir;

    /// <summary>Why an entry may not be acted on (null = it may). Entries it refuses are never undone, never used as the
    /// prior for turning a toggle off, and never count as another tweak holding a setting. The client sets it
    /// (<see cref="JournalTrust"/>): its journal is in a folder the user's programs can write.</summary>
    public Func<JournalEntry, string?>? EntryRefusal { get; init; }

    private bool Refused(JournalEntry e) => EntryRefusal?.Invoke(e) is not null;

    public UndoJournal(string directory, TimeProvider? clock = null)
    {
        _dir = directory;
        _clock = clock ?? TimeProvider.System;
        System.IO.Directory.CreateDirectory(_dir);
        Reload();
    }

    /// <summary>Re-reads every run file from disk. Unreadable lines are skipped, not fatal.</summary>
    public void Reload()
    {
        lock (_gate)
        {
            _runs.Clear();
            _lines.Clear();
            foreach (var tmp in System.IO.Directory.EnumerateFiles(_dir, "*.tmp")) TryDelete(tmp);
            foreach (var file in System.IO.Directory.EnumerateFiles(_dir, "run-*.jsonl"))
            {
                var records = new List<JournalRecord>();
                var lines = new List<string>();
                foreach (var line in File.ReadAllLines(file, Encoding.UTF8))
                {
                    if (string.IsNullOrWhiteSpace(line)) continue;
                    JournalRecord? rec;
                    try { rec = JsonSerializer.Deserialize<JournalRecord>(line, Json); }
                    catch (JsonException) { continue; }
                    if (rec is null) continue;
                    records.Add(rec);
                    lines.Add(line);
                }
                if (records.FirstOrDefault() is RunHeaderRecord header)
                {
                    _runs[header.RunId] = records;
                    _lines[header.RunId] = lines;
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
            var seq = _runs.Values.Select(r => r.FirstOrDefault() is RunHeaderRecord h ? h.Seq : 0).DefaultIfEmpty(0).Max() + 1;
            _runs[id] = [];
            _lines[id] = [];
            AppendLocked(id, new RunHeaderRecord(id, now, title, seq, ownerSid));
        }
        return id;
    }

    /// <summary>Records a step's prior state. Call BEFORE making the change. Returns the entry id.</summary>
    public int AppendStep(string runId, string tweakId, string tweakName, int stepIndex, bool turnOn, StepState prior, string description)
    {
        lock (_gate)
        {
            var records = RunRecords(runId);
            var entryId = records.OfType<StepRecord>().Select(s => s.EntryId).DefaultIfEmpty(0).Max() + 1;
            AppendLocked(runId, new StepRecord(entryId, tweakId, tweakName, stepIndex, turnOn, prior, description, _clock.GetUtcNow()));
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
            return _runs.Keys.Select(BuildLocked).OfType<JournalRun>()
                .OrderByDescending(r => r.Seq).ThenByDescending(r => r.TimeUtc).ToList();
    }

    public JournalRun? GetRun(string runId)
    {
        lock (_gate) return BuildLocked(runId);
    }

    /// <summary>
    /// The prior state Spruce recorded the last time it turned this step ON, skipping records whose prior was
    /// already the ON state (re-applying). Null when Spruce never changed it.
    /// A failed step still counts when it is not a command: a service step can change the startup type and then fail
    /// to stop the service, and its prior is the only record of what the startup type was.
    /// Per-user (HKCU) priors only count for the same account (<paramref name="ownerSid"/>): one user's settings are
    /// never written into another user's hive.
    /// </summary>
    public StepState? FindPriorForTurningOff(string tweakId, int stepIndex, Func<StepState, bool> isOnState, string? ownerSid = null)
    {
        foreach (var run in ListRuns())
            foreach (var e in run.Entries.Reverse())
            {
                if (e.TweakId != tweakId || e.StepIndex != stepIndex || e.Undone || Refused(e)) continue;
                if (e.Ok == false && e.Prior is CommandState) continue;
                if (IsPerUser(e.Prior) && !string.Equals(run.OwnerSid, ownerSid, StringComparison.OrdinalIgnoreCase)) continue;
                if (!e.TurnOn) return null; // a later OFF already happened; anything older is stale
                if (!isOnState(e.Prior)) return e.Prior;
            }
        return null;
    }

    /// <summary>
    /// Whether another tweak Spruce turned ON (and that is still on: its newest record for this target is an ON that
    /// wasn't undone) changed the same thing <paramref name="target"/> describes (the same registry value or key,
    /// service, task or Store app). Turning this tweak off then leaves it alone: privacy.copilot and privacy.windows-ai
    /// both set TurnOffWindowsCopilot, and turning one off must not switch Copilot back on under the other.
    /// </summary>
    public string? HeldByOtherTweak(string tweakId, StepState target, string? ownerSid = null)
    {
        var key = TargetKey(target);
        if (key is null) return null;
        var seen = new HashSet<string>(StringComparer.Ordinal) { tweakId };
        foreach (var run in ListRuns())
            foreach (var e in run.Entries.Reverse())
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

    /// <summary>Whether a Spruce run (any tweak, not undone) really changed the target <paramref name="target"/> describes:
    /// an ON whose after-state differs from its prior. A value that was already there when Spruce "applied" it (set by
    /// Group Policy or Intune) doesn't count, so turning a policy off never deletes what the organisation set.</summary>
    public bool SpruceChanged(StepState target, string? ownerSid = null)
    {
        var key = TargetKey(target);
        if (key is null) return false;
        foreach (var run in ListRuns())
            foreach (var e in run.Entries)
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
                failures.Add(new UndoFailure(e.EntryId, e.TweakId, ex.Message));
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
        var lines = _lines[runId];
        var line = JsonSerializer.Serialize(rec, Json);
        var path = Path.Combine(_dir, $"run-{runId}.jsonl");
        var tmp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        var sb = new StringBuilder();
        foreach (var l in lines) sb.Append(l).Append('\n');
        sb.Append(line).Append('\n');
        using (var fs = new FileStream(tmp, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096, FileOptions.WriteThrough))
        {
            var bytes = new UTF8Encoding(false).GetBytes(sb.ToString());
            fs.Write(bytes);
            fs.Flush(true);
        }
        Spruce.Core.IO.DurableFile.Replace(tmp, path); // the rename itself reaches the disk before the step is applied
        records.Add(rec);
        lines.Add(line);
    }

    private JournalRun? BuildLocked(string runId)
    {
        if (!_runs.TryGetValue(runId, out var records) || records.FirstOrDefault() is not RunHeaderRecord header) return null;
        var results = new Dictionary<int, StepResultRecord>();
        var undone = new Dictionary<int, UndoneRecord>();
        foreach (var r in records)
        {
            if (r is StepResultRecord res) results[res.EntryId] = res;
            else if (r is UndoneRecord u && (u.Ok || !undone.ContainsKey(u.EntryId) || !undone[u.EntryId].Ok)) undone[u.EntryId] = u;
        }
        var entries = records.OfType<StepRecord>().Select(s =>
        {
            results.TryGetValue(s.EntryId, out var res);
            undone.TryGetValue(s.EntryId, out var u);
            return new JournalEntry(s.EntryId, s.TweakId, s.TweakName, s.StepIndex, s.TurnOn, s.Prior, s.Description, s.TimeUtc,
                res is { Interrupted: true } ? null : res?.Ok, res?.Error, res?.After, u?.Ok == true, u?.Ok == true ? u.TimeUtc : null, u is { Ok: false } ? u.Error : null);
        }).OrderBy(e => e.EntryId).ToList();
        return new JournalRun(header.RunId, header.TimeUtc, header.Title, entries, header.Seq, header.OwnerSid);
    }

    private static void TryDelete(string path)
    {
        try { File.Delete(path); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }
}
