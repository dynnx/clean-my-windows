using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Security.Principal;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;
using Spruce.Ipc;

namespace Spruce.Helper;

/// <summary>
/// Decides whether the process on the other end of a freshly connected pipe may talk to the helper. All of it, in one place:
///  1. the client's process id comes from the kernel (GetNamedPipeClientProcessId), not from the client;
///  2. its image path must sit inside the helper's own install folder;
///  3. the process handle is opened before the path is read and the pipe's client id is read again afterwards,
///     so a recycled process id cannot pass for the real client;
///  4. Release builds: the image must carry a valid Authenticode signature (WinVerifyTrust) from the same certificate
///     that signed the helper (SHA-256 thumbprint compare).
/// Debug builds only: step 4 is skipped when HKLM\SOFTWARE\Policies\Spruce\Helper AllowUnsignedClients = 1
/// (writable by administrators only). Release builds ignore that value.
/// </summary>
internal sealed class ClientVerifier
{
    public sealed record Verdict(bool Allowed, string Reason, ClientIdentity Identity);

    private readonly string _installRoot;
    private readonly ILogger<ClientVerifier> _log;
    private readonly bool _requireSignature;
    private readonly string? _helperThumbprint;

    public ClientVerifier(ILogger<ClientVerifier> log)
        : this(HelperPaths.InstallRoot, Environment.ProcessPath, log)
    {
    }

    internal ClientVerifier(string installRoot, string? helperExePath, ILogger<ClientVerifier> log)
    {
        _installRoot = Path.TrimEndingDirectorySeparator(Path.GetFullPath(installRoot)) + Path.DirectorySeparatorChar;
        _log = log;
        _requireSignature = SignatureRequired();
        if (_requireSignature)
        {
            _helperThumbprint = helperExePath is null ? null : SignerThumbprint(helperExePath);
            if (_helperThumbprint is null)
                _log.LogCritical("Spruce.Helper is not Authenticode-signed, so no client can match its publisher. All clients will be refused.");
        }
        else
        {
            _log.LogWarning("Client signature check is OFF (Debug build with policy AllowUnsignedClients=1). Never ship this.");
        }
    }

    public bool RequiresSignature => _requireSignature;

    private static bool SignatureRequired()
    {
#if DEBUG
        using var key = Registry.LocalMachine.OpenSubKey(HelperPaths.PolicyKey, writable: false);
        return key?.GetValue("AllowUnsignedClients") is not int v || v != 1;
#else
        return true;
#endif
    }

    public Verdict Verify(NamedPipeServerStream pipe)
    {
        if (!NativeMethods.GetNamedPipeClientProcessId(pipe.SafePipeHandle, out var pid))
            return Deny("Could not read the client process id.", ClientIdentity.Unknown);

        using var process = NativeMethods.OpenProcess(NativeMethods.PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
        if (process.IsInvalid)
            return Deny($"Could not open client process {pid}.", new ClientIdentity((int)pid, null, null));

        var image = ImagePath(process);
        var (user, sid, isAdmin, isElevated) = ProcessUser(process);
        var identity = new ClientIdentity((int)pid, image, user, sid, isAdmin, isElevated);

        // Same process still on the pipe, and still alive (we hold its handle, so its id can't be reused now).
        if (!NativeMethods.GetNamedPipeClientProcessId(pipe.SafePipeHandle, out var pidAgain) || pidAgain != pid
            || !NativeMethods.GetExitCodeProcess(process, out var exit) || exit != NativeMethods.STILL_ACTIVE)
            return Deny("Client process changed during the check.", identity);

        if (image is null) return Deny("Could not read the client image path.", identity);
        if (!IsInsideInstallRoot(image)) return Deny($"Client {image} is outside {_installRoot}.", identity);
        if (sid is null) return Deny("Could not read the client's account.", identity);

        if (_requireSignature)
        {
            if (_helperThumbprint is null) return Deny("Helper is unsigned; signed clients cannot be matched.", identity);
            if (!AuthenticodeValid(image)) return Deny($"Client {image} has no valid Authenticode signature.", identity);
            var thumb = SignerThumbprint(image);
            if (thumb is null || !CryptographicOperations.FixedTimeEquals(Convert.FromHexString(thumb), Convert.FromHexString(_helperThumbprint)))
                return Deny($"Client {image} is signed by a different publisher.", identity);
        }

        return new Verdict(true, "ok", identity);
    }

    private Verdict Deny(string reason, ClientIdentity identity)
    {
        _log.LogWarning("Refused pipe client pid {Pid} ({Image}): {Reason}", identity.ProcessId, identity.ImagePath, reason);
        return new Verdict(false, reason, identity);
    }

    internal bool IsInsideInstallRoot(string imagePath)
    {
        // Reject anything that is not a plain drive path: device paths, UNC, alternate data streams, relative bits.
        if (imagePath.StartsWith(@"\\", StringComparison.Ordinal) || imagePath.IndexOf(':', 2) >= 0) return false;
        string full;
        try { full = Path.GetFullPath(imagePath); }
        catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException) { return false; }
        if (!string.Equals(full, imagePath, StringComparison.OrdinalIgnoreCase)) return false;
        return full.StartsWith(_installRoot, StringComparison.OrdinalIgnoreCase)
            && full.EndsWith(".exe", StringComparison.OrdinalIgnoreCase);
    }

    private static unsafe string? ImagePath(Microsoft.Win32.SafeHandles.SafeProcessHandle process)
    {
        var buffer = new char[32768];
        uint size = (uint)buffer.Length;
        fixed (char* p = buffer)
        {
            if (!NativeMethods.QueryFullProcessImageName(process, 0, p, ref size)) return null;
        }
        return new string(buffer, 0, (int)size);
    }

    /// <summary>Account that owns the verified client process (read from its token, which SYSTEM may query).
    /// Taken from the same process handle as the image path, so identity and image always describe one process.</summary>
    private static unsafe (string? User, string? Sid, bool IsAdmin, bool IsElevated) ProcessUser(Microsoft.Win32.SafeHandles.SafeProcessHandle process)
    {
        if (!NativeMethods.OpenProcessToken(process, NativeMethods.TOKEN_QUERY, out var token)) return (null, null, false, false);
        using (token)
        {
            try
            {
                using var id = new WindowsIdentity(token.DangerousGetHandle());
                int type = 0;
                if (!NativeMethods.GetTokenInformation(token, NativeMethods.TokenElevationType, &type, sizeof(int), out _))
                    return (id.Name, id.User?.Value, false, false);
                switch (type)
                {
                    case NativeMethods.TokenElevationTypeLimited:
                        // A split token's limited half has Administrators deny-only, so IsInRole says no. A split token is
                        // NOT proof of admin: Backup Operators, Network Configuration Operators and other privileged
                        // groups get one too. Membership is read from the linked full token instead.
                        return (id.Name, id.User?.Value, LinkedTokenIsAdmin(token), false);
                    default:
                        // Full (elevated) or Default (UAC off, the built-in Administrator, or a plain standard user).
                        var admin = new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator);
                        return (id.Name, id.User?.Value, admin, admin);
                }
            }
            catch (Exception e) when (e is ArgumentException or UnauthorizedAccessException or System.Security.SecurityException)
            {
                return (null, null, false, false);
            }
        }
    }

    /// <summary>Whether the full token linked to a limited (split) token has Administrators enabled.</summary>
    private static unsafe bool LinkedTokenIsAdmin(SafeAccessTokenHandle limited)
    {
        nint linked = 0;
        if (!NativeMethods.GetTokenInformation(limited, NativeMethods.TokenLinkedToken, &linked, (uint)sizeof(nint), out _) || linked == 0)
            return false;
        try
        {
            using var full = new WindowsIdentity(linked);
            return new WindowsPrincipal(full).IsInRole(WindowsBuiltInRole.Administrator);
        }
        catch (Exception e) when (e is ArgumentException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            return false;
        }
        finally
        {
            NativeMethods.CloseHandle(linked);
        }
    }

    /// <summary>WinVerifyTrust with the generic Authenticode policy. No UI, no network revocation fetch (cached only).
    /// The file is held open without write/delete sharing while it is checked.</summary>
    private static unsafe bool AuthenticodeValid(string path)
    {
        using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        var pathPtr = Marshal.StringToHGlobalUni(path);
        try
        {
            var fileInfo = new NativeMethods.WINTRUST_FILE_INFO
            {
                cbStruct = (uint)sizeof(NativeMethods.WINTRUST_FILE_INFO),
                pcwszFilePath = pathPtr,
                hFile = file.SafeFileHandle.DangerousGetHandle(),
            };
            var data = new NativeMethods.WINTRUST_DATA
            {
                cbStruct = (uint)sizeof(NativeMethods.WINTRUST_DATA),
                dwUIChoice = NativeMethods.WTD_UI_NONE,
                fdwRevocationChecks = NativeMethods.WTD_REVOKE_NONE,
                dwUnionChoice = NativeMethods.WTD_CHOICE_FILE,
                pFile = (nint)(&fileInfo),
                dwStateAction = NativeMethods.WTD_STATEACTION_VERIFY,
                dwProvFlags = NativeMethods.WTD_CACHE_ONLY_URL_RETRIEVAL | NativeMethods.WTD_REVOCATION_CHECK_NONE,
            };
            var action = NativeMethods.GenericVerifyV2;
            var hr = NativeMethods.WinVerifyTrust(-1, ref action, ref data);
            data.dwStateAction = NativeMethods.WTD_STATEACTION_CLOSE;
            NativeMethods.WinVerifyTrust(-1, ref action, ref data);
            GC.KeepAlive(file);
            return hr == 0;
        }
        finally
        {
            Marshal.FreeHGlobal(pathPtr);
        }
    }

    /// <summary>SHA-256 thumbprint (hex) of the certificate that signed the file, or null when unsigned.</summary>
    private static string? SignerThumbprint(string path)
    {
        try
        {
#pragma warning disable SYSLIB0057 // CreateFromSignedFile is the supported way to read an Authenticode signer.
            using var signer = X509Certificate.CreateFromSignedFile(path);
#pragma warning restore SYSLIB0057
            using var cert = new X509Certificate2(signer);
            return cert.GetCertHashString(HashAlgorithmName.SHA256);
        }
        catch (CryptographicException)
        {
            return null;
        }
    }
}
