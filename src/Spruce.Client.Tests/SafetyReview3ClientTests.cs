using Spruce.Client.Helper;
using Spruce.Client.Platform;
using Spruce.Core.Abstractions;
using Spruce.Core.Catalog;
using Spruce.Core.Journal;
using Spruce.Ipc;

namespace Spruce.Client.Tests;

/// <summary>Client-side fixes from the third 2026-12-07 safety review: the user-writable journal is checked against the
/// catalogue before Spruce acts on it, and tweaks that change the same setting run on the same side (one journal).</summary>
public class SafetyReview3ClientTests
{
    private static TweakDefinition Def(string id) => TestEnv.Catalog.Tweaks.Single(t => t.Id == id);

    private static void Helper(TestEnv env) =>
        env.Helper.Handle = (r, _) => r is CreateRestorePointRequest
            ? Task.FromResult<HelperResult>(new RestorePointResult(true, false, env.Sys.Clock.GetUtcNow()))
            : throw new HelperException(IpcErrorCode.Unsupported, "no");

    /// <summary>Rewrites the run file the way any program the user runs could, then makes the journal read it again.</summary>
    private static void Tamper(TestEnv env, Func<string, string> edit)
    {
        foreach (var f in Directory.EnumerateFiles(env.Rt.Options.JournalDirectory, "run-*.jsonl"))
            File.WriteAllText(f, edit(File.ReadAllText(f)));
        env.Rt.LocalTweaks.Journal.Reload();
    }

    [Fact]
    public async Task A_planted_journal_record_for_HKLM_is_never_undone()
    {
        await using var env = new TestEnv();
        Helper(env);
        const string adv = @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced";
        const string run = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run";
        env.Sys.Registry.SetValue(RegHive.HKCU, adv, "TaskbarAl", new RegValue(RegValueKind.DWord, 1u));
        var r = await env.Rt.LocalTweaks.ApplyAsync([(Def("taskbar.align-left"), true)], "t", false, null, default);
        Assert.NotNull(r.RunId);

        // The record now claims to be a value under HKLM\...\Run, with the attacker's program as its "prior".
        Tamper(env, s => s.Replace("\"hkcu\"", "\"hklm\"", StringComparison.OrdinalIgnoreCase)
            .Replace(adv.Replace(@"\", @"\\"), run.Replace(@"\", @"\\"), StringComparison.Ordinal)
            .Replace("\"TaskbarAl\"", "\"Updater\"", StringComparison.Ordinal));

        var undo = await env.Rt.LocalTweaks.UndoAsync(r.RunId!, default);
        Assert.False(undo.Ok);
        Assert.Contains(undo.Failures, f => f.Error == JournalTrust.Mismatch);
        Assert.Null(env.Sys.Registry.GetValue(RegHive.HKLM, run, "Updater"));
        Assert.Equal(0u, (uint)env.Sys.Registry.GetValue(RegHive.HKCU, adv, "TaskbarAl")!.Data); // not touched either
    }

    [Fact]
    public async Task A_command_record_naming_another_program_is_never_run()
    {
        await using var env = new TestEnv();
        Helper(env);
        var cmd = Def("sound.windows-sounds-off").Steps.OfType<CommandStep>().Single();
        env.Sys.Processes.Handler = (_, args) => args.SequenceEqual(cmd.DetectArgs!) ? new ProcessResult(1, "", "") : new ProcessResult(0, "", "");
        var r = await env.Rt.LocalTweaks.ApplyAsync([(Def("sound.windows-sounds-off"), true)], "t", false, null, default);
        Assert.NotNull(r.RunId);

        Tamper(env, s => s.Replace(cmd.File.Replace(@"\", @"\\"), @"C:\\Users\\bob\\AppData\\Local\\evil.exe", StringComparison.Ordinal));
        env.Sys.Processes.Calls.Clear();

        var undo = await env.Rt.LocalTweaks.UndoAsync(r.RunId!, default);
        Assert.Contains(undo.Failures, f => f.Error == JournalTrust.Mismatch);
        Assert.DoesNotContain(env.Sys.Processes.Calls, c => c.File.Contains("evil", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task An_untampered_local_run_still_undoes()
    {
        await using var env = new TestEnv();
        Helper(env);
        const string adv = @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced";
        env.Sys.Registry.SetValue(RegHive.HKCU, adv, "TaskbarAl", new RegValue(RegValueKind.DWord, 1u));
        var r = await env.Rt.LocalTweaks.ApplyAsync([(Def("taskbar.align-left"), true)], "t", false, null, default);
        var undo = await env.Rt.LocalTweaks.UndoAsync(r.RunId!, default);
        Assert.True(undo.Ok, string.Join("; ", undo.Failures.Select(f => f.Error)));
        Assert.Equal(1u, (uint)env.Sys.Registry.GetValue(RegHive.HKCU, adv, "TaskbarAl")!.Data);
    }

    [Fact]
    public async Task A_helper_only_tweak_is_never_trusted_from_the_users_journal()
    {
        await using var env = new TestEnv();
        Assert.Null(env.Rt.LocalTweaks.LocalDefinition("privacy.telemetry"));     // helper only
        Assert.NotNull(env.Rt.LocalTweaks.LocalDefinition("taskbar.align-left")); // local
        Assert.All(env.Rt.LocalTweaks.LocalDefinition("privacy.copilot")!.Steps, s => Assert.IsType<AppxStep>(s)); // split: its user part
    }

    /// <summary>Undo review finding 4: the "held by another tweak" check only sees one journal. Two tweaks that change the
    /// same setting must therefore run on the same side (both in the helper's journal, or both in the user's).</summary>
    [Fact]
    public void Tweaks_that_change_the_same_setting_run_on_the_same_side()
    {
        static string? Target(TweakStep s) => s switch
        {
            RegistryStep r => $"reg|{r.Hive}|{r.Path}|{r.Name}".ToLowerInvariant(),
            RegistryKeyStep k => $"key|{k.Hive}|{k.Path}".ToLowerInvariant(),
            ServiceStep v => $"svc|{v.Name}".ToLowerInvariant(),
            ScheduledTaskStep t => $"task|{t.Path}".ToLowerInvariant(),
            AppxStep a => $"appx|{a.Package}".ToLowerInvariant(),
            _ => null,
        };
        static bool Local(TweakDefinition t, TweakStep s) => TweakRouting.Route(t) switch
        {
            TweakRoute.Local => true,
            TweakRoute.Split => s is AppxStep,
            _ => false,
        };
        var sides = TestEnv.Catalog.Tweaks.Where(t => t.Kind == TweakKind.Toggle)
            .SelectMany(t => t.Steps.Select(s => (Key: Target(s), Local: Local(t, s), t.Id)))
            .Where(x => x.Key is not null)
            .GroupBy(x => x.Key)
            .Where(g => g.Select(x => x.Local).Distinct().Count() > 1)
            .Select(g => $"{g.Key}: {string.Join(", ", g.Select(x => $"{x.Id}={(x.Local ? "local" : "helper")}"))}")
            .ToList();
        Assert.Empty(sides);
        Assert.Equal(TweakRoute.Helper, TweakRouting.Route(Def("explorer.open-to-this-pc"))); // LaunchTo, like explorer.remove-home
    }

    // ---- data-loss review finding 6: "moved to the Recycle Bin" must be true ----

    [Fact]
    public void Items_the_Recycle_Bin_would_not_keep_are_refused()
    {
        const long gb = 1L << 30;
        Assert.Null(ShellRecycleMover.Refusal(new(true, false, null, 500 * gb, 1 * gb)));
        Assert.NotNull(ShellRecycleMover.Refusal(new(false, false, null, 500 * gb, 1)));          // USB stick, network share
        Assert.NotNull(ShellRecycleMover.Refusal(new(true, true, null, 500 * gb, 1)));            // NukeOnDelete / NoRecycleFiles
        Assert.NotNull(ShellRecycleMover.Refusal(new(true, false, null, 500 * gb, 30 * gb)));     // over the 5% default
        Assert.NotNull(ShellRecycleMover.Refusal(new(true, false, 1 * gb, 500 * gb, 2 * gb)));    // over the set limit
        Assert.Null(ShellRecycleMover.Refusal(new(true, false, 100 * gb, 500 * gb, 30 * gb)));
    }

    /// <summary>Reads the real drive and Recycle Bin settings, recycles nothing.</summary>
    [Fact]
    public void Recycle_facts_on_this_PC()
    {
        if (!OperatingSystem.IsWindows()) return;
        var dir = Path.Combine(Path.GetTempPath(), "spruce-recycle-facts", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var file = Path.Combine(dir, "x.tmp");
            File.WriteAllBytes(file, new byte[4096]);
            var f = ShellRecycleMover.Facts(file);
            Assert.True(f.LocalFixedDrive);
            Assert.Equal(4096, f.ItemBytes);
            Assert.True(f.DriveBytes > 0);
            Assert.False(ShellRecycleMover.Facts(@"\\server\share\x.tmp").LocalFixedDrive);
        }
        finally { Directory.Delete(dir, true); }
    }
}
