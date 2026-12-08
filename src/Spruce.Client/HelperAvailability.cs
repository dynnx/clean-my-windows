using System.ServiceProcess;
using Spruce.Client.Helper;
using Spruce.Ipc;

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

/// <summary>What the app should do at start. <see cref="UseDemo"/> = run with DemoServices and show
/// <see cref="BannerText"/> once in the window.</summary>
public sealed record HelperStatus(HelperState State, string? HelperVersion, IReadOnlyList<string> Capabilities, bool Elevated, string? BannerText)
{
    public bool IsAvailable => State == HelperState.Running;
    public bool UseDemo => !IsAvailable;
    public bool Has(string capability) => Capabilities.Contains(capability, StringComparer.Ordinal);
}

/// <summary>
/// Is the elevated helper there? Checks the Windows service (CleanMyWindowsHelper), then opens the pipe and exchanges hello.
/// When it isn't, the app falls back to demo data with a banner (App.xaml.cs):
/// <code>
/// var status = await HelperAvailability.DetectAsync();
/// var services = status.UseDemo ? DemoServices.Create(...) : provider.GetRequiredService&lt;SpruceServices&gt;();
/// shell = new ShellViewModel(services, isDemo: status.UseDemo);   // + show status.BannerText
/// </code>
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
            HelperState.NotInstalled => "Demo mode: the Clean My Windows helper isn't installed, so this is example data. Reinstall Clean My Windows to care for this PC.",
            HelperState.Stopped => "Demo mode: the Clean My Windows helper service is stopped, so this is example data. Start it in Services, or reinstall Clean My Windows.",
            HelperState.Pending => "Demo mode: the Clean My Windows helper is starting. Reopen Clean My Windows in a moment.",
            _ => error?.InnerException is HelperException { Code: IpcErrorCode.VersionMismatch }
                ? "Demo mode: the Clean My Windows helper is a different version. Reinstall Clean My Windows to fix this."
                : "Demo mode: Clean My Windows couldn't reach its helper, so this is example data. Reinstall Clean My Windows if this keeps happening.",
        });
    }
}
