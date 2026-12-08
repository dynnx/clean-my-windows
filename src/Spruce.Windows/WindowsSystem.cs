using System.Runtime.Versioning;
using Spruce.Core.Abstractions;

namespace Spruce.Windows;

/// <summary>Builds the real Windows implementations of every Spruce.Core abstraction.</summary>
[SupportedOSPlatform("windows10.0.19041.0")]
public static class WindowsSystem
{
    /// <summary>
    /// Everything, for a process running as the signed-in user (the UI / tray).
    /// </summary>
    public static SystemServices Create() => Create(new WindowsSystemOptions());

    /// <summary>
    /// Everything, with options. The elevated helper (LocalSystem) should pass the signed-in user's SID in
    /// <see cref="WindowsSystemOptions.CurrentUserSid"/> so HKCU tweaks land in that user's hive, not SYSTEM's.
    /// </summary>
    public static SystemServices Create(WindowsSystemOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        var core = CreateAccess(options);
        return new SystemServices(
            core,
            new WinRunningApps(),
            new WinRecycleBin(),
            new WinDefender(core.Processes),
            new WinStartupItems(core.Processes),
            new WinInstalledApps(core.Files),
            new WinWinget(core.Processes),
            new WinMachineState(),
            new WinImageDecoder());
    }

    /// <summary>Only the basic SystemAccess bundle (what the catalog executors need).</summary>
    public static SystemAccess CreateAccess(WindowsSystemOptions? options = null)
    {
        options ??= new WindowsSystemOptions();
        var runner = new WinProcessRunner(options.PinnedChildTemp);
        return new SystemAccess(
            new WinRegistry(options.CurrentUserSid),
            new WinServiceControl(),
            new WinScheduledTasks(runner),
            new WinAppxPackages(runner, options.ExtraStoreIds),
            runner,
            new WinFileSystem(),
            new WinRestorePoints(),
            new WinSystemInfo(),
            Dns: new WinDnsSettings(runner),
            Power: new Spruce.Core.Tools.PowercfgSettings(runner));
    }
}

public sealed record WindowsSystemOptions
{
    /// <summary>When set, HKCU maps to HKEY_USERS\&lt;sid&gt;. Use in the LocalSystem helper.</summary>
    public string? CurrentUserSid { get; init; }

    /// <summary>For the LocalSystem helper: a folder only SYSTEM and Administrators can write. Every program the helper
    /// starts then gets Windows' own folders as PATH and this folder as TEMP/TMP (see <see cref="WinProcessRunner"/>).</summary>
    public string? PinnedChildTemp { get; init; }

    /// <summary>Extra Appx package name → Store product id pairs for reinstall (e.g. from the catalog).</summary>
    public IReadOnlyDictionary<string, string>? ExtraStoreIds { get; init; }
}
