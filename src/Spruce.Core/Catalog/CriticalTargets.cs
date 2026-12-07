using System.Text.RegularExpressions;
using Spruce.Core.Abstractions;

namespace Spruce.Core.Catalog;

/// <summary>
/// What no catalogue entry may ever change, checked in code and not only in tests: catalogue updates can ship apart
/// from the app (PLAN.md §3), and one bad entry run as SYSTEM could leave a PC that doesn't boot, has no network or no
/// updates. The helper drops any tweak that hits these when it loads the catalogue, and Spruce.Windows refuses them again
/// at the moment of the change (services, tasks, registry), whatever asked for it.
/// </summary>
public static partial class CriticalTargets
{
    /// <summary>Services Windows can't boot, sign in, reach the network, stay protected or update without. Never set to
    /// anything but automatic, never stopped.</summary>
    public static readonly IReadOnlySet<string> Services = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "RpcSs", "RpcEptMapper", "DcomLaunch", "BrokerInfrastructure", "LSM", "SamSs", "EventLog", "PlugPlay", "Power",
        "ProfSvc", "Schedule", "Winmgmt", "CryptSvc", "BFE", "mpssvc", "WinDefend", "WdNisSvc", "SecurityHealthService",
        "wscsvc", "wuauserv", "WaaSMedicSvc", "UsoSvc", "TrustedInstaller", "Dhcp", "Dnscache", "nsi", "NlaSvc", "netprofm",
        "gpsvc", "CoreMessagingRegistrar", "SystemEventsBroker", "UserManager", "msiserver",
        "LanmanWorkstation", "BITS",
    };

    /// <summary>Scheduled-task folders that keep Windows updated and protected: never disabled.</summary>
    public static readonly IReadOnlyList<string> TaskFolders =
    [
        @"\Microsoft\Windows\WindowsUpdate\", @"\Microsoft\Windows\UpdateOrchestrator\", @"\Microsoft\Windows\WaaSMedic\",
        @"\Microsoft\Windows\Windows Defender\",
    ];

    public const string Refused = "Clean My Windows never changes this part of Windows (it is needed to start, sign in, stay online, stay protected or update).";

    public static string? ServiceRefusal(string name, ServiceStartup? startup, bool stop) =>
        Services.Contains(name.Trim()) && (stop || startup is not (null or ServiceStartup.Automatic or ServiceStartup.AutomaticDelayed))
            ? Refused : null;

    public static string? TaskRefusal(string path, bool enabled) =>
        !enabled && TaskFolders.Any(f => Normalize(path).StartsWith(f, StringComparison.OrdinalIgnoreCase)) ? Refused : null;

    /// <summary>Deleting a key: never a broad one under HKLM SYSTEM or SOFTWARE\Microsoft (at least five levels:
    /// SYSTEM\CurrentControlSet\Services\X\Parameters, SOFTWARE\Microsoft\Windows\CurrentVersion\X), and never anything
    /// of a critical service.</summary>
    public static string? KeyDeleteRefusal(RegHive hive, string path)
    {
        if (hive != RegHive.HKLM) return null;
        var segs = Segments(path);
        if (segs.Length == 0) return Refused;
        var underSystem = segs[0].Equals("SYSTEM", StringComparison.OrdinalIgnoreCase);
        var underMicrosoft = segs.Length >= 2 && segs[0].Equals("SOFTWARE", StringComparison.OrdinalIgnoreCase)
                             && (segs[1].Equals("Microsoft", StringComparison.OrdinalIgnoreCase)
                                 || segs[1].Equals("WOW6432Node", StringComparison.OrdinalIgnoreCase));
        if ((underSystem || underMicrosoft) && segs.Length < 5) return Refused;
        return CriticalServiceKey(segs) ? Refused : null;
    }

    /// <summary>Writing or deleting a value: nothing under a critical service's own key (its Start value is its startup type).</summary>
    public static string? ValueRefusal(RegHive hive, string path) =>
        hive == RegHive.HKLM && CriticalServiceKey(Segments(path)) ? Refused : null;

    /// <summary>The first step of <paramref name="t"/> that hits a critical target, as a reason; null when none does.</summary>
    public static string? Refusal(TweakDefinition t)
    {
        foreach (var step in t.Steps)
        {
            var why = step switch
            {
                ServiceStep s => ServiceRefusal(s.Name, s.Startup, s.StopNow),
                ScheduledTaskStep k => TaskRefusal(k.Path, k.Enabled),
                RegistryStep r => ValueRefusal(r.Hive, r.Path),
                // Present = false deletes the key when the tweak is on; true deletes it when it is turned off.
                RegistryKeyStep k => KeyDeleteRefusal(k.Hive, k.Path),
                _ => null,
            };
            if (why is not null) return $"{t.Id}: {why}";
        }
        return null;
    }

    private static bool CriticalServiceKey(string[] segs) =>
        segs.Length >= 4 && segs[0].Equals("SYSTEM", StringComparison.OrdinalIgnoreCase) && ControlSet().IsMatch(segs[1])
        && segs[2].Equals("Services", StringComparison.OrdinalIgnoreCase) && Services.Contains(segs[3]);

    private static string Normalize(string path) => path.Replace('/', '\\').Trim();

    private static string[] Segments(string path) => Normalize(path).Split('\\', StringSplitOptions.RemoveEmptyEntries);

    [GeneratedRegex(@"^(CurrentControlSet|ControlSet\d{3})$", RegexOptions.IgnoreCase)]
    private static partial Regex ControlSet();
}
