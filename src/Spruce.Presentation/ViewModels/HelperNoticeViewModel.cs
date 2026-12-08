using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Spruce.Presentation.Infrastructure;
using Spruce.Presentation.Models;
using Spruce.Presentation.Services;

namespace Spruce.Presentation.ViewModels;

/// <summary>Why the app is showing example data (POLISH_PLAN 0.13). The app maps Spruce.Client's HelperStatus to this.</summary>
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

/// <summary>What a repair attempt did. <paramref name="Fixed"/> = the helper now answers (a restart switches to real
/// data); otherwise <paramref name="Message"/> says why not, in a plain sentence.</summary>
public sealed record HelperRepairResult(bool Fixed, string? Message = null);

/// <summary>
/// The "Showing example data" strip at the top of every page, its Repair / Install helper button and the sheet that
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

    public HelperNoticeViewModel(HelperIssue issue, string? detail = null, ISoundService? sound = null)
    {
        Issue = issue;
        Detail = detail;
        _sound = sound;
    }

    public HelperIssue Issue { get; }

    /// <summary>The helper's own banner text (HelperStatus.BannerText), for the explanation sheet.</summary>
    public string? Detail { get; }

    /// <summary>The services are the demo ones.</summary>
    public bool IsExampleData => Issue != HelperIssue.None;

    /// <summary>The screenshot tour hides the strip (it runs on demo data on purpose) and shows it for one extra shot.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowStrip))]
    public partial bool IsHidden { get; set; }

    /// <summary>The screenshot tour lets the demo run and clean so its done screens look real.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(BlocksActions))]
    public partial bool AllowExampleActions { get; set; }

    public bool ShowStrip => IsExampleData && !IsHidden;

    /// <summary>Clean / Run / Apply open the repair instead of running on example data. Not with --demo (on purpose).</summary>
    public bool BlocksActions => IsExampleData && Issue != HelperIssue.DemoRequested && !AllowExampleActions;

    public string StripText => Issue == HelperIssue.DemoRequested
        ? "Showing example data: Clean My Windows was started in demo mode"
        : "Showing example data: the Clean My Windows helper isn't running";

    /// <summary>The strip's button, and what the Clean / Run buttons say while <see cref="BlocksActions"/>. While an
    /// elevation offer is open: the sheet's restart button.</summary>
    public string ActionLabel => IsElevationOffer ? RestartAsAdminLabel : Issue switch
    {
        HelperIssue.NotInstalled => "Install helper",
        HelperIssue.Stopped => "Start helper",
        HelperIssue.Starting => "Check again",
        HelperIssue.DemoRequested => "About demo mode",
        _ => "Repair helper",
    };

    public const string RestartAsAdminLabel = "Restart Clean My Windows as administrator";

    public string ExplainTitle => IsElevationOffer ? "This needs administrator rights" : Fixed ? "The helper is running" : Issue switch
    {
        HelperIssue.NotInstalled => "The helper isn't installed",
        HelperIssue.Stopped => "The helper is stopped",
        HelperIssue.Starting => "The helper is starting",
        HelperIssue.VersionMismatch => "The helper is a different version",
        HelperIssue.DemoRequested => "This is demo mode",
        _ => "Clean My Windows can't reach its helper",
    };

    public string ExplainBody => IsElevationOffer
        ? ElevationReason + (ElevatedRestartHandler is not null
            ? " Restart Clean My Windows as administrator to do it: Windows asks you to confirm, and Clean My Windows opens again on this page."
            : " To do it, close Clean My Windows, then right-click it and choose Run as administrator.")
        : Fixed
        ? "Restart Clean My Windows to scan this PC with real data."
        : Issue switch
        {
            HelperIssue.NotInstalled =>
                "Clean My Windows uses a small helper service for the jobs that need administrator rights, such as cleaning " +
                "system files and changing Windows settings. It's added by the Clean My Windows installer. Run the installer " +
                "again to add it. Until then, every screen shows example data and nothing on this PC is changed.",
            HelperIssue.Stopped =>
                "The helper service is installed but not running. Start it to scan and clean this PC; Windows will ask for " +
                "permission. Until then, every screen shows example data and nothing on this PC is changed.",
            HelperIssue.Starting =>
                "Windows is starting the helper service. Check again in a moment. Until then, every screen shows example data.",
            HelperIssue.VersionMismatch =>
                "The helper and the app come from different versions, so they won't work together. Run the Clean My Windows " +
                "installer again to bring them in line. Until then, every screen shows example data.",
            HelperIssue.DemoRequested =>
                "Clean My Windows was started with --demo, so every screen shows example data and nothing on this PC is " +
                "changed. Start it normally to care for this PC.",
            _ =>
                "The helper service is running but didn't answer. Restarting your PC usually fixes this; if it doesn't, run " +
                "the Clean My Windows installer again. Until then, every screen shows example data and nothing is changed.",
        };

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
        notice?.OfferElevation(error, page);
        return UserMessages.Error(error);
    }

    private static ElevationRequiredException? Unwrap(Exception? e)
    {
        for (var x = e; x is not null; x = x.InnerException)
        {
            if (x is ElevationRequiredException found) return found;
            if (x is AggregateException { InnerExceptions.Count: 1 } agg) return Unwrap(agg.InnerExceptions[0]);
        }
        return null;
    }

    /// <summary>The explanation sheet is open.</summary>
    [ObservableProperty] public partial bool IsExplainOpen { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ExplainTitle), nameof(ExplainBody), nameof(CanRestart))]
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
            Fixed = result.Fixed;
            Outcome = result.Message;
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
            Outcome = "Clean My Windows didn't restart as administrator, so nothing was changed. Try again, and choose Yes when Windows asks.";
            _sound?.Play(SoundEvent.Error);
        }
    }
}
