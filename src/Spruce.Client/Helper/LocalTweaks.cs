using Spruce.Core.Abstractions;
using Spruce.Core.Catalog;
using Spruce.Core.Engine;
using Spruce.Core.Journal;
using Spruce.Ipc;
using CoreChange = Spruce.Core.Engine.TweakChange;
using CoreState = Spruce.Core.Engine.TweakState;
using CoreUndo = Spruce.Core.Journal.UndoResult;

namespace Spruce.Client.Helper;

/// <summary>
/// Tweaks (or the Store-app part of a tweak) that run in this process, as the signed-in user: Spruce.Core's TweakEngine
/// over the user's own SystemAccess (Spruce.Windows), journaled in the user's own journal
/// (%LocalAppData%\Clean My Windows\journal), so they are undone exactly like a helper run. See <see cref="TweakRouting"/>.
/// The one thing a standard account can't do itself is make a restore point: the engine asks the helper for one
/// (createRestorePoint, which any caller may ask for) through <see cref="HelperRestorePoints"/>.
/// </summary>
internal sealed class LocalTweaks
{
    private readonly ClientRuntime _rt;
    private readonly Lazy<UndoJournal> _journal;

    public LocalTweaks(ClientRuntime rt)
    {
        _rt = rt;
        _journal = new Lazy<UndoJournal>(() =>
        {
            var journal = new UndoJournal(rt.Options.JournalDirectory, rt.Time)
            {
                // The journal is in the user's own folder: a record is only acted on when it is exactly the catalogue step
                // this side runs (HKCU, a Store app, a catalogue command), so a planted record can't make an elevated
                // Spruce write HKLM or run another program.
                EntryRefusal = JournalTrust.MatchCatalog(LocalDefinition, perUserOnly: true),
            };
            // Nothing of this process has run yet: a run with no end record was cut off (the app or the PC stopped).
            // Mark it so, like the helper does at its start (docs/HELPER.md §3.2); Undo history flags it.
            try { journal.MarkInterruptedRuns(); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* still read as interrupted */ }
            return journal;
        }, LazyThreadSafetyMode.ExecutionAndPublication);
    }

    public UndoJournal Journal => _journal.Value;

    /// <summary>A tweak as this side runs it (its user part), or null for one that only the helper runs.</summary>
    internal TweakDefinition? LocalDefinition(string id) =>
        _rt.Catalog.Tweak(id) is { } t && TweakRouting.Route(t) != TweakRoute.Helper ? TweakRouting.UserPart(t) : null;

    private (TweakEngine Engine, HelperRestorePoints RestorePoints) Engine()
    {
        var rp = new HelperRestorePoints(_rt);
        return (new TweakEngine(_rt.System.Core with { RestorePoints = rp }, Journal, _rt.Time), rp);
    }

    /// <summary>State of whole tweaks, read here. Reading needs no rights a standard account lacks (HKLM and service
    /// configuration are readable by everyone); anything that can't be read is Unknown.</summary>
    public Task<IReadOnlyDictionary<string, TweakStatus>> DetectAsync(IReadOnlyList<TweakDefinition> defs, CancellationToken ct) =>
        Task.Run<IReadOnlyDictionary<string, TweakStatus>>(async () =>
        {
            var (engine, _) = Engine();
            var states = new Dictionary<string, TweakStatus>(StringComparer.Ordinal);
            foreach (var d in defs)
            {
                ct.ThrowIfCancellationRequested();
                try { states[d.Id] = Map(await engine.DetectAsync(d, ct).ConfigureAwait(false)); }
                catch (OperationCanceledException) { throw; }
                catch (Exception) { states[d.Id] = TweakStatus.Unknown; }
            }
            return states;
        }, ct);

    /// <summary>One local run. RunId null = nothing was journaled (every change not applicable).</summary>
    public sealed record Run(string? RunId, IReadOnlyList<ChangeResult> Changes, IReadOnlyList<RestartNeed> Restarts, bool Cancelled);

    /// <summary>Applies the given (whole or user-part) definitions as one journaled run. Throws
    /// <see cref="RestorePointFailedException"/> / <see cref="HelperUnavailableException"/> when a restore point was
    /// needed and couldn't be made: then nothing was changed.</summary>
    public async Task<Run> ApplyAsync(IReadOnlyList<(TweakDefinition Tweak, bool On)> changes, string title, bool expertMode,
        IProgress<double>? progress, CancellationToken ct)
    {
        var (engine, rp) = Engine();
        var p = progress is null ? null : new SyncProgress<ApplyProgress>(a => progress.Report(a.Fraction));
        var r = await Task.Run(() => engine.ApplyAsync(changes.Select(c => new CoreChange(c.Tweak, c.On)).ToList(),
            new ApplyOptions { Title = title, ExpertMode = expertMode }, p, ct), CancellationToken.None).ConfigureAwait(false);
        switch (r.Outcome)
        {
            case RunOutcome.Refused:
                throw new InvalidOperationException(r.Message ?? "Clean My Windows refused that change.");
            case RunOutcome.RestorePointFailed:
                if (rp.Error is HelperUnavailableException unavailable) throw unavailable;
                throw new RestorePointFailedException(
                    "Windows couldn't make a restore point, so nothing was changed. Turn on System Protection for your system drive and try again.", rp.Error);
        }
        var runId = r.RunId is { } id && Journal.GetRun(id) is { Entries.Count: > 0 } ? id : null;
        return new Run(runId, r.Changes, r.RestartNeeds, r.Outcome == RunOutcome.Cancelled);
    }

    /// <summary>Undoes one local run (newest step first). A run that will run programs again gets a restore point first,
    /// best effort, as in the helper.</summary>
    public async Task<CoreUndo> UndoAsync(string runId, CancellationToken ct)
    {
        if (Journal.GetRun(runId) is null) throw new InvalidOperationException("That change is no longer in the history.");
        var (engine, _) = Engine();
        return await Task.Run(() => engine.UndoRunAsync(runId, null, ct), CancellationToken.None).ConfigureAwait(false);
    }

    public static bool Succeeded(ChangeResult c) => c.Status is ChangeStatus.Applied or ChangeStatus.NotApplicable;

    /// <summary>Turning a command setting off was refused because this journal shows no successful run of it by Clean
    /// My Windows: it was set outside Clean My Windows, so its undo command didn't run (docs/HELPER.md §3.2).</summary>
    public static bool IsSetOutside(ChangeResult c) =>
        c.Status == ChangeStatus.SetOutside || (c.Status != ChangeStatus.Applied && c.Failures.Count > 0 && c.Failures.All(f => f.SetOutside));

    public static string Error(ChangeResult c) =>
        IsSetOutside(c) ? "Set outside Clean My Windows, so it wasn't turned off."
        : c.Failures.Count > 0 ? string.Join("; ", c.Failures.Select(f => f.Error)) : c.Status.ToString();

    private static TweakStatus Map(CoreState s) => s switch
    {
        CoreState.On => TweakStatus.On,
        CoreState.Off => TweakStatus.Off,
        CoreState.Partial => TweakStatus.Partial,
        CoreState.NotApplicable => TweakStatus.NotApplicable,
        _ => TweakStatus.Unknown,
    };
}

/// <summary>
/// Restore points for runs made in this process: a standard account can't create one, so it is asked of the helper
/// (which makes one, or reuses one from the last 24 hours, and fails with restorePointFailed when Windows can't).
/// The engine only calls this when its run needs a point. <see cref="Error"/> keeps why it failed (helper down, or
/// System Protection off), so the caller can say which.
/// </summary>
internal sealed class HelperRestorePoints(ClientRuntime rt) : IRestorePoints
{
    private DateTimeOffset? _confirmed;

    public Exception? Error { get; private set; }

    public DateTimeOffset? LastCreatedUtc() => _confirmed;

    public async Task<bool> CreateAsync(string description, CancellationToken ct)
    {
        try
        {
            await rt.Helper.CallAsync((c, t) => c.CreateRestorePointAsync(null, t), ct).ConfigureAwait(false);
            _confirmed = rt.Time.GetUtcNow();
            return true;
        }
        catch (InvalidOperationException e)
        {
            Error = e;
            return false;
        }
    }
}
