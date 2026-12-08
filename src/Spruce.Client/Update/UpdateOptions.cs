using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json;
using Microsoft.Win32;

namespace Spruce.Client.Update;

/// <summary>Where updates come from and how they are checked. Defaults suit the installed app.</summary>
public sealed record UpdateOptions
{
    /// <summary>The release feed: GitHub's "latest release" API for the public repository that publishes the installers
    /// (docs/RELEASE.md §Auto-update). It answers 404 while a repository has no published release.</summary>
    public const string DefaultFeedUrl = "https://api.github.com/repos/dynnx/clean-my-windows/releases/latest";

    /// <summary>Public half of the release signing key (DER SubjectPublicKeyInfo, ECDSA P-256, base64). Its private half
    /// is the GitHub Actions secret UPDATE_SIGNING_KEY_PEM. Changing keys means shipping a build with the new public key
    /// signed by the old one first (docs/RELEASE.md §Keys).</summary>
    public const string ReleasePublicKey =
        "MFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAEoyaddQ5q0AF9ibo5oqElkr+4HJtGyDMYpqHuRqVYHzOI3OCr/giAg+gb5uu5EAFL/xWxkUiRP3CHWe/YwQYQ9g==";

    /// <summary>Admin override of the feed: HKLM\SOFTWARE\Policies\Spruce\Update, string value FeedUrl.</summary>
    public const string PolicyKey = @"SOFTWARE\Policies\Spruce\Update";

    /// <summary>Per-user override of the feed: %LocalAppData%\Clean My Windows\update.json, <c>{"feedUrl": "https://..."}</c>.</summary>
    public const string SettingsFileName = "update.json";

    /// <summary>Name of the sums file on every release.</summary>
    public const string ChecksumsAsset = "SHA256SUMS.txt";

    public Uri FeedUrl { get; init; } = new(DefaultFeedUrl);
    public byte[] PublicKey { get; init; } = Convert.FromBase64String(ReleasePublicKey);
    /// <summary>"x64" or "arm64": which installer this PC gets.</summary>
    public string Architecture { get; init; } = RuntimeInformation.OSArchitecture == System.Runtime.InteropServices.Architecture.Arm64 ? "arm64" : "x64";
    public string CurrentVersion { get; init; } = RunningVersion();
    /// <summary>Downloads go to &lt;this&gt;\&lt;version&gt;\ (per user, %LocalAppData%\Clean My Windows\updates by default).</summary>
    public string DownloadDirectory { get; init; } = Path.Combine(new ClientOptions().DataDirectory, "updates");
    public long MaxInstallerBytes { get; init; } = 1L << 30;
    /// <summary>The installer's own switch (installer/CleanMyWindows.iss, ShouldRelaunch): start the app once setup is
    /// done. The app closes itself as soon as setup starts, so Restart Manager has nothing to restart.</summary>
    public const string RelaunchSwitch = "/RELAUNCH";

    /// <summary>Arguments for the installer: progress only, no questions, the app is closed and started again.</summary>
    public string InstallerArguments { get; init; } = "/SP- /SILENT /NOCANCEL /NORESTART /CLOSEAPPLICATIONS /RESTARTAPPLICATIONS " + RelaunchSwitch;

    /// <summary>Installer asset name for a version and architecture (the release workflow uses the same pattern).</summary>
    public static string InstallerName(string version, string architecture) => $"CleanMyWindows-{version}-{architecture}-setup.exe";

    /// <summary>The app's own version, from the build (<c>-p:Version</c> from the release tag).</summary>
    public static string RunningVersion()
    {
        var asm = Assembly.GetEntryAssembly() ?? typeof(UpdateOptions).Assembly;
        var info = asm.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        return UpdateVersion.Normalize(info) ?? UpdateVersion.Normalize(asm.GetName().Version?.ToString(3)) ?? "0.0.0";
    }

    /// <summary>Defaults, with the feed taken from (first wins) the machine policy, the user's update.json, then
    /// <paramref name="fallbackFeed"/> (<see cref="ClientOptions.UpdateFeedUrl"/>). An override that isn't an https URL
    /// is ignored. The feed can't make the app run anything: every installer is checked against the embedded key.</summary>
    public static UpdateOptions Resolve(ClientOptions client)
    {
        var feed = FromPolicy() ?? FromSettingsFile(Path.Combine(client.DataDirectory, SettingsFileName)) ?? Https(client.UpdateFeedUrl)
            ?? new Uri(DefaultFeedUrl);
        return new UpdateOptions { FeedUrl = feed, DownloadDirectory = Path.Combine(client.DataDirectory, "updates") };
    }

    internal static Uri? Https(string? s) =>
        Uri.TryCreate(s?.Trim(), UriKind.Absolute, out var u) && u.Scheme == Uri.UriSchemeHttps ? u : null;

    private static Uri? FromPolicy()
    {
        if (!OperatingSystem.IsWindows()) return null;
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(PolicyKey, writable: false);
            return Https(key?.GetValue("FeedUrl") as string);
        }
        catch (Exception e) when (e is System.Security.SecurityException or UnauthorizedAccessException or IOException)
        {
            return null;
        }
    }

    internal static Uri? FromSettingsFile(string path)
    {
        try
        {
            if (!File.Exists(path)) return null;
            using var doc = JsonDocument.Parse(File.ReadAllText(path));
            return doc.RootElement.ValueKind == JsonValueKind.Object && doc.RootElement.TryGetProperty("feedUrl", out var v)
                && v.ValueKind == JsonValueKind.String ? Https(v.GetString()) : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }
}
