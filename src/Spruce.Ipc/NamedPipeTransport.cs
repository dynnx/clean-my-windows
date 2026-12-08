using System.IO.Pipes;
using System.Security.AccessControl;
using System.Security.Principal;

namespace Spruce.Ipc;

/// <summary>Client side of the named-pipe transport (\\.\pipe\CleanMyWindows.Helper.v1). The server side, with its
/// access list and caller checks, lives in Spruce.Helper.</summary>
public static partial class NamedPipeTransport
{
    /// <summary>Opens the helper's pipe. Uses Identification-level impersonation so the helper can read who the
    /// caller is but can never act as the caller. On Windows, when <paramref name="requirePrivilegedServer"/> is set,
    /// the pipe must be owned by LocalSystem or Administrators: a pipe created by an ordinary user squatting on the
    /// name is refused before any byte is sent.</summary>
    public static async Task<NamedPipeClientStream> ConnectAsync(TimeSpan timeout, CancellationToken ct,
        string pipeName = IpcConstants.PipeName, bool requirePrivilegedServer = true)
    {
        var pipe = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut, PipeOptions.Asynchronous,
            TokenImpersonationLevel.Identification);
        try
        {
            try
            {
                await pipe.ConnectAsync(timeout, ct).ConfigureAwait(false);
            }
            catch (UnauthorizedAccessException)
            {
                // The pipe's access list let this account in no further than the door. By design that is a remote
                // (NETWORK) logon such as SSH or WinRM, or a service or batch account that is neither signed in at the
                // console/Remote Desktop (INTERACTIVE) nor an elevated administrator. See docs/HELPER.md §4.
                throw new HelperException(IpcErrorCode.Unauthorized,
                    "Windows refused this account access to the Clean My Windows helper. It only serves people signed in at this PC " +
                    "(at the console or over Remote Desktop) and elevated administrators; remote shells such as SSH are refused.");
            }
            if (requirePrivilegedServer && OperatingSystem.IsWindows() && !IsOwnedBySystemOrAdmins(pipe))
                throw new HelperException(IpcErrorCode.Unauthorized, "The helper pipe is not owned by the system. Refusing to use it.");
            // Owner alone isn't enough: any administrator's process could create the pipe while the service is stopped.
            // The process serving it must be the running CleanMyWindowsHelper service itself.
            if (requirePrivilegedServer && OperatingSystem.IsWindows() && !IsServedByHelperService(pipe))
                throw new HelperException(IpcErrorCode.Unauthorized, "The helper pipe is not served by the Clean My Windows helper service. Refusing to use it.");
            return pipe;
        }
        catch
        {
            await pipe.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    /// <summary>Connects and returns a ready <see cref="HelperClient"/> (hello already exchanged).</summary>
    public static async Task<(HelperClient Client, HelloResult Hello)> ConnectClientAsync(string clientVersion, TimeSpan timeout,
        CancellationToken ct, string pipeName = IpcConstants.PipeName, bool requirePrivilegedServer = true)
    {
        var pipe = await ConnectAsync(timeout, ct, pipeName, requirePrivilegedServer).ConfigureAwait(false);
        var client = new HelperClient(pipe);
        try
        {
            var hello = await client.HelloAsync(clientVersion, ct).ConfigureAwait(false);
            return (client, hello);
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

    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private static unsafe bool IsServedByHelperService(NamedPipeClientStream pipe)
    {
        if (!GetNamedPipeServerProcessId(pipe.SafePipeHandle, out var serverPid)) return false;
        var scm = OpenSCManager(null, null, SC_MANAGER_CONNECT);
        if (scm == 0) return false;
        try
        {
            var svc = OpenService(scm, IpcConstants.ServiceName, SERVICE_QUERY_STATUS);
            if (svc == 0) return false;
            try
            {
                SERVICE_STATUS_PROCESS status;
                if (!QueryServiceStatusEx(svc, SC_STATUS_PROCESS_INFO, &status, (uint)sizeof(SERVICE_STATUS_PROCESS), out _)) return false;
                return status.dwProcessId != 0 && status.dwProcessId == serverPid;
            }
            finally { CloseServiceHandle(svc); }
        }
        finally { CloseServiceHandle(scm); }
    }

    private const uint SC_MANAGER_CONNECT = 0x0001;
    private const uint SERVICE_QUERY_STATUS = 0x0004;
    private const int SC_STATUS_PROCESS_INFO = 0;

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    private struct SERVICE_STATUS_PROCESS
    {
        public uint dwServiceType, dwCurrentState, dwControlsAccepted, dwWin32ExitCode, dwServiceSpecificExitCode,
            dwCheckPoint, dwWaitHint, dwProcessId, dwServiceFlags;
    }

    [System.Runtime.InteropServices.LibraryImport("kernel32.dll", SetLastError = true)]
    [return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)]
    private static partial bool GetNamedPipeServerProcessId(Microsoft.Win32.SafeHandles.SafePipeHandle pipe, out uint serverProcessId);

    [System.Runtime.InteropServices.LibraryImport("advapi32.dll", EntryPoint = "OpenSCManagerW", SetLastError = true,
        StringMarshalling = System.Runtime.InteropServices.StringMarshalling.Utf16)]
    private static partial nint OpenSCManager(string? machine, string? database, uint access);

    [System.Runtime.InteropServices.LibraryImport("advapi32.dll", EntryPoint = "OpenServiceW", SetLastError = true,
        StringMarshalling = System.Runtime.InteropServices.StringMarshalling.Utf16)]
    private static partial nint OpenService(nint scm, string name, uint access);

    [System.Runtime.InteropServices.LibraryImport("advapi32.dll", SetLastError = true)]
    [return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)]
    private static unsafe partial bool QueryServiceStatusEx(nint service, int infoLevel, void* buffer, uint size, out uint needed);

    [System.Runtime.InteropServices.LibraryImport("advapi32.dll", SetLastError = true)]
    [return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)]
    private static partial bool CloseServiceHandle(nint handle);
}
