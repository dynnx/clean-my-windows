using Spruce.Core.Abstractions;
using Spruce.Ipc;

namespace Spruce.Helper;

/// <summary>The fixed maintenance jobs the helper will run. Each id maps to programs in System32 with fixed arguments.
/// Nothing from the client reaches a command line. Jobs that must run as the signed-in user (restart Explorer,
/// rebuild the icon cache) are not here: the UI does those itself, without elevation.</summary>
internal static class MaintenanceActions
{
    private sealed record Command(string Exe, string[] Args, TimeSpan Timeout);

    private sealed record Action(string Id, string Label, RestartKind Restart, Command[]? Commands = null,
        Func<SystemAccess, CancellationToken, Task<(bool Ok, string Summary)>>? Custom = null);

    private static string Sys32(string exe) => Path.Combine(Environment.SystemDirectory, exe);

    private static readonly Dictionary<string, Action> Actions = new Action[]
    {
        new("maint.flush-dns", "Flush DNS cache", RestartKind.None,
            [new(Sys32("ipconfig.exe"), ["/flushdns"], TimeSpan.FromMinutes(1))]),
        new("maint.reset-network", "Reset network stack", RestartKind.Reboot,
            [new(Sys32("netsh.exe"), ["winsock", "reset"], TimeSpan.FromMinutes(2)),
             new(Sys32("netsh.exe"), ["int", "ip", "reset"], TimeSpan.FromMinutes(2))]),
        new("maint.sfc", "System file check", RestartKind.None,
            [new(Sys32("sfc.exe"), ["/scannow"], TimeSpan.FromHours(2))]),
        new("maint.dism-restore-health", "Repair the Windows image", RestartKind.None,
            [new(Sys32("dism.exe"), ["/Online", "/Cleanup-Image", "/RestoreHealth"], TimeSpan.FromHours(3))]),
        new("maint.component-cleanup", "Clean up Windows Update leftovers", RestartKind.None,
            [new(Sys32("dism.exe"), ["/Online", "/Cleanup-Image", "/StartComponentCleanup"], TimeSpan.FromHours(2))]),
        new("maint.optimize-drives", "Optimise drives", RestartKind.None,
            [new(Sys32("defrag.exe"), ["/C", "/O"], TimeSpan.FromHours(4))]),
        new("maint.check-disk-on-restart", "Check the system disk on next restart", RestartKind.Reboot,
            [new(Sys32("fsutil.exe"), ["dirty", "set", Path.GetPathRoot(Environment.SystemDirectory)!.TrimEnd('\\')], TimeSpan.FromMinutes(1))]),
        new("maint.restart-audio", "Restart the sound service", RestartKind.None, Custom: RestartAudioAsync),
    }.ToDictionary(a => a.Id, StringComparer.Ordinal);

    public static IReadOnlyCollection<string> Ids => Actions.Keys;

    public static async Task<MaintenanceResult> RunAsync(string id, SystemAccess sys, IProgress<OperationProgress> progress, CancellationToken ct)
    {
        if (!Actions.TryGetValue(id, out var action))
            throw new HelperException(IpcErrorCode.NotFound, "No such maintenance action.");

        progress.Report(new OperationProgress(0, "running", action.Label));
        if (action.Custom is { } custom)
        {
            var (ok, summary) = await custom(sys, ct).ConfigureAwait(false);
            progress.Report(new OperationProgress(1, "done", action.Label));
            return new MaintenanceResult(id, ok, null, summary, ok ? action.Restart : RestartKind.None);
        }

        int? lastExit = null;
        string? tail = null;
        var commands = action.Commands!;
        for (var i = 0; i < commands.Length; i++)
        {
            var c = commands[i];
            var r = await sys.Processes.RunAsync(c.Exe, c.Args, c.Timeout, ct).ConfigureAwait(false);
            lastExit = r.ExitCode;
            tail = LastLine(r.StdOut) ?? LastLine(r.StdErr);
            progress.Report(new OperationProgress((i + 1) / (double)commands.Length, "running", action.Label));
            if (r.ExitCode != 0)
                return new MaintenanceResult(id, false, r.ExitCode, tail, RestartKind.None);
        }
        return new MaintenanceResult(id, true, lastExit, tail, action.Restart);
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
