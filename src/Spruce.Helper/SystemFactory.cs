using Spruce.Core.Abstractions;
using Spruce.Core.IO;
using Spruce.Windows;

namespace Spruce.Helper;

/// <summary>What the helper uses from the machine. Machine is nullable so tests can leave "Free up RAM" unsupported.</summary>
internal sealed record HelperSystem(
    SystemAccess Access,
    IDefender Defender,
    IRecycleBin RecycleBin,
    IRunningApps RunningApps,
    IMachineState? Machine,
    IReparsePointProbe ReparseProbe);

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
        var access = raw with { Processes = new System32OnlyRunner(raw.Processes), Appx = new NotInServiceAppx() };
        return new HelperSystem(
            access,
            Defender: new WinDefender(raw.Processes),
            RecycleBin: new WinRecycleBin(),
            RunningApps: new WinRunningApps(),
            Machine: new WinMachineState(),
            ReparseProbe: PhysicalReparsePointProbe.Instance);
    }
}
