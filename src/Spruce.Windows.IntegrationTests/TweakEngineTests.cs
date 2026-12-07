using System.Text;
using Microsoft.Win32;
using Spruce.Core.Abstractions;
using Spruce.Core.Catalog;
using Spruce.Core.Engine;
using Spruce.Core.Journal;
using Spruce.Helper;
using Xunit.Abstractions;

namespace Spruce.Windows.IntegrationTests;

/// <summary>
/// TweakEngine end to end with the REAL Windows SystemAccess (WindowsSystem.CreateAccess) on three Safe, HKCU-only
/// catalog toggles: apply → detect On → undo → detect and a raw registry snapshot back to exactly what they were.
/// Proves: the catalog's registry steps, WinRegistry, the journal's prior-state capture and undo (including pruning keys
/// the apply had to create) agree on a real registry.
/// Can't prove: that Windows/Explorer honours the setting (no Explorer restart or sign-out), and nothing about
/// services, tasks, Store apps, commands or HKLM tweaks (they would change the runner machine-wide).
/// </summary>
public sealed class TweakEngineTests(ITestOutputHelper output)
{
    /// <summary>Preferred: one string value deleted on OFF, one DWORD with an explicit OFF value, one DWORD deleted on OFF.</summary>
    private static readonly string[] Preferred = ["explorer.auto-folder-discovery-off", "explorer.full-path-title", "explorer.file-copy-details"];

    [WindowsFact]
    public async Task Three_safe_HKCU_tweaks_apply_detect_and_undo_to_the_exact_original_registry()
    {
        var catalog = CatalogLoader.LoadDirectory(FindCatalog());
        using var journalDir = new TempDir();
        var sys = WindowsSystem.CreateAccess();
        var engine = new TweakEngine(sys, new UndoJournal(journalDir.Path));

        var eligible = catalog.Tweaks
            .Where(t => t.Risk == Risk.Safe && t.Kind == TweakKind.Toggle && HelperPolicy.IsOwnAccountOnly(t)
                        && t.Steps.All(s => s is RegistryStep) && engine.Detect(t) == TweakState.Off)
            .ToList();
        var chosen = Preferred.Select(id => eligible.FirstOrDefault(t => t.Id == id)).OfType<TweakDefinition>()
            .Concat(eligible.Where(t => !Preferred.Contains(t.Id)))
            .Take(3)
            .ToList();
        Assert.True(chosen.Count == 3, $"only {chosen.Count} Safe HKCU-only toggles are OFF on this machine");
        output.WriteLine("tweaks: " + string.Join(", ", chosen.Select(t => t.Id)));

        var steps = chosen.SelectMany(t => t.Steps).Cast<RegistryStep>().ToList();
        var before = Snapshot(steps);
        string? runId = null;
        var undoneOk = false;
        try
        {
            var applied = await engine.ApplyAsync(chosen.Select(t => new TweakChange(t, true)).ToList(),
                new ApplyOptions { Title = "Integration test", OwnerSid = TestEnv.CurrentUserSid });
            foreach (var c in applied.Changes)
                output.WriteLine($"{c.TweakId}: {c.Status} {string.Join("; ", c.Failures.Select(f => f.Error))}");
            Assert.Equal(RunOutcome.Completed, applied.Outcome);
            Assert.Equal(RestorePointUse.NotNeeded, applied.RestorePoint);
            Assert.All(applied.Changes, c => Assert.Equal(ChangeStatus.Applied, c.Status));
            runId = applied.RunId;
            Assert.NotNull(runId);
            foreach (var t in chosen) Assert.Equal(TweakState.On, engine.Detect(t));
            Assert.NotEqual(before, Snapshot(steps));

            var undone = await engine.UndoRunAsync(runId);
            foreach (var f in undone.Failures) output.WriteLine($"undo failure: {f}");
            Assert.Empty(undone.Failures);
            undoneOk = true;
            foreach (var t in chosen) Assert.Equal(TweakState.Off, engine.Detect(t));
            var after = Snapshot(steps);
            Assert.Equal(before, after);
        }
        finally
        {
            // A failed assertion must not leave the runner's (or a developer's) settings changed.
            if (runId is not null && !undoneOk)
            {
                try { await engine.UndoRunAsync(runId); }
                catch (Exception e) when (e is not OutOfMemoryException) { output.WriteLine("cleanup undo threw: " + e.Message); }
            }
            Restore(before, steps);
        }
    }

    // ---- raw registry snapshot (Microsoft.Win32 directly, not WinRegistry) ----

    /// <summary>One line per step value (type + exact data, or absent) and per key on its path (exists or not).</summary>
    private static List<string> Snapshot(IEnumerable<RegistryStep> steps)
    {
        var lines = new List<string>();
        foreach (var s in steps)
        {
            Assert.Equal(RegHive.HKCU, s.Hive);
            foreach (var key in KeyChain(s.Path))
            {
                using var k = Registry.CurrentUser.OpenSubKey(key, writable: false);
                lines.Add($"key {key} = {(k is null ? "absent" : "present")}");
            }
            using (var k = Registry.CurrentUser.OpenSubKey(s.Path, writable: false))
            {
                var data = k?.GetValue(s.Name, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
                lines.Add(data is null
                    ? $"value {s.Path}\\{s.Name} = absent"
                    : $"value {s.Path}\\{s.Name} = {k!.GetValueKind(s.Name)}:{Format(data)}");
            }
        }
        return lines.Distinct().ToList();
    }

    /// <summary>Every key from below Software down to the step's key: these are the ones an apply may create.</summary>
    private static IEnumerable<string> KeyChain(string path)
    {
        var parts = path.Split('\\', StringSplitOptions.RemoveEmptyEntries);
        for (var i = 2; i <= parts.Length; i++) yield return string.Join('\\', parts[..i]);
    }

    private static string Format(object data) => data switch
    {
        byte[] b => Convert.ToHexString(b),
        string[] m => string.Join("|", m.Select(x => Convert.ToBase64String(Encoding.UTF8.GetBytes(x)))),
        string s => Convert.ToBase64String(Encoding.UTF8.GetBytes(s)),
        _ => Convert.ToString(data, System.Globalization.CultureInfo.InvariantCulture) ?? "",
    };

    /// <summary>After a failed run's cleanup undo: deletes values and empty keys that were absent before.</summary>
    private void Restore(List<string> before, List<RegistryStep> steps)
    {
        if (Snapshot(steps).SequenceEqual(before)) return;
        output.WriteLine("Registry differs from the snapshot: restoring it.");
        foreach (var s in steps)
        {
            var line = before.First(l => l.StartsWith($"value {s.Path}\\{s.Name} = ", StringComparison.Ordinal));
            if (line.EndsWith("= absent", StringComparison.Ordinal))
            {
                using var k = Registry.CurrentUser.OpenSubKey(s.Path, writable: true);
                k?.DeleteValue(s.Name, throwOnMissingValue: false);
            }
        }
        foreach (var key in before.Where(l => l.StartsWith("key ", StringComparison.Ordinal) && l.EndsWith("= absent", StringComparison.Ordinal))
                     .Select(l => l[4..l.IndexOf(" = ", StringComparison.Ordinal)])
                     .OrderByDescending(k => k.Length))
        {
            using var k = Registry.CurrentUser.OpenSubKey(key, writable: false);
            if (k is not null && k.SubKeyCount == 0 && k.ValueCount == 0)
                Registry.CurrentUser.DeleteSubKey(key, throwOnMissingSubKey: false);
        }
    }

    internal static string FindCatalog()
    {
        var local = Path.Combine(AppContext.BaseDirectory, "catalog");
        if (Directory.Exists(Path.Combine(local, "tweaks"))) return local; // copied next to Spruce.Helper's output
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var c = Path.Combine(dir.FullName, "catalog");
            if (Directory.Exists(Path.Combine(c, "tweaks"))) return c;
        }
        throw new DirectoryNotFoundException("catalog\\tweaks not found next to the tests or above them.");
    }
}
