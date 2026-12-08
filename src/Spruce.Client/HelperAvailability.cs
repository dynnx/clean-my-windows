using System.ServiceProcess;
using Spruce.Client.Helper;
using Spruce.Ipc;
using Spruce.Presentation.Infrastructure;

namespace Spruce.Client;

public enum HelperState
{
    /// <summary>The CleanMyWindowsHelper service isn't installed.</summary>
    NotInstalled,
    /// <summary>Installed but stopped, paused or disabled.</summary>
    Stopped,
    /// <summary>Starting or stopping right now.</summary>
    Pending,
    /// <summary>Running, but the pipe didn't answer (or refused this app).</summary>
    Unreachable,
    /// <summary>Running and answered hello.</summary>
    Running,
}

/// <summary>The CleanMyWindowsHelper service's start type, as far as the app is concerned.</summary>
public enum HelperStartType
{
    /// <summary>Couldn't be read (or not Windows).</summary>
    Unknown,
    /// <summary>Windows starts it itself: automatic, or delayed automatic (what the installer sets: it comes up a minute
    /// or two after sign-in).</summary>
    Automatic,
    /// <summary>Only started when someone starts it.</summary>
    Manual,
    Disabled,
}

/// <summary>What the helper check found. <see cref="BannerText"/> says it in a sentence (null when the helper answered);
/// it goes into the helper notice's detail and the diagnostics.</summary>
public sealed record HelperStatus(HelperState State, string? HelperVersion, IReadOnlyList<string> Capabilities, bool Elevated, string? BannerText)
{
    public bool IsAvailable => State == HelperState.Running;
    /// <summary>The helper didn't answer. The app still runs the real services (this PC is scanned and the user's own
    /// files are cleaned); changes that need administrator rights are off and open the helper sheet. Example data is
    /// only for --demo and the screenshot tour.</summary>
    public bool UseDemo => !IsAvailable;
    public bool Has(string capability) => Capabilities.Contains(capability, StringComparer.Ordinal);
}

/// <summary>
/// Is the elevated helper there? Checks the Windows service (CleanMyWindowsHelper), then opens the pipe and exchanges hello.
/// The app (App.cs) runs the real services either way; without the helper it shows the "helper isn't running" strip,
/// and the changes that need administrator rights open the helper sheet:
/// <code>
/// var status = await HelperAvailability.DetectAsync();
/// // a helper that can't appear by itself gets the OfflineHelperConnection (calls fail at once)
/// if (HelperAvailability.StaysOffline(status.State, HelperAvailability.QueryStartType())) ...
/// </code>
/// The installer registers the service as delayed automatic, so right after sign-in it is often still stopped: the app
/// then keeps the real connection and checks again every few seconds until the helper answers.
/// </summary>
public static class HelperAvailability
{
    /// <summary>Service name used by the installer (docs/HELPER.md §6).</summary>
    public const string ServiceName = Spruce.Ipc.IpcConstants.ServiceName;

    public static HelperState QueryService(string serviceName = ServiceName)
    {
        if (!OperatingSystem.IsWindows()) return HelperState.NotInstalled;
        try
        {
            using var sc = new ServiceController(serviceName);
            return sc.Status switch
            {
                ServiceControllerStatus.Running => HelperState.Running,
                ServiceControllerStatus.StartPending or ServiceControllerStatus.StopPending
                    or ServiceControllerStatus.ContinuePending or ServiceControllerStatus.PausePending => HelperState.Pending,
                _ => HelperState.Stopped,
            };
        }
        catch (InvalidOperationException) { return HelperState.NotInstalled; }      // no such service
        catch (System.ComponentModel.Win32Exception) { return HelperState.NotInstalled; }
    }

    /// <summary>How the service starts. Unknown when it can't be read (not installed, no access, not Windows).</summary>
    public static HelperStartType QueryStartType(string serviceName = ServiceName)
    {
        if (!OperatingSystem.IsWindows()) return HelperStartType.Unknown;
        try
        {
            using var sc = new ServiceController(serviceName);
            return sc.StartType switch
            {
                ServiceStartMode.Automatic or ServiceStartMode.Boot or ServiceStartMode.System => HelperStartType.Automatic,
                ServiceStartMode.Manual => HelperStartType.Manual,
                ServiceStartMode.Disabled => HelperStartType.Disabled,
                _ => HelperStartType.Unknown,
            };
        }
        catch (InvalidOperationException) { return HelperStartType.Unknown; }
        catch (System.ComponentModel.Win32Exception) { return HelperStartType.Unknown; }
    }

    /// <summary>True when the helper can't appear during this run without someone acting: it isn't installed, or it is
    /// stopped and Windows won't start it (manual or disabled). Only then does the app use the OfflineHelperConnection.
    /// A stopped automatic (delayed) service is usually just not started yet after sign-in, and an unknown start type
    /// gets the benefit of the doubt: the app keeps the real connection and checks again.</summary>
    public static bool StaysOffline(HelperState state, HelperStartType startType) =>
        state == HelperState.NotInstalled
        || (state == HelperState.Stopped && startType is HelperStartType.Manual or HelperStartType.Disabled);

    /// <summary>Service check, then a real hello over the pipe (a running service that won't talk to this app — an
    /// unsigned dev build, a version mismatch — counts as unreachable).</summary>
    public static async Task<HelperStatus> DetectAsync(ClientOptions? options = null, CancellationToken ct = default)
    {
        options ??= new ClientOptions();
        var service = QueryService();
#if DEBUG
        // A helper run by hand: the service is stopped (or not installed) on purpose, so only the pipe decides.
        if (Helper.DevHelper.Enabled)
        {
            Helper.DevHelper.Warn($"ignoring the {ServiceName} service state ({service}).");
            service = HelperState.Running;
        }
#endif
        if (service is HelperState.NotInstalled or HelperState.Stopped) return Evaluate(service, null, null);
        await using var conn = HelperConnection.ForPipe(options);
        try
        {
            var hello = await conn.HelloAsync(ct).ConfigureAwait(false);
            return Evaluate(HelperState.Running, hello, null);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception e) when (e is InvalidOperationException or IOException or System.TimeoutException or OperationCanceledException)
        {
            return Evaluate(service == HelperState.Pending ? HelperState.Pending : HelperState.Unreachable, null, e);
        }
    }

    /// <summary>Pure decision from the service state and the hello outcome.</summary>
    public static HelperStatus Evaluate(HelperState service, HelloResult? hello, Exception? error)
    {
        if (service == HelperState.Running && hello is not null)
            return new HelperStatus(HelperState.Running, hello.HelperVersion, hello.Capabilities, hello.Elevated, null);
        var state = service == HelperState.Running ? HelperState.Unreachable : service;
        return new HelperStatus(state, null, [], false, state switch
        {
            HelperState.NotInstalled => L.T("DemoModeNotInstalled"),
            HelperState.Stopped => L.T("DemoModeStopped"),
            HelperState.Pending => L.T("DemoModePending"),
            _ => error?.InnerException is HelperException { Code: IpcErrorCode.VersionMismatch }
                ? L.T("DemoModeVersionMismatch")
                : L.T("DemoModeUnreachable"),
        });
    }
}
