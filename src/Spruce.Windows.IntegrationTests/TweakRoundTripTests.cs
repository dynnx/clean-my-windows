using System.Globalization;
using System.Text;
using Spruce.Core.Abstractions;
using Spruce.Core.Catalog;
using Spruce.Core.Engine;
using Spruce.Core.Journal;
using Spruce.Helper;
using Xunit.Abstractions;

namespace Spruce.Windows.IntegrationTests;

/// <summary>Runs only when SPRUCE_TWEAK_ROUNDTRIP=1, on a throwaway elevated runner (the nightly job in
/// .github/workflows/tweak-roundtrip.yml). It changes the machine, so it never runs in the normal integration jobs
/// or on a developer's PC.</summary>
public sealed class TweakRoundTripFactAttribute : FactAttribute
{
    public TweakRoundTripFactAttribute()
    {
        if (!OperatingSystem.IsWindows()) Skip = "Windows only.";
        else if (Environment.GetEnvironmentVariable("SPRUCE_TWEAK_ROUNDTRIP") != "1")
            Skip = "Changes the machine: runs only in the nightly tweak-roundtrip job (SPRUCE_TWEAK_ROUNDTRIP=1).";
        else if (!TestEnv.IsElevatedAdmin) Skip = "Needs an elevated administrator.";
    }
}

/// <summary>
/// Every Safe and Moderate toggle in the catalogue, one at a time, on a disposable machine: flip it (OFF → ON, or ON →
/// OFF when it is already on), check that it now reads the other way, undo the run, and check that every registry value
/// and key, service start type and scheduled task it touches is exactly as it was, and that it reads as before.
/// Proves: apply and undo agree with detect and with each other for every step type on real Windows.
/// Can't prove: that Windows honours each setting (no reboot or sign-out), or anything about Store app removal (not
/// round-tripped: reinstalling needs the Store) and Expert items (left to people who know the PC).
/// Split with SPRUCE_ROUNDTRIP_SHARD=i/n; skip ids with SPRUCE_ROUNDTRIP_SKIP=id1,id2. Writes a Markdown report to
/// SPRUCE_ROUNDTRIP_REPORT when set.
/// </summary>
public sealed class TweakRoundTripTests(ITestOutputHelper output)
{
    [TweakRoundTripFact]
    public async Task Every_safe_and_moderate_toggle_applies_and_undoes_to_the_exact_original_state()
    {
        var catalog = CatalogLoader.LoadDirectory(TweakEngineTests.FindCatalog());
        using var journalDir = new TempDir();
        var sys = WindowsSystem.CreateAccess();
        var engine = new TweakEngine(sys, new UndoJournal(journalDir.Path));
        var skip = (Environment.GetEnvironmentVariable("SPRUCE_ROUNDTRIP_SKIP") ?? "")
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToHashSet(StringComparer.Ordinal);
        var (shard, shards) = Shard();

        var all = catalog.Tweaks
            .Where(t => t.Kind == TweakKind.Toggle && t.Risk is Risk.Safe or Risk.Moderate
                        && !t.Steps.Any(s => s is AppxStep) && engine.IsApplicable(t))
            .OrderBy(t => t.Id, StringComparer.Ordinal)
            .ToList();
        var mine = all.Where((_, i) => i % shards == shard).ToList();
        output.WriteLine($"shard {shard + 1}/{shards}: {mine.Count} of {all.Count} toggles");

        var rows = new List<(string Id, string Result, string Detail)>();
        // One line per tweak as it finishes, so a run cut off by the job's time limit still shows how far it got.
        var progressLog = Environment.GetEnvironmentVariable("SPRUCE_ROUNDTRIP_REPORT") is { Length: > 0 } rp ? rp + ".progress.txt" : null;
        if (progressLog is not null) Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(progressLog))!);
        foreach (var t in mine)
        {
            var clock = System.Diagnostics.Stopwatch.StartNew();
            if (skip.Contains(t.Id)) rows.Add((t.Id, "skipped", "listed in SPRUCE_ROUNDTRIP_SKIP"));
            else
            {
                if (progressLog is not null) await File.AppendAllTextAsync(progressLog, $"{DateTime.UtcNow:HH:mm:ss} start {t.Id}\n");
                try { rows.Add(await RoundTrip(engine, sys, t)); }
                catch (Exception e) when (e is not OutOfMemoryException) { rows.Add((t.Id, "FAIL", $"threw {e.GetType().Name}: {e.Message}")); }
            }
            var last = rows[^1];
            var line = $"{last.Id}: {last.Result} ({clock.Elapsed.TotalSeconds:0.0} s) {last.Detail}";
            output.WriteLine(line);
            Console.WriteLine(line);
            if (progressLog is not null) await File.AppendAllTextAsync(progressLog, $"{DateTime.UtcNow:HH:mm:ss} {line}\n");
        }

        var failed = rows.Where(r => r.Result == "FAIL").ToList();
        var summary = string.Join(", ", rows.GroupBy(r => r.Result).OrderBy(g => g.Key, StringComparer.Ordinal).Select(g => $"{g.Key} {g.Count()}"));
        output.WriteLine(summary);
        if (Environment.GetEnvironmentVariable("SPRUCE_ROUNDTRIP_REPORT") is { Length: > 0 } report)
        {
            var md = new StringBuilder($"# Tweak round trip, shard {shard + 1}/{shards}\n\n{summary}\n\n| Tweak | Result | Detail |\n|---|---|---|\n");
            foreach (var r in rows.OrderBy(r => r.Result == "FAIL" ? 0 : 1).ThenBy(r => r.Id, StringComparer.Ordinal))
                md.Append($"| `{r.Id}` | {r.Result} | {r.Detail.Replace("|", "\\|").Replace("\n", " ")} |\n");
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(report))!);
            await File.WriteAllTextAsync(report, md.ToString());
        }
        Assert.True(failed.Count == 0, $"{failed.Count} toggle(s) failed:\n" + string.Join("\n", failed.Select(f => $"{f.Id}: {f.Detail}")));
    }

    private async Task<(string Id, string Result, string Detail)> RoundTrip(TweakEngine engine, SystemAccess sys, TweakDefinition t)
    {
        var stateBefore = await engine.DetectAsync(t);
        if (stateBefore is TweakState.NotApplicable) return (t.Id, "n/a", "nothing to change on this PC");
        var turnOn = stateBefore != TweakState.On;
        var before = Snapshot(sys, t);

        var applied = await engine.ApplyAsync([new TweakChange(t, turnOn)],
            new ApplyOptions { Title = "Round trip", OwnerSid = TestEnv.CurrentUserSid, ContinueWithoutRestorePoint = true });
        var change = applied.Changes.Single();
        if (change.Status == ChangeStatus.SetOutside)
            return (t.Id, "set outside", "already on, set by Windows: its undo script isn't run (by design)");
        if (change.Status == ChangeStatus.NotApplicable) return (t.Id, "n/a", "engine reported not applicable");

        var problems = new List<string>();
        if (change.Status != ChangeStatus.Applied)
            problems.Add($"{(turnOn ? "on" : "off")}: {change.Status} {string.Join("; ", change.Failures.Select(f => f.Error))}");
        var stateMid = await engine.DetectAsync(t);
        var expected = turnOn ? TweakState.On : TweakState.Off;
        if (change.Status == ChangeStatus.Applied && stateMid is not (TweakState.Unknown) && stateMid != expected)
            problems.Add($"after {(turnOn ? "on" : "off")} it reads {stateMid}");

        if (applied.RunId is { } runId)
        {
            var undone = await engine.UndoRunAsync(runId);
            foreach (var f in undone.Failures) problems.Add($"undo: {f}");
        }
        else if (change.Status is ChangeStatus.Applied or ChangeStatus.PartiallyApplied) problems.Add("no run id to undo");

        var after = Snapshot(sys, t);
        var diff = before.Except(after).Select(l => $"was [{l}]")
            .Concat(after.Except(before).Select(l => $"now [{l}]"))
            .ToList();
        problems.AddRange(diff.Take(5));
        var stateAfter = await engine.DetectAsync(t);
        if (stateAfter != stateBefore && stateAfter is not TweakState.Unknown && stateBefore is not TweakState.Unknown)
            problems.Add($"reads {stateAfter} after undo, {stateBefore} before");

        return problems.Count == 0
            ? (t.Id, "ok", $"{stateBefore} → {(turnOn ? "on" : "off")} → {stateAfter}")
            : (t.Id, "FAIL", string.Join("; ", problems));
    }

    // ---- what each step touches, read through the real SystemAccess ----

    private static List<string> Snapshot(SystemAccess sys, TweakDefinition t)
    {
        var lines = new List<string>();
        foreach (var s in t.Steps)
        {
            switch (s)
            {
                case RegistryStep r:
                    lines.Add($"key {r.Hive}\\{r.Path} = {(sys.Registry.KeyExists(r.Hive, r.Path) ? "present" : "absent")}");
                    lines.Add($"value {r.Hive}\\{r.Path}\\{r.Name} = {Format(sys.Registry.GetValue(r.Hive, r.Path, r.Name))}");
                    break;
                case RegistryKeyStep k:
                    lines.Add($"key {k.Hive}\\{k.Path} = {(sys.Registry.KeyExists(k.Hive, k.Path) ? "present" : "absent")}");
                    foreach (var name in sys.Registry.GetValueNames(k.Hive, k.Path).Order(StringComparer.OrdinalIgnoreCase))
                        lines.Add($"value {k.Hive}\\{k.Path}\\{name} = {Format(sys.Registry.GetValue(k.Hive, k.Path, name))}");
                    lines.Add($"subkeys {k.Hive}\\{k.Path} = {string.Join(",", sys.Registry.GetSubKeyNames(k.Hive, k.Path).Order(StringComparer.OrdinalIgnoreCase))}");
                    break;
                case ServiceStep v:
                    lines.Add($"service {v.Name} = {sys.Services.GetStartup(v.Name)?.ToString() ?? "not installed"}");
                    break;
                case ScheduledTaskStep k:
                    lines.Add($"task {k.Path} = {sys.Tasks.IsEnabled(k.Path)?.ToString() ?? "not present"}");
                    break;
            }
        }
        return lines.Distinct().ToList();
    }

    private static string Format(RegValue? v) => v is null ? "absent" : v.Kind + ":" + v.Data switch
    {
        byte[] b => Convert.ToHexString(b),
        string[] m => string.Join("|", m),
        IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
        var o => o.ToString() ?? "",
    };

    private static (int Shard, int Shards) Shard()
    {
        var s = Environment.GetEnvironmentVariable("SPRUCE_ROUNDTRIP_SHARD");
        if (s?.Split('/') is [var a, var b] && int.TryParse(a, out var i) && int.TryParse(b, out var n) && n > 0 && i >= 1 && i <= n)
            return (i - 1, n);
        return (0, 1);
    }
}
