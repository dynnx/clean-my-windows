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
/// <summary>SetOutside: turning a command toggle off was refused because Clean My Windows never ran it successfully
/// (Windows, the user or another program set it), so its undo script wasn't run (polish plan 0.9).</summary>
public enum ChangeStatus { Applied, PartiallyApplied, Failed, NotApplicable, Skipped, SetOutside }

/// <summary>SetOutside: this step is a command Clean My Windows didn't run (see <see cref="ChangeStatus.SetOutside"/>).</summary>
public sealed record StepFailure(int StepIndex, string Description, string Error, bool SetOutside = false);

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
        if (t.Os.DesktopOnly == true && os.IsLaptop) return false;
        return true;
    }

    /// <summary>Reads the current state. Command steps can't be read without running a program: see DetectAsync.</summary>
    public TweakState Detect(TweakDefinition t)
    {
        if (!IsApplicable(t)) return TweakState.NotApplicable;
        if (t.Kind == TweakKind.Action) return TweakState.Unknown;
        var classes = t.Steps.Select(ClassifyNow).ToList();
        return Combine(classes);
    }

    /// <summary>A value Spruce can't record (REG_NONE and other odd types) reads as "can't tell", not as an error.</summary>
    private StepClass ClassifyNow(TweakStep s)
    {
        try { return StepOps.Classify(s, StepOps.Capture(s, _sys)); }
        catch (NotSupportedException) { return StepClass.Unknown; }
    }

    /// <summary>Like Detect, but also runs each CommandStep's DetectArgs (exit 0 = ON, 1 = OFF, 3 = not on this PC, else
    /// can't tell).</summary>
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
                classes.Add(DetectClass(res));
            }
            else classes.Add(ClassifyNow(s));
        }
        return Combine(classes);
    }

    /// <summary>Detect exit codes: 0 = ON, 1 = OFF, 3 = not on this PC (an optional feature this edition doesn't have, a
    /// PC that can't hibernate): the step is left out, like a service that isn't installed. Anything else (DISM busy, a
    /// timeout, a script that threw, a program that couldn't start) is "can't tell": never read as OFF, or turning a
    /// feature off would be skipped as already done.</summary>
    internal static StepClass DetectClass(ProcessResult res) =>
        res.TimedOut ? StepClass.Unknown : res.ExitCode switch { 0 => StepClass.On, 1 => StepClass.Off, 3 => StepClass.Ignore, _ => StepClass.Unknown };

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

        // The per-change gate runs first: a refused change must not cause a restore point (on a full shadow store that
        // pushes out the oldest point, and the next real run within 24 h would then "reuse" a point it never needed).
        var refusals = new Dictionary<int, string>();
        for (var i = 0; i < changes.Count; i++)
            if (IsApplicable(changes[i].Tweak) && options.Gate?.Invoke(changes[i]) is { } why) refusals[i] = why;
        var applicable = changes.Where((c, i) => IsApplicable(c.Tweak) && !refusals.ContainsKey(i)).ToList();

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
                try { created = await _sys.RestorePoints.CreateAsync($"Clean My Windows: {options.Title}", ct).ConfigureAwait(false); }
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
        try
        {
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
                if (refusals.TryGetValue(i, out var refusal))
                {
                    results.Add(new ChangeResult(change.Tweak.Id, change.Tweak.Name, change.TurnOn, ChangeStatus.Failed,
                        [new StepFailure(-1, "", refusal)], RestartNeed.None));
                    continue;
                }
                try
                {
                    var (result, stopped) = await ApplyOneAsync(runId, change, options.OwnerSid, ct).ConfigureAwait(false);
                    results.Add(result);
                    if (stopped) cancelled = true;
                }
                catch (OperationCanceledException)
                {
                    cancelled = true;
                    results.Add(new ChangeResult(change.Tweak.Id, change.Tweak.Name, change.TurnOn, ChangeStatus.Failed,
                        [new StepFailure(-1, "", "Stopped")], RestartNeed.None));
                }
            }
        }
        catch
        {
            // An unexpected error ended the run part-way: say so in the journal, so it is listed as interrupted.
            try { _journal.EndRun(runId, interrupted: true); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            throw;
        }
        // The run's end (polish plan 0.8): a run without one is listed as interrupted after a crash or power loss.
        _journal.EndRun(runId);
        progress?.Report(new ApplyProgress(ApplyPhase.Done, changes.Count, changes.Count, null, null, 1));

        var restarts = results.Where(r => r.Status is ChangeStatus.Applied or ChangeStatus.PartiallyApplied && r.Restart != RestartNeed.None)
            .Select(r => r.Restart).Distinct().OrderByDescending(r => r).ToList();
        var outcome = cancelled ? RunOutcome.Cancelled
            : results.Any(r => r.Status is ChangeStatus.Failed or ChangeStatus.PartiallyApplied) ? RunOutcome.CompletedWithErrors
            : RunOutcome.Completed;
        return new ApplyResult(runId, outcome, rp, results, restarts, null);
    }

    /// <summary>Applies one change. Stop is checked between steps (a running program is never killed for it); a change
    /// stopped part-way reports what did happen (PartiallyApplied, with its restart need) and Stopped = true.</summary>
    private async Task<(ChangeResult Result, bool Stopped)> ApplyOneAsync(string runId, TweakChange change, string? ownerSid, CancellationToken ct)
    {
        var t = change.Tweak;
        if (!change.TurnOn && t.Kind == TweakKind.Action)
            return (new ChangeResult(t.Id, t.Name, false, ChangeStatus.Failed, [new StepFailure(-1, "", "An action runs once; it has no off state.")], RestartNeed.None), false);

        var failures = new List<StepFailure>();
        var succeeded = 0;
        var changedSomething = false;
        var stopped = false;
        // OFF walks the steps backwards, mirroring how they were applied.
        var order = change.TurnOn ? Enumerable.Range(0, t.Steps.Count) : Enumerable.Range(0, t.Steps.Count).Reverse();
        foreach (var idx in order)
        {
            if (ct.IsCancellationRequested) { stopped = true; break; }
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

            // Looked up before this step's own record is written, so it finds the earlier ON.
            var journalPrior = change.TurnOn ? null : _journal.FindPriorForTurningOff(t.Id, idx, s => StepOps.IsOnState(step, s), ownerSid);

            // OFF only takes back what is still this tweak's: a step whose current state is not its ON state was changed
            // since (by the user, Windows, or another toggle writing the same value, e.g. ipv6-off and prefer-ipv4 both
            // set DisabledComponents). Restoring the old prior then would silently undo that other change.
            // Likewise a value another tweak that is still on also set (copilot / windows-ai) stays as it is.
            if (!change.TurnOn && step is not CommandStep
                && (StepOps.Classify(step, prior) == StepClass.Off || _journal.HeldByOtherTweak(t.Id, prior, ownerSid) is not null))
            {
                // Journaled as an OFF that changed nothing (after = prior), so this tweak's history shows it off.
                var leftId = _journal.AppendStep(runId, t.Id, t.Name, idx, change.TurnOn, prior, description + " (left as it is)");
                _journal.AppendResult(runId, leftId, true, null, prior);
                succeeded++;
                continue;
            }

            // A command step Spruce found already done when it turned the tweak on (a feature Windows or the user had
            // enabled) is not reversed by turning the tweak off: Spruce never changed it.
            if (!change.TurnOn && step is CommandStep && journalPrior is CommandState { AlreadyDone: true } && prior is CommandState offPrior)
            {
                var keepId = _journal.AppendStep(runId, t.Id, t.Name, idx, change.TurnOn, offPrior with { AlreadyDone = true }, description);
                _journal.AppendResult(runId, keepId, true, null, null);
                succeeded++;
                continue;
            }

            // A command whose detect says the target state already holds (or that the step isn't on this PC) is not run:
            // nothing changes, and undo will then not reverse a state the user had before Spruce (a feature they enabled
            // themselves stays enabled).
            // "Can't tell" (DISM busy, a timeout) runs the step as asked.
            bool alreadyHolds;
            try
            {
                alreadyHolds = step is CommandStep { DetectArgs: { } detect } cmd
                               && await TargetAlreadyHoldsAsync(cmd, detect, change.TurnOn, ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException) { stopped = true; break; } // Stop during the (read-only) detect: nothing ran
            if (alreadyHolds && prior is CommandState cmdPrior)
            {
                var skipId = _journal.AppendStep(runId, t.Id, t.Name, idx, change.TurnOn, cmdPrior with { AlreadyDone = true }, description);
                _journal.AppendResult(runId, skipId, true, null, null);
                succeeded++;
                continue;
            }
            if (ct.IsCancellationRequested) { stopped = true; break; }

            // Turning a command off runs its undo script as SYSTEM. Only when the journal shows Clean My Windows ran that
            // step successfully (polish plan 0.9): a state Windows, the user or another program set is not ours to
            // reverse, and a run that never finished can't say what it did. Nothing is run or journaled then.
            var commandRanOk = false;
            if (!change.TurnOn && step is CommandStep)
            {
                var on = _journal.LatestCommandOn(t.Id, idx);
                commandRanOk = on is { TurnOn: true, Ok: true, Prior: CommandState { AlreadyDone: false } };
                if (!commandRanOk)
                {
                    failures.Add(on is { Ok: null }
                        ? new StepFailure(idx, description, StepOps.UnfinishedCommandMessage)
                        : new StepFailure(idx, description, StepOps.SetOutsideMessage, SetOutside: true));
                    continue;
                }
            }

            var entryId = _journal.AppendStep(runId, t.Id, t.Name, idx, change.TurnOn, prior, description,
                change.TurnOn ? StepOps.OnStateOf(step, prior) : null);
            try
            {
                if (change.TurnOn) await StepOps.ApplyOnAsync(step, _sys, ct).ConfigureAwait(false);
                else await StepOps.ApplyOffAsync(step, journalPrior, _sys, ct,
                    spruceChangedIt: journalPrior is not null || _journal.SpruceChanged(prior, ownerSid), commandRanOk: commandRanOk).ConfigureAwait(false);
                StepState? after = null;
                try { after = step is CommandStep ? null : StepOps.Capture(step, _sys); } catch (Exception e) when (e is not OperationCanceledException) { }
                _journal.AppendResult(runId, entryId, true, null, after);
                succeeded++;
                changedSomething = true;
            }
            catch (CommandInterruptedException e)
            {
                // Cut off part-way: may have changed something. Journaled as interrupted (outcome unknown), so undo and
                // OFF never treat it as "failed, nothing to reverse".
                _journal.AppendInterrupted(runId, entryId, e.Message);
                failures.Add(new StepFailure(idx, description, e.Message));
                changedSomething = true;
            }
            catch (OperationCanceledException)
            {
                _journal.AppendInterrupted(runId, entryId, "Stopped while this step ran.");
                failures.Add(new StepFailure(idx, description, "Stopped while this step ran."));
                changedSomething = true;
                stopped = true;
                break;
            }
            catch (Exception e)
            {
                _journal.AppendResult(runId, entryId, false, e.Message, null);
                failures.Add(new StepFailure(idx, description, e.Message, SetOutside: e is SetOutsideException));
            }
        }

        if (stopped) failures.Add(new StepFailure(-1, "", "Stopped"));
        var status = failures.Count == 0 ? ChangeStatus.Applied
            // Nothing changed and every refusal is "set outside": the steps that "succeeded" only found nothing to do
            // (a part this PC doesn't have, a value already as asked), so the change as a whole was set outside.
            : !changedSomething && !stopped && failures.All(f => f.SetOutside) ? ChangeStatus.SetOutside
            : succeeded == 0 && !changedSomething ? ChangeStatus.Failed
            : ChangeStatus.PartiallyApplied;
        // A change stopped after some steps ran still needs its restart (a telemetry change cut short after the policy
        // and DiagTrack steps needs the reboot just the same).
        var restart = status == ChangeStatus.Failed ? RestartNeed.None : t.Restart;
        return (new ChangeResult(t.Id, t.Name, change.TurnOn, status, failures, restart), stopped);
    }

    private async Task<bool> TargetAlreadyHoldsAsync(CommandStep c, IReadOnlyList<string> detect, bool turnOn, CancellationToken ct)
    {
        try
        {
            var res = await _sys.Processes.RunAsync(_sys.Files.ExpandEnvironment(c.File), detect,
                TimeSpan.FromSeconds(Math.Max(1, Math.Min(c.TimeoutSeconds, 60))), ct).ConfigureAwait(false);
            var cls = DetectClass(res);
            return cls == StepClass.Ignore || cls == (turnOn ? StepClass.On : StepClass.Off); // not on this PC: nothing to run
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
        try { await _sys.RestorePoints.CreateAsync("Clean My Windows: before undo", ct).ConfigureAwait(false); }
        catch (Exception e) when (e is not OperationCanceledException) { }
    }
}
