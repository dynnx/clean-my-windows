using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Spruce.Presentation.Infrastructure;
using Spruce.Presentation.Services;

namespace Spruce.Presentation.ViewModels;

/// <summary>Where Settings › About › "Check for updates" is.</summary>
public enum UpdateStage { Idle, Checking, UpToDate, Available, Downloading, Installing, Failed }

/// <summary>
/// Settings › About › "Check for updates" (docs/RELEASE.md §Auto-update) and the quiet daily check:
/// <see cref="CheckCommand"/> → when a newer release exists, its version and notes → <see cref="InstallCommand"/>
/// downloads it with progress, verifies it (the service does), starts the installer and raises
/// <see cref="InstallerStarted"/> so the app quits. <see cref="CheckQuietlyAsync"/> is the background check: at most
/// once a day, and each new version is announced once.
/// </summary>
public sealed partial class UpdateViewModel : ObservableObject
{
    /// <summary>The background check runs at most this often.</summary>
    public static readonly TimeSpan QuietInterval = TimeSpan.FromHours(24);

    private readonly IUpdateService _service;
    private readonly PreferencesViewModel _prefs;
    private readonly IClock _clock;
    private CancellationTokenSource? _download;
    private UpdateInfo? _update;

    public UpdateViewModel(IUpdateService service, PreferencesViewModel prefs, IClock clock)
    {
        _service = service;
        _prefs = prefs;
        _clock = clock;
        StatusText = $"You have version {service.CurrentVersion}.";
    }

    public string CurrentVersion => _service.CurrentVersion;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsBusy), nameof(CanInstall), nameof(IsDownloading))]
    [NotifyCanExecuteChangedFor(nameof(CheckCommand), nameof(InstallCommand), nameof(CancelDownloadCommand))]
    public partial UpdateStage Stage { get; set; }

    /// <summary>One plain sentence about where things are.</summary>
    [ObservableProperty] public partial string StatusText { get; set; }

    /// <summary>The newer version on offer (null when there is none).</summary>
    [ObservableProperty] public partial string? AvailableVersion { get; set; }

    /// <summary>The release notes of <see cref="AvailableVersion"/> as written on the release page.</summary>
    [ObservableProperty] public partial string? Notes { get; set; }

    /// <summary>Download progress, 0–1.</summary>
    [ObservableProperty] public partial double Progress { get; set; }

    public bool IsBusy => Stage is UpdateStage.Checking or UpdateStage.Downloading or UpdateStage.Installing;
    public bool IsDownloading => Stage == UpdateStage.Downloading;
    public bool CanInstall => Stage == UpdateStage.Available;

    /// <summary>The verified installer is running: the app should quit now (the installer closes it anyway and starts it
    /// again when done).</summary>
    public event EventHandler? InstallerStarted;

    private bool CanCheck() => !IsBusy;

    [RelayCommand(CanExecute = nameof(CanCheck))]
    private async Task CheckAsync()
    {
        Stage = UpdateStage.Checking;
        StatusText = "Checking for updates…";
        UpdateCheckResult result;
        try
        {
            result = await _service.CheckAsync(CancellationToken.None);
        }
        catch (Exception e)
        {
            UserMessages.Log?.Invoke("update-check", e);
            Show(new UpdateCheckResult(UpdateCheckStatus.FeedUnavailable, null, "Couldn't check for updates. Try again later."));
            return;
        }
        _prefs.UpdateLastChecked = _clock.Now;
        Show(result);
    }

    [RelayCommand(CanExecute = nameof(CanInstall))]
    private async Task InstallAsync()
    {
        if (_update is not { } update) return;
        Stage = UpdateStage.Downloading;
        Progress = 0;
        StatusText = $"Downloading version {update.Version}…";
        using var cts = new CancellationTokenSource();
        _download = cts;
        VerifiedUpdate? verified = null;
        try
        {
            verified = await _service.DownloadAsync(update, new Progress<double>(p => Progress = Math.Clamp(p, 0, 1)), cts.Token);
            Stage = UpdateStage.Installing;
            StatusText = $"Starting the installer for version {update.Version}…";
            _service.LaunchInstaller(verified);
            InstallerStarted?.Invoke(this, EventArgs.Empty);
        }
        catch (OperationCanceledException)
        {
            Stage = UpdateStage.Available;
            StatusText = $"Version {update.Version} is available.";
        }
        catch (UpdateVerificationException e)
        {
            UserMessages.Log?.Invoke("update-verify", e);
            Stage = UpdateStage.Failed;
            StatusText = "The download didn't pass its safety checks, so nothing was installed. " + e.Message;
        }
        catch (Exception e)
        {
            UserMessages.Log?.Invoke("update-install", e);
            Stage = UpdateStage.Available;
            StatusText = e is System.ComponentModel.Win32Exception { NativeErrorCode: 1223 }
                ? "The installer didn't start because Windows didn't get permission. Try again and choose Yes when Windows asks."
                : "The update couldn't be downloaded or started. Check your connection and try again.";
        }
        finally
        {
            _download = null;
            // The service keeps the verified file locked until it is run or disposed; once the installer runs it is no longer needed.
            verified?.Dispose();
        }
    }

    private bool CanCancel() => IsDownloading;

    [RelayCommand(CanExecute = nameof(CanCancel))]
    private void CancelDownload() => _download?.Cancel();

    /// <summary>
    /// The quiet daily check (no UI unless something is found). Returns the update the first time a given newer version
    /// is seen, so the caller shows one notification for it; null otherwise (up to date, already announced, checked in
    /// the last day, the feed unreachable, or a check or download already running).
    /// </summary>
    public async Task<UpdateInfo?> CheckQuietlyAsync(CancellationToken ct)
    {
        if (IsBusy) return null;
        var now = _clock.Now;
        if (_prefs.UpdateLastChecked is { } last && last <= now && now - last < QuietInterval) return null;
        UpdateCheckResult result;
        try
        {
            result = await _service.CheckAsync(ct);
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception e)
        {
            UserMessages.Log?.Invoke("update-quiet-check", e);
            return null;
        }
        if (result.Status == UpdateCheckStatus.FeedUnavailable) return null; // try again at the next tick, not tomorrow
        _prefs.UpdateLastChecked = now;
        if (result.Status != UpdateCheckStatus.Available || result.Update is not { } update) return null;
        if (!IsBusy) Show(result);
        if (string.Equals(_prefs.UpdateNotifiedVersion, update.Version, StringComparison.Ordinal)) return null;
        _prefs.UpdateNotifiedVersion = update.Version;
        return update;
    }

    private void Show(UpdateCheckResult result)
    {
        _update = result.Status == UpdateCheckStatus.Available ? result.Update : null;
        AvailableVersion = _update?.Version;
        Notes = _update is { } u ? Trim(u.Notes) : null;
        Progress = 0;
        StatusText = result.Message;
        Stage = result.Status switch
        {
            UpdateCheckStatus.Available when _update is not null => UpdateStage.Available,
            UpdateCheckStatus.UpToDate => UpdateStage.UpToDate,
            _ => UpdateStage.Failed,
        };
    }

    /// <summary>Release notes as shown in Settings: at most 1,200 characters.</summary>
    private static string? Trim(string? notes)
    {
        if (string.IsNullOrWhiteSpace(notes)) return null;
        notes = notes.Trim();
        return notes.Length <= 1200 ? notes : notes[..1200].TrimEnd() + "…";
    }
}
