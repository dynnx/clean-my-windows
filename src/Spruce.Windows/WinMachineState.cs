using System.Diagnostics;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Microsoft.Win32;
using Spruce.Core.Abstractions;

namespace Spruce.Windows;

/// <summary>
/// Live machine numbers for the tray menu, without PerformanceCounter: CPU from GetSystemTimes deltas, memory from
/// GlobalMemoryStatusEx, network from NetworkInterface byte counters, battery from GetSystemPowerStatus.
/// Thread-safe; meant to be sampled about once a second.
/// </summary>
[SupportedOSPlatform("windows10.0.19041.0")]
public sealed class WinMachineState : IMachineState
{
    private readonly object _gate = new();
    private long _lastIdle, _lastKernel, _lastUser;
    private long _lastRx, _lastTx;
    private readonly Stopwatch _netClock = new();
    private bool _primed;
    private Dictionary<char, bool?>? _ssdByLetter;

    public IReadOnlyList<DriveInfoLite> Drives()
    {
        var systemRoot = Path.GetPathRoot(Environment.SystemDirectory) ?? @"C:\";
        var ssd = SsdMap();
        var list = new List<DriveInfoLite>();
        foreach (var d in DriveInfo.GetDrives())
        {
            try
            {
                if (d.DriveType != DriveType.Fixed || !d.IsReady) continue;
                var letter = char.ToUpperInvariant(d.Name[0]);
                var isSsd = ssd.TryGetValue(letter, out var known) ? known : WinSeekPenalty.IsSolidState(letter);
                list.Add(new DriveInfoLite(d.Name, string.IsNullOrWhiteSpace(d.VolumeLabel) ? null : d.VolumeLabel,
                    d.TotalSize, d.AvailableFreeSpace,
                    string.Equals(d.Name, systemRoot, StringComparison.OrdinalIgnoreCase),
                    isSsd == true, string.IsNullOrWhiteSpace(d.DriveFormat) ? null : d.DriveFormat, isSsd));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
        return list;
    }

    public MetricsSnapshot Sample()
    {
        lock (_gate)
        {
            double cpu = 0;
            if (Native.GetSystemTimes(out var idle, out var kernel, out var user))
            {
                if (_primed)
                {
                    var dIdle = idle - _lastIdle;
                    var dTotal = (kernel - _lastKernel) + (user - _lastUser); // kernel time includes idle time
                    if (dTotal > 0) cpu = Math.Clamp((dTotal - dIdle) * 100.0 / dTotal, 0, 100);
                }
                (_lastIdle, _lastKernel, _lastUser) = (idle, kernel, user);
            }

            long usedMem = 0, totalMem = 0;
            var mem = new Native.MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf<Native.MEMORYSTATUSEX>() };
            if (Native.GlobalMemoryStatusEx(ref mem))
            {
                totalMem = (long)mem.ullTotalPhys;
                usedMem = (long)(mem.ullTotalPhys - mem.ullAvailPhys);
            }

            var (rx, tx) = NetworkTotals();
            long down = 0, up = 0;
            if (_primed && _netClock.Elapsed.TotalSeconds > 0.05)
            {
                var secs = _netClock.Elapsed.TotalSeconds;
                down = Math.Max(0, (long)((rx - _lastRx) / secs)); // adapter changes can make counters drop
                up = Math.Max(0, (long)((tx - _lastTx) / secs));
            }
            (_lastRx, _lastTx) = (rx, tx);
            _netClock.Restart();
            _primed = true;

            int? battery = null;
            bool? onBattery = null;
            if (Native.GetSystemPowerStatus(out var ps) && ps.BatteryFlag != 128 && ps.BatteryFlag != 255)
            {
                if (ps.BatteryLifePercent <= 100) battery = ps.BatteryLifePercent;
                onBattery = ps.ACLineStatus switch { 0 => true, 1 => false, _ => null };
            }

            return new MetricsSnapshot(cpu, usedMem, totalMem, down, up, battery, onBattery);
        }
    }

    public bool RestartPending()
    {
        using var hklm = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
        if (Exists(hklm, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Component Based Servicing\RebootPending")) return true;
        if (Exists(hklm, @"SOFTWARE\Microsoft\Windows\CurrentVersion\WindowsUpdate\Auto Update\RebootRequired")) return true;
        using var sm = hklm.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Session Manager", writable: false);
        return sm?.GetValue("PendingFileRenameOperations") is string[] ops && ops.Any(o => !string.IsNullOrWhiteSpace(o));
    }

    /// <summary>Empties the standby list (NtSetSystemInformation SystemMemoryListInformation / MemoryPurgeStandbyList).
    /// Needs admin: SeProfileSingleProcessPrivilege must be present in the token to be enabled.</summary>
    public bool TryTrimStandbyMemory()
    {
        if (!EnablePrivilege("SeProfileSingleProcessPrivilege")) return false;
        var command = Native.MemoryPurgeStandbyList;
        return Native.NtSetSystemInformation(Native.SystemMemoryListInformation, ref command, sizeof(int)) == 0;
    }

    // ---------- helpers ----------

    private static bool Exists(RegistryKey root, string path)
    {
        using var k = root.OpenSubKey(path, writable: false);
        return k is not null;
    }

    private static (long Rx, long Tx) NetworkTotals()
    {
        long rx = 0, tx = 0;
        try
        {
            foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (nic.OperationalStatus != OperationalStatus.Up) continue;
                if (nic.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel) continue;
                try
                {
                    var s = nic.GetIPStatistics();
                    rx += s.BytesReceived;
                    tx += s.BytesSent;
                }
                catch (NetworkInformationException) { }
            }
        }
        catch (NetworkInformationException) { }
        return (rx, tx);
    }

    /// <summary>Drive letter → SSD, from MSFT_Partition (letter → disk number) and MSFT_PhysicalDisk (MediaType 4 = SSD,
    /// 3 = HDD). Storage spaces and some RAID drivers report 0 (unspecified): those letters ask the volume itself whether
    /// it has a seek penalty (<see cref="WinSeekPenalty"/>), and stay null when that doesn't answer either. Cached.</summary>
    private Dictionary<char, bool?> SsdMap()
    {
        if (_ssdByLetter is { } cached) return cached;
        var map = new Dictionary<char, bool?>();
        const string scope = @"\\.\root\Microsoft\Windows\Storage";
        var disks = Wmi.Query(scope, "SELECT DeviceId, MediaType FROM MSFT_PhysicalDisk");
        var parts = Wmi.Query(scope, "SELECT DriveLetter, DiskNumber FROM MSFT_Partition");
        try
        {
            var media = new Dictionary<string, bool?>();
            foreach (var d in disks)
                if (Wmi.Prop(d, "DeviceId") is string id)
                    media[id] = Convert.ToInt32(Wmi.Prop(d, "MediaType") ?? 0, System.Globalization.CultureInfo.InvariantCulture) switch
                    {
                        4 => true,
                        3 => false,
                        _ => null,
                    };
            foreach (var p in parts)
            {
                var letter = Wmi.Prop(p, "DriveLetter") switch { char c => c, ushort u => (char)u, string s when s.Length > 0 => s[0], _ => '\0' };
                if (letter == '\0' || !char.IsLetter(letter)) continue;
                var disk = Convert.ToString(Wmi.Prop(p, "DiskNumber"), System.Globalization.CultureInfo.InvariantCulture);
                if (disk is null) continue;
                var up = char.ToUpperInvariant(letter);
                map[up] = media.GetValueOrDefault(disk) ?? WinSeekPenalty.IsSolidState(up);
            }
        }
        catch (Exception ex) when (ex is InvalidCastException or FormatException or OverflowException) { }
        finally
        {
            Wmi.DisposeAll(disks);
            Wmi.DisposeAll(parts);
        }
        _ssdByLetter = map;
        return map;
    }

    private static bool EnablePrivilege(string name)
    {
        if (!Native.OpenProcessToken(Native.GetCurrentProcess(), Native.TOKEN_ADJUST_PRIVILEGES | Native.TOKEN_QUERY, out var token))
            return false;
        try
        {
            if (!Native.LookupPrivilegeValue(null, name, out var luid)) return false;
            var tp = new Native.TOKEN_PRIVILEGES_1 { PrivilegeCount = 1, Luid = luid, Attributes = Native.SE_PRIVILEGE_ENABLED };
            if (!Native.AdjustTokenPrivileges(token, false, ref tp, 0, IntPtr.Zero, IntPtr.Zero)) return false;
            // AdjustTokenPrivileges "succeeds" when the privilege is not in the token at all; that is this error.
            return Marshal.GetLastPInvokeError() != Native.ERROR_NOT_ALL_ASSIGNED;
        }
        finally { Native.CloseHandle(token); }
    }
}
