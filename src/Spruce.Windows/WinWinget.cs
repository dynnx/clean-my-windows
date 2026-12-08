using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.Versioning;
using System.Text;
using System.Text.RegularExpressions;
using Spruce.Core.Abstractions;

namespace Spruce.Windows;

/// <summary>
/// winget through its command line. Upgrades are read from "winget upgrade --include-unknown". That table is meant
/// for people (localised headers, truncated names, padded by display width), so rows are parsed from the right:
/// the source column is a fixed, unlocalised word (winget / msstore), and Id, Version and Available never contain
/// spaces (except a "&lt; " prefix on unknown-range versions), so everything left of the Id is the name.
/// </summary>
/// <remarks>winget is per user (an App Execution Alias in %LOCALAPPDATA%\Microsoft\WindowsApps); it is not available
/// to LocalSystem, so run this in the signed-in user's process.</remarks>
[SupportedOSPlatform("windows10.0.19041.0")]
public sealed partial class WinWinget(IProcessRunner runner) : IWinget, IWingetInstaller
{
    private static readonly string[] CommonArgs = ["--accept-source-agreements", "--disable-interactivity"];
    private static readonly HashSet<string> KnownSources = new(StringComparer.Ordinal) { "winget", "msstore" };

    private readonly Lazy<bool> _available = new(() => Detect(runner));

    public bool IsAvailable => _available.Value;

    public async Task<IReadOnlyList<WingetPackage>> ListUpgradesAsync(CancellationToken ct)
    {
        var exe = Locate();
        if (exe is null) return [];
        var r = await runner.RunAsync(exe, ["upgrade", "--include-unknown", .. CommonArgs], TimeSpan.FromMinutes(3), ct).ConfigureAwait(false);
        // Exit code is non-zero when there is nothing to upgrade on some versions; parse whatever came back.
        return ParseTable(r.StdOut);
    }

    public Task<bool> UpgradeAsync(string id, IProgress<double>? progress, CancellationToken ct) => RunPackageCommand("upgrade", id, progress, ct);

    public Task<bool> InstallAsync(string id, IProgress<double>? progress, CancellationToken ct) => RunPackageCommand("install", id, progress, ct);

    private async Task<bool> RunPackageCommand(string verb, string id, IProgress<double>? progress, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(id) || !PackageIdRegex().IsMatch(id)) throw new ArgumentException($"Invalid winget id '{id}'.", nameof(id));
        var exe = Locate();
        if (exe is null) return false;
        progress?.Report(0);
        var r = await runner.RunAsync(exe,
            [verb, "--id", id, "--exact", "--silent", "--accept-package-agreements", .. CommonArgs],
            TimeSpan.FromMinutes(30), ct).ConfigureAwait(false);
        progress?.Report(1);
        return r.ExitCode == 0;
    }

    /// <summary>
    /// "winget install" for one package with live status: the output is read as it comes (winget redraws its
    /// progress bar with \r) and fed to <see cref="WingetInstallParser"/>. Runs as the signed-in user with
    /// --silent and every agreement accepted up front (--disable-interactivity: winget never waits for an answer);
    /// an installer that installs for every user raises its own UAC prompt. Cancellation kills winget only while it is
    /// downloading (nothing is installed yet); once the installer has started, it is left to finish and the caller
    /// stops after it. After 30 minutes the run is stopped.
    /// </summary>
    public async Task<WingetInstallResult> InstallPackageAsync(string id, IProgress<WingetInstallUpdate>? progress, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(id) || !PackageIdRegex().IsMatch(id)) throw new ArgumentException($"Invalid winget id '{id}'.", nameof(id));
        var exe = Locate();
        if (exe is null) return new WingetInstallResult(WingetInstallResultKind.Failed, WingetInstallResult.NotStarted);
        if (ct.IsCancellationRequested) return new WingetInstallResult(WingetInstallResultKind.Cancelled, WingetInstallResult.NotStarted);

        var psi = new ProcessStartInfo
        {
            FileName = exe,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = new UTF8Encoding(false),
            StandardErrorEncoding = new UTF8Encoding(false),
            WorkingDirectory = Environment.SystemDirectory,
        };
        foreach (var a in InstallArguments(id)) psi.ArgumentList.Add(a);

        using var p = new Process { StartInfo = psi };
        try
        {
            if (!p.Start()) return new WingetInstallResult(WingetInstallResultKind.Failed, WingetInstallResult.NotStarted);
        }
        catch (Win32Exception) { return new WingetInstallResult(WingetInstallResultKind.Failed, WingetInstallResult.NotStarted); }
        try { p.StandardInput.Close(); } catch (IOException) { }

        var parser = new WingetInstallParser();
        var gate = new Lock();
        bool installing = false, killedForCancel = false;
        void KillForCancel()
        {
            lock (gate)
            {
                if (installing || killedForCancel) return;
                killedForCancel = true;
            }
            KillTree(p);
        }
        void Feed(StringBuilder line)
        {
            if (line.Length == 0) return;
            var update = parser.Feed(line.ToString());
            line.Clear();
            if (update is null) return;
            lock (gate) installing = update.Stage == WingetInstallStage.Installing;
            // A cancel that came while an installer ran waits for it; a new download after it (the next dependency) stops.
            if (update.Stage == WingetInstallStage.Downloading && ct.IsCancellationRequested) KillForCancel();
            progress?.Report(update);
        }

        using var reg = ct.Register(KillForCancel);
        var errTask = p.StandardError.ReadToEndAsync(CancellationToken.None);
        var outTask = Task.Run(async () =>
        {
            var buffer = new char[4096];
            var line = new StringBuilder();
            int n;
            while ((n = await p.StandardOutput.ReadAsync(buffer.AsMemory(), CancellationToken.None).ConfigureAwait(false)) > 0)
            {
                for (int i = 0; i < n; i++)
                {
                    var c = buffer[i];
                    if (c is '\r' or '\n') Feed(line);
                    else line.Append(c);
                }
            }
            Feed(line);
        }, CancellationToken.None);

        bool timedOut = false;
        using (var timeout = new CancellationTokenSource(InstallTimeout))
        {
            try { await p.WaitForExitAsync(timeout.Token).ConfigureAwait(false); }
            catch (OperationCanceledException)
            {
                timedOut = true;
                KillTree(p);
                try { await p.WaitForExitAsync(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(false); }
                catch (TimeoutException) { }
            }
        }
        // Children that inherited the pipes can hold them open; don't wait forever for the end of the output.
        await Task.WhenAny(Task.WhenAll(outTask, errTask), Task.Delay(TimeSpan.FromSeconds(10), CancellationToken.None)).ConfigureAwait(false);
        int exit;
        try { exit = p.HasExited ? p.ExitCode : WingetInstallResult.NotStarted; }
        catch (InvalidOperationException) { exit = WingetInstallResult.NotStarted; }
        bool cancelled;
        lock (gate) cancelled = killedForCancel;
        return WingetInstallParser.Classify(exit, cancelled, timedOut);
    }

    internal static readonly TimeSpan InstallTimeout = TimeSpan.FromMinutes(30);

    /// <summary>The fixed argument list of an install (the id is validated; nothing else comes from outside).</summary>
    public static IReadOnlyList<string> InstallArguments(string id) =>
        ["install", "--id", id, "--exact", "--source", "winget", "--silent", "--accept-package-agreements", .. CommonArgs];

    private static void KillTree(Process p)
    {
        try { if (!p.HasExited) p.Kill(entireProcessTree: true); }
        catch (InvalidOperationException) { }
        catch (Win32Exception) { }
        catch (NotSupportedException) { }
    }

    // ---------- parsing ----------

    /// <summary>Parses every table in winget's output (the main list and the "require explicit targeting" list).</summary>
    internal static List<WingetPackage> ParseTable(string output)
    {
        var result = new List<WingetPackage>();
        var lines = CleanLines(output);
        var inTable = false;
        foreach (var line in lines)
        {
            if (IsSeparator(line)) { inTable = true; continue; }
            // Headers, footers ("3 upgrades available.") and notes never end in a source name, so they fall out here.
            if (inTable && TryParseRow(line) is { } pkg) result.Add(pkg);
        }
        return result.DistinctBy(p => p.Id, StringComparer.OrdinalIgnoreCase).ToList();
    }

    internal static WingetPackage? TryParseRow(string line)
    {
        var t = line.Split(' ', StringSplitOptions.RemoveEmptyEntries).ToList();
        if (t.Count < 5) return null;
        var source = t[^1];
        if (!KnownSources.Contains(source)) return null;
        var available = t[^2];
        var idx = t.Count - 3;
        var version = t[idx];
        if (idx - 1 >= 0 && t[idx - 1] is "<" or ">") { version = t[idx - 1] + " " + version; idx--; }
        var idIndex = idx - 1;
        if (idIndex < 1) return null; // need at least one name token
        var id = t[idIndex];
        if (!PackageIdRegex().IsMatch(id)) return null;
        var name = string.Join(' ', t.Take(idIndex)).TrimEnd('…').Trim();
        return new WingetPackage(id, name, version, available, source);
    }

    private static List<string> CleanLines(string output)
    {
        var list = new List<string>();
        foreach (var raw in output.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n'))
        {
            var line = raw;
            var cr = line.LastIndexOf('\r');
            if (cr >= 0) line = line[(cr + 1)..];          // progress spinners redraw with \r
            line = AnsiRegex().Replace(line, "");
            list.Add(line.TrimEnd());
        }
        return list;
    }

    private static bool IsSeparator(string line)
    {
        var s = line.Trim();
        return s.Length >= 10 && s.All(c => c == '-' || c == '─');
    }

    // ---------- locating winget ----------

    internal static string? Locate()
    {
        var alias = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Microsoft", "WindowsApps", "winget.exe");
        if (File.Exists(alias)) return alias;
        foreach (var dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            try
            {
                if (!Path.IsPathFullyQualified(dir)) continue; // never pick up winget.exe from a relative PATH entry
                var candidate = Path.Combine(dir, "winget.exe");
                if (File.Exists(candidate)) return candidate;
            }
            catch (ArgumentException) { }
        }
        return null;
    }

    private static bool Detect(IProcessRunner runner)
    {
        var exe = Locate();
        if (exe is null) return false;
        try
        {
            var r = Sync.Run(() => runner.RunAsync(exe, ["--version"], TimeSpan.FromSeconds(20), CancellationToken.None));
            return r.ExitCode == 0 && r.StdOut.TrimStart().StartsWith('v');
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException) { return false; }
    }

    // winget ids: Publisher.Package(.Sub), or a 12-char Store product id. No spaces, no quotes.
    [GeneratedRegex(@"^[A-Za-z0-9][A-Za-z0-9.\-_+]{0,127}$")]
    internal static partial Regex PackageIdRegex();

    [GeneratedRegex(@"\x1B\[[0-9;?]*[A-Za-z]")]
    private static partial Regex AnsiRegex();
}

// ---------- install with live status (platform-neutral, so the parser is testable anywhere) ----------

public enum WingetInstallStage { Downloading, Installing }

/// <summary>A change in an install's stage. DownloadPercent: what winget's progress bar shows, null when it shows no
/// size (or no bar at all).</summary>
public sealed record WingetInstallUpdate(WingetInstallStage Stage, int? DownloadPercent);

public enum WingetInstallResultKind { Installed, AlreadyInstalled, Failed, Cancelled }

/// <summary>How an install ended. ExitCode is winget's (an HRESULT such as 0x8A150061), or
/// <see cref="NotStarted"/> when winget couldn't be started.</summary>
public sealed record WingetInstallResult(WingetInstallResultKind Kind, int ExitCode, bool RestartNeeded = false, bool TimedOut = false)
{
    public const int NotStarted = -1;
}

/// <summary>winget install with live status. <see cref="WinWinget"/> implements it next to <see cref="IWinget"/>.</summary>
public interface IWingetInstaller
{
    Task<WingetInstallResult> InstallPackageAsync(string id, IProgress<WingetInstallUpdate>? progress, CancellationToken ct);
}

/// <summary>winget's own result codes (AppInstallerErrors.h in microsoft/winget-cli) that the installer page tells apart.</summary>
public static class WingetCodes
{
    public const int InternalError = unchecked((int)0x8A150001);
    public const int CtrlSignal = unchecked((int)0x8A150005);
    public const int ShellExecInstallFailed = unchecked((int)0x8A150006);
    public const int DownloadFailed = unchecked((int)0x8A150008);
    public const int SourcesInvalid = unchecked((int)0x8A15000B);
    public const int NoApplicableInstaller = unchecked((int)0x8A150010);
    public const int InstallerHashMismatch = unchecked((int)0x8A150011);
    public const int NoApplicationsFound = unchecked((int)0x8A150014);
    public const int NoSourcesDefined = unchecked((int)0x8A150015);
    public const int UpdateNotApplicable = unchecked((int)0x8A15002B);
    public const int BlockedByPolicy = unchecked((int)0x8A15003A);
    public const int SourceOpenFailed = unchecked((int)0x8A150045);
    public const int MsiInstallFailed = unchecked((int)0x8A150049);
    public const int PackageAlreadyInstalled = unchecked((int)0x8A150061);
    public const int InstallPackageInUse = unchecked((int)0x8A150101);
    public const int InstallInProgress = unchecked((int)0x8A150102);
    public const int InstallFileInUse = unchecked((int)0x8A150103);
    public const int InstallMissingDependency = unchecked((int)0x8A150104);
    public const int InstallDiskFull = unchecked((int)0x8A150105);
    public const int InstallInsufficientMemory = unchecked((int)0x8A150106);
    public const int InstallNoNetwork = unchecked((int)0x8A150107);
    public const int InstallRebootRequiredToFinish = unchecked((int)0x8A150109);
    public const int InstallRebootRequiredForInstall = unchecked((int)0x8A15010A);
    public const int InstallRebootInitiated = unchecked((int)0x8A15010B);
    public const int InstallCancelledByUser = unchecked((int)0x8A15010C);
    public const int InstallAlreadyInstalled = unchecked((int)0x8A15010D);
    public const int InstallDowngrade = unchecked((int)0x8A15010E);
    public const int InstallBlockedByPolicy = unchecked((int)0x8A15010F);
    public const int InstallPackageInUseByApplication = unchecked((int)0x8A150111);
    public const int InstallSystemNotSupported = unchecked((int)0x8A150113);
    /// <summary>ERROR_CANCELLED as an HRESULT: the UAC prompt was declined.</summary>
    public const int UacDeclined = unchecked((int)0x800704C7);
    /// <summary>ERROR_CANCELLED as a plain exit code.</summary>
    public const int UacDeclinedWin32 = 1223;
}

/// <summary>
/// Reads winget's install output one line (or \r-redrawn progress segment) at a time and reports stage changes.
/// winget's text is localised, so the stages are read from what isn't: its progress bar ("██▒▒  12.0 MB / 60.2 MB" or
/// "45%"), the download URL line, and the first ordinary line after a download (the hash check, then "Starting
/// package install"). The result comes from the exit code alone (<see cref="Classify"/>).
/// </summary>
public sealed partial class WingetInstallParser
{
    private WingetInstallStage? _stage;
    private int? _lastPercent;
    private bool _sawDownload;

    public WingetInstallStage? Stage => _stage;

    /// <summary>One segment of output; returns an update when the stage or the download percentage changed.</summary>
    public WingetInstallUpdate? Feed(string segment)
    {
        var s = AnsiRegex().Replace(segment, "").Trim();
        if (s.Length == 0 || s.All(c => c is '-' or '\\' or '|' or '/' or ' ')) return null; // blank or spinner
        if (TryReadProgress(s, out var percent))
        {
            if (_stage == WingetInstallStage.Installing) return null; // an installer's own progress (MSIX), not a download
            return Downloading(percent);
        }
        if (s.Contains("http://", StringComparison.OrdinalIgnoreCase) || s.Contains("https://", StringComparison.OrdinalIgnoreCase))
            return _stage == WingetInstallStage.Downloading ? null : Downloading(null);
        if (_stage != WingetInstallStage.Installing && (_sawDownload || s.StartsWith("Starting package install", StringComparison.OrdinalIgnoreCase)))
        {
            _stage = WingetInstallStage.Installing;
            _lastPercent = null;
            return new WingetInstallUpdate(WingetInstallStage.Installing, null);
        }
        return null;
    }

    private WingetInstallUpdate? Downloading(int? percent)
    {
        bool changed = _stage != WingetInstallStage.Downloading || (percent is not null && percent != _lastPercent);
        _stage = WingetInstallStage.Downloading;
        _sawDownload = true;
        if (percent is not null) _lastPercent = percent;
        return changed ? new WingetInstallUpdate(WingetInstallStage.Downloading, _lastPercent) : null;
    }

    /// <summary>A progress segment: "x MB / y MB" (percent = x / y), "n%", or a size alone (percent unknown).</summary>
    public static bool TryReadProgress(string s, out int? percent)
    {
        percent = null;
        var m = BytesOfRegex().Match(s);
        if (m.Success)
        {
            double cur = Bytes(m.Groups[1].Value, m.Groups[2].Value), max = Bytes(m.Groups[3].Value, m.Groups[4].Value);
            if (max > 0) percent = (int)Math.Clamp(Math.Floor(cur / max * 100), 0, 100);
            return true;
        }
        m = PercentRegex().Match(s);
        if (m.Success && (s.Contains('\u2588') || s.Contains('\u2592') || s.Length == m.Length))
        {
            percent = Math.Clamp(int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture), 0, 100);
            return true;
        }
        return BytesAloneRegex().IsMatch(s);
    }

    private static double Bytes(string number, string unit)
    {
        var v = double.Parse(number.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture);
        int power = unit.ToUpperInvariant() switch { "KB" => 10, "MB" => 20, "GB" => 30, "TB" => 40, _ => 0 };
        return v * Math.Pow(2, power);
    }

    /// <summary>The result of an install from winget's exit code (language-independent).</summary>
    public static WingetInstallResult Classify(int exitCode, bool cancelled, bool timedOut)
    {
        if (cancelled) return new WingetInstallResult(WingetInstallResultKind.Cancelled, exitCode);
        if (timedOut) return new WingetInstallResult(WingetInstallResultKind.Failed, exitCode, TimedOut: true);
        return exitCode switch
        {
            0 => new WingetInstallResult(WingetInstallResultKind.Installed, 0),
            WingetCodes.InstallRebootRequiredToFinish or WingetCodes.InstallRebootInitiated =>
                new WingetInstallResult(WingetInstallResultKind.Installed, exitCode, RestartNeeded: true),
            WingetCodes.UpdateNotApplicable or WingetCodes.PackageAlreadyInstalled or WingetCodes.InstallAlreadyInstalled or WingetCodes.InstallDowngrade =>
                new WingetInstallResult(WingetInstallResultKind.AlreadyInstalled, exitCode),
            _ => new WingetInstallResult(WingetInstallResultKind.Failed, exitCode),
        };
    }

    [GeneratedRegex(@"(\d+(?:[.,]\d+)?)\s*(TB|GB|MB|KB|B)\s*/\s*(\d+(?:[.,]\d+)?)\s*(TB|GB|MB|KB|B)\b", RegexOptions.IgnoreCase)]
    private static partial Regex BytesOfRegex();

    [GeneratedRegex(@"(\d{1,3})\s*%\s*$")]
    private static partial Regex PercentRegex();

    [GeneratedRegex(@"^[\u2588\u2592\s]*\d+(?:[.,]\d+)?\s*(TB|GB|MB|KB|B)$", RegexOptions.IgnoreCase)]
    private static partial Regex BytesAloneRegex();

    [GeneratedRegex(@"\x1B\[[0-9;?]*[A-Za-z]")]
    private static partial Regex AnsiRegex();
}
