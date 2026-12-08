using Spruce.Client.Helper;
using Spruce.Client.Services;
using Spruce.Client.State;
using Spruce.Core.Abstractions;
using Spruce.Ipc;
using Spruce.Presentation.Services;
using M = Spruce.Presentation.Models;

namespace Spruce.Client.Tests;

/// <summary>Smart Care, Performance and Undo history without the helper: tasks that need it aren't picked, a run
/// skips them with a note and still finishes, and a split undo changes nothing when the helper is missing.</summary>
public class HelperMissingRunTests
{
    private const string Temp = @"C:\Users\bob\AppData\Local\Temp";
    private static readonly DateTimeOffset Old = new(2026, 11, 1, 0, 0, 0, TimeSpan.Zero);
    private const string CopilotAppx = "Microsoft.Copilot";
    private const string AppxRefusalFromHelper = "Couldn't read the current state: " + TweakRouting.HelperAppxRefusal;

    private static IEnumerable<M.ReviewItem> Items(M.ModuleScanResult r) => r.Categories.SelectMany(c => c.Items);

    // ---- Smart Care ----

    [Fact]
    public async Task Smart_scan_without_the_helper_lists_its_tasks_unticked_with_a_note()
    {
        await using var env = new TestEnv();
        env.Helper.Down = true;

        var r = await new ClientScanService(env.Rt).ScanAsync(M.ModuleId.Smart, new ListProgress<M.ScanProgress>(), default);

        var tasks = r.Categories.Single(c => c.Id == "tasks");
        Assert.NotEmpty(tasks.Items);
        Assert.All(tasks.Items, i => Assert.False(i.Selected));
        Assert.Contains("helper isn't running", tasks.Note);
        var card = r.Cards.Single(c => c.Key == ClientScanService.CardPerformance);
        Assert.Equal(0, card.Value);
        Assert.Equal("the helper isn't running", card.Sub);
    }

    [Fact]
    public async Task Smart_scan_with_the_helper_ticks_its_tasks()
    {
        await using var env = new TestEnv();

        var r = await new ClientScanService(env.Rt).ScanAsync(M.ModuleId.Smart, new ListProgress<M.ScanProgress>(), default);

        var tasks = r.Categories.Single(c => c.Id == "tasks");
        Assert.All(tasks.Items, i => Assert.True(i.Selected));
        Assert.Null(tasks.Note);
        Assert.Equal(tasks.Items.Count, r.Cards.Single(c => c.Key == ClientScanService.CardPerformance).Value);
    }

    [Fact]
    public async Task Smart_run_without_the_helper_finishes_with_the_default_selection()
    {
        await using var env = new TestEnv();
        env.Helper.Down = true;
        env.Sys.Files.AddFile(Temp + @"\old.tmp", 2_000_000, Old, Old);
        var scan = new ClientScanService(env.Rt);
        await scan.ScanAsync(M.ModuleId.Smart, new ListProgress<M.ScanProgress>(), default);

        var sum = await scan.RunAsync(M.ModuleId.Smart, [], new ListProgress<M.RunProgress>(), default);

        Assert.False(env.Sys.Files.FileExists(Temp + @"\old.tmp"));
        Assert.Equal(2_000_000, sum.HeldBytes);
        Assert.NotNull(sum.HistoryEntryId);
        Assert.Equal("0", sum.Stats[1].Value);   // no tasks ran
    }

    [Fact]
    public async Task Smart_run_with_helper_tasks_ticked_anyway_skips_them_with_a_note()
    {
        await using var env = new TestEnv();
        env.Helper.Down = true;
        env.Sys.Files.AddFile(Temp + @"\old.tmp", 2_000_000, Old, Old);
        var scan = new ClientScanService(env.Rt);
        var found = await scan.ScanAsync(M.ModuleId.Smart, new ListProgress<M.ScanProgress>(), default);

        var sum = await scan.RunAsync(M.ModuleId.Smart, Items(found).Select(i => i.Id).ToList(), new ListProgress<M.RunProgress>(), default);

        Assert.False(env.Sys.Files.FileExists(Temp + @"\old.tmp"));
        Assert.Contains("need the helper, so they didn't run", sum.Sub);
        Assert.Contains("Flush DNS", sum.Sub, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(2_000_000, sum.HeldBytes);
    }

    // ---- Performance ----

    [Fact]
    public async Task Performance_run_without_the_helper_still_switches_startup_items_off()
    {
        await using var env = new TestEnv();
        env.Helper.Down = true;
        env.Sys.Startup.Items.Add(new StartupItem("heavy", "Heavy App", "Contoso", @"C:\Heavy\heavy.exe", StartupSource.RunKeyUser, true, "High"));
        var scan = new ClientScanService(env.Rt);
        var found = await scan.ScanAsync(M.ModuleId.Performance, new ListProgress<M.ScanProgress>(), default);

        var maint = found.Categories.Single(c => c.Id == "maint");
        Assert.All(maint.Items, i => Assert.False(i.Selected));
        Assert.NotNull(maint.Note);
        Assert.Equal(0, found.Cards.Single(c => c.Key == "maintenance").Value);
        Assert.True(Items(found).Single(i => i.Id == "st:heavy").Selected);

        var sum = await scan.RunAsync(M.ModuleId.Performance, Items(found).Select(i => i.Id).ToList(), new ListProgress<M.RunProgress>(), default);

        Assert.False(env.Sys.Startup.Items.Single().Enabled);
        Assert.Contains("didn't run", sum.Sub);
        Assert.Equal("1", sum.Stats[1].Value);
    }

    [Fact]
    public async Task Performance_run_of_helper_tasks_alone_without_the_helper_asks_for_it()
    {
        await using var env = new TestEnv();
        env.Helper.Down = true;
        var scan = new ClientScanService(env.Rt);
        var found = await scan.ScanAsync(M.ModuleId.Performance, new ListProgress<M.ScanProgress>(), default);

        await Assert.ThrowsAsync<HelperUnavailableException>(() =>
            scan.RunAsync(M.ModuleId.Performance, Items(found).Where(i => i.Id.StartsWith("mt:", StringComparison.Ordinal)).Select(i => i.Id).ToList(),
                new ListProgress<M.RunProgress>(), default));
    }

    [Fact]
    public async Task Maintenance_runs_the_per_user_task_then_asks_for_the_helper_for_the_rest()
    {
        await using var env = new TestEnv();
        env.Helper.Down = true;
        var perf = new ClientPerformanceService(env.Rt);
        var progress = new ListProgress<M.RunProgress>();

        // The Performance page can't show a partial result, so a skipped task brings up the helper sheet; the icon cache
        // still ran and is in history, and the skipped task's row never reads as finished.
        await Assert.ThrowsAsync<HelperUnavailableException>(() =>
            perf.RunMaintenanceAsync(["user.rebuild-icon-cache", "maint.flush-dns"], progress, default));

        Assert.Contains(env.Sys.Processes.Calls, c => c.File.EndsWith("ie4uinit.exe", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(progress.Items, p => p.CardKey == "user.rebuild-icon-cache" && p.Fraction >= 1);
        Assert.DoesNotContain(progress.Items, p => p.CardKey == "maint.flush-dns" && p.Fraction >= 1);
        Assert.Single(env.Rt.History.All());
        Assert.NotNull(env.Rt.MaintenanceDates.Get("user.rebuild-icon-cache"));
        Assert.Null(env.Rt.MaintenanceDates.Get("maint.flush-dns"));

        // Only tasks that need the helper: nothing ran.
        await Assert.ThrowsAsync<HelperUnavailableException>(() => perf.RunMaintenanceAsync(["maint.flush-dns"], null, default));
        Assert.Single(env.Rt.History.All());
    }

    [Fact]
    public async Task Smart_care_tasks_without_the_helper_are_skipped_with_a_note()
    {
        await using var env = new TestEnv();
        env.Helper.Down = true;
        var progress = new ListProgress<M.RunProgress>();

        var run = await ClientPerformanceService.RunTasksAsync(env.Rt, ["user.rebuild-icon-cache", "maint.flush-dns"], _ => "maintenance",
            progress, record: true, default);

        Assert.Equal(1, run.Result.Succeeded);
        Assert.Equal(1, run.Result.Failed);
        Assert.Contains("needs the helper, so it didn't run", run.Result.Message);
        Assert.NotNull(run.HelperMissing);
        // A shared card still reaches the end.
        Assert.Contains(progress.Items, p => p.CardKey == "maintenance" && p.Fraction >= 1);
    }

    [Fact]
    public void Only_the_icon_cache_task_runs_without_the_helper()
    {
        Assert.False(ClientPerformanceService.NeedsHelper("user.rebuild-icon-cache"));
        Assert.True(ClientPerformanceService.NeedsHelper("maint.free-ram"));
        Assert.True(ClientPerformanceService.NeedsHelper("maint.flush-dns"));
        Assert.True(ClientPerformanceService.NeedsHelper("maintenance.registry-backup"));
        Assert.True(ClientPerformanceService.NeedsHelper("maint.unknown"));
    }

    [Fact]
    public async Task Helper_reachable_check_answers_for_each_kind_of_connection()
    {
        await using var up = new TestEnv();
        Assert.True(await up.Rt.HelperReachableAsync(default));

        await using var down = new TestEnv();
        down.Helper.Down = true;
        Assert.False(await down.Rt.HelperReachableAsync(default));

        var offline = down.RuntimeWith(new OfflineHelperConnection("no helper"));
        Assert.False(await offline.HelperReachableAsync(default));
    }

    // ---- Undo history ----

    [Fact]
    public async Task Split_undo_without_the_helper_leaves_both_halves_alone()
    {
        await using var env = new TestEnv();
        env.Sys.Appx.Add(CopilotAppx);
        env.Helper.Handle = (r, _) => Task.FromResult<HelperResult>(r switch
        {
            CreateRestorePointRequest => new RestorePointResult(true, false, env.Sys.Clock.GetUtcNow()),
            ApplyTweaksRequest => new RunResult("h-run-1", [new TweakOutcome("privacy.copilot", false, AppxRefusalFromHelper)], RestartKind.Explorer, true),
            _ => throw new HelperException(IpcErrorCode.Unsupported, "no"),
        });
        var applied = await new ClientProtectionService(env.Rt).ApplyPrivacyAsync(["privacy.copilot"], null, default);
        Assert.DoesNotContain(env.Sys.Appx.ListInstalled(), p => p.Name == CopilotAppx);
        var (_, localRun) = SplitRun.Parse(env.Rt.History.Find(applied.HistoryEntryId!)!.UndoArg!);

        // The app started again without the helper.
        var offline = env.RuntimeWith(new OfflineHelperConnection("no helper"));
        await Assert.ThrowsAsync<HelperUnavailableException>(() => new ClientHistoryService(offline).UndoAsync(applied.HistoryEntryId!, default));

        Assert.DoesNotContain(env.Sys.Appx.ListInstalled(), p => p.Name == CopilotAppx);   // the Store app wasn't put back
        Assert.False(offline.LocalTweaks.Journal.GetRun(localRun)!.FullyUndone);
        Assert.False(offline.History.Find(applied.HistoryEntryId!)!.Undone);
        Assert.Empty(env.Helper.Requests.OfType<UndoRunRequest>());
    }
}
