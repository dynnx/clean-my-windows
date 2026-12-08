#if DEBUG
using System.IO.Pipes;
using System.Security.AccessControl;
using System.Security.Principal;
using Spruce.Ipc;

namespace Spruce.Client.Helper;

/// <summary>
/// DEBUG BUILDS ONLY (this whole file is compiled out of Release). With <c>SPRUCE_DEV_HELPER=1</c> the client talks to
/// a helper started by hand as a console process (stop the service, run CleanMyWindows.Helper.exe as SYSTEM with
/// <c>psexec -s -i</c>, the UI exe in the same folder: docs/HELPER.md). It skips exactly one check: that the pipe is
/// served by the running CleanMyWindowsHelper service's process (that service is stopped on purpose then). The pipe must still
/// be owned by LocalSystem or Administrators, so a pipe an ordinary user squats on is refused as before. Every use is
/// written to stderr and the debugger output.
/// </summary>
internal static class DevHelper
{
    public const string EnvironmentVariable = "SPRUCE_DEV_HELPER";

    /// <summary>Exactly "1" turns it on; anything else (unset, "0", "true") leaves every check in place.</summary>
    internal static bool IsRequested(string? value) => string.Equals(value?.Trim(), "1", StringComparison.Ordinal);

    public static bool Enabled => IsRequested(Environment.GetEnvironmentVariable(EnvironmentVariable));

    public static void Warn(string what)
    {
        var line = $"[Clean My Windows] *** {EnvironmentVariable}=1 (Debug build): {what} The CleanMyWindowsHelper service-process check is OFF; never ship this. ***";
        Console.Error.WriteLine(line);
        System.Diagnostics.Trace.TraceWarning(line);
    }

    /// <summary>Like NamedPipeTransport.ConnectClientAsync, minus the service-process check, plus the owner check.</summary>
    public static async Task<(HelperClient Client, HelloResult Hello)> ConnectClientAsync(ClientOptions options, CancellationToken ct)
    {
        Warn($"connecting to \\\\.\\pipe\\{options.PipeName} served by any SYSTEM/Administrators-owned process.");
        var pipe = await NamedPipeTransport.ConnectAsync(options.ConnectTimeout, ct, options.PipeName, requirePrivilegedServer: false).ConfigureAwait(false);
        try
        {
            if (OperatingSystem.IsWindows() && !IsOwnedBySystemOrAdmins(pipe))
                throw new HelperException(IpcErrorCode.Unauthorized, "The helper pipe is not owned by the system. Refusing to use it.");
        }
        catch
        {
            await pipe.DisposeAsync().ConfigureAwait(false);
            throw;
        }
        var client = new HelperClient(pipe);
        try
        {
            return (client, await client.HelloAsync(options.ClientVersion, ct).ConfigureAwait(false));
        }
        catch
        {
            await client.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private static bool IsOwnedBySystemOrAdmins(NamedPipeClientStream pipe)
    {
        var owner = pipe.GetAccessControl().GetOwner(typeof(SecurityIdentifier)) as SecurityIdentifier;
        return owner is not null
            && (owner.IsWellKnown(WellKnownSidType.LocalSystemSid) || owner.IsWellKnown(WellKnownSidType.BuiltinAdministratorsSid));
    }
}
#endif
