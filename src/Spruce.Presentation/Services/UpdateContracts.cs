namespace Spruce.Presentation.Services;

/// <summary>
/// Settings › About "Check for updates" (docs/RELEASE.md §Auto-update). The UI calls, in order:
/// <see cref="CheckAsync"/> → (when <see cref="UpdateCheckStatus.Available"/>) <see cref="DownloadAsync"/> →
/// <see cref="LaunchInstaller"/>, then closes the app (the installer closes it anyway and starts it again when done).
/// Nothing is run unless the download matched the release's SHA-256 sum and its signature from the release key.
/// </summary>
public interface IUpdateService
{
    /// <summary>The running app's version (from the build, e.g. "0.2.0").</summary>
    string CurrentVersion { get; }

    /// <summary>Reads the latest release from the update feed. Never throws for network or feed problems: those come back
    /// as <see cref="UpdateCheckStatus.FeedUnavailable"/> with a plain message.</summary>
    Task<UpdateCheckResult> CheckAsync(CancellationToken ct);

    /// <summary>Downloads the installer for this PC's architecture and verifies it (SHA-256 against the release's sums
    /// file, then the detached signature). The returned file stays locked against changes until it is disposed or run.
    /// Throws <see cref="UpdateVerificationException"/> when anything doesn't match; the file is then deleted.</summary>
    Task<VerifiedUpdate> DownloadAsync(UpdateInfo update, IProgress<double>? progress, CancellationToken ct);

    /// <summary>Starts the verified installer (Windows asks for administrator approval). The app should exit afterwards.</summary>
    void LaunchInstaller(VerifiedUpdate update);
}

public enum UpdateCheckStatus
{
    UpToDate,
    Available,
    /// <summary>The feed could not be read (offline, the repository is private, rate limited, no release yet...).</summary>
    FeedUnavailable,
}

/// <param name="Message">Plain sentence for the UI ("You have the latest version.", "Couldn't reach the update server.").</param>
public sealed record UpdateCheckResult(UpdateCheckStatus Status, UpdateInfo? Update, string Message);

/// <summary>One release on the feed, with the three assets an update needs for this PC's architecture.</summary>
public sealed record UpdateInfo(
    string Version,
    string Title,
    string Notes,
    Uri ReleasePage,
    DateTimeOffset? PublishedUtc,
    string InstallerName,
    Uri InstallerUrl,
    long InstallerBytes,
    Uri ChecksumsUrl,
    Uri SignatureUrl);

/// <summary>A downloaded installer that passed both checks. Holds the file open (read sharing only) so it can't be
/// swapped between the check and the launch.</summary>
public abstract class VerifiedUpdate : IDisposable
{
    public abstract UpdateInfo Update { get; }
    public abstract string InstallerPath { get; }
    public abstract string Sha256 { get; }
    public abstract void Dispose();
}

/// <summary>The download didn't match its checksum or signature (or the release was incomplete). Nothing was run.</summary>
public sealed class UpdateVerificationException(string message) : Exception(message);
