using Spruce.Core.Abstractions;
using Spruce.Ipc;

namespace Spruce.Helper;

/// <summary>The fixed maintenance jobs the helper will run. Each id maps to programs in System32 with fixed arguments.
/// Nothing from the client reaches a command line. Jobs that must run as the signed-in user (restart Explorer,
/// rebuild the icon cache) are not here: the UI does those itself, without elevation.</summary>
internal static class MaintenanceActions
{
    /// <summary>Killable = may be stopped part-way (Stop, or the client going away). Servicing jobs are not: killing
    /// DISM /RestoreHealth, SFC or a network stack reset mid-way can leave Windows worse than before. They run to the end
    /// (the change lock stays held until they do); only their time limit ends them early.</summary>
    private sealed record Command(string Exe, string[] Args, TimeSpan Timeout, bool Killable = false);

    /// <summary>NeedsRestorePoint: the job changes settings the journal can't record (static IP, DNS, VPN adapters for a
    /// network reset), so a restore point is made (or a recent one reused) first, and the job refused without one.</summary>
    private sealed record Action(string Id, string Label, RestartKind Restart, Command[]? Commands = null,
        Func<SystemAccess, CancellationToken, Task<(bool Ok, string Summary)>>? Custom = null, bool NeedsRestorePoint = false);

    private static string Sys32(string exe) => Path.Combine(Environment.SystemDirectory, exe);

    private static readonly Dictionary<string, Action> Actions = new Action[]
    {
        new("maint.flush-dns", "Flush DNS cache", RestartKind.None,
            [new(Sys32("ipconfig.exe"), ["/flushdns"], TimeSpan.FromMinutes(1), Killable: true)]),
        new("maint.reset-network", "Reset network stack", RestartKind.Reboot,
            [new(Sys32("netsh.exe"), ["winsock", "reset"], TimeSpan.FromMinutes(2)),
             new(Sys32("netsh.exe"), ["int", "ip", "reset"], TimeSpan.FromMinutes(2))], NeedsRestorePoint: true),
        new("maint.sfc", "System file check", RestartKind.None,
            [new(Sys32("sfc.exe"), ["/scannow"], TimeSpan.FromHours(2))]),
        new("maint.dism-restore-health", "Repair the Windows image", RestartKind.None,
            [new(Sys32("dism.exe"), ["/Online", "/Cleanup-Image", "/RestoreHealth"], TimeSpan.FromHours(3))]),
        new("maint.component-cleanup", "Clean up Windows Update leftovers", RestartKind.None,
            [new(Sys32("dism.exe"), ["/Online", "/Cleanup-Image", "/StartComponentCleanup"], TimeSpan.FromHours(2))]),
        new("maint.optimize-drives", "Optimise drives", RestartKind.None,
            [new(Sys32("defrag.exe"), ["/C", "/O"], TimeSpan.FromHours(4), Killable: true)]),
        new("maint.check-disk-on-restart", "Check the system disk on next restart", RestartKind.Reboot,
            [new(Sys32("fsutil.exe"), ["dirty", "set", Path.GetPathRoot(Environment.SystemDirectory)!.TrimEnd('\\')], TimeSpan.FromMinutes(1))]),
        new("maint.restart-audio", "Restart the sound service", RestartKind.None, Custom: RestartAudioAsync),
    }.ToDictionary(a => a.Id, StringComparer.Ordinal);

    public static IReadOnlyCollection<string> Ids => Actions.Keys;

    /// <summary>True when the job needs an elevated caller: every job that changes machine state (<see cref="HelperPolicy.MaintenanceNeedsElevation"/>).</summary>
    public static bool NeedsElevation(string id) => HelperPolicy.MaintenanceNeedsElevation(id);

    /// <param name="streamOutput">Also report each console line the job writes (stage <see cref="ProgressStages.Output"/> /
    /// <see cref="ProgressStages.OutputError"/>), decoded and with redrawn progress lines collapsed, and its percentage as
    /// the progress fraction (System Repair's live console).</param>
    public static async Task<MaintenanceResult> RunAsync(string id, SystemAccess sys, IProgress<OperationProgress> progress, CancellationToken ct,
        TimeProvider? time = null, bool streamOutput = false)
    {
        if (!Actions.TryGetValue(id, out var action))
            throw new HelperException(IpcErrorCode.NotFound, "No such maintenance action.");

        if (action.NeedsRestorePoint)
        {
            var now = (time ?? TimeProvider.System).GetUtcNow();
            var last = sys.RestorePoints.LastCreatedUtc();
            if (last is not { } l || now - l >= TimeSpan.FromHours(24) || now < l)
            {
                progress.Report(new OperationProgress(0, "restorePoint", "Creating a restore point"));
                bool created;
                try { created = await sys.RestorePoints.CreateAsync($"Clean My Windows: before {action.Label.ToLowerInvariant()}", ct).ConfigureAwait(false); }
                catch (Exception e) when (e is not OperationCanceledException) { created = false; }
                if (!created)
                    throw new HelperException(IpcErrorCode.RestorePointFailed,
                        "Windows couldn't make a restore point, so the network settings were not reset. Turn on System Protection for the system drive and try again.");
            }
        }

        if (action.Custom is { } custom)
        {
            progress.Report(new OperationProgress(0, "running", action.Label));
            var (ok, summary) = await custom(sys, ct).ConfigureAwait(false);
            progress.Report(new OperationProgress(1, "done", action.Label));
            return new MaintenanceResult(id, ok, null, summary, ok ? action.Restart : RestartKind.None);
        }

        return await RunCommandsAsync(id, action.Label, action.Restart, action.Commands!, sys, progress, ct, streamOutput).ConfigureAwait(false);
    }

    /// <summary>Wire ids of the per-drive jobs (they answer with a <see cref="MaintenanceResult"/> like the jobs above).</summary>
    public const string OptimizeDriveId = "optimizeDrive", ScheduleCheckDiskId = "scheduleCheckDisk";

    /// <summary>Optimises one drive: defrag.exe X: /O (the right job for the media: TRIM on an SSD, defragment on a hard disk)
    /// /U (progress) /V (detailed output). The letter must already be checked (<see cref="HelperOperations"/>: a local fixed
    /// NTFS or ReFS volume); here it only has to be one letter. Killable, like "maint.optimize-drives".</summary>
    public static Task<MaintenanceResult> OptimizeDriveAsync(char drive, SystemAccess sys, IProgress<OperationProgress> progress, CancellationToken ct,
        bool streamOutput = false) =>
        RunCommandsAsync(OptimizeDriveId, $"Optimise drive {Letter(drive)}:", RestartKind.None,
            [new(Sys32("defrag.exe"), [$"{Letter(drive)}:", "/O", "/U", "/V"], TimeSpan.FromHours(4), Killable: true)], sys, progress, ct, streamOutput);

    /// <summary>Marks one drive so Windows checks it at the next start (fsutil dirty set X:). Windows clears the mark after
    /// the check; nothing to undo.</summary>
    public static Task<MaintenanceResult> ScheduleCheckDiskAsync(char drive, SystemAccess sys, IProgress<OperationProgress> progress, CancellationToken ct) =>
        RunCommandsAsync(ScheduleCheckDiskId, $"Check drive {Letter(drive)}: on next restart", RestartKind.Reboot,
            [new(Sys32("fsutil.exe"), ["dirty", "set", $"{Letter(drive)}:"], TimeSpan.FromMinutes(1))], sys, progress, ct, false);

    private static char Letter(char drive) =>
        char.IsAsciiLetter(drive) ? char.ToUpperInvariant(drive) : throw new HelperException(IpcErrorCode.BadRequest, "Invalid drive.");

    private static async Task<MaintenanceResult> RunCommandsAsync(string id, string label, RestartKind restart, Command[] commands, SystemAccess sys,
        IProgress<OperationProgress> progress, CancellationToken ct, bool streamOutput)
    {
        progress.Report(new OperationProgress(0, "running", label));
        int? lastExit = null;
        string? tail = null;
        for (var i = 0; i < commands.Length; i++)
        {
            var c = commands[i];
            ct.ThrowIfCancellationRequested();
            var step = i;
            var r = streamOutput
                ? await sys.Processes.RunStreamingAsync(c.Exe, c.Args, c.Timeout, (line, isError) =>
                {
                    progress.Report(new OperationProgress(null, isError ? ProgressStages.OutputError : ProgressStages.Output, line));
                    if (Spruce.Core.Tools.ConsoleOutputDecoder.PercentOf(line) is { } pct)
                        progress.Report(new OperationProgress((step + pct / 100) / commands.Length, "running", label));
                }, c.Killable ? ct : CancellationToken.None).ConfigureAwait(false)
                : await sys.Processes.RunAsync(c.Exe, c.Args, c.Timeout, c.Killable ? ct : CancellationToken.None).ConfigureAwait(false);
            if (r.TimedOut)
                return new MaintenanceResult(id, false, r.ExitCode, $"{Path.GetFileName(c.Exe)} ran past its time limit and was stopped part-way.", RestartKind.None);
            lastExit = r.ExitCode;
            tail = LastLine(r.StdOut) ?? LastLine(r.StdErr);
            progress.Report(new OperationProgress((i + 1) / (double)commands.Length, "running", label));
            if (r.ExitCode != 0)
                return new MaintenanceResult(id, false, r.ExitCode, tail, RestartKind.None);
        }
        return new MaintenanceResult(id, true, lastExit, tail, restart);
    }

    private static async Task<(bool, string)> RestartAudioAsync(SystemAccess sys, CancellationToken ct)
    {
        const string service = "Audiosrv";
        if (sys.Services.GetStartup(service) is null) return (false, "The Windows Audio service is not installed.");
        if (sys.Services.IsRunning(service)) sys.Services.Stop(service);
        await Task.Delay(TimeSpan.FromSeconds(1), ct).ConfigureAwait(false);
        sys.Services.Start(service);
        return (sys.Services.IsRunning(service), "Windows Audio restarted.");
    }

    /// <summary>Last non-empty output line, trimmed and capped, for the result row ("Windows Resource Protection did not find…").</summary>
    private static string? LastLine(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var line = text.Replace("\0", "").Split('\n').Select(l => l.Trim()).LastOrDefault(l => l.Length > 0);
        return line is null ? null : line.Length > 300 ? line[..300] : line;
    }
}
