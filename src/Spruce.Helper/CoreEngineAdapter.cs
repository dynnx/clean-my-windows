using Spruce.Core.Catalog;
using Spruce.Core.Cleanup;
using Spruce.Core.Engine;
using Spruce.Ipc;
using CoreChange = Spruce.Core.Engine.TweakChange;
using CoreTweakState = Spruce.Core.Engine.TweakState;
using IpcUndoResult = Spruce.Ipc.UndoResult;
using TweakState = Spruce.Ipc.TweakState;

namespace Spruce.Helper;

/// <summary>Engine work the helper delegates to Spruce.Core. Kept behind one interface so a change in Core's API
/// is a change in <see cref="CoreEngineAdapter"/> only.</summary>
internal interface IHelperEngine
{
    Task<TweakStatesResult> DetectAsync(IReadOnlyList<TweakDefinition> tweaks, RequestContext ctx);
    Task<RunResult> ApplyAsync(IReadOnlyList<(TweakDefinition Tweak, bool On)> changes, bool expertMode, bool continueWithoutRestorePoint, RequestContext ctx);
    Task<IpcUndoResult> UndoAsync(string runId, string? tweakId, RequestContext ctx);
    Task<RunListResult> ListRunsAsync(RequestContext ctx);
    /// <summary>Returns the items for the client and, keyed by the same item ids, what the helper keeps to clean them.</summary>
    Task<(IReadOnlyList<JunkItem> Items, IReadOnlyDictionary<string, object> Keep)> ScanJunkAsync(IReadOnlyList<JunkRule> rules, RequestContext ctx);
    Task<CleanResult> CleanJunkAsync(IReadOnlyList<object> kept, RequestContext ctx);
}

/// <summary>IHelperEngine over Spruce.Core's TweakEngine, UndoJournal, JunkScanner and JunkCleaner, for one connection's user.
/// <paramref name="systemFor"/> builds system access for another account (the owner of a run an administrator undoes), so
/// a run's HKCU entries always go back into the hive they came from.</summary>
internal sealed class CoreEngineAdapter(HelperState state, HelperSystem sys, Func<string?, HelperSystem>? systemFor = null) : IHelperEngine
{
    private sealed record Kept(string ItemId, JunkFinding Finding);

    /// <summary>How long cleaned system files stay in %ProgramData%\Spruce\holding before they are purged (PLAN.md §5 rule 2).</summary>
    public static readonly TimeSpan HoldFor = TimeSpan.FromDays(7);

    private TweakEngine Engine() => new(sys.Access, state.Journal, state.Time);

    private string? PendingRestart() => WindowsOldHandler.PendingRestartReason(sys.Access.Registry);

    /// <summary>A non-administrator sees and undoes only their own runs.</summary>
    private static bool MaySee(Spruce.Core.Journal.JournalRun run, ClientIdentity caller) =>
        caller.IsAdmin || (run.OwnerSid is not null && string.Equals(run.OwnerSid, caller.UserSid, StringComparison.OrdinalIgnoreCase));

    public async Task<TweakStatesResult> DetectAsync(IReadOnlyList<TweakDefinition> tweaks, RequestContext ctx)
    {
        var engine = Engine();
        var states = new List<TweakState>(tweaks.Count);
        for (var i = 0; i < tweaks.Count; i++)
        {
            ctx.CancellationToken.ThrowIfCancellationRequested();
            var t = tweaks[i];
            ctx.Progress.Report(new OperationProgress(i / (double)tweaks.Count, "detecting", t.Name));
            try
            {
                states.Add(new TweakState(t.Id, Map(await engine.DetectAsync(t, ctx.CancellationToken).ConfigureAwait(false)), null));
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception e)
            {
                states.Add(new TweakState(t.Id, TweakStatus.Unknown, Short(e.Message)));
            }
        }
        ctx.Progress.Report(new OperationProgress(1, "detecting"));
        return new TweakStatesResult(states);
    }

    public async Task<RunResult> ApplyAsync(IReadOnlyList<(TweakDefinition Tweak, bool On)> changes, bool expertMode,
        bool continueWithoutRestorePoint, RequestContext ctx)
    {
        var progress = new SyncProgress<ApplyProgress>(p =>
            ctx.Progress.Report(new OperationProgress(p.Fraction, p.Phase.ToString().ToLowerInvariant(), p.TweakName)));
        ApplyResult r;
        await state.JournalGate.WaitAsync(ctx.CancellationToken).ConfigureAwait(false);
        try
        {
            r = await Engine().ApplyAsync(
                changes.Select(c => new CoreChange(c.Tweak, c.On)).ToList(),
                new ApplyOptions
                {
                    Title = "Tweaks", ExpertMode = expertMode, ContinueWithoutRestorePoint = continueWithoutRestorePoint,
                    OwnerSid = ctx.Client.UserSid,
                    Gate = c => HelperPolicy.Refusal(c.Tweak, ctx.Client),
                },
                progress, ctx.CancellationToken).ConfigureAwait(false);
        }
        finally
        {
            state.JournalGate.Release();
        }

        return r.Outcome switch
        {
            RunOutcome.Refused => throw new HelperException(IpcErrorCode.NotAllowed, r.Message ?? "Refused."),
            RunOutcome.RestorePointFailed => throw new HelperException(IpcErrorCode.RestorePointFailed,
                r.Message ?? "Windows could not create a restore point. Nothing was changed."),
            _ => new RunResult(
                r.RunId ?? "",
                r.Changes.Select(c => new TweakOutcome(c.TweakId,
                    c.Status is ChangeStatus.Applied or ChangeStatus.NotApplicable,
                    c.Failures.Count == 0 ? (c.Status == ChangeStatus.Applied ? null : c.Status.ToString())
                        : Short(string.Join("; ", c.Failures.Select(f => f.Error))))).ToList(),
                MapRestart(r.RestartNeeds),
                r.RestorePoint == RestorePointUse.Created,
                Cancelled: r.Outcome == RunOutcome.Cancelled),
        };
    }

    public async Task<IpcUndoResult> UndoAsync(string runId, string? tweakId, RequestContext ctx)
    {
        await state.JournalGate.WaitAsync(ctx.CancellationToken).ConfigureAwait(false);
        try
        {
            var run = state.Journal.GetRun(runId);
            if (run is null || !MaySee(run, ctx.Client)) throw new HelperException(IpcErrorCode.NotFound, "No such run.");
            if (tweakId is not null && !run.TweakIds.Contains(tweakId, StringComparer.Ordinal))
                throw new HelperException(IpcErrorCode.NotFound, "That tweak is not part of this run.");

            var progress = new SyncProgress<double>(f => ctx.Progress.Report(new OperationProgress(f, "undoing")));
            // HKCU entries go back into the hive of the account the run was for, whoever asks for the undo. A run
            // recorded before owners were kept (OwnerSid null) is undone into the caller's hive (admins only reach it).
            var owner = run.OwnerSid ?? ctx.Client.UserSid;
            var target = owner is not null && !string.Equals(owner, ctx.Client.UserSid, StringComparison.OrdinalIgnoreCase) && systemFor is not null
                ? systemFor(owner) : sys;
            var engine = new TweakEngine(target.Access, state.Journal, state.Time);
            var r = tweakId is null
                ? await engine.UndoRunAsync(runId, progress, ctx.CancellationToken).ConfigureAwait(false)
                : await engine.UndoTweakAsync(runId, tweakId, progress, ctx.CancellationToken).ConfigureAwait(false);
            return new IpcUndoResult(r.RunId, r.Restored, r.Skipped,
                r.Failures.Select(f => new TweakOutcome(f.TweakId, false, Short(f.Error))).ToList());
        }
        finally
        {
            state.JournalGate.Release();
        }
    }

    public async Task<RunListResult> ListRunsAsync(RequestContext ctx)
    {
        await state.JournalGate.WaitAsync(ctx.CancellationToken).ConfigureAwait(false);
        try
        {
            return new RunListResult(state.Journal.ListRuns()
                .Where(r => MaySee(r, ctx.Client))
                .Select(r => new RunSummary(r.RunId, r.TimeUtc, r.Title, r.TweakIds.Count(), r.FullyUndone))
                .ToList());
        }
        finally
        {
            state.JournalGate.Release();
        }
    }

    public async Task<(IReadOnlyList<JunkItem> Items, IReadOnlyDictionary<string, object> Keep)> ScanJunkAsync(IReadOnlyList<JunkRule> rules, RequestContext ctx)
    {
        var scanner = new JunkScanner(sys.Access.Files, sys.RunningApps, sys.RecycleBin, state.Time,
            JunkHandlers.CreateDefault(sys.Access, sys.RecycleBin, sys.ReparseProbe), sys.ReparseProbe, HelperPaths.HoldingDir)
        {
            PendingRestart = PendingRestart,
        };
        // File names inside Windows\Temp and the WER queues are not listable by ordinary users: only administrators
        // get paths back; everyone else gets rule names, sizes and counts.
        var admin = ctx.Client.IsAdmin;
        var report = await scanner.ScanAsync(rules,
            new SyncProgress<JunkScanProgress>(p => ctx.Progress.Report(new OperationProgress(p.Fraction, "scanning", admin ? p.CurrentPath ?? p.RuleName : p.RuleName))),
            ctx.CancellationToken).ConfigureAwait(false);

        var items = new List<JunkItem>(report.Findings.Count);
        var keep = new Dictionary<string, object>(StringComparer.Ordinal);
        for (var i = 0; i < report.Findings.Count; i++)
        {
            var f = report.Findings[i];
            var id = "i" + i;
            items.Add(new JunkItem(id, f.Rule.Id, f.Rule.Name, f.Rule.Group, Map(f.Status), f.SizeBytes, f.ItemCount,
                f.Selected, !admin ? [] : f.Files.Count > 0 ? f.Files.Take(5).Select(x => x.Path).ToList() : f.Roots.Take(3).ToList(),
                f.Note));
            if (f.Status == JunkStatus.Ready) keep[id] = new Kept(id, f);
        }
        return (items, keep);
    }

    public async Task<CleanResult> CleanJunkAsync(IReadOnlyList<object> kept, RequestContext ctx)
    {
        var picked = kept.Cast<Kept>().ToList();
        PurgeExpiredHolds();
        var handlers = JunkHandlers.CreateDefault(sys.Access, sys.RecycleBin, sys.ReparseProbe);
        var admin = ctx.Client.IsAdmin;
        var report = new SyncProgress<JunkCleanProgress>(p =>
            ctx.Progress.Report(new OperationProgress(p.Fraction, "cleaning", admin ? p.CurrentPath ?? p.RuleName : p.RuleName)));

        // PLAN.md §5 rule 2: anything that isn't a cache is held for 7 days (crash dumps, CBS/DISM logs, WER reports,
        // Windows Temp), not deleted. The hold is SYSTEM/Administrators-only, and moved by handle (see SafeFileOps).
        var toHold = picked.Where(p => JunkHolding.ShouldHold(p.Finding.Rule)).ToList();
        var direct = picked.Where(p => !JunkHolding.ShouldHold(p.Finding.Rule)).ToList();
        var results = new List<RuleCleanResult>();
        if (toHold.Count > 0)
        {
            var holdRoot = Path.Combine(HelperPaths.HoldingDir,
                state.Time.GetUtcNow().UtcDateTime.ToString("yyyyMMdd-HHmmss", System.Globalization.CultureInfo.InvariantCulture) + "-" + Guid.NewGuid().ToString("N")[..6]);
            var holder = new JunkCleaner(sys.Access.Files, sys.ReparseProbe, handlers, sys.RunningApps,
                new CleanOptions { HoldingRoot = holdRoot, PendingRestart = PendingRestart });
            results.AddRange((await holder.CleanAsync(toHold.Select(p => p.Finding), report, ctx.CancellationToken).ConfigureAwait(false)).Rules);
        }
        if (direct.Count > 0)
        {
            var cleaner = new JunkCleaner(sys.Access.Files, sys.ReparseProbe, handlers, sys.RunningApps,
                new CleanOptions { PendingRestart = PendingRestart });
            results.AddRange((await cleaner.CleanAsync(direct.Select(p => p.Finding), report, ctx.CancellationToken).ConfigureAwait(false)).Rules);
        }

        var failedRules = results.Where(x => x.Error is not null).Select(x => x.RuleId).ToHashSet(StringComparer.Ordinal);
        return new CleanResult(results.Sum(x => x.FreedBytes), results.Sum(x => x.RemovedFiles), results.Sum(x => x.Skipped.Count),
            picked.Where(p => failedRules.Contains(p.Finding.Rule.Id)).Select(p => p.ItemId).ToList());
    }

    /// <summary>Deletes hold folders older than <see cref="HoldFor"/>. The holding folder is SYSTEM/Administrators-only, so
    /// nothing in it was planted by an ordinary user; links are still never followed.</summary>
    private void PurgeExpiredHolds()
    {
        try
        {
            var root = new DirectoryInfo(HelperPaths.HoldingDir);
            if (!root.Exists) return;
            var cutoff = state.Time.GetUtcNow().UtcDateTime - HoldFor;
            foreach (var run in root.EnumerateDirectories())
            {
                if (run.Attributes.HasFlag(FileAttributes.ReparsePoint)) { run.Delete(); continue; } // the link only
                if (run.CreationTimeUtc < cutoff) run.Delete(recursive: true); // .NET removes links inside, never their targets
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    private static TweakStatus Map(CoreTweakState s) => s switch
    {
        CoreTweakState.On => TweakStatus.On,
        CoreTweakState.Off => TweakStatus.Off,
        CoreTweakState.Partial => TweakStatus.Partial,
        CoreTweakState.NotApplicable => TweakStatus.NotApplicable,
        _ => TweakStatus.Unknown,
    };

    private static JunkItemStatus Map(JunkStatus s) => s switch
    {
        JunkStatus.Ready => JunkItemStatus.Ready,
        JunkStatus.Empty => JunkItemStatus.Empty,
        JunkStatus.AppRunning => JunkItemStatus.AppRunning,
        JunkStatus.Refused => JunkItemStatus.Refused,
        JunkStatus.Unavailable => JunkItemStatus.Unavailable,
        _ => JunkItemStatus.Failed,
    };

    private static RestartKind MapRestart(IReadOnlyList<RestartNeed> needs) =>
        needs.Contains(RestartNeed.Reboot) ? RestartKind.Reboot
        : needs.Contains(RestartNeed.SignOut) ? RestartKind.SignOut
        : needs.Contains(RestartNeed.Explorer) ? RestartKind.Explorer
        : RestartKind.None;

    private static string Short(string s) => s.Length <= 300 ? s : s[..300] + "…";
}

/// <summary>IProgress that calls back on the reporting thread (Progress&lt;T&gt; would post to a sync context the service doesn't have).</summary>
internal sealed class SyncProgress<T>(Action<T> report) : IProgress<T>
{
    public void Report(T value) => report(value);
}
