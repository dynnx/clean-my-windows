using System.Globalization;
using System.Management;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text.RegularExpressions;
using Microsoft.Win32;
using Spruce.Core.Abstractions;
using Spruce.Core.Tools;

namespace Spruce.Windows;

/// <summary>
/// DNS servers per adapter. Reading works for any account: System.Net.NetworkInformation for the adapters and the servers
/// in use, the TCP/IP parameters in HKLM (readable by everyone) for whether they are set by hand (NameServer holds them)
/// or come from DHCP, and WMI's Win32_NetworkAdapter.PhysicalAdapter to leave out virtual switches and VPN adapters (except
/// a Hyper-V external switch's vEthernet adapter, which carries the PC's traffic; adapters with no IPv4 bound are left out).
/// Writing runs netsh from System32 with fixed verbs and the adapter's interface index (<see cref="DnsCommands"/>), so it
/// needs the helper (an administrator).
/// </summary>
[SupportedOSPlatform("windows10.0.19041.0")]
public sealed class WinDnsSettings(IProcessRunner runner) : IDnsSettings
{
    private const string V4Interfaces = @"SYSTEM\CurrentControlSet\Services\Tcpip\Parameters\Interfaces\";
    private const string V6Interfaces = @"SYSTEM\CurrentControlSet\Services\Tcpip6\Parameters\Interfaces\";
    private static readonly TimeSpan Timeout = TimeSpan.FromMinutes(1);

    public IReadOnlyList<DnsConfig> ActiveAdapters()
    {
        var physical = PhysicalAdapterIds();
        var list = new List<DnsConfig>();
        foreach (var nic in Interfaces())
        {
            if (nic.OperationalStatus != OperationalStatus.Up) continue;
            if (nic.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel or NetworkInterfaceType.Unknown) continue;
            // WMI unreadable: fall back to the adapter types that are physical on a normal PC. A Hyper-V host's external
            // switch moves the PC's traffic onto a virtual adapter (vEthernet), which is kept when it has a gateway.
            var isPhysical = physical is not null ? physical.Contains(nic.Id) : nic.NetworkInterfaceType is NetworkInterfaceType.Ethernet or NetworkInterfaceType.Wireless80211 or NetworkInterfaceType.GigabitEthernet or NetworkInterfaceType.FastEthernetT;
            if (!isPhysical && !IsExternalSwitch(nic)) continue;
            // An adapter with no IPv4 bound (the physical NIC under an external switch) has no DNS of its own to set.
            if (V4Index(nic) is null) continue;
            if (Describe(nic) is { } c) list.Add(c);
        }
        return list.OrderBy(c => c.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    public DnsConfig? Read(string adapterId)
    {
        var nic = Interfaces().FirstOrDefault(n => string.Equals(n.Id, adapterId, StringComparison.OrdinalIgnoreCase));
        return nic is null ? null : Describe(nic);
    }

    public async Task SetAsync(DnsConfig target, CancellationToken ct)
    {
        var nic = Interfaces().FirstOrDefault(n => string.Equals(n.Id, target.AdapterId, StringComparison.OrdinalIgnoreCase))
            ?? throw new InvalidOperationException($"The network adapter \"{target.Name}\" is no longer on this PC.");
        IPInterfaceProperties props;
        try { props = nic.GetIPProperties(); }
        catch (NetworkInformationException e) { throw new InvalidOperationException($"Windows couldn't read the settings of \"{target.Name}\": {e.Message}", e); }
        var v4 = V4Index(props) ?? throw new InvalidOperationException($"\"{target.Name}\" has no IPv4 settings.");
        foreach (var args in DnsCommands.Build(v4, ipv6: false, target.V4Automatic, target.V4Servers))
            await RunAsync(args, ct).ConfigureAwait(false);
        if (target.HasV6 && V6Index(props) is { } v6)
            foreach (var args in DnsCommands.Build(v6, ipv6: true, target.V6Automatic, target.V6Servers))
                await RunAsync(args, ct).ConfigureAwait(false);
    }

    public async Task FlushCacheAsync(CancellationToken ct)
    {
        // A failed flush only delays the change until the cache entries expire: not an error.
        try { await runner.RunAsync(WinPaths.System32("ipconfig.exe"), ["/flushdns"], Timeout, ct).ConfigureAwait(false); }
        catch (InvalidOperationException) { }
    }

    private async Task RunAsync(IReadOnlyList<string> args, CancellationToken ct)
    {
        var r = await runner.RunAsync(WinPaths.System32("netsh.exe"), args, Timeout, ct).ConfigureAwait(false);
        if (r.ExitCode != 0 || r.TimedOut)
        {
            var why = (string.IsNullOrWhiteSpace(r.StdOut) ? r.StdErr : r.StdOut).Trim();
            throw new InvalidOperationException($"Windows didn't accept the DNS change (netsh exit code {r.ExitCode}){(why.Length > 0 ? ": " + why : ".")}");
        }
    }

    private static NetworkInterface[] Interfaces()
    {
        try { return NetworkInterface.GetAllNetworkInterfaces(); }
        catch (NetworkInformationException) { return []; }
    }

    /// <summary>The IPv4 interface index, or null when IPv4 isn't bound to the adapter (GetIPv4Properties throws then).</summary>
    private static int? V4Index(IPInterfaceProperties props)
    {
        try { return props.GetIPv4Properties()?.Index; }
        catch (NetworkInformationException) { return null; }
    }

    private static int? V4Index(NetworkInterface nic)
    {
        try { return V4Index(nic.GetIPProperties()); }
        catch (NetworkInformationException) { return null; }
    }

    /// <summary>A Hyper-V virtual adapter that carries the PC's own traffic (an external switch): it has a default gateway.
    /// The Default Switch and internal switches have none, so they stay out.</summary>
    private static bool IsExternalSwitch(NetworkInterface nic)
    {
        if (!nic.Description.StartsWith("Hyper-V Virtual Ethernet Adapter", StringComparison.OrdinalIgnoreCase)) return false;
        try
        {
            return nic.GetIPProperties().GatewayAddresses.Any(g =>
                !g.Address.Equals(System.Net.IPAddress.Any) && !g.Address.Equals(System.Net.IPAddress.IPv6Any));
        }
        catch (NetworkInformationException) { return false; }
    }

    private static int? V6Index(IPInterfaceProperties props)
    {
        try { return props.GetIPv6Properties()?.Index; }
        catch (NetworkInformationException) { return null; } // IPv6 unbound on this adapter
    }

    private static DnsConfig? Describe(NetworkInterface nic)
    {
        IPInterfaceProperties props;
        try { props = nic.GetIPProperties(); }
        catch (NetworkInformationException) { return null; }
        var inUse = props.DnsAddresses.Select(a => a.ToString()).ToList();
        var v4Use = inUse.Where(a => !a.Contains(':')).ToList();
        var v6Use = inUse.Where(a => a.Contains(':') && !a.StartsWith("fec0:", StringComparison.OrdinalIgnoreCase)).Select(a => a.Split('%')[0]).ToList();
        var v4Static = NameServers(V4Interfaces + nic.Id);
        var hasV6 = V6Index(props) is not null;
        var v6Static = hasV6 ? NameServers(V6Interfaces + nic.Id) : [];
        return new DnsConfig(nic.Id, nic.Name,
            V4Automatic: v4Static.Count == 0, V4Servers: v4Static.Count > 0 ? v4Static : v4Use,
            V6Automatic: v6Static.Count == 0, V6Servers: v6Static.Count > 0 ? v6Static : v6Use, HasV6: hasV6);
    }

    /// <summary>Servers set by hand on the interface (NameServer, comma or space separated); empty = from DHCP.</summary>
    private static IReadOnlyList<string> NameServers(string key)
    {
        try
        {
            using var k = Registry.LocalMachine.OpenSubKey(key);
            return k?.GetValue("NameServer") is string s
                ? s.Split([',', ' '], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Where(HostsFile.IsValidAddress).ToList()
                : [];
        }
        catch (Exception e) when (e is System.Security.SecurityException or UnauthorizedAccessException or IOException) { return []; }
    }

    /// <summary>Interface GUIDs of physical adapters ({...}), or null when WMI can't be read.</summary>
    private static HashSet<string>? PhysicalAdapterIds()
    {
        var rows = Wmi.Query(@"\\.\root\cimv2", "SELECT GUID FROM Win32_NetworkAdapter WHERE PhysicalAdapter = TRUE");
        if (rows.Count == 0) return null;
        try
        {
            return rows.Select(r => Wmi.Prop(r, "GUID") as string).OfType<string>().ToHashSet(StringComparer.OrdinalIgnoreCase);
        }
        finally { Wmi.DisposeAll(rows); }
    }
}

/// <summary>Volume Shadow Copies through WMI (Win32_ShadowCopy). Listing and deleting need an administrator (the helper).</summary>
[SupportedOSPlatform("windows10.0.19041.0")]
public sealed partial class WinShadowCopies : IShadowCopies
{
    private const string Scope = @"\\.\root\cimv2";

    public IReadOnlyList<ShadowCopy> List()
    {
        var drives = VolumeLetters();
        var rows = Wmi.Query(Scope, "SELECT ID, VolumeName, InstallDate FROM Win32_ShadowCopy");
        try
        {
            var list = new List<ShadowCopy>();
            foreach (var r in rows)
            {
                if (Wmi.Prop(r, "ID") is not string id || !GuidId().IsMatch(id)) continue;
                var volume = Wmi.Prop(r, "VolumeName") as string ?? "";
                var created = Wmi.CimDate(Wmi.Prop(r, "InstallDate")) ?? DateTimeOffset.MinValue;
                list.Add(new ShadowCopy(id, volume, drives.GetValueOrDefault(volume), created));
            }
            return list.OrderBy(s => s.Drive ?? s.VolumeId, StringComparer.OrdinalIgnoreCase).ThenByDescending(s => s.CreatedUtc).ToList();
        }
        finally { Wmi.DisposeAll(rows); }
    }

    public bool Delete(string id)
    {
        if (!GuidId().IsMatch(id)) return false;
        var rows = Wmi.Query(Scope, $"SELECT * FROM Win32_ShadowCopy WHERE ID = '{id}'");
        try
        {
            if (rows.Count != 1) return false;
            rows[0].Delete();
            return true;
        }
        catch (ManagementException) { return false; }
        catch (COMException) { return false; }
        catch (UnauthorizedAccessException) { return false; }
        finally { Wmi.DisposeAll(rows); }
    }

    /// <summary>\\?\Volume{guid}\ → "C:".</summary>
    private static Dictionary<string, string> VolumeLetters()
    {
        var rows = Wmi.Query(Scope, "SELECT DeviceID, DriveLetter FROM Win32_Volume");
        try
        {
            var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var r in rows)
                if (Wmi.Prop(r, "DeviceID") is string dev && Wmi.Prop(r, "DriveLetter") is string letter && letter.Length > 0)
                    map[dev] = letter;
            return map;
        }
        finally { Wmi.DisposeAll(rows); }
    }

    [GeneratedRegex(@"^\{[0-9A-Fa-f]{8}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{12}\}$", RegexOptions.CultureInvariant)]
    private static partial Regex GuidId();
}

/// <summary>One logical processor as the "Processor Information" counters report it.</summary>
public sealed record CoreSample(int Index, bool? Parked, double LoadPercent);

/// <summary>Per-core parking state and load, from WMI's formatted "Processor Information" counters
/// (Win32_PerfFormattedData_Counters_ProcessorInformation: ParkingStatus, PercentProcessorTime), which a standard user
/// may read. Null when the counters can't be read (disabled performance counters, WMI repository broken).</summary>
[SupportedOSPlatform("windows10.0.19041.0")]
public static class WinCoreParking
{
    public static IReadOnlyList<CoreSample>? Sample()
    {
        var rows = Wmi.Query(@"\\.\root\cimv2", "SELECT Name, ParkingStatus, PercentProcessorTime FROM Win32_PerfFormattedData_Counters_ProcessorInformation");
        if (rows.Count == 0) return null;
        try
        {
            var cores = new List<(int Group, int Number, bool? Parked, double Load)>();
            foreach (var r in rows)
            {
                // "0,3" = group 0, processor 3. "_Total" and "0,_Total" are sums.
                if (Wmi.Prop(r, "Name") is not string name || name.Contains("_Total", StringComparison.Ordinal)) continue;
                var parts = name.Split(',');
                if (parts.Length != 2 || !int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out var g)
                    || !int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var n)) continue;
                bool? parked = Wmi.Prop(r, "ParkingStatus") is { } ps ? Convert.ToUInt64(ps, CultureInfo.InvariantCulture) != 0 : null;
                var load = Wmi.Prop(r, "PercentProcessorTime") is { } pt ? Math.Clamp(Convert.ToDouble(pt, CultureInfo.InvariantCulture), 0, 100) : 0;
                cores.Add((g, n, parked, load));
            }
            return cores.OrderBy(c => c.Group).ThenBy(c => c.Number).Select((c, i) => new CoreSample(i, c.Parked, c.Load)).ToList();
        }
        finally { Wmi.DisposeAll(rows); }
    }
}

/// <summary>The system timer's resolution, in milliseconds, from ntdll's NtQueryTimerResolution (100 ns units).</summary>
public sealed record TimerResolution(double CurrentMs, double FinestMs, double CoarsestMs);

[SupportedOSPlatform("windows10.0.19041.0")]
public static partial class WinTimer
{
    public static TimerResolution? Query()
    {
        // Minimum = the coarsest (largest) period, Maximum = the finest (smallest), as ntdll names them.
        if (NtQueryTimerResolution(out var coarsest, out var finest, out var current) != 0) return null;
        return new TimerResolution(current / 10_000.0, finest / 10_000.0, coarsest / 10_000.0);
    }

    [LibraryImport("ntdll.dll")]
    private static partial int NtQueryTimerResolution(out uint minimumResolution, out uint maximumResolution, out uint currentResolution);
}
