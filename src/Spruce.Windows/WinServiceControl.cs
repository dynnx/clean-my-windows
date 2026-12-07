using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.ServiceProcess;
using Microsoft.Win32;
using Spruce.Core.Abstractions;

namespace Spruce.Windows;

/// <summary>
/// Service status and start/stop through ServiceController. The startup type is READ from the registry
/// (HKLM\SYSTEM\CurrentControlSet\Services\&lt;name&gt; Start + DelayedAutostart: exact, and works for services whose
/// SCM DACL hides their config). It is WRITTEN through the SCM (ChangeServiceConfig / ChangeServiceConfig2), which
/// updates the same registry values and the SCM's in-memory copy, so services.msc shows the change at once.
/// Only when the SCM refuses with access denied (some protected services) does it fall back to writing the registry
/// values directly; that takes effect at the next boot, exactly like the reg-based tweaks in vukilis's tool.
/// </summary>
[SupportedOSPlatform("windows10.0.19041.0")]
public sealed class WinServiceControl : IServiceControl
{
    private static readonly TimeSpan WaitTimeout = TimeSpan.FromSeconds(30);
    private const string ServicesKey = @"SYSTEM\CurrentControlSet\Services\";

    public ServiceStartup? GetStartup(string serviceName)
    {
        ValidateName(serviceName);
        using var hklm = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
        using var key = hklm.OpenSubKey(ServicesKey + serviceName, writable: false);
        if (key?.GetValue("Start") is not int start) return null;
        // Drivers (Type 1 kernel, 2 file system, 4 adapter, 8 recognizer) and boot/system start types are never
        // Spruce's business: report them as "not installed", so no step ever records or writes their start type
        // (writing SERVICE_AUTO_START over a boot-start driver can leave Windows unable to boot).
        if (start is 0 or 1 || (key.GetValue("Type") is int type && (type & 0xF) != 0)) return null;
        var delayed = key.GetValue("DelayedAutostart") is int d && d != 0;
        return start switch
        {
            2 => delayed ? ServiceStartup.AutomaticDelayed : ServiceStartup.Automatic,
            3 => ServiceStartup.Manual,
            4 => ServiceStartup.Disabled,
            _ => ServiceStartup.Manual,
        };
    }

    public void SetStartup(string serviceName, ServiceStartup startup)
    {
        ValidateName(serviceName);
        if (Spruce.Core.Catalog.CriticalTargets.ServiceRefusal(serviceName, startup, stop: false) is { } refused)
            throw new InvalidOperationException($"{serviceName}: {refused}");
        if (GetStartup(serviceName) is null) return; // not installed: nothing to change
        var startType = startup switch
        {
            ServiceStartup.Automatic or ServiceStartup.AutomaticDelayed => Native.SERVICE_AUTO_START,
            ServiceStartup.Manual => Native.SERVICE_DEMAND_START,
            ServiceStartup.Disabled => Native.SERVICE_DISABLED,
            _ => throw new ArgumentOutOfRangeException(nameof(startup)),
        };
        var delayed = startup == ServiceStartup.AutomaticDelayed;

        var error = TrySetViaScm(serviceName, startType, delayed);
        if (error == 0) return;
        if (error == Native.ERROR_ACCESS_DENIED)
        {
            SetViaRegistry(serviceName, startType, delayed);
            return;
        }
        throw new Win32Exception(error, $"Could not change the startup type of service '{serviceName}'.");
    }

    public bool IsRunning(string serviceName)
    {
        ValidateName(serviceName);
        try
        {
            using var sc = new ServiceController(serviceName);
            return sc.Status is ServiceControllerStatus.Running or ServiceControllerStatus.StartPending or ServiceControllerStatus.ContinuePending;
        }
        catch (InvalidOperationException) { return false; } // not installed
    }

    public void Stop(string serviceName)
    {
        ValidateName(serviceName);
        if (Spruce.Core.Catalog.CriticalTargets.ServiceRefusal(serviceName, null, stop: true) is { } refused)
            throw new InvalidOperationException($"{serviceName}: {refused}");
        using var sc = new ServiceController(serviceName);
        ServiceControllerStatus status;
        try { status = sc.Status; }
        catch (InvalidOperationException) { return; } // not installed
        if (status is ServiceControllerStatus.Stopped) return;
        if (status is not ServiceControllerStatus.StopPending)
        {
            if (!sc.CanStop) throw new InvalidOperationException($"Service '{serviceName}' does not accept a stop request.");
            // Never takes dependents down with it: the engine checks HasRunningDependents first, and if one started
            // since, the service control manager refuses this stop instead of stopping services nothing recorded.
            sc.Stop(stopDependentServices: false);
        }
        sc.WaitForStatus(ServiceControllerStatus.Stopped, WaitTimeout);
    }

    public bool HasRunningDependents(string serviceName)
    {
        ValidateName(serviceName);
        try
        {
            using var sc = new ServiceController(serviceName);
            var dependents = sc.DependentServices;
            try { return dependents.Any(d => d.Status is not ServiceControllerStatus.Stopped); }
            finally { foreach (var d in dependents) d.Dispose(); }
        }
        catch (InvalidOperationException) { return false; } // not installed
    }

    public void Start(string serviceName)
    {
        ValidateName(serviceName);
        using var sc = new ServiceController(serviceName);
        ServiceControllerStatus status;
        try { status = sc.Status; }
        catch (InvalidOperationException) { return; }
        if (status is ServiceControllerStatus.Running) return;
        if (status is ServiceControllerStatus.StopPending) sc.WaitForStatus(ServiceControllerStatus.Stopped, WaitTimeout);
        if (status is not ServiceControllerStatus.StartPending) sc.Start();
        sc.WaitForStatus(ServiceControllerStatus.Running, WaitTimeout);
    }

    // ---------- helpers ----------

    private static int TrySetViaScm(string name, uint startType, bool delayed)
    {
        var scm = Native.OpenSCManager(null, null, Native.SC_MANAGER_CONNECT);
        if (scm == IntPtr.Zero) return Marshal.GetLastPInvokeError();
        try
        {
            var svc = Native.OpenService(scm, name, Native.SERVICE_CHANGE_CONFIG | Native.SERVICE_QUERY_CONFIG);
            if (svc == IntPtr.Zero) return Marshal.GetLastPInvokeError();
            try
            {
                if (!Native.ChangeServiceConfig(svc, Native.SERVICE_NO_CHANGE, startType, Native.SERVICE_NO_CHANGE,
                        null, null, IntPtr.Zero, null, null, null, null))
                    return Marshal.GetLastPInvokeError();
                // The delayed flag only matters for automatic services, but clear it otherwise so the value is exact.
                var info = new Native.SERVICE_DELAYED_AUTO_START_INFO { fDelayedAutostart = delayed ? 1 : 0 };
                if (startType == Native.SERVICE_AUTO_START || HasDelayedValue(name))
                {
                    if (!Native.ChangeServiceConfig2(svc, Native.SERVICE_CONFIG_DELAYED_AUTO_START_INFO, ref info))
                    {
                        var err = Marshal.GetLastPInvokeError();
                        // Some services (drivers, some protected ones) reject the delayed flag; only fail when it was asked for.
                        if (delayed) return err;
                    }
                }
                return 0;
            }
            finally { Native.CloseServiceHandle(svc); }
        }
        finally { Native.CloseServiceHandle(scm); }
    }

    private static bool HasDelayedValue(string name)
    {
        using var hklm = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
        using var key = hklm.OpenSubKey(ServicesKey + name, writable: false);
        return key?.GetValue("DelayedAutostart") is int d && d != 0;
    }

    private static void SetViaRegistry(string name, uint startType, bool delayed)
    {
        using var hklm = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
        using var key = hklm.OpenSubKey(ServicesKey + name, writable: true)
            ?? throw new InvalidOperationException($"Service key for '{name}' not found.");
        key.SetValue("Start", unchecked((int)startType), RegistryValueKind.DWord);
        if (delayed) key.SetValue("DelayedAutostart", 1, RegistryValueKind.DWord);
        else if (key.GetValue("DelayedAutostart") is not null) key.SetValue("DelayedAutostart", 0, RegistryValueKind.DWord);
    }

    private static void ValidateName(string name)
    {
        // Service key names never contain backslashes; this also stops path walking out of the Services key.
        if (string.IsNullOrWhiteSpace(name) || name.Contains('\\') || name.Contains('/') || name.Length > 256)
            throw new ArgumentException($"Invalid service name '{name}'.", nameof(name));
    }
}
