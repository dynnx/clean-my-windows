using Spruce.Client.Services;
using Spruce.Client.State;
using Spruce.Core.Abstractions;
using Spruce.Ipc;
using Spruce.Presentation.Services;
using M = Spruce.Presentation.Models;

namespace Spruce.Client.Tests;

/// <summary>Brief 2 on the client: the Expert Prefetch rule (Cleanup only, Expert mode only, never Smart Care), the drive
/// tools, Configure Scan (parts left out aren't scanned) and the Performance toggles on the Tweaks page.</summary>
public class Brief2FeatureTests
{
    private static Task<HelperResult> EmptyJunk(HelperRequest r) => Task.FromResult<HelperResult>(r switch
    {
        ScanJunkRequest => new JunkScanResult("tok-0123456789abcdef", DateTimeOffset.UnixEpoch, []),
        DetectTweaksRequest => new TweakStatesResult([]),
        _ => new OkResult(true, null),
    });

    // ---- Prefetch ----

    [Fact]
    public async Task Prefetch_is_scanned_only_by_cleanup_in_expert_mode()
    {
        await using var env = new TestEnv();
        env.Helper.Handle = (r, _) => EmptyJunk(r);
        var scan = new ClientScanService(env.Rt);

        await scan.ScanAsync(M.ModuleId.Cleanup, new ListProgress<M.ScanProgress>(), default);
        var off = env.Helper.Single<ScanJunkRequest>();
        Assert.DoesNotContain("junk.prefetch", off.RuleIds);
        Assert.False(off.ExpertMode);
        Assert.DoesNotContain(env.Rt.Cleanup.Last!.Entries, e => e.Rule.Id == "junk.prefetch");

        env.Settings.Save(env.Settings.Load() with { ExpertMode = true });
        while (env.Helper.Requests.TryDequeue(out _)) { }
        await scan.ScanAsync(M.ModuleId.Cleanup, new ListProgress<M.ScanProgress>(), default);
        var on = env.Helper.Single<ScanJunkRequest>();
        Assert.Contains("junk.prefetch", on.RuleIds);
        Assert.True(on.ExpertMode);

        // Smart Care never, Expert mode or not.
        while (env.Helper.Requests.TryDequeue(out _)) { }
        await scan.ScanAsync(M.ModuleId.Smart, new ListProgress<M.ScanProgress>(), default);
        var smart = env.Helper.Single<ScanJunkRequest>();
        Assert.DoesNotContain("junk.prefetch", smart.RuleIds);
        Assert.False(smart.ExpertMode);
    }

    // ---- Configure Scan ----

    [Fact]
    public async Task Parts_left_out_of_a_cleanup_scan_are_not_scanned()
    {
        await using var env = new TestEnv();
        env.Helper.Handle = (r, _) => EmptyJunk(r);
        var scan = new ClientScanService(env.Rt);

        await scan.ScanAsync(M.ModuleId.Cleanup, new M.ScanScope(M.ModuleId.Cleanup, ["junk", "recycle"]), new ListProgress<M.ScanProgress>(), default);

        // Only browser caches were asked for: they are the user's own (no helper), so the helper gets nothing to scan.
        Assert.Empty(env.Helper.Requests.OfType<ScanJunkRequest>());
        Assert.All(env.Rt.Cleanup.Last!.Entries, e => Assert.Equal("Browser caches", e.Rule.Group));
    }

    [Fact]
    public async Task Parts_left_out_of_smart_care_are_not_scanned()
    {
        await using var env = new TestEnv();
        env.Helper.Handle = (r, _) => EmptyJunk(r);
        var scan = new ClientScanService(env.Rt);

        var result = await scan.ScanAsync(M.ModuleId.Smart,
            new M.ScanScope(M.ModuleId.Smart, [ClientScanService.CardCleanup, ClientScanService.CardProtection]), new ListProgress<M.ScanProgress>(), default);

        Assert.Empty(env.Helper.Requests.OfType<ScanJunkRequest>());
        Assert.Empty(env.Helper.Requests.OfType<DefenderStatusRequest>());
        Assert.DoesNotContain(result.Categories, c => c.CardKey == ClientScanService.CardCleanup);
    }

    [Fact]
    public async Task Protection_without_privacy_reads_no_settings()
    {
        await using var env = new TestEnv();
        env.Helper.Handle = (r, _) => EmptyJunk(r);
        var result = await new ClientScanService(env.Rt).ScanAsync(M.ModuleId.Protection,
            new M.ScanScope(M.ModuleId.Protection, ["privacy"]), new ListProgress<M.ScanProgress>(), default);
        Assert.Empty(env.Helper.Requests.OfType<DetectTweaksRequest>());
        Assert.Empty(result.Categories);
    }

    // ---- drive tools ----

    [Fact]
    public async Task Drives_are_read_here_system_first_with_ssd_known_or_not()
    {
        await using var env = new TestEnv();
        env.Sys.Machine.DriveList.Clear();
        env.Sys.Machine.DriveList.Add(new DriveInfoLite(@"D:\", "Games", 2000, 900, false, false, "NTFS", false));
        env.Sys.Machine.DriveList.Add(new DriveInfoLite(@"C:\", null, 1000, 100, true, true, "NTFS", true));
        env.Sys.Machine.DriveList.Add(new DriveInfoLite(@"E:\", "Data", 500, 50, false, false, "NTFS", null));

        var drives = await new ClientToolsService(env.Rt).GetDrivesAsync(default);

        Assert.Equal(['C', 'D', 'E'], drives.Select(d => d.Letter));
        Assert.Equal([true, false, null], drives.Select(d => d.IsSsd));
        Assert.Equal("Games", drives[1].Label);
        Assert.False(string.IsNullOrEmpty(drives[0].Label)); // no label: "Windows" for the system drive
        Assert.Empty(env.Helper.Requests);
    }

    [Fact]
    public async Task Optimising_a_drive_sends_only_its_letter_and_streams_the_output()
    {
        await using var env = new TestEnv();
        env.Helper.Capabilities.Add(ClientToolsService.CapDriveTools);
        env.Helper.Handle = (req, c) =>
        {
            c.Progress.Report(new OperationProgress(null, ProgressStages.Output, "Invoking retrim on Windows (C:)...\r\n\tRetrim: 100% complete."));
            return Task.FromResult<HelperResult>(new MaintenanceResult("optimizeDrive", true, 0, "The operation completed successfully.", RestartKind.None));
        };
        var lines = new ListProgress<ConsoleLine>();

        var r = await new ClientToolsService(env.Rt).OptimizeDriveAsync('c', lines, default);

        var req = env.Helper.Single<OptimizeDriveRequest>();
        Assert.Equal("C", req.Drive);
        Assert.True(req.StreamOutput);
        Assert.Equal(2, lines.Items.Count);
        Assert.Equal(1, r.Succeeded);
        var h = Assert.Single(env.Rt.History.All());
        Assert.Equal(UndoKind.None, h.UndoKind);
    }

    [Fact]
    public async Task Scheduling_a_check_needs_a_restart_and_is_not_undoable()
    {
        await using var env = new TestEnv();
        env.Helper.Capabilities.Add(ClientToolsService.CapDriveTools);
        env.Helper.Handle = (_, _) => Task.FromResult<HelperResult>(new MaintenanceResult("scheduleCheckDisk", true, 0, null, RestartKind.Reboot));

        var r = await new ClientToolsService(env.Rt).ScheduleCheckDiskAsync('D', default);

        Assert.Equal("D", env.Helper.Single<ScheduleCheckDiskRequest>().Drive);
        Assert.True(r.RestartNeeded);
        Assert.Equal(UndoKind.None, Assert.Single(env.Rt.History.All()).UndoKind);
    }

    [Fact]
    public async Task Drive_tools_refuse_a_non_letter_and_an_older_helper()
    {
        await using var env = new TestEnv();
        var svc = new ClientToolsService(env.Rt);
        await Assert.ThrowsAsync<InvalidOperationException>(() => svc.ScheduleCheckDiskAsync('1', default));
        await Assert.ThrowsAsync<InvalidOperationException>(() => svc.OptimizeDriveAsync('C', new ListProgress<ConsoleLine>(), default)); // no driveTools
        Assert.Empty(env.Helper.Requests.OfType<OptimizeDriveRequest>());
        Assert.Empty(env.Helper.Requests.OfType<ScheduleCheckDiskRequest>());
    }

    // ---- Tweaks page ----

    [Fact]
    public async Task Tweaks_page_lists_the_performance_toggles_without_recommending_them()
    {
        await using var env = new TestEnv();
        env.Helper.Handle = (r, _) => EmptyJunk(r);
        var list = await new ClientTweakService(env.Rt).GetTweaksAsync(default);
        foreach (var id in new[] { "services.sysmain-off", "services.diagtrack-off", "services.fax-off", "services.print-spooler-off",
                     "performance.multimedia-responsiveness", "performance.system-responsiveness-zero", "gaming.platform-clock-default",
                     "gaming.platform-clock-force", "context.classic-menu", "taskbar.align-left" })
            Assert.Contains(list, t => t.Id == id);
        Assert.All(list.Where(t => t.Id.StartsWith("services.", StringComparison.Ordinal)), t => Assert.Null(t.Recommended));
        Assert.Equal(M.Risk.Expert, list.Single(t => t.Id == "gaming.platform-clock-force").Risk);
    }
}
