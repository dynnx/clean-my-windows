using Spruce.Client.Helper;
using Spruce.Client.State;
using Spruce.Core.Abstractions;
using Spruce.Ipc;
using Spruce.Presentation.Infrastructure;
using M = Spruce.Presentation.Models;
using Spruce.Presentation.Services;

namespace Spruce.Client.Services;

/// <summary>Performance: startup items and heavy apps in-process (as the user), maintenance through the helper's
/// fixed table (plus the two jobs that must run as the user), and the speed presets as one journaled helper run.</summary>
public sealed class ClientPerformanceService(ClientRuntime rt) : IPerformanceService
{
    internal enum MaintKind { Helper, FreeRam, IconCache, CatalogAction }

    internal sealed record MaintDef(string Id, string Name, string Description, MaintKind Kind, bool Restart = false, bool Recommended = false);

    /// <summary>Maintenance tasks, in display order. Helper ids are the helper's fixed table (docs/HELPER.md §2.3).</summary>
    internal static readonly IReadOnlyList<MaintDef> Maintenance =
    [
        new("maint.free-ram", "Free up RAM", "Empty the standby memory list.", MaintKind.FreeRam, Recommended: true),
        new("maint.flush-dns", "Flush DNS cache", "Fixes sites that moved but still open the old address.", MaintKind.Helper, Recommended: true),
        new("maint.optimize-drives", "Optimise drives", "TRIM for SSDs, defragment for hard disks.", MaintKind.Helper, Recommended: true),
        new("user.rebuild-icon-cache", "Rebuild icon cache", "Fixes blank or wrong icons.", MaintKind.IconCache),
        new("maint.sfc", "Check system files", "Runs sfc /scannow to find and repair damaged Windows files. Can take a while.", MaintKind.Helper),
        new("maint.dism-restore-health", "Repair the Windows image", "Runs DISM /RestoreHealth. Can take a while.", MaintKind.Helper),
        new("maint.component-cleanup", "Clean up update leftovers", "Removes superseded Windows components (DISM).", MaintKind.Helper),
        new("maint.restart-audio", "Restart sound service", "Fixes sound that stopped working.", MaintKind.Helper),
        new("maint.reset-network", "Reset network stack", "Resets Winsock and TCP/IP. Removes static IP and custom DNS settings and can remove VPN entries. Restart needed.", MaintKind.Helper, Restart: true),
        new("maintenance.registry-backup", "Back up the registry", "Saves a copy of the registry now.", MaintKind.CatalogAction),
        new("maintenance.reset-windows-update", "Repair Windows Update", "Resets the update components. Use only if updates fail.", MaintKind.CatalogAction),
        new("maint.check-disk-on-restart", "Check disk at next restart", "Runs a disk check on the system drive when Windows starts.", MaintKind.Helper, Restart: true),
    ];

    internal static readonly IReadOnlyList<(string Id, string Name, string Description)> PresetInfo =
    [
        ("gentle", "Gentle", "Small, safe changes that never get in the way."),
        ("balanced", "Balanced", "Gentle plus visual effects, power and background tuning."),
        ("thorough", "Thorough", "Balanced plus service tuning and app removals."),
    ];

    // ---- startup ----

    public Task<IReadOnlyList<M.StartupItem>> GetStartupItemsAsync(CancellationToken ct) =>
        Task.Run<IReadOnlyList<M.StartupItem>>(() => rt.System.Startup.List().Select(Map).ToList(), ct);

    public static M.StartupItem Map(StartupItem s) => new(s.Id, s.Name, s.Publisher ?? "", Location(s.Source), Impact(s.Impact), s.Enabled);

    public static string Location(StartupSource s) => s switch
    {
        StartupSource.RunKeyUser => "Registry (this account)",
        StartupSource.RunKeyMachine => "Registry (all users)",
        StartupSource.StartupFolderUser => "Startup folder",
        StartupSource.StartupFolderAll => "Startup folder (all users)",
        StartupSource.ScheduledTaskLogon => "Scheduled task",
        _ => "Store app",
    };

    /// <summary>True for items only this account starts, which the app can switch without admin rights.</summary>
    public static bool IsPerUser(StartupSource s) => s is StartupSource.RunKeyUser or StartupSource.StartupFolderUser or StartupSource.StoreApp;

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
        var item = rt.System.Startup.List().FirstOrDefault(s => s.Id == id) ?? throw new InvalidOperationException("That startup item is gone.");
        try
        {
            await Task.Run(() => rt.System.Startup.SetEnabled(id, enabled), ct).ConfigureAwait(false);
        }
        catch (Exception e) when (e is UnauthorizedAccessException or System.Security.SecurityException)
        {
            throw new InvalidOperationException(
                $"{item.Name} starts for every account on this PC, so switching it needs administrator rights. Use Task Manager → Startup apps for this one.", e);
        }
        if (record)
            rt.Record(M.ModuleId.Performance, $"{item.Name} {(enabled ? "starts" : "no longer starts")} with Windows", Location(item.Source),
                UndoKind.Startup, StartupUndo.Make(id, !enabled));
    }

    // ---- heavy apps ----

    public Task<IReadOnlyList<M.HeavyConsumer>> GetHeavyConsumersAsync(CancellationToken ct) =>
        Task.Run<IReadOnlyList<M.HeavyConsumer>>(() => rt.System.RunningApps.TopByUsage(8)
            .Select(a => new M.HeavyConsumer(a.ProcessId, string.IsNullOrWhiteSpace(a.Title) ? a.Name : a.Title!, a.CpuPercent, a.WorkingSetBytes)).ToList(), ct);

    public async Task QuitProcessAsync(int processId, CancellationToken ct)
    {
        if (!await Task.Run(() => rt.System.RunningApps.TryQuit(processId), ct).ConfigureAwait(false))
            throw new InvalidOperationException("That app didn't close. It may be waiting for you to save something.");
    }

    // ---- maintenance ----

    public Task<IReadOnlyList<M.MaintenanceTask>> GetMaintenanceTasksAsync(CancellationToken ct) =>
        Task.FromResult(Tasks(rt));

    internal static IReadOnlyList<M.MaintenanceTask> Tasks(ClientRuntime rt) =>
        Maintenance.Where(m => m.Kind != MaintKind.CatalogAction || rt.Catalog.Tweak(m.Id) is not null)
            .Select(m => new M.MaintenanceTask(m.Id, m.Name, m.Description, rt.MaintenanceDates.Get(m.Id), m.Restart, m.Recommended))
            .ToList();

    public Task<M.OperationResult> RunMaintenanceAsync(IReadOnlyCollection<string> taskIds, IProgress<M.RunProgress>? progress, CancellationToken ct) =>
        RunTasksAsync(rt, taskIds, id => id, progress, record: true, ct);

    /// <summary>Runs tasks one after another; <paramref name="cardOf"/> names the progress key for each task id.</summary>
    internal static async Task<M.OperationResult> RunTasksAsync(ClientRuntime rt, IReadOnlyCollection<string> taskIds, Func<string, string> cardOf,
        IProgress<M.RunProgress>? progress, bool record, CancellationToken ct)
    {
        var wanted = taskIds.ToHashSet(StringComparer.Ordinal);
        var list = Maintenance.Where(m => wanted.Contains(m.Id)).ToList();
        int ok = 0, failed = 0;
        var restart = false;
        var notes = new List<string>();
        var done = new List<string>();
        for (var i = 0; i < list.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            var m = list[i];
            var key = cardOf(m.Id);
            var (from, to) = cardOf(m.Id) == m.Id ? (0.0, 1.0) : (i / (double)list.Count, (i + 1) / (double)list.Count);
            void Report(double f) => progress?.Report(new M.RunProgress(key, from + (to - from) * Math.Clamp(f, 0, 1), m.Name));
            Report(0);
            try
            {
                var (good, needsRestart, note) = await RunOneAsync(rt, m, Report, ct).ConfigureAwait(false);
                if (good) { ok++; done.Add(m.Name); rt.MaintenanceDates.Set(m.Id, rt.Now); restart |= needsRestart; }
                else { failed++; if (note is not null) notes.Add($"{m.Name}: {note}"); }
            }
            catch (InvalidOperationException e) when (e is not HelperUnavailableException)
            {
                failed++;
                notes.Add($"{m.Name}: {e.Message}");
            }
            Report(1);
        }
        string? historyId = null;
        if (record && ok > 0)
            historyId = rt.Record(M.ModuleId.Performance, $"Maintenance: {Format.Plural(ok, "task")}", string.Join(", ", done)).Id;
        return new M.OperationResult(ok, failed, restart, historyId, notes.Count > 0 ? string.Join(" ", notes) : null);
    }

    private static async Task<(bool Ok, bool Restart, string? Note)> RunOneAsync(ClientRuntime rt, MaintDef m, Action<double> report, CancellationToken ct)
    {
        switch (m.Kind)
        {
            case MaintKind.Helper:
            {
                var r = await rt.Helper.CallAsync((c, t) => c.RunMaintenanceAsync(m.Id, Progresses.Fraction((f, _) => report(f)), t), ct).ConfigureAwait(false);
                return (r.Ok, Mapping.NeedsRestart(r.Restart), r.Ok ? null : r.Summary ?? "It didn't finish.");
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
                return (r.ExitCode == 0, false, r.ExitCode == 0 ? null : "Windows didn't rebuild it.");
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
        if (info.Id is null || defs.Count == 0) throw new InvalidOperationException("Unknown preset.");
        var r = await rt.Tweaks.ApplyAsync(defs.Select(d => (d.Id, true)).ToList(), M.ModuleId.Performance,
            $"Preset: {info.Name}", Format.Plural(defs.Count, "change"), progress, ct).ConfigureAwait(false);
        return new M.OperationResult(r.Ok, r.Failed, r.Restart, r.HistoryId,
            r.Failed > 0 ? $"{Format.Plural(r.Failed, "change")} couldn't be made." : null);
    }
}
