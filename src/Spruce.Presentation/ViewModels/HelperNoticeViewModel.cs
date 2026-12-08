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

    /// <summary>The strip's button, and what the Clean / Run buttons say while <see cref="BlocksActions"/>.</summary>
    public string ActionLabel => Issue switch
    {
        HelperIssue.NotInstalled => "Install helper",
        HelperIssue.Stopped => "Start helper",
        HelperIssue.Starting => "Check again",
        HelperIssue.DemoRequested => "About demo mode",
        _ => "Repair helper",
    };

    public string ExplainTitle => Fixed ? "The helper is running" : Issue switch
    {
        HelperIssue.NotInstalled => "The helper isn't installed",
        HelperIssue.Stopped => "The helper is stopped",
        HelperIssue.Starting => "The helper is starting",
        HelperIssue.VersionMismatch => "The helper is a different version",
        HelperIssue.DemoRequested => "This is demo mode",
        _ => "Clean My Windows can't reach its helper",
    };

    public string ExplainBody => Fixed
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

    /// <summary>The app can try something for this issue (start the service, check again).</summary>
    public bool CanRepair => RepairHandler is not null && Issue is HelperIssue.Stopped or HelperIssue.Starting or HelperIssue.Unreachable;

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
        _sound?.Play(SoundEvent.Close);
    }

    /// <summary>The sheet's "Start helper" / "Check again": runs the app's repair.</summary>
    [RelayCommand]
    private async Task RepairAsync()
    {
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
}
