using System.Management;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Microsoft.Win32;
using Spruce.Core.Abstractions;

namespace Spruce.Windows;

/// <summary>
/// System Restore through WMI (root\default SystemRestore.CreateRestorePoint), the same call Checkpoint-Computer makes.
/// Windows silently skips a new point when the last one is newer than SystemRestorePointCreationFrequency
/// (default 1440 minutes) while still returning success; this class reports that honestly as false, both by checking
/// the frequency up front and by confirming a new point exists afterwards. Needs admin.
/// </summary>
[SupportedOSPlatform("windows10.0.19041.0")]
public sealed class WinRestorePoints : IRestorePoints
{
    private const string Scope = @"\\.\root\default";
    private const uint ModifySettings = 12;      // RestorePointType: MODIFY_SETTINGS
    private const uint BeginSystemChange = 100;  // EventType: BEGIN_SYSTEM_CHANGE
    private const int DefaultFrequencyMinutes = 1440;

    public Task<bool> CreateAsync(string description, CancellationToken ct) => Task.Run(() =>
    {
        ct.ThrowIfCancellationRequested();
        var before = LastCreatedUtc();
        var freq = FrequencyMinutes();
        if (before is { } last && freq > 0 && DateTimeOffset.UtcNow - last < TimeSpan.FromMinutes(freq))
            return false; // Windows would skip it; the engine can reuse the recent point

        var desc = string.IsNullOrWhiteSpace(description) ? "Clean My Windows" : description.Trim();
        if (desc.Length > 63) desc = desc[..63]; // the restore point description field holds 64 characters

        uint rv;
        try
        {
            using var cls = new ManagementClass(new ManagementScope(Scope), new ManagementPath("SystemRestore"), null);
            using var inParams = cls.GetMethodParameters("CreateRestorePoint");
            inParams["Description"] = desc;
            inParams["RestorePointType"] = ModifySettings;
            inParams["EventType"] = BeginSystemChange;
            using var outParams = cls.InvokeMethod("CreateRestorePoint", inParams, null);
            rv = System.Convert.ToUInt32(outParams?["ReturnValue"] ?? 1u);
        }
        catch (ManagementException) { return false; } // System Restore missing (Server SKUs) or turned off
        catch (COMException) { return false; }
        catch (UnauthorizedAccessException) { return false; }
        if (rv != 0) return false;

        // Success code is also returned when Windows skipped the point. Confirm a newer one exists.
        var after = LastCreatedUtc();
        return after is not null && (before is null || after > before);
    }, ct);

    public DateTimeOffset? LastCreatedUtc()
    {
        var points = Wmi.Query(Scope, "SELECT CreationTime FROM SystemRestore");
        try
        {
            DateTimeOffset? newest = null;
            foreach (var p in points)
            {
                var t = Wmi.CimDate(Wmi.Prop(p, "CreationTime"));
                if (t is not null && (newest is null || t > newest)) newest = t;
            }
            return newest;
        }
        finally { Wmi.DisposeAll(points); }
    }

    private static int FrequencyMinutes()
    {
        using var hklm = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
        using var key = hklm.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion\SystemRestore", writable: false);
        return key?.GetValue("SystemRestorePointCreationFrequency") is int v && v >= 0 ? v : DefaultFrequencyMinutes;
    }
}
