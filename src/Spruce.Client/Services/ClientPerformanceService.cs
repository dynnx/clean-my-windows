using System.Runtime.ExceptionServices;
using Spruce.Client.Helper;
using Spruce.Client.State;
using Spruce.Core.Abstractions;
using Spruce.Ipc;
using Spruce.Presentation.Infrastructure;
using M = Spruce.Presentation.Models;
using Spruce.Presentation.Services;
using StartupIds = Spruce.Presentation.ViewModels.StartupIds;

namespace Spruce.Client.Services;

/// <summary>Performance: startup items and heavy apps in-process (as the user), maintenance through the helper's
/// fixed table (plus the two jobs that must run as the user), and the speed presets as one journaled helper run.</summary>
public sealed class ClientPerformanceService(ClientRuntime rt) : IPerformanceService
{
    internal enum MaintKind { Helper, FreeRam, IconCache, CatalogAction }

    internal sealed record MaintDef(string Id, string Name, string Description, MaintKind Kind, bool Restart = false, bool Recommended = false);

    /// <summary>Maintenance tasks, in display order. Helper ids are the helper's fixed table (docs/HELPER.md §2.3).</summary>
    internal static IReadOnlyList<MaintDef> Maintenance =>
    [
        new("maint.free-ram", L.T("MaintFreeRam"), L.T("MaintFreeRamDesc"), MaintKind.FreeRam, Recommended: true),
        new("maint.flush-dns", L.T("MaintFlushDns"), L.T("MaintFlushDnsDesc"), MaintKind.Helper, Recommended: true),
        new("maint.optimize-drives", L.T("MaintOptimizeDrives"), L.T("MaintOptimizeDrivesDesc"), MaintKind.Helper, Recommended: true),
        new("user.rebuild-icon-cache", L.T("MaintIconCache"), L.T("MaintIconCacheDesc"), MaintKind.IconCache),
        new("maint.sfc", L.T("MaintSfc"), L.T("MaintSfcDesc"), MaintKind.Helper),
        new("maint.dism-restore-health", L.T("MaintDism"), L.T("MaintDismDesc"), MaintKind.Helper),
        new("maint.component-cleanup", L.T("MaintComponentCleanup"), L.T("MaintComponentCleanupDesc"), MaintKind.Helper),
        new("maint.restart-audio", L.T("MaintRestartAudio"), L.T("MaintRestartAudioDesc"), MaintKind.Helper),
        new("maint.reset-network", L.T("MaintResetNetwork"), L.T("MaintResetNetworkDesc"), MaintKind.Helper, Restart: true),
        new("maintenance.registry-backup", L.T("MaintRegistryBackup"), L.T("MaintRegistryBackupDesc"), MaintKind.CatalogAction),
        new("maintenance.reset-windows-update", L.T("MaintResetWindowsUpdate"), L.T("MaintResetWindowsUpdateDesc"), MaintKind.CatalogAction),
        new("maint.check-disk-on-restart", L.T("MaintCheckDisk"), L.T("MaintCheckDiskDesc"), MaintKind.Helper, Restart: true),
    ];

    internal static IReadOnlyList<(string Id, string Name, string Description)> PresetInfo =>
    [
        ("gentle", L.T("PresetGentle"), L.T("PresetGentleDesc")),
        ("balanced", L.T("PresetBalanced"), L.T("PresetBalancedDesc")),
        ("thorough", L.T("PresetThorough"), L.T("PresetThoroughDesc")),
    ];

    // ---- startup ----

    public Task<IReadOnlyList<M.StartupItem>> GetStartupItemsAsync(CancellationToken ct) =>
        Task.Run<IReadOnlyList<M.StartupItem>>(() => rt.System.Startup.List().Select(Map).ToList(), ct);

    public static M.StartupItem Map(StartupItem s) => new(s.Id, s.Name, s.Publisher ?? "", Location(s), Impact(s.Impact), s.Enabled);

    /// <summary>Where an item starts from. RunOnce entries and tasks share a StartupSource with other items, so their
    /// id (Spruce.Windows' scheme, <see cref="StartupIds"/>) tells them apart.</summary>
    public static string Location(StartupItem s) =>
        StartupIds.IsRunOnce(s.Id) ? L.T(StartupIds.IsMachine(s.Id) ? "StartupSourceRunOnceMachine" : "StartupSourceRunOnceUser")
        : StartupIds.IsTask(s.Id) ? L.T(StartupIds.IsMachine(s.Id) ? "StartupSourceTaskMachine" : "StartupSourceTaskUser")
        : Location(s.Source);

    public static string Location(StartupSource s) => s switch
    {
        StartupSource.RunKeyUser => L.T("StartupSourceRunUser"),
        StartupSource.RunKeyMachine => L.T("StartupSourceRunMachine"),
        StartupSource.StartupFolderUser => L.T("StartupSourceFolderUser"),
        StartupSource.StartupFolderAll => L.T("StartupSourceFolderAll"),
        StartupSource.ScheduledTaskLogon => L.T("LeftoverScheduledTask"),
        _ => L.T("StartupSourceStore"),
    };

    /// <summary>True for items only this account starts, which the app can switch without admin rights.</summary>
    public static bool IsPerUser(StartupSource s) => s is StartupSource.RunKeyUser or StartupSource.StartupFolderUser or StartupSource.StoreApp;

    /// <summary>The same for one item: a task is per-user only when it runs as this account (its id says so).</summary>
    public static bool IsPerUser(StartupItem s) => StartupIds.IsTask(s.Id) ? !StartupIds.IsMachine(s.Id) : IsPerUser(s.Source);

    public static M.StartupImpact Impact(string? impact) => impact?.Trim().ToLowerInvariant() switch
    {
        "high" => M.StartupImpact.High,
        "medium" => M.StartupImpact.Medium,
        "low" => M.StartupImpact.Low,
        _ => M.StartupImpact.None,
    };

    public Task SetStartupEnabledAsync(string id, bool enabled, CancellationToken ct) => SetStartupAsync(rt, id, enabled, record: true, ct);

    internal static async Task SetStartupAsync(ClientRuntime rt, string id, bool enabled, bool record, CancellationToken ct)
    {
        // List() may run schtasks (when its task cache has expired); keep that off the caller's (UI) thread.
        var items = await Task.Run(() => rt.System.Startup.List(), ct).ConfigureAwait(false);
        var item = items.FirstOrDefault(s => s.Id == id) ?? throw new InvalidOperationException(L.T("StartupGone"));
        try
        {
            await Task.Run(() => rt.System.Startup.SetEnabled(id, enabled), ct).ConfigureAwait(false);
        }
        catch (Exception e) when (e is UnauthorizedAccessException or System.Security.SecurityException)
        {
            throw new InvalidOperationException(
                L.T(StartupIds.IsTask(id) || StartupIds.IsRunOnce(id) ? "StartupNeedsAdminOther" : "StartupNeedsAdmin", item.Name), e);
        }
        if (record)
            rt.Record(M.ModuleId.Performance, StartupIds.IsRunOnce(id)
                    ? (enabled ? L.T("HistoryRunOncePutBack", item.Name) : L.T("HistoryRunOnceRemoved", item.Name))
                    : enabled ? L.T("HistoryStartupOn", item.Name) : L.T("HistoryStartupOff", item.Name), Location(item),
                UndoKind.Startup, StartupUndo.Make(id, !enabled));
    }

    // ---- heavy apps ----

    public Task<IReadOnlyList<M.HeavyConsumer>> GetHeavyConsumersAsync(CancellationToken ct) =>
        Task.Run<IReadOnlyList<M.HeavyConsumer>>(() => rt.System.RunningApps.TopByUsage(8)
            .Select(a => new M.HeavyConsumer(a.ProcessId, string.IsNullOrWhiteSpace(a.Title) ? a.Name : a.Title!, a.CpuPercent, a.WorkingSetBytes)).ToList(), ct);

    public async Task QuitProcessAsync(int processId, CancellationToken ct)
    {
        if (!await Task.Run(() => rt.System.RunningApps.TryQuit(processId), ct).ConfigureAwait(false))
            throw new InvalidOperationException(L.T("PerfQuitFailed"));
    }

    // ---- maintenance ----

    public Task<IReadOnlyList<M.MaintenanceTask>> GetMaintenanceTasksAsync(CancellationToken ct) =>
        Task.FromResult(Tasks(rt));

    internal static IReadOnlyList<M.MaintenanceTask> Tasks(ClientRuntime rt) =>
        Maintenance.Where(m => m.Kind != MaintKind.CatalogAction || rt.Catalog.Tweak(m.Id) is not null)
            .Select(m => new M.MaintenanceTask(m.Id, m.Name, m.Description, rt.MaintenanceDates.Get(m.Id), m.Restart, m.Recommended))
            .ToList();

    /// <summary>True for a task only the helper can run (all but the per-user icon cache rebuild). Unknown ids count
    /// as needing it.</summary>
    internal static bool NeedsHelper(string id) => Maintenance.FirstOrDefault(m => m.Id == id) is not { Kind: MaintKind.IconCache };

    public async Task<M.OperationResult> RunMaintenanceAsync(IReadOnlyCollection<string> taskIds, IProgress<M.RunProgress>? progress, CancellationToken ct)
    {
        var run = await RunTasksAsync(rt, taskIds, id => id, progress, record: true, ct).ConfigureAwait(false);
        // A task was skipped because the helper is missing: say so with the helper sheet, as before. The page shows no
        // partial results, and it would mark the skipped tasks as done; what did run is already in history.
        if (run.HelperMissing is { } e) ExceptionDispatchInfo.Throw(e);
        return run.Result;
    }

    /// <summary>What <see cref="RunTasksAsync"/> did. <paramref name="HelperMissing"/>: the first task skipped because the
    /// helper couldn't be reached (the others still ran), or null.</summary>
    internal sealed record TaskRun(M.OperationResult Result, HelperNeededException? HelperMissing);

    /// <summary>Runs tasks one after another; <paramref name="cardOf"/> names the progress key for each task id. A task
    /// that needs the helper while it can't be reached is skipped with a note; it never stops the other tasks.</summary>
    internal static async Task<TaskRun> RunTasksAsync(ClientRuntime rt, IReadOnlyCollection<string> taskIds, Func<string, string> cardOf,
        IProgress<M.RunProgress>? progress, bool record, CancellationToken ct)
    {
        var wanted = taskIds.ToHashSet(StringComparer.Ordinal);
        var list = Maintenance.Where(m => wanted.Contains(m.Id)).ToList();
        int ok = 0, failed = 0;
        var restart = false;
        var notes = new List<string>();
        var done = new List<string>();
        var needHelper = new List<string>();
        HelperNeededException? helperMissing = null;
        for (var i = 0; i < list.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            var m = list[i];
            var key = cardOf(m.Id);
            var (from, to) = cardOf(m.Id) == m.Id ? (0.0, 1.0) : (i / (double)list.Count, (i + 1) / (double)list.Count);
            void Report(double f) => progress?.Report(new M.RunProgress(key, from + (to - from) * Math.Clamp(f, 0, 1), m.Name));
            Report(0);
            var skipped = false;
            try
            {
                var (good, needsRestart, note) = await RunOneAsync(rt, m, Report, ct).ConfigureAwait(false);
                if (good) { ok++; done.Add(m.Name); rt.MaintenanceDates.Set(m.Id, rt.Now); restart |= needsRestart; }
                else { failed++; if (note is not null) notes.Add(L.T("PerfTaskNote", m.Name, note)); }
            }
            catch (HelperNeededException e)
            {
                failed++;
                needHelper.Add(m.Name);
                helperMissing ??= e;
                skipped = true;
            }
            catch (InvalidOperationException e)
            {
                failed++;
                notes.Add(L.T("PerfTaskNote", m.Name, e.Message));
            }
            // A task's own row would read "Done" at 1; a card shared by several tasks still moves on.
            if (!skipped || key != m.Id) Report(1);
        }
        if (needHelper.Count > 0)
            notes.Add(L.Plural("PerfTasksNeedHelper", needHelper.Count, string.Join(L.T("ListSeparator"), needHelper)));
        string? historyId = null;
        if (record && ok > 0)
            historyId = rt.Record(M.ModuleId.Performance, L.Plural("HistoryMaintenance", ok), string.Join(L.T("ListSeparator"), done)).Id;
        return new TaskRun(new M.OperationResult(ok, failed, restart, historyId, notes.Count > 0 ? string.Join(" ", notes) : null), helperMissing);
    }

    private static async Task<(bool Ok, bool Restart, string? Note)> RunOneAsync(ClientRuntime rt, MaintDef m, Action<double> report, CancellationToken ct)
    {
        switch (m.Kind)
        {
            case MaintKind.Helper:
            {
                var r = await rt.Helper.CallAsync((c, t) => c.RunMaintenanceAsync(m.Id, Progresses.Fraction((f, _) => report(f)), t), ct).ConfigureAwait(false);
                return (r.Ok, Mapping.NeedsRestart(r.Restart), r.Ok ? null : r.Summary ?? L.T("PerfTaskUnfinished"));
            }
            case MaintKind.FreeRam:
            {
                var r = await rt.Helper.CallAsync((c, t) => c.TrimStandbyMemoryAsync(t), ct).ConfigureAwait(false);
                return (r.Ok, false, r.Detail);
            }
            case MaintKind.IconCache:
            {
                // Runs as the signed-in user (the icon cache is per user): Windows' own refresh tool.
                var exe = Path.Combine(Environment.SystemDirectory, "ie4uinit.exe");
                var r = await rt.System.Core.Processes.RunAsync(exe, ["-show"], TimeSpan.FromMinutes(1), ct).ConfigureAwait(false);
                return (r.ExitCode == 0, false, r.ExitCode == 0 ? null : L.T("PerfIconCacheFailed"));
            }
            default:
            {
                var r = await rt.Helper.CallAsync((c, t) => c.ApplyTweaksAsync([new Spruce.Ipc.TweakChange(m.Id, true)], rt.ExpertMode,
                    Progresses.Fraction((f, _) => report(f)), t), ct).ConfigureAwait(false);
                var outcome = r.Outcomes.FirstOrDefault(o => o.Id == m.Id);
                return (outcome?.Ok ?? true, Mapping.NeedsRestart(r.Restart), outcome?.Error);
            }
        }
    }

    // ---- presets ----

    public Task<IReadOnlyList<M.PerformancePreset>> GetPresetsAsync(CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<M.PerformancePreset>>(PresetInfo.Select(p =>
        {
            var defs = rt.Catalog.Preset(p.Id);
            return new M.PerformancePreset(p.Id, p.Name, p.Description, defs.Select(d => d.Id).ToList(),
                defs.Any(d => d.Restart is Core.Catalog.RestartNeed.Reboot or Core.Catalog.RestartNeed.SignOut));
        }).Where(p => p.TweakIds.Count > 0).ToList());

    public async Task<M.OperationResult> ApplyPresetAsync(string presetId, IProgress<double>? progress, CancellationToken ct)
    {
        var info = PresetInfo.FirstOrDefault(p => p.Id == presetId);
        var defs = rt.Catalog.Preset(presetId);
        if (info.Id is null || defs.Count == 0) throw new InvalidOperationException(L.T("PresetUnknown"));
        var r = await rt.Tweaks.ApplyAsync(defs.Select(d => (d.Id, true)).ToList(), M.ModuleId.Performance,
            L.T("HistoryPreset", info.Name), L.Plural("HistoryChanges", defs.Count), progress, ct).ConfigureAwait(false);
        return new M.OperationResult(r.Ok, r.Failed, r.Restart, r.HistoryId,
            r.Failed > 0 ? L.Plural("PresetNotMade", r.Failed) : null);
    }
}
