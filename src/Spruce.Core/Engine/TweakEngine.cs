using Spruce.Core.Abstractions;
using Spruce.Core.Catalog;
using Spruce.Core.Journal;

namespace Spruce.Core.Engine;

public enum TweakState { On, Off, Partial, Unknown, NotApplicable }

/// <summary>One requested change: turn this tweak on (or run this action) or turn it off.</summary>
public sealed record TweakChange(TweakDefinition Tweak, bool TurnOn);

public sealed record ApplyOptions
{
    public string Title { get; init; } = "Tweaks";
    /// <summary>Expert-risk tweaks are refused unless this is set (Settings › Expert mode).</summary>
    public bool ExpertMode { get; init; }
    /// <summary>When a restore point is required but Windows can't make one (System Protection off), the run stops
    /// unless this is set (the UI asks the user first).</summary>
    public bool ContinueWithoutRestorePoint { get; init; }
    /// <summary>The account the run is for (its SID). Journaled with the run, so HKCU priors are only ever reused for
    /// that same account and undo can target that account's hive.</summary>
    public string? OwnerSid { get; init; }
    /// <summary>Per-change refusal: a non-null reason fails that change before any step runs (the helper uses this
    /// for caller authorization and for steps that must run as the signed-in user).</summary>
    public Func<TweakChange, string?>? Gate { get; init; }
}

public enum ApplyPhase { RestorePoint, Applying, Done }

public sealed record ApplyProgress(ApplyPhase Phase, int Index, int Total, string? TweakId, string? TweakName, double Fraction);

public enum RunOutcome { Completed, CompletedWithErrors, Refused, RestorePointFailed, Cancelled }
public enum RestorePointUse { NotNeeded, Created, Reused, Failed }
public enum ChangeStatus { Applied, PartiallyApplied, Failed, NotApplicable, Skipped }

public sealed record StepFailure(int StepIndex, string Description, string Error);

public sealed record ChangeResult(string TweakId, string TweakName, bool TurnOn, ChangeStatus Status, IReadOnlyList<StepFailure> Failures, RestartNeed Restart);

public sealed record ApplyResult(
    string? RunId,
    RunOutcome Outcome,
    RestorePointUse RestorePoint,
    IReadOnlyList<ChangeResult> Changes,
    IReadOnlyList<RestartNeed> RestartNeeds,   // distinct, most disruptive first (Reboot, SignOut, Explorer)
    string? Message)
{
    public bool NeedsRestart => RestartNeeds.Count > 0;
}

/// <summary>
/// Reads and changes tweak state through SystemAccess, journaling every step's prior state before changing it.
/// </summary>
public sealed class TweakEngine
{
    public static readonly TimeSpan RestorePointReuseWindow = TimeSpan.FromHours(24);

    private readonly SystemAccess _sys;
    private readonly UndoJournal _journal;
    private readonly TimeProvider _clock;

    public TweakEngine(SystemAccess sys, UndoJournal journal, TimeProvider? clock = null)
    {
        _sys = sys;
        _journal = journal;
        _clock = clock ?? TimeProvider.System;
    }

    public UndoJournal Journal => _journal;

    // ── detect ──

    /// <summary>Whether the tweak can run on this PC at all (Windows build range, laptop-only).</summary>
    public bool IsApplicable(TweakDefinition t)
    {
        var os = _sys.Info.Os;
        if (t.Os is null) return true;
        if (t.Os.MinBuild is { } min && os.Build < min) return false;
        if (t.Os.MaxBuild is { } max && os.Build > max) return false;
        if (t.Os.LaptopOnly == true && !os.IsLaptop) return false;
        return true;
    }

    /// <summary>Reads the current state. Command steps can't be read without running a program: see DetectAsync.</summary>
    public TweakState Detect(TweakDefinition t)
    {
        if (!IsApplicable(t)) return TweakState.NotApplicable;
        if (t.Kind == TweakKind.Action) return TweakState.Unknown;
        var classes = t.Steps.Select(s => StepOps.Classify(s, StepOps.Capture(s, _sys))).ToList();
        return Combine(classes);
    }

    /// <summary>Like Detect, but also runs each CommandStep's DetectArgs (exit code 0 = ON).</summary>
    public async Task<TweakState> DetectAsync(TweakDefinition t, CancellationToken ct = default)
    {
        if (!IsApplicable(t)) return TweakState.NotApplicable;
        if (t.Kind == TweakKind.Action) return TweakState.Unknown;
        var classes = new List<StepClass>();
        foreach (var s in t.Steps)
        {
            if (s is CommandStep { DetectArgs: { } detect } c)
            {
                var res = await _sys.Processes.RunAsync(_sys.Files.ExpandEnvironment(c.File), detect,
                    TimeSpan.FromSeconds(Math.Max(1, Math.Min(c.TimeoutSeconds, 30))), ct).ConfigureAwait(false);
                classes.Add(res.ExitCode == 0 ? StepClass.On : StepClass.Off);
            }
            else classes.Add(StepOps.Classify(s, StepOps.Capture(s, _sys)));
        }
        return Combine(classes);
    }

    private static TweakState Combine(IReadOnlyList<StepClass> classes)
    {
        var known = classes.Where(c => c is StepClass.On or StepClass.Off).ToList();
        if (known.Count == 0)
            return classes.Any(c => c == StepClass.Unknown) ? TweakState.Unknown : TweakState.NotApplicable;
        if (known.All(c => c == StepClass.On)) return TweakState.On;
        if (known.All(c => c == StepClass.Off)) return TweakState.Off;
        return TweakState.Partial;
    }

    // ── policy ──

    /// <summary>A restore point is required when any change is Moderate or Expert, or touches anything beyond plain
    /// registry values: services, scheduled tasks, Store apps and commands can't always be put back by the journal alone
    /// (a "Safe" services preset still changes dozens of services).</summary>
    public static bool NeedsRestorePoint(IEnumerable<TweakChange> changes) =>
        changes.Any(c => c.Tweak.Risk >= Risk.Moderate
                         || c.Tweak.Steps.Any(s => s is ServiceStep or ScheduledTaskStep or AppxStep or CommandStep));

    // ── apply ──

    public async Task<ApplyResult> ApplyAsync(IReadOnlyList<TweakChange> changes, ApplyOptions? options = null,
        IProgress<ApplyProgress>? progress = null, CancellationToken ct = default)
    {
        options ??= new ApplyOptions();

        // Turning an Expert item OFF puts protection back (UAC, HVCI, BitLocker): never blocked by Expert mode being off.
        var expert = changes.Where(c => c.Tweak.Risk == Risk.Expert && c.TurnOn).Select(c => c.Tweak.Name).ToList();
        if (expert.Count > 0 && !options.ExpertMode)
            return new ApplyResult(null, RunOutcome.Refused, RestorePointUse.NotNeeded,
                changes.Select(c => new ChangeResult(c.Tweak.Id, c.Tweak.Name, c.TurnOn, ChangeStatus.Skipped, [], RestartNeed.None)).ToList(), [],
                $"Expert mode is off. Turn it on in Settings to change: {string.Join(", ", expert)}.");

        var applicable = changes.Where(c => IsApplicable(c.Tweak)).ToList();

        var rp = RestorePointUse.NotNeeded;
        if (applicable.Count > 0 && NeedsRestorePoint(applicable))
        {
            progress?.Report(new ApplyProgress(ApplyPhase.RestorePoint, 0, changes.Count, null, null, 0));
            var last = _sys.RestorePoints.LastCreatedUtc();
            if (last is { } l && _clock.GetUtcNow() - l < RestorePointReuseWindow && _clock.GetUtcNow() >= l)
                rp = RestorePointUse.Reused;
            else
            {
                bool created;
                try { created = await _sys.RestorePoints.CreateAsync($"Spruce: {options.Title}", ct).ConfigureAwait(false); }
                catch (Exception e) when (e is not OperationCanceledException) { created = false; }
                rp = created ? RestorePointUse.Created : RestorePointUse.Failed;
                if (!created && !options.ContinueWithoutRestorePoint)
                    return new ApplyResult(null, RunOutcome.RestorePointFailed, rp,
                        changes.Select(c => new ChangeResult(c.Tweak.Id, c.Tweak.Name, c.TurnOn, ChangeStatus.Skipped, [], RestartNeed.None)).ToList(), [],
                        "Windows couldn't make a restore point, so nothing was changed. Turn on System Protection for the system drive, or choose to continue without one.");
            }
        }

        var runId = _journal.BeginRun(options.Title, options.OwnerSid);
        var results = new List<ChangeResult>();
        var cancelled = false;
        for (var i = 0; i < changes.Count; i++)
        {
            var change = changes[i];
            if (ct.IsCancellationRequested) { cancelled = true; }
            if (cancelled)
            {
                results.Add(new ChangeResult(change.Tweak.Id, change.Tweak.Name, change.TurnOn, ChangeStatus.Skipped, [], RestartNeed.None));
                continue;
            }
            progress?.Report(new ApplyProgress(ApplyPhase.Applying, i, changes.Count, change.Tweak.Id, change.Tweak.Name, i / (double)changes.Count));
            if (!IsApplicable(change.Tweak))
            {
                results.Add(new ChangeResult(change.Tweak.Id, change.Tweak.Name, change.TurnOn, ChangeStatus.NotApplicable, [], RestartNeed.None));
                continue;
            }
            if (options.Gate?.Invoke(change) is { } refusal)
            {
                results.Add(new ChangeResult(change.Tweak.Id, change.Tweak.Name, change.TurnOn, ChangeStatus.Failed,
                    [new StepFailure(-1, "", refusal)], RestartNeed.None));
                continue;
            }
            try
            {
                results.Add(await ApplyOneAsync(runId, change, options.OwnerSid, ct).ConfigureAwait(false));
            }
            catch (OperationCanceledException)
            {
                cancelled = true;
                results.Add(new ChangeResult(change.Tweak.Id, change.Tweak.Name, change.TurnOn, ChangeStatus.Failed,
                    [new StepFailure(-1, "", "Stopped")], RestartNeed.None));
            }
        }
        progress?.Report(new ApplyProgress(ApplyPhase.Done, changes.Count, changes.Count, null, null, 1));

        var restarts = results.Where(r => r.Status is ChangeStatus.Applied or ChangeStatus.PartiallyApplied && r.Restart != RestartNeed.None)
            .Select(r => r.Restart).Distinct().OrderByDescending(r => r).ToList();
        var outcome = cancelled ? RunOutcome.Cancelled
            : results.Any(r => r.Status is ChangeStatus.Failed or ChangeStatus.PartiallyApplied) ? RunOutcome.CompletedWithErrors
            : RunOutcome.Completed;
        return new ApplyResult(runId, outcome, rp, results, restarts, null);
    }

    private async Task<ChangeResult> ApplyOneAsync(string runId, TweakChange change, string? ownerSid, CancellationToken ct)
    {
        var t = change.Tweak;
        if (!change.TurnOn && t.Kind == TweakKind.Action)
            return new ChangeResult(t.Id, t.Name, false, ChangeStatus.Failed, [new StepFailure(-1, "", "An action runs once; it has no off state.")], RestartNeed.None);

        var failures = new List<StepFailure>();
        var succeeded = 0;
        // OFF walks the steps backwards, mirroring how they were applied.
        var order = change.TurnOn ? Enumerable.Range(0, t.Steps.Count) : Enumerable.Range(0, t.Steps.Count).Reverse();
        foreach (var idx in order)
        {
            ct.ThrowIfCancellationRequested();
            var step = t.Steps[idx];
            var description = StepOps.Describe(step, change.TurnOn);
            StepState prior;
            try
            {
                prior = StepOps.Capture(step, _sys);
                if (prior is CommandState cs && !change.TurnOn)
                    prior = cs with { RanArgs = cs.ReverseArgs ?? [], ReverseArgs = cs.RanArgs };
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                failures.Add(new StepFailure(idx, description, "Couldn't read the current state: " + e.Message));
                continue; // never change what we couldn't record
            }

            // A command whose detect says the target state already holds is not run: nothing changes, and undo will
            // then not reverse a state the user had before Spruce (a feature they enabled themselves stays enabled).
            if (step is CommandStep { DetectArgs: { } detect } cmd && prior is CommandState cmdPrior
                && await TargetAlreadyHoldsAsync(cmd, detect, change.TurnOn, ct).ConfigureAwait(false))
            {
                var skipId = _journal.AppendStep(runId, t.Id, t.Name, idx, change.TurnOn, cmdPrior with { AlreadyDone = true }, description);
                _journal.AppendResult(runId, skipId, true, null, null);
                succeeded++;
                continue;
            }

            // Looked up before this step's own record is written, so it finds the earlier ON.
            var journalPrior = change.TurnOn ? null : _journal.FindPriorForTurningOff(t.Id, idx, s => StepOps.IsOnState(step, s), ownerSid);
            var entryId = _journal.AppendStep(runId, t.Id, t.Name, idx, change.TurnOn, prior, description);
            try
            {
                if (change.TurnOn) await StepOps.ApplyOnAsync(step, _sys, ct).ConfigureAwait(false);
                else await StepOps.ApplyOffAsync(step, journalPrior, _sys, ct).ConfigureAwait(false);
                StepState? after = null;
                try { after = step is CommandStep ? null : StepOps.Capture(step, _sys); } catch (Exception e) when (e is not OperationCanceledException) { }
                _journal.AppendResult(runId, entryId, true, null, after);
                succeeded++;
            }
            catch (OperationCanceledException)
            {
                _journal.AppendResult(runId, entryId, false, "Stopped", null);
                throw;
            }
            catch (Exception e)
            {
                _journal.AppendResult(runId, entryId, false, e.Message, null);
                failures.Add(new StepFailure(idx, description, e.Message));
            }
        }

        var status = failures.Count == 0 ? ChangeStatus.Applied : succeeded == 0 ? ChangeStatus.Failed : ChangeStatus.PartiallyApplied;
        return new ChangeResult(t.Id, t.Name, change.TurnOn, status, failures, t.Restart);
    }

    private async Task<bool> TargetAlreadyHoldsAsync(CommandStep c, IReadOnlyList<string> detect, bool turnOn, CancellationToken ct)
    {
        try
        {
            var res = await _sys.Processes.RunAsync(_sys.Files.ExpandEnvironment(c.File), detect,
                TimeSpan.FromSeconds(Math.Max(1, Math.Min(c.TimeoutSeconds, 60))), ct).ConfigureAwait(false);
            return turnOn ? res.ExitCode == 0 : res.ExitCode != 0;
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            return false; // can't tell: run the step as asked
        }
    }

    // ── undo convenience ──

    public async Task<UndoResult> UndoRunAsync(string runId, IProgress<double>? progress = null, CancellationToken ct = default)
    {
        await RestorePointBeforeUndoAsync(runId, null, ct).ConfigureAwait(false);
        return await _journal.UndoRunAsync(runId, _sys, progress, ct).ConfigureAwait(false);
    }

    public async Task<UndoResult> UndoTweakAsync(string runId, string tweakId, IProgress<double>? progress = null, CancellationToken ct = default)
    {
        await RestorePointBeforeUndoAsync(runId, tweakId, ct).ConfigureAwait(false);
        return await _journal.UndoTweakAsync(runId, tweakId, _sys, progress, ct).ConfigureAwait(false);
    }

    /// <summary>An undo that will run programs again (DISM, powercfg…) gets a restore point first, like the run did.
    /// Best effort: an undo is itself the way back, so a failed restore point does not block it.</summary>
    private async Task RestorePointBeforeUndoAsync(string runId, string? tweakId, CancellationToken ct)
    {
        var run = _journal.GetRun(runId);
        if (run is null) return;
        var runsCommands = run.Entries.Any(e => !e.Undone && (tweakId is null || e.TweakId == tweakId)
                                                && e.Prior is CommandState { AlreadyDone: false } && e.Ok == true);
        if (!runsCommands) return;
        var last = _sys.RestorePoints.LastCreatedUtc();
        if (last is { } l && _clock.GetUtcNow() - l < RestorePointReuseWindow && _clock.GetUtcNow() >= l) return;
        try { await _sys.RestorePoints.CreateAsync("Spruce: before undo", ct).ConfigureAwait(false); }
        catch (Exception e) when (e is not OperationCanceledException) { }
    }
}
