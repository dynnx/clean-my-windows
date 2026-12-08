// Phase 5 before/after timings. "Before" replays the code as it was (copied below as Legacy*), "after" calls the
// shipped Spruce.Core code. Writes go to a temp folder on the machine's own disk, so the journal numbers include the
// real write-through and flush costs.
using System.Diagnostics;
using System.Text;
using System.Text.Json;
using Spruce.Core.Abstractions;
using Spruce.Core.Catalog;
using Spruce.Core.Cleanup;
using Spruce.Core.IO;
using Spruce.Core.Journal;

var quick = args.Contains("quick");
var work = Path.Combine(Path.GetTempPath(), "spruce-bench-" + Guid.NewGuid().ToString("N")[..8]);
Directory.CreateDirectory(work);
Console.WriteLine($"Spruce phase 5 bench on {Environment.OSVersion} ({Environment.ProcessorCount} CPUs), work folder {work}");
try
{
    JournalBench.Run(work, steps: 300, historyRuns: quick ? 5 : 20, historySteps: 100);
    ScanBench.Run(work, quick);
}
finally
{
    try { Directory.Delete(work, true); } catch (IOException) { }
}

static class Timer
{
    public static double Ms(Action a)
    {
        var sw = Stopwatch.StartNew();
        a();
        return sw.Elapsed.TotalMilliseconds;
    }
}

// ───────────────────────────── journal ─────────────────────────────

static class JournalBench
{
    private static RegistryValueState Val(int i, uint? v) =>
        new(RegHive.HKLM, @"SOFTWARE\Policies\Bench\K" + (i % 40), "V" + i, v is { } x ? new RegValueData(RegValueKind.DWord, Number: x) : null, null);

    public static void Run(string work, int steps, int historyRuns, int historySteps)
    {
        Console.WriteLine();
        Console.WriteLine($"Journal: one run of {steps} steps (step + result records, write-through), after {historyRuns} earlier runs of {historySteps} steps");
        static bool IsOn(StepState s) => s is RegistryValueState { Value.Number: 1 };

        foreach (var withQueries in new[] { false, true })
        {
            var legacyDir = Path.Combine(work, "legacy-" + withQueries);
            var newDir = Path.Combine(work, "new-" + withQueries);
            var legacy = new LegacyJournal(legacyDir);
            var current = new UndoJournal(newDir);
            Seed(legacy.BeginRun, legacy.AppendStep, legacy.AppendResult, historyRuns, historySteps);
            Seed(t => current.BeginRun(t), (r, t, i, on, p) => current.AppendStep(r, t, t, i, on, p, "d"), (r, e, a) => current.AppendResult(r, e, true, null, a), historyRuns, historySteps);

            legacy.BytesWritten = 0;
            var before = Timer.Ms(() =>
            {
                var run = legacy.BeginRun();
                for (var i = 0; i < steps; i++)
                {
                    if (withQueries)
                    {
                        legacy.FindPriorForTurningOff("t" + (i % 30), i % 7, IsOn);
                        legacy.HeldByOtherTweak("t" + (i % 30), Val(i, 1));
                        legacy.SpruceChanged(Val(i, 1));
                    }
                    var id = legacy.AppendStep(run, "t" + (i % 30), i % 7, true, Val(i, 0));
                    legacy.AppendResult(run, id, Val(i, 1));
                }
            });
            var after = Timer.Ms(() =>
            {
                var run = current.BeginRun("bench");
                for (var i = 0; i < steps; i++)
                {
                    if (withQueries)
                    {
                        current.FindPriorForTurningOff("t" + (i % 30), i % 7, IsOn);
                        current.HeldByOtherTweak("t" + (i % 30), Val(i, 1));
                        current.SpruceChanged(Val(i, 1));
                    }
                    var id = current.AppendStep(run, "t" + (i % 30), "t", i % 7, true, Val(i, 0), "d");
                    current.AppendResult(run, id, true, null, Val(i, 1));
                }
                current.EndRun(run);
            });
            var bytes = legacy.BytesWritten;
            Console.WriteLine($"  {(withQueries ? "writes + the engine's 3 lookups per step" : "writes only"),-42} before {before,9:N0} ms ({bytes / 1024 / 1024.0:N1} MB written)   after {after,7:N0} ms   ({before / after:N0}x)");
        }
    }

    private static void Seed(Func<string, string> begin, Func<string, string, int, bool, StepState, int> step, Action<string, int, StepState> result, int runs, int steps)
    {
        for (var r = 0; r < runs; r++)
        {
            var run = begin("history");
            for (var i = 0; i < steps; i++)
            {
                var id = step(run, "t" + (i % 30), i % 7, true, Val(i, 0));
                result(run, id, Val(i, 1));
            }
        }
    }
}

/// <summary>The journal's write path and lookups as they were before phase 5: every record rewrites the whole run file
/// (temp file written through, then renamed over it), and every lookup rebuilds every run.</summary>
sealed class LegacyJournal(string dir)
{
    private readonly Dictionary<string, List<JournalRecord>> _runs = [];
    private readonly Dictionary<string, List<string>> _lines = [];
    private long _seq;
    public long BytesWritten { get; set; }

    public string BeginRun(string title = "bench")
    {
        Directory.CreateDirectory(dir);
        var id = DateTime.UtcNow.ToString("yyyyMMdd-HHmmss", System.Globalization.CultureInfo.InvariantCulture) + "-" + Guid.NewGuid().ToString("N")[..6];
        _runs[id] = [];
        _lines[id] = [];
        Append(id, new RunHeaderRecord(id, DateTimeOffset.UtcNow, title, ++_seq, null, TracksEnd: true));
        return id;
    }

    public int AppendStep(string run, string tweak, int step, bool on, StepState prior)
    {
        var entry = _runs[run].OfType<StepRecord>().Select(s => s.EntryId).DefaultIfEmpty(0).Max() + 1;
        Append(run, new StepRecord(entry, tweak, tweak, step, on, prior, "d", DateTimeOffset.UtcNow));
        return entry;
    }

    public void AppendResult(string run, int entry, StepState after) => Append(run, new StepResultRecord(entry, true, null, after));

    private void Append(string runId, JournalRecord rec)
    {
        var lines = _lines[runId];
        var line = JsonSerializer.Serialize(rec, UndoJournal.Json);
        var path = Path.Combine(dir, $"run-{runId}.jsonl");
        var tmp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        var sb = new StringBuilder();
        foreach (var l in lines) sb.Append(l).Append('\n');
        sb.Append(line).Append('\n');
        using (var fs = new FileStream(tmp, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096, FileOptions.WriteThrough))
        {
            var bytes = new UTF8Encoding(false).GetBytes(sb.ToString());
            fs.Write(bytes);
            fs.Flush(true);
            BytesWritten += bytes.Length;
        }
        DurableFile.Replace(tmp, path);
        _runs[runId].Add(rec);
        lines.Add(line);
    }

    private List<JournalRun> ListRuns() => _runs.Keys.Select(Build).OrderByDescending(r => r.Seq).ToList();

    private JournalRun Build(string runId)
    {
        var records = _runs[runId];
        var header = (RunHeaderRecord)records[0];
        var results = new Dictionary<int, StepResultRecord>();
        foreach (var r in records) if (r is StepResultRecord res) results[res.EntryId] = res;
        var entries = records.OfType<StepRecord>().Select(s =>
        {
            results.TryGetValue(s.EntryId, out var res);
            return new JournalEntry(s.EntryId, s.TweakId, s.TweakName, s.StepIndex, s.TurnOn, s.Prior, s.Description, s.TimeUtc,
                res?.Ok, res?.Error, res?.After, false, null, null, s.OnState);
        }).OrderBy(e => e.EntryId).ToList();
        return new JournalRun(header.RunId, header.TimeUtc, header.Title, entries, header.Seq, header.OwnerSid);
    }

    private static string? Key(StepState s) => s is RegistryValueState v ? $"v|{v.Hive}|{v.Path}|{v.Name}".ToUpperInvariant() : null;

    public StepState? FindPriorForTurningOff(string tweak, int step, Func<StepState, bool> isOn)
    {
        foreach (var run in ListRuns())
            foreach (var e in run.Entries.Reverse())
            {
                if (e.TweakId != tweak || e.StepIndex != step || e.Undone) continue;
                if (!e.TurnOn) return null;
                if (!isOn(e.Prior)) return e.Prior;
            }
        return null;
    }

    public string? HeldByOtherTweak(string tweak, StepState target)
    {
        var key = Key(target);
        var seen = new HashSet<string> { tweak };
        foreach (var run in ListRuns())
            foreach (var e in run.Entries.Reverse())
            {
                if (seen.Contains(e.TweakId) || Key(e.Prior) != key) continue;
                seen.Add(e.TweakId);
                if (e.TurnOn && !e.Undone && e.Ok != false && e.After is not null) return e.TweakName;
            }
        return null;
    }

    public bool SpruceChanged(StepState target)
    {
        var key = Key(target);
        foreach (var run in ListRuns())
            foreach (var e in run.Entries)
                if (e.TurnOn && !e.Undone && e.Ok != false && Key(e.Prior) == key && e.After is not null) return true;
        return false;
    }
}

// ───────────────────────────── scan ─────────────────────────────

static class ScanBench
{
    public static void Run(string work, bool quick)
    {
        Console.WriteLine();
        Console.WriteLine("Synthetic scan");
        var fs = new BenchFs(profiles: 6);

        // 1. PathGuard: every file a clean touches goes through it. Accounts outside a shared Users folder (D:\bob)
        // add 24 protected trees each.
        foreach (var spread in new[] { false, true })
        {
            var guard = new PathGuard(new BenchFs(profiles: 6, spread));
            var paths = Enumerable.Range(0, quick ? 20_000 : 200_000)
                .Select(i => spread ? $@"E:\user{i % 6}\AppData\Local\Temp\job{i % 50}\sub{i % 7}\file{i}.tmp"
                                    : $@"C:\Users\user{i % 6}\AppData\Local\Temp\job{i % 50}\sub{i % 7}\file{i}.tmp").ToList();
            foreach (var p in paths.Take(1000)) if (LegacyGuard.ProtectedReason(guard, p) != guard.ProtectedReason(p)) throw new InvalidOperationException("guards disagree: " + p);
            var oldGuard = Timer.Ms(() => { foreach (var p in paths) LegacyGuard.ProtectedReason(guard, p); });
            var newGuard = Timer.Ms(() => { foreach (var p in paths) guard.ProtectedReason(p); });
            Console.WriteLine($"  PathGuard, {paths.Count:N0} files, {guard.ProtectedTrees.Count,3} protected trees{(spread ? " (profiles on E:)" : "                  ")}   before {oldGuard,7:N0} ms   after {newGuard,5:N0} ms   ({oldGuard / newGuard:N1}x)");
        }

        // 2. The cleaner's link probe, against a real tree on this disk (each probe is a file-attributes call). Windows
        // paths only: WinPath doesn't walk macOS paths.
        if (!OperatingSystem.IsWindows()) Console.WriteLine("  Link probe: Windows only (skipped)");
        else LinkProbe(work, quick);

        // 3. A slow handler (stand-in for DISM's analyse) beside a file rule over 300,000 files.
        var slowMs = quick ? 800 : 2000;
        var dism = new SlowHandler(TimeSpan.FromMilliseconds(slowMs));
        var handlerRule = Rule("dism", JunkHandler.ComponentStore);
        var fileRule = Rule("temp", JunkHandler.Files, @"C:\Windows\Temp");
        var scanner = new JunkScanner(fs, new NoApps(), new NoBin(), null, [dism], probe: null);
        var sequential = Timer.Ms(() =>
        {
            scanner.ScanAsync([handlerRule]).GetAwaiter().GetResult();   // what the old loop did: one rule after the other
            scanner.ScanAsync([fileRule]).GetAwaiter().GetResult();
        });
        var together = Timer.Ms(() => scanner.ScanAsync([handlerRule, fileRule]).GetAwaiter().GetResult());
        Console.WriteLine($"  Scan: {slowMs} ms handler + file rule over {BenchFs.TempFiles:N0} files                 before {sequential,7:N0} ms   after {together,5:N0} ms");
    }

    private static void LinkProbe(string work, bool quick)
    {
        var root = Path.Combine(work, "tree");
        var files = new List<string>();
        var folders = quick ? 10 : 40;
        for (var d = 0; d < folders; d++)
        {
            var dir = Path.Combine(root, "a", "b", "c", "folder" + d);
            Directory.CreateDirectory(dir);
            for (var f = 0; f < 250; f++)
            {
                var file = Path.Combine(dir, $"f{f}.tmp");
                File.WriteAllBytes(file, []);
                files.Add(WinPathish(file));
            }
        }
        var probe = new CountingProbe(PhysicalReparsePointProbe.Instance);
        var fresh = Timer.Ms(() => { foreach (var f in files) JunkRoots.CrossesReparsePoint(probe, f); });
        var freshCalls = probe.Calls;
        probe.Calls = 0;
        var cache = new Dictionary<string, bool>(WinPath.Comparer);
        var cached = Timer.Ms(() => { foreach (var f in files) JunkRoots.CrossesReparsePoint(probe, f, cache); });
        Console.WriteLine($"  Link probe, {files.Count:N0} files {Depth(files[0])} folders deep                    before {fresh,7:N0} ms ({freshCalls:N0} probes)   after {cached,5:N0} ms ({probe.Calls:N0} probes)");
    }

    private static int Depth(string p) => p.Count(c => c == '\\');

    /// <summary>The bench reads Windows-style paths; on macOS/Linux a real path is used as is.</summary>
    private static string WinPathish(string p) => p;

    private static JunkRule Rule(string id, JunkHandler handler, string? path = null) => new()
    {
        Id = id, Name = id, Group = "Bench", Description = "Bench rule.", Risk = Risk.Safe, Handler = handler,
        Paths = path is null ? [] : [path], Pattern = "*", Recursive = true, MinAgeHours = 0,
    };
}

sealed class CountingProbe(IReparsePointProbe inner) : IReparsePointProbe
{
    public long Calls;
    public bool IsReparsePoint(string path)
    {
        Calls++;
        // CrossesReparsePoint walks with Windows separators; on macOS the bench's paths use '/', so map them back.
        return inner.IsReparsePoint(path);
    }
}

sealed class SlowHandler(TimeSpan delay) : IJunkHandler
{
    public JunkHandler Kind => JunkHandler.ComponentStore;
    public async Task<HandlerEstimate> EstimateAsync(JunkRule rule, CancellationToken ct)
    {
        await Task.Delay(delay, ct);
        return new HandlerEstimate(JunkStatus.Ready, 1, 1, null);
    }
    public Task<HandlerCleanResult> CleanAsync(JunkRule rule, CancellationToken ct) => Task.FromResult(new HandlerCleanResult(true, 0, null));
}

sealed class NoApps : IRunningApps
{
    public bool IsRunning(string processName) => false;
    public IReadOnlyList<RunningApp> TopByUsage(int count) => [];
    public bool TryQuit(int processId) => false;
}

sealed class NoBin : IRecycleBin
{
    public (long SizeBytes, long ItemCount) Query() => (0, 0);
    public bool Empty() => true;
}

/// <summary>An in-memory Windows-shaped file system: environment, profiles, and 300,000 files under C:\Windows\Temp.</summary>
sealed class BenchFs(int profiles, bool spread = false) : IFileSystem
{
    public const int TempFiles = 300_000;
    private static readonly DateTimeOffset Old = new(2020, 1, 1, 0, 0, 0, TimeSpan.Zero);
    private readonly Dictionary<string, string> _env = new(StringComparer.OrdinalIgnoreCase)
    {
        ["WINDIR"] = @"C:\Windows", ["SystemRoot"] = @"C:\Windows", ["SystemDrive"] = "C:", ["USERPROFILE"] = @"C:\Users\user0",
        ["APPDATA"] = @"C:\Users\user0\AppData\Roaming", ["LOCALAPPDATA"] = @"C:\Users\user0\AppData\Local", ["ProgramFiles"] = @"C:\Program Files",
        ["ProgramFiles(x86)"] = @"C:\Program Files (x86)", ["ProgramW6432"] = @"C:\Program Files", ["ProgramData"] = @"C:\ProgramData",
        ["PUBLIC"] = @"C:\Users\Public", ["OneDrive"] = @"C:\Users\user0\OneDrive",
    };

    public string ExpandEnvironment(string path)
    {
        foreach (var (k, v) in _env) path = path.Replace("%" + k + "%", v, StringComparison.OrdinalIgnoreCase);
        return path;
    }

    public IReadOnlyList<string> ProfileFolders() =>
        Enumerable.Range(0, profiles).Select(i => spread ? $@"E:\user{i}" : i % 2 == 0 ? $@"C:\Users\user{i}" : $@"D:\Users\user{i}").ToList();

    public bool DirectoryExists(string path) => true;
    public bool FileExists(string path) => false;
    public IEnumerable<string> ExpandDirectoryGlob(string pathWithWildcards) => [ExpandEnvironment(pathWithWildcards)];
    public FileEntry? GetFileEntry(string path) => null;
    public bool TryDeleteFile(string path) => false;
    public bool TryDeleteEmptyDirectory(string path) => false;
    public bool TryMoveToHolding(string path, string holdingRoot, out string? heldPath) { heldPath = null; return false; }

    public IEnumerable<FileEntry> EnumerateFiles(string root, string pattern, bool recursive)
    {
        if (!root.Equals(@"C:\Windows\Temp", StringComparison.OrdinalIgnoreCase)) yield break;
        for (var i = 0; i < TempFiles; i++)
            yield return new FileEntry($@"C:\Windows\Temp\job{i % 300}\part{i % 11}\f{i}.tmp", 4096, Old, Old, false, Old);
    }
}

/// <summary>PathGuard.ProtectedReason as it was before phase 5: a walk over every protected tree and profiles root.</summary>
static class LegacyGuard
{
    public static string? ProtectedReason(PathGuard g, string p)
    {
        foreach (var t in g.ProtectedTrees)
            if (WinPath.IsSameOrUnder(p, t)) return $"Protected folder ({t})";
        foreach (var r in g.ProfilesRoots)
        {
            if (!WinPath.IsStrictlyUnder(p, r)) continue;
            var rel = WinPath.RelativeSegments(p, r);
            if (rel.Length >= 2 && (PathGuard.ProtectedProfileFolders.Contains(rel[1], StringComparer.OrdinalIgnoreCase)
                                    || rel[1].StartsWith("OneDrive", StringComparison.OrdinalIgnoreCase)))
                return $"Personal folder ({rel[1]})";
            if (rel.Length >= 2)
            {
                var inside = string.Join('\\', rel.Skip(1));
                foreach (var sub in PathGuard.ProtectedProfileSubtrees)
                    if (inside.Equals(sub, StringComparison.OrdinalIgnoreCase) || inside.StartsWith(sub + "\\", StringComparison.OrdinalIgnoreCase))
                        return $"Keys, passwords or mail ({sub})";
            }
        }
        return null;
    }
}
