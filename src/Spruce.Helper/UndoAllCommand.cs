using System.Security.Principal;
using System.ServiceProcess;
using Spruce.Core.Cleanup;
using Spruce.Core.Engine;
using Spruce.Core.Journal;
using Spruce.Ipc;

namespace Spruce.Helper;

/// <summary>
/// The uninstaller's "Undo all changes Clean My Windows made" (docs/HELPER.md §6, installer/CleanMyWindows.iss):
/// <c>CleanMyWindows.Helper.exe --undo-all [--holds=restore|purge|keep]</c>, and <c>--holds=...</c> on its own.
///  * <c>--undo-all</c> undoes every journaled run that is not fully undone yet, newest first, each into the hive of the
///    account it was made for (as the pipe's undo does). A run whose owner's profile isn't loaded fails its per-user steps
///    (reported, not hidden).
///  * <c>--holds=restore</c> puts every held file back where it came from (the same rules as restoreHolding);
///    <c>--holds=purge</c> deletes the hold folder now; <c>keep</c> (default) leaves it for the normal 7-day purge.
/// Runs only as an elevated administrator and only while the CleanMyWindowsHelper service is stopped (the journal has one writer).
/// It never takes a path or id from the command line: what it undoes is what the journal in %ProgramData%\Clean My Windows holds.
/// Exit codes: 0 done, 1 done with failures, 2 refused or bad arguments.
/// </summary>
internal static class UndoAllCommand
{
    public const string UndoAllSwitch = "--undo-all";
    public const string HoldsSwitch = "--holds=";

    public enum HoldsChoice { Keep, Restore, Purge }

    /// <summary>True when the arguments ask for this command (the service is started with no arguments).</summary>
    public static bool Requested(string[] args) =>
        args.Any(a => a.Equals(UndoAllSwitch, StringComparison.OrdinalIgnoreCase) || a.StartsWith(HoldsSwitch, StringComparison.OrdinalIgnoreCase));

    /// <summary>Parses the arguments. Null when anything is unknown.</summary>
    internal static (bool UndoAll, HoldsChoice Holds)? Parse(string[] args)
    {
        bool undo = false;
        var holds = HoldsChoice.Keep;
        foreach (var a in args)
        {
            if (a.Equals(UndoAllSwitch, StringComparison.OrdinalIgnoreCase)) undo = true;
            else if (a.StartsWith(HoldsSwitch, StringComparison.OrdinalIgnoreCase))
            {
                switch (a[HoldsSwitch.Length..].ToLowerInvariant())
                {
                    case "keep": holds = HoldsChoice.Keep; break;
                    case "restore": holds = HoldsChoice.Restore; break;
                    case "purge": holds = HoldsChoice.Purge; break;
                    default: return null;
                }
            }
            else return null;
        }
        return (undo, holds);
    }

    public static async Task<int> RunAsync(string[] args)
    {
        if (Parse(args) is not { } choice)
        {
            Console.Error.WriteLine($"Usage: CleanMyWindows.Helper.exe [{UndoAllSwitch}] [{HoldsSwitch}keep|restore|purge]");
            return 2;
        }
        if (!OperatingSystem.IsWindows()) { Console.Error.WriteLine("Windows only."); return 2; }

        using (var me = WindowsIdentity.GetCurrent())
        {
            if (!new WindowsPrincipal(me).IsInRole(WindowsBuiltInRole.Administrator))
            {
                Console.Error.WriteLine("Run this from an elevated administrator (the uninstaller does).");
                return 2;
            }
        }
        if (ServiceRunning())
        {
            Console.Error.WriteLine($"Stop the {HelperPaths.ServiceName} service first: the journal has one writer at a time.");
            return 2;
        }
        if (!Directory.Exists(HelperPaths.DataRoot))
        {
            Console.WriteLine($"{HelperPaths.DataRoot} does not exist: Clean My Windows made no system changes here.");
            return 0;
        }

        using var loggers = LoggerFactory.Create(b => b.AddSimpleConsole(o => o.SingleLine = true));
        var log = loggers.CreateLogger("Spruce.Helper.UndoAll");
        // Read-only checks (an administrator's token can't re-own these folders to SYSTEM the way the service does at
        // start): the undo writes HKLM as an administrator, so the journal and the hold must be ones nobody else could
        // have written, and the catalog that decides where held files may go back must sit in an admin-only folder.
        foreach (var dir in new[] { HelperPaths.DataRoot, HelperPaths.JournalDir, HelperPaths.HoldingDir })
        {
            if (Directory.Exists(dir) && !SecureDirectory.IsTrusted(dir))
            {
                Console.Error.WriteLine($"{dir} is owned or writable by someone other than SYSTEM or Administrators. Refusing to act on it.");
                return 2;
            }
        }
#if !DEBUG
        if (SecureDirectory.IsUserWritable(HelperPaths.InstallRoot) || SecureDirectory.ReplaceableAncestor(HelperPaths.InstallRoot) is not null)
        {
            Console.Error.WriteLine($"The install folder {HelperPaths.InstallRoot} can be changed by ordinary users. Refusing to run from it.");
            return 2;
        }
#endif

        var failures = 0;
        if (choice.UndoAll) failures += await UndoAllRunsAsync(log).ConfigureAwait(false);
        failures += Holds(choice.Holds, log);
        Console.WriteLine(failures == 0 ? "Done." : $"Done, with {failures} problem(s). See above.");
        return failures == 0 ? 0 : 1;
    }

    private static bool ServiceRunning()
    {
        try
        {
            using var sc = new ServiceController(HelperPaths.ServiceName);
            return sc.Status != ServiceControllerStatus.Stopped;
        }
        catch (InvalidOperationException)
        {
            return false; // not installed
        }
    }

    private static async Task<int> UndoAllRunsAsync(ILogger log)
    {
        var journal = new UndoJournal(HelperPaths.JournalDir);
        var runs = journal.ListRuns().Where(r => !r.FullyUndone)
            .OrderByDescending(r => r.TimeUtc).ThenByDescending(r => r.Seq).ToList();
        Console.WriteLine($"{runs.Count} run(s) to undo, newest first.");
        var failures = 0;
        var systems = new Dictionary<string, HelperSystem>(StringComparer.OrdinalIgnoreCase);
        foreach (var run in runs)
        {
            // HKCU entries go back into the hive of the account the run was made for, as the pipe's undoRun does.
            var key = run.OwnerSid ?? "";
            if (!systems.TryGetValue(key, out var sys)) systems[key] = sys = SystemFactory.Create(run.OwnerSid);
            try
            {
                var r = await new TweakEngine(sys.Access, journal).UndoRunAsync(run.RunId).ConfigureAwait(false);
                Console.WriteLine($"run {run.RunId} ({run.TimeUtc:u}, {run.Title}): {r.Restored} restored, {r.Skipped} skipped, {r.Failures.Count} failed");
                foreach (var f in r.Failures) Console.WriteLine($"  {f.TweakId}: {f.Error}");
                failures += r.Failures.Count;
            }
            catch (Exception e) when (e is not OutOfMemoryException)
            {
                log.LogError(e, "Undo of run {Run} failed", run.RunId);
                failures++;
            }
        }
        return failures;
    }

    private static int Holds(HoldsChoice choice, ILogger log)
    {
        switch (choice)
        {
            case HoldsChoice.Keep:
                return 0;
            case HoldsChoice.Purge:
                if (!Directory.Exists(HelperPaths.HoldingDir)) return 0;
                try
                {
                    Directory.Delete(HelperPaths.HoldingDir, recursive: true); // removes links inside, never their targets
                    Console.WriteLine("Held files deleted.");
                    return 0;
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    log.LogError(e, "Could not delete {Dir}", HelperPaths.HoldingDir);
                    return 1;
                }
            default:
                return RestoreAllHolds(log);
        }
    }

    private static int RestoreAllHolds(ILogger log)
    {
        // Files only go back to folders a helper cleanup rule cleans, worked out from the installed catalog, exactly as
        // restoreHolding does for an administrator over the pipe.
        var state = new HelperState(HelperState.LoadCatalog(HelperPaths.CatalogRoot, log), new UndoJournal(HelperPaths.JournalDir), "undo-all");
        var sys = SystemFactory.Create(null);
        var holdings = new HelperHoldings(HelperPaths.HoldingDir, state.Time,
            mayRestoreTo: path => state.JunkRules.Values.Any(r => r.NeedsAdmin && JunkRoots.Covers(sys.Access.Files, r, path)),
            clock: HelperPaths.PurgeClock);
        using var me = WindowsIdentity.GetCurrent();
        var admin = new ClientIdentity(Environment.ProcessId, Environment.ProcessPath, me.Name, me.User?.Value, IsAdmin: true, IsElevated: true);
        var ctx = new RequestContext(admin, new Progress<OperationProgress>(), CancellationToken.None);
        var failures = 0;
        foreach (var hold in holdings.List(admin).Holdings)
        {
            try
            {
                var r = holdings.Restore(new RestoreHoldingRequest(hold.RunId), ctx);
                Console.WriteLine($"hold {r.RunId}: {r.Restored} restored, {r.Occupied} left (something is already there), {r.Failed} failed");
                failures += r.Failed;
            }
            catch (HelperException e)
            {
                Console.WriteLine($"hold {hold.RunId}: {e.Message}");
                failures++;
            }
        }
        return failures;
    }
}
