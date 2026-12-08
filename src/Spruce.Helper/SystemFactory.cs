using Spruce.Core.Abstractions;
using Spruce.Core.IO;
using Spruce.Core.SpaceLens;
using Spruce.Windows;

namespace Spruce.Helper;

/// <summary>What the helper uses from the machine. Machine is nullable so tests can leave "Free up RAM" unsupported.
/// VolumeLens: Space Lens' file-table reader for a whole drive (lensVolume), given a progress sink; null = unsupported.</summary>
internal sealed record HelperSystem(
    SystemAccess Access,
    IDefender Defender,
    IRecycleBin RecycleBin,
    IRunningApps RunningApps,
    IMachineState? Machine,
    IReparsePointProbe ReparseProbe,
    Func<IProgress<double>?, ISpaceLensSource>? VolumeLens = null,
    IShadowCopies? ShadowCopies = null);

/// <summary>
/// The only place the helper names Spruce.Windows types. Built once per connection, for the connected user:
/// <paramref name="userSid"/> makes HKCU steps land in that user's hive (HKU\&lt;sid&gt;) instead of SYSTEM's.
/// </summary>
internal static class SystemFactory
{
    public static HelperSystem Create(string? userSid)
    {
        // Children get a clean PATH and a SYSTEM/Administrators-only TEMP (WinProcessRunner): dism, sfc, netsh, powercfg...
        // run as SYSTEM and would otherwise search the machine PATH, which often holds user-writable folders.
        var raw = WindowsSystem.CreateAccess(new WindowsSystemOptions { CurrentUserSid = userSid, PinnedChildTemp = HelperPaths.TempDir });
        // Catalog work runs only System32 programs and never touches Store apps (see HelperGuards). Defender keeps the
        // unrestricted runner: MpCmdRun lives under Program Files / ProgramData\Microsoft\Windows Defender (admin-only).
        // DNS (netsh) and power settings (powercfg) run through the same System32-only runner.
        var guarded = new System32OnlyRunner(raw.Processes);
        var access = raw with
        {
            Processes = guarded, Appx = new NotInServiceAppx(),
            Dns = new WinDnsSettings(guarded), Power = new Spruce.Core.Tools.PowercfgSettings(guarded),
        };
        return new HelperSystem(
            access,
            Defender: new WinDefender(raw.Processes),
            RecycleBin: new WinRecycleBin(),
            RunningApps: new WinRunningApps(),
            Machine: new WinMachineState(),
            ReparseProbe: PhysicalReparsePointProbe.Instance,
            VolumeLens: progress => new WinMftLensSource(progress),
            ShadowCopies: new WinShadowCopies());
    }
}
