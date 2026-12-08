using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Spruce.Presentation.Infrastructure;
using Spruce.Presentation.Models;
using Spruce.Presentation.Services;

namespace Spruce.Presentation.ViewModels;

/// <summary>Why the helper can't do its part right now (POLISH_PLAN 0.13): with the real services, changes that need
/// administrator rights are off; with --demo, every screen is example data. The app maps Spruce.Client's HelperStatus
/// to this.</summary>
public enum HelperIssue
{
    /// <summary>The helper answered: real data.</summary>
    None,
    /// <summary>Started with --demo on purpose (developers, the screenshot tour).</summary>
    DemoRequested,
    NotInstalled,
    Stopped,
    /// <summary>The service is starting or stopping right now.</summary>
    Starting,
    /// <summary>Running, but it didn't answer or refused this app.</summary>
    Unreachable,
    VersionMismatch,
}

/// <summary>What a repair attempt did. <paramref name="Fixed"/> = the helper now answers; otherwise
/// <paramref name="Message"/> says why not, in a plain sentence. <paramref name="RestartNeeded"/> = this run can't use
/// the helper until Clean My Windows restarts (it started on the offline connection, or on the demo services); false =
/// the connection in use picks the helper up, so a successful repair just clears the strip.</summary>
public sealed record HelperRepairResult(bool Fixed, string? Message = null, bool RestartNeeded = true);

/// <summary>
/// The "helper isn't running" strip at the top of every page (or "showing example data" with --demo), its Repair / Install helper button and the sheet that
/// explains what is needed (POLISH_PLAN 0.13). While the helper is missing, the module flows' Clean / Run buttons say
/// what is needed (<see cref="ActionLabel"/>) and open this repair instead of pretending to clean.
/// The app supplies <see cref="RepairHandler"/> (start the service, re-check) and <see cref="RestartHandler"/>.
///
/// The same sheet also answers "needs elevation" (<see cref="OfferElevation"/>): when the helper refuses a change because
/// this copy isn't running as administrator, it explains why and offers "Restart Clean My Windows as administrator"
/// (<see cref="ElevatedRestartHandler"/>: relaunch elevated on the same page, then quit this process). Without that
/// handler it only explains what to do.
/// </summary>
public sealed partial class HelperNoticeViewModel : ObservableObject
{
    private readonly ISoundService? _sound;

    /// <param name="realData">The services are the real ones even though the helper isn't there ("limited": this PC is
    /// scanned and the user's own files are cleaned; what only the helper can do opens this sheet). False = the demo
    /// services (--demo, the tour).</param>
    public HelperNoticeViewModel(HelperIssue issue, string? detail = null, ISoundService? sound = null, bool realData = false)
    {
        Issue = issue;
        Detail = detail;
        _sound = sound;
        RealData = realData && issue != HelperIssue.DemoRequested;
    }

    /// <summary>What is wrong with the helper. The app re-checks while it isn't <see cref="HelperIssue.None"/> (a
    /// delayed-start service comes up a minute or two after sign-in) and sets <see cref="HelperIssue.None"/> when the helper
    /// answers: the strip goes away.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsLimited), nameof(IsExampleData), nameof(ShowStrip), nameof(BlocksActions),
        nameof(StripText), nameof(ActionLabel), nameof(ExplainTitle), nameof(ExplainBody), nameof(CanRepair))]
    public partial HelperIssue Issue { get; set; }

    /// <summary>The helper's own banner text (HelperStatus.BannerText), for the explanation sheet.</summary>
    public string? Detail { get; }

    /// <summary>Real services without the helper: changes that need it open this sheet when they are tried.</summary>
    public bool RealData { get; }

    /// <summary>The helper isn't there (or answered nothing): real data with those changes off, or example data.</summary>
    public bool IsLimited => Issue != HelperIssue.None;

    /// <summary>The services are the demo ones.</summary>
    public bool IsExampleData => Issue != HelperIssue.None && !RealData;

    /// <summary>The screenshot tour hides the strip (it runs on demo data on purpose) and shows it for one extra shot.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowStrip))]
    public partial bool IsHidden { get; set; }

    /// <summary>The screenshot tour lets the demo run and clean so its done screens look real.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(BlocksActions))]
    public partial bool AllowExampleActions { get; set; }

    public bool ShowStrip => IsLimited && !IsHidden;

    /// <summary>Clean / Run / Apply open the repair instead of running on example data. Not with --demo (on purpose).</summary>
    public bool BlocksActions => IsExampleData && Issue != HelperIssue.DemoRequested && !AllowExampleActions;

    public string StripText => Issue == HelperIssue.DemoRequested
        ? L.T("HelperStripDemo")
        : Fixed ? L.T("HelperStripRestart") : L.T("HelperStripMissing");

    /// <summary>The strip's button, and what the Clean / Run buttons say while <see cref="BlocksActions"/>. While an
    /// elevation offer is open: the sheet's restart button.</summary>
    public string ActionLabel => IsElevationOffer ? RestartAsAdminLabel : Fixed ? L.T("RestartApp") : Issue switch
    {
        HelperIssue.NotInstalled => L.T("HelperActionInstall"),
        HelperIssue.Stopped => L.T("HelperActionStart"),
        HelperIssue.Starting => L.T("HelperActionCheckAgain"),
        HelperIssue.DemoRequested => L.T("HelperActionAboutDemo"),
        _ => L.T("HelperActionRepair"),
    };

    public static string RestartAsAdminLabel => L.T("HelperRestartAsAdmin");

    public string ExplainTitle => IsElevationOffer ? L.T("HelperTitleElevation") : Fixed ? L.T("HelperTitleFixed") : Issue switch
    {
        HelperIssue.NotInstalled => L.T("HelperTitleNotInstalled"),
        HelperIssue.Stopped => L.T("HelperTitleStopped"),
        HelperIssue.Starting => L.T("HelperTitleStarting"),
        HelperIssue.VersionMismatch => L.T("HelperTitleVersionMismatch"),
        HelperIssue.DemoRequested => L.T("HelperTitleDemo"),
        _ => L.T("HelperTitleUnreachable"),
    };

    public string ExplainBody => IsElevationOffer
        ? ElevationReason + (ElevatedRestartHandler is not null
            ? L.T("HelperBodyElevationRestart")
            : L.T("HelperBodyElevationManual"))
        : Fixed
        ? L.T("HelperBodyFixed")
        : Issue switch
        {
            HelperIssue.NotInstalled => L.T("HelperBodyNotInstalled"),
            HelperIssue.Stopped => L.T("HelperBodyStopped"),
            HelperIssue.Starting => L.T("HelperBodyStarting"),
            HelperIssue.VersionMismatch => L.T("HelperBodyVersionMismatch"),
            HelperIssue.DemoRequested => L.T("HelperBodyDemo"),
            _ => L.T("HelperBodyUnreachable"),
        };

    /// <summary>The app checks the helper again while this run is without it (real services, a helper that may still
    /// come up), until <see cref="Recheck"/> says to stop.</summary>
    public bool WantsRecheck => RealData && Issue is not (HelperIssue.None or HelperIssue.DemoRequested or HelperIssue.VersionMismatch);

    /// <summary>What the app's re-check found; returns whether to keep checking. The helper answered
    /// (<paramref name="issue"/> = None): with <paramref name="restartNeeded"/> (this run started on the offline connection
    /// and can't use it) the strip stays and the sheet offers the restart (<see cref="Fixed"/>); otherwise the strip goes
    /// away, and the sheet closes unless it is an elevation offer. Still missing: the strip and sheet follow the new state
    /// (stopped, starting…).</summary>
    public bool Recheck(HelperIssue issue, bool restartNeeded)
    {
        if (!WantsRecheck) return false;
        if (issue is not HelperIssue.None)
        {
            if (issue is not HelperIssue.DemoRequested) Issue = issue;
            return WantsRecheck;
        }
        if (restartNeeded)
        {
            Fixed = true;
            return false;
        }
        ClearIssue();
        return false;
    }

    /// <summary>The helper answers and this run uses it: the strip goes away, and the sheet closes unless it is an
    /// elevation offer.</summary>
    private void ClearIssue()
    {
        Fixed = false;
        Outcome = null;
        if (IsExplainOpen && !IsElevationOffer) IsExplainOpen = false;
        Issue = HelperIssue.None;
    }

    /// <summary>Starts the helper or re-checks it; null = nothing can be done from the app (the sheet explains).</summary>
    public Func<HelperIssue, CancellationToken, Task<HelperRepairResult>>? RepairHandler { get; set; }

    /// <summary>Restarts the app (after a repair, the next start uses the real services).</summary>
    public Action? RestartHandler { get; set; }

    /// <summary>The app can try something for this issue (start the service, check again; for an elevation offer,
    /// restart as administrator).</summary>
    public bool CanRepair => IsElevationOffer
        ? ElevatedRestartHandler is not null
        : RepairHandler is not null && Issue is HelperIssue.Stopped or HelperIssue.Starting or HelperIssue.Unreachable;

    // ---------- needs elevation ----------

    /// <summary>Starts Clean My Windows again as administrator on the given page and, when Windows started it, closes this
    /// process. Returns false when it didn't start (the UAC prompt was cancelled): this one keeps running.</summary>
    public Func<ModuleId?, bool>? ElevatedRestartHandler { get; set; }

    /// <summary>Why the change that was refused needs administrator rights; null = no elevation offer open.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsElevationOffer), nameof(ExplainTitle), nameof(ExplainBody), nameof(ActionLabel), nameof(CanRepair))]
    public partial string? ElevationReason { get; set; }

    /// <summary>The page to reopen on after restarting as administrator.</summary>
    public ModuleId? ElevationPage { get; private set; }

    public bool IsElevationOffer => ElevationReason is not null;

    /// <summary>A call failed for want of the helper after it had answered (stopped, crashed, a dropped pipe): the app
    /// checks the helper itself and calls <see cref="Lost"/> only when it is really gone.</summary>
    public event EventHandler? HelperLost;

    /// <summary>With the real services: when <paramref name="error"/> says the change needs the helper
    /// (<see cref="HelperNeededException"/>) and the strip is up, opens the sheet that explains how to get it and returns
    /// true. With the strip down (the helper had answered) it raises <see cref="HelperLost"/> instead and returns false:
    /// the caller shows its message, and the strip comes back only if the app's check finds the helper gone.</summary>
    public bool OfferHelper(Exception? error)
    {
        if (!RealData || Find<HelperNeededException>(error) is null) return false;
        if (!IsLimited)
        {
            HelperLost?.Invoke(this, EventArgs.Empty);
            return false;
        }
        Explain();
        return true;
    }

    /// <summary>The app's check after <see cref="HelperLost"/> found the helper gone: the strip comes back with what it
    /// found (the next change that needs the helper opens the sheet), and <see cref="WantsRecheck"/> asks for the 20 s
    /// re-check again. Ignored unless the strip is down and <paramref name="issue"/> says the helper is missing.</summary>
    public void Lost(HelperIssue issue)
    {
        if (!RealData || IsLimited || issue is HelperIssue.None or HelperIssue.DemoRequested) return;
        Fixed = false;
        Outcome = null;
        Issue = issue;
    }

    /// <summary>When <paramref name="error"/> is the helper's "needs elevation" answer, opens the sheet that explains it and
    /// offers to restart as administrator on <paramref name="page"/>, and returns true. Anything else: false, nothing
    /// shown (the caller shows its own message).</summary>
    public bool OfferElevation(Exception? error, ModuleId? page)
    {
        var elevation = Unwrap(error);
        if (elevation is null) return false;
        ElevationPage = page;
        ElevationReason = elevation.Reason;
        Outcome = null;
        if (!IsExplainOpen)
        {
            IsExplainOpen = true;
            _sound?.Play(SoundEvent.Open);
        }
        return true;
    }

    /// <summary><see cref="UserMessages.Error"/> plus the elevation offer: the message to show for
    /// <paramref name="error"/>, after opening the restart-as-administrator sheet when that is what it needs.</summary>
    public static string Fail(HelperNoticeViewModel? notice, Exception error, ModuleId? page)
    {
        if (notice is not null && !notice.OfferElevation(error, page)) notice.OfferHelper(error);
        return UserMessages.Error(error);
    }

    private static ElevationRequiredException? Unwrap(Exception? e) => Find<ElevationRequiredException>(e);

    private static T? Find<T>(Exception? e) where T : Exception
    {
        for (var x = e; x is not null; x = x.InnerException)
        {
            if (x is T found) return found;
            if (x is AggregateException { InnerExceptions.Count: 1 } agg) return Find<T>(agg.InnerExceptions[0]);
        }
        return null;
    }

    /// <summary>The explanation sheet is open.</summary>
    [ObservableProperty] public partial bool IsExplainOpen { get; set; }

    /// <summary>The helper answers now, but this run can't use it (it started on the offline connection or the demo
    /// services): the strip and the sheet offer to restart Clean My Windows.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ExplainTitle), nameof(ExplainBody), nameof(CanRestart), nameof(StripText), nameof(ActionLabel))]
    public partial bool Fixed { get; set; }

    [ObservableProperty] public partial bool IsRepairing { get; set; }

    /// <summary>What the last repair attempt said (shown in the sheet).</summary>
    [ObservableProperty] public partial string? Outcome { get; set; }

    public bool CanRestart => Fixed && RestartHandler is not null;

    /// <summary>The strip's button and the blocked Clean / Run buttons: opens the sheet that explains what is needed.</summary>
    [RelayCommand]
    private void Explain()
    {
        if (IsExplainOpen) return;
        ElevationReason = null;
        IsExplainOpen = true;
        _sound?.Play(SoundEvent.Open);
    }

    /// <summary>Used by the module flows when a blocked action is pressed.</summary>
    public Task RequestAsync()
    {
        Explain();
        return Task.CompletedTask;
    }

    [RelayCommand]
    private void CloseExplain()
    {
        if (!IsExplainOpen) return;
        IsExplainOpen = false;
        ElevationReason = null;
        _sound?.Play(SoundEvent.Close);
    }

    /// <summary>The sheet's "Start helper" / "Check again": runs the app's repair.</summary>
    [RelayCommand]
    private async Task RepairAsync()
    {
        if (IsElevationOffer)
        {
            RestartAsAdministrator();
            return;
        }
        if (RepairHandler is null || IsRepairing) return;
        IsRepairing = true;
        Outcome = null;
        try
        {
            var result = await RepairHandler(Issue, CancellationToken.None);
            if (result.Fixed && !result.RestartNeeded && RealData)
            {
                // The connection in use picks the helper up: no restart to offer, the strip and sheet go away.
                ClearIssue();
            }
            else
            {
                Fixed = result.Fixed;
                Outcome = result.Message;
            }
            _sound?.Play(result.Fixed ? SoundEvent.Done : SoundEvent.Error);
        }
        catch (Exception e)
        {
            Outcome = UserMessages.Error(e);
            _sound?.Play(SoundEvent.Error);
        }
        finally
        {
            IsRepairing = false;
        }
    }

    [RelayCommand]
    private void Restart() => RestartHandler?.Invoke();

    private void RestartAsAdministrator()
    {
        if (ElevatedRestartHandler is null) return;
        bool started;
        try { started = ElevatedRestartHandler(ElevationPage); }
        catch (Exception e)
        {
            Outcome = UserMessages.Error(e);
            _sound?.Play(SoundEvent.Error);
            return;
        }
        if (!started)
        {
            Outcome = L.T("HelperRestartDeclined");
            _sound?.Play(SoundEvent.Error);
        }
    }
}
