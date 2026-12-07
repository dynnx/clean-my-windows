using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.Principal;
using Microsoft.Win32;
using Spruce.Core.Abstractions;

namespace Spruce.Windows;

/// <summary>
/// Windows version from HKLM\SOFTWARE\Microsoft\Windows NT\CurrentVersion (CurrentBuildNumber + UBR, EditionID,
/// InstallationType). Laptop = portable chassis type in Win32_SystemEnclosure, or a system battery present.
/// Elevation = the process token is in the Administrators role (true only when running elevated).
/// </summary>
[SupportedOSPlatform("windows10.0.19041.0")]
public sealed class WinSystemInfo : ISystemInfo
{
    // SMBIOS chassis types that are portable: Portable 8, Laptop 9, Notebook 10, Hand Held 11, Docking Station 12,
    // Sub Notebook 14, Tablet 30, Convertible 31, Detachable 32 (DMTF SMBIOS 3.x, System Enclosure type field).
    private static readonly HashSet<int> PortableChassis = [8, 9, 10, 11, 12, 14, 30, 31, 32];

    private readonly Lazy<OsInfo> _os = new(ReadOs);
    private readonly Lazy<bool> _elevated = new(ReadElevated);

    public OsInfo Os => _os.Value;
    public bool IsElevated => _elevated.Value;

    private static OsInfo ReadOs()
    {
        using var hklm = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
        using var cv = hklm.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion", writable: false);
        var build = int.TryParse(cv?.GetValue("CurrentBuildNumber") as string, out var b) ? b : Environment.OSVersion.Version.Build;
        var ubr = cv?.GetValue("UBR") is int u ? u : 0;
        var edition = cv?.GetValue("EditionID") as string ?? "Unknown";
        var installType = cv?.GetValue("InstallationType") as string ?? "";
        var isServer = installType.Contains("Server", StringComparison.OrdinalIgnoreCase);
        // OSArchitecture reports the native machine, also for an x64 process emulated on ARM64.
        var isArm64 = RuntimeInformation.OSArchitecture == Architecture.Arm64;
        return new OsInfo(build, ubr, edition, isServer, IsLaptop(), isArm64);
    }

    private static bool IsLaptop()
    {
        var enclosures = Wmi.Query(@"\\.\root\cimv2", "SELECT ChassisTypes FROM Win32_SystemEnclosure");
        try
        {
            foreach (var e in enclosures)
            {
                if (Wmi.Prop(e, "ChassisTypes") is ushort[] types && types.Any(t => PortableChassis.Contains(t)))
                    return true;
            }
        }
        finally { Wmi.DisposeAll(enclosures); }

        // Fallback: a system battery (BatteryFlag 128 = no battery, 255 = unknown).
        return Native.GetSystemPowerStatus(out var ps) && ps.BatteryFlag != 128 && ps.BatteryFlag != 255;
    }

    private static bool ReadElevated()
    {
        using var id = WindowsIdentity.GetCurrent();
        return new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator);
    }
}
