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
///  4. Release builds: the image must carry a valid Authenticode signature (WinVerifyTrust, revocation checked from the
///     cache) from the same publisher as the helper: the same signer identity (<see cref="SignerIdentity"/>), read from
///     the helper's own image. Two kinds of signer are understood:
///     a. a certificate that chains to a root: the certificate's subject, its root and its key usages, not the same
///        certificate. Short-lived signing certificates (Azure Trusted Signing renews them daily) would otherwise lock
///        every client out whenever the UI and the helper were signed on different days;
///     b. a self-signed certificate (the free release path, docs/HELPER.md §4.1): no chain, so Windows reports
///        "untrusted root". That one verdict is accepted only when the helper is itself signed by a self-signed
///        certificate, and then the client's signing key must be the helper's own (SHA-256 of the public key).
/// Debug builds only: step 4 is skipped when HKLM\SOFTWARE\Policies\Spruce\Helper AllowUnsignedClients = 1
/// (writable by administrators only). Release builds ignore that value.
/// </summary>
internal sealed class ClientVerifier
{
    public sealed record Verdict(bool Allowed, string Reason, ClientIdentity Identity);

    private readonly string _installRoot;
    private readonly ILogger<ClientVerifier> _log;
    private readonly bool _requireSignature;
    private readonly string? _helperSigner;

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
            _helperSigner = helperExePath is null ? null : SignerIdentity(helperExePath);
            if (_helperSigner is null)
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
        var (user, sid, isAdmin, isElevated, accountError) = ProcessUser(process);
        var identity = new ClientIdentity((int)pid, image, user, sid, isAdmin, isElevated);

        // Same process still on the pipe, and still alive (we hold its handle, so its id can't be reused now).
        if (!NativeMethods.GetNamedPipeClientProcessId(pipe.SafePipeHandle, out var pidAgain) || pidAgain != pid
            || !NativeMethods.GetExitCodeProcess(process, out var exit) || exit != NativeMethods.STILL_ACTIVE)
            return Deny("Client process changed during the check.", identity);

        if (image is null) return Deny("Could not read the client image path.", identity);
        if (!IsInsideInstallRoot(image)) return Deny($"Client {image} is outside {_installRoot}.", identity);
        if (sid is null) return Deny($"Could not read the client's account ({accountError ?? "no user in its token"}).", identity);

        if (_requireSignature)
        {
            if (_helperSigner is null) return Deny("Helper is unsigned; signed clients cannot be matched.", identity);
            if (!AuthenticodeValid(image, allowUntrustedRoot: IsSelfSigned(_helperSigner))) return Deny($"Client {image} has no valid Authenticode signature (or its certificate was revoked).", identity);
            var signer = SignerIdentity(image);
            if (signer is null || !SameSigner(signer, _helperSigner))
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
    /// Taken from the same process handle as the image path, so identity and image always describe one process.
    /// The token is opened for query + duplicate: <see cref="WindowsPrincipal.IsInRole(WindowsBuiltInRole)"/> on a primary
    /// token makes an identification-level copy (DuplicateTokenEx) before CheckTokenMembership, and DuplicateTokenEx needs
    /// TOKEN_DUPLICATE on the handle it is given (WindowsIdentity keeps the handle's access as it is). With TOKEN_QUERY
    /// alone that copy failed, IsInRole threw, and every client whose token is not a UAC-limited one was refused as
    /// "account unreadable". Nothing here impersonates the client or uses its token for anything but these reads.</summary>
    private static unsafe (string? User, string? Sid, bool IsAdmin, bool IsElevated, string? Error) ProcessUser(Microsoft.Win32.SafeHandles.SafeProcessHandle process)
    {
        if (!NativeMethods.OpenProcessToken(process, NativeMethods.TOKEN_QUERY | NativeMethods.TOKEN_DUPLICATE, out var token))
            return (null, null, false, false, $"OpenProcessToken failed, error {Marshal.GetLastPInvokeError()}");
        using (token)
        {
            try
            {
                using var id = new WindowsIdentity(token.DangerousGetHandle());
                int type = 0;
                if (!NativeMethods.GetTokenInformation(token, NativeMethods.TokenElevationType, &type, sizeof(int), out _))
                    return (id.Name, id.User?.Value, false, false, null);
                switch (type)
                {
                    case NativeMethods.TokenElevationTypeLimited:
                        // A split token's limited half has Administrators deny-only, so IsInRole says no. A split token is
                        // NOT proof of admin: Backup Operators, Network Configuration Operators and other privileged
                        // groups get one too. Membership is read from the linked full token instead.
                        return (id.Name, id.User?.Value, LinkedTokenIsAdmin(token), false, null);
                    default:
                        // Full (elevated) or Default (UAC off, the built-in Administrator, or a plain standard user).
                        var admin = new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator);
                        return (id.Name, id.User?.Value, admin, admin, null);
                }
            }
            catch (Exception e) when (e is ArgumentException or UnauthorizedAccessException or System.Security.SecurityException)
            {
                return (null, null, false, false, $"{e.GetType().Name}: {e.Message}");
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

    private const int CRYPT_E_NO_REVOCATION_CHECK = unchecked((int)0x80092012);
    private const int CRYPT_E_REVOCATION_OFFLINE = unchecked((int)0x80092013);
    private const int CERT_E_UNTRUSTEDROOT = unchecked((int)0x800B0109);

    /// <summary>Start of a <see cref="SignerIdentity"/> for a self-signed certificate (pinned by its public key).</summary>
    internal const string SelfSignedPrefix = "self|";

    internal static bool IsSelfSigned(string signerIdentity) => signerIdentity.StartsWith(SelfSignedPrefix, StringComparison.Ordinal);

    /// <summary>WinVerifyTrust with the generic Authenticode policy. No UI. Revocation is checked for the whole chain, but
    /// only from what Windows already has cached (no network fetch while a client waits on the pipe): a certificate known
    /// to be revoked is refused; when no revocation answer is cached the signature still counts (soft fail), so a PC
    /// offline doesn't lock every client out. The file is held open without write/delete sharing while it is checked.
    /// <paramref name="allowUntrustedRoot"/>: also accept CERT_E_UNTRUSTEDROOT, the verdict for a self-signed publisher.
    /// WinVerifyTrust reaches that verdict only in its last (policy) step, after the file's hash and the signer's signature
    /// have been verified; a changed file or a broken signature fails earlier with its own error (TRUST_E_BAD_DIGEST,
    /// TRUST_E_NOSIGNATURE...), which is never accepted. Who the signer is gets pinned by the caller (public key).</summary>
    internal static unsafe bool AuthenticodeValid(string path, bool allowUntrustedRoot)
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
                fdwRevocationChecks = NativeMethods.WTD_REVOKE_WHOLECHAIN,
                dwUnionChoice = NativeMethods.WTD_CHOICE_FILE,
                pFile = (nint)(&fileInfo),
                dwStateAction = NativeMethods.WTD_STATEACTION_VERIFY,
                dwProvFlags = NativeMethods.WTD_CACHE_ONLY_URL_RETRIEVAL | NativeMethods.WTD_REVOCATION_CHECK_CHAIN,
            };
            var action = NativeMethods.GenericVerifyV2;
            var hr = NativeMethods.WinVerifyTrust(-1, ref action, ref data);
            data.dwStateAction = NativeMethods.WTD_STATEACTION_CLOSE;
            NativeMethods.WinVerifyTrust(-1, ref action, ref data);
            GC.KeepAlive(file);
            return hr is 0 or CRYPT_E_NO_REVOCATION_CHECK or CRYPT_E_REVOCATION_OFFLINE
                || (allowUntrustedRoot && hr == CERT_E_UNTRUSTEDROOT);
        }
        finally
        {
            Marshal.FreeHGlobal(pathPtr);
        }
    }

    /// <summary>
    /// Who signed the file. For a certificate that chains to a root: a value that stays the same when the publisher's
    /// certificate is renewed: the certificate's full subject name, the SHA-256 thumbprint of the root it chains to, and
    /// its enhanced key usages (Azure Trusted Signing puts a per-identity OID there). For a self-signed certificate
    /// (subject and issuer equal, nothing above it): <c>self|spki:&lt;SHA-256 of the public key&gt;|eku:...</c>, so only
    /// a file signed with the very same private key matches; a self-signed certificate anyone can make with the same name
    /// doesn't. Null when the file is unsigned or the chain can't be read. The signature itself is validated by
    /// <see cref="AuthenticodeValid"/>; this only says whose it is.
    /// </summary>
    internal static string? SignerIdentity(string path)
    {
        try
        {
#pragma warning disable SYSLIB0057 // CreateFromSignedFile is the supported way to read an Authenticode signer.
            using var signer = X509Certificate.CreateFromSignedFile(path);
#pragma warning restore SYSLIB0057
            using var cert = new X509Certificate2(signer);
            using var chain = new X509Chain();
            chain.ChainPolicy.RevocationMode = X509RevocationMode.NoCheck; // revocation is WinVerifyTrust's job
            chain.ChainPolicy.VerificationFlags = X509VerificationFlags.IgnoreNotTimeValid; // a timestamped signature outlives its cert
            chain.Build(cert);
            var ekus = cert.Extensions.OfType<X509EnhancedKeyUsageExtension>()
                .SelectMany(e => e.EnhancedKeyUsages.Cast<Oid>().Select(o => o.Value ?? ""))
                .Order(StringComparer.Ordinal).ToList();
            if (chain.ChainElements.Count == 1)
            {
                // Self-signed: the certificate is its own root. Its own signature must check out; then the key is the pin.
                var self = chain.ChainElements[0];
                if (!cert.SubjectName.RawData.AsSpan().SequenceEqual(cert.IssuerName.RawData)) return null; // issuer not found
                if (self.ChainElementStatus.Any(s => (s.Status & (X509ChainStatusFlags.NotSignatureValid | X509ChainStatusFlags.PartialChain)) != 0)) return null;
                var spki = Convert.ToHexString(SHA256.HashData(cert.PublicKey.ExportSubjectPublicKeyInfo()));
                return $"{SelfSignedPrefix}spki:{spki}|eku:{string.Join(',', ekus)}";
            }
            if (chain.ChainElements.Count < 2) return null; // no chain: no publisher to speak of
            var root = chain.ChainElements[^1].Certificate;
            if (!root.SubjectName.RawData.AsSpan().SequenceEqual(root.IssuerName.RawData)) return null; // didn't reach a root
            return $"{cert.SubjectName.Name}|root:{root.GetCertHashString(HashAlgorithmName.SHA256)}|eku:{string.Join(',', ekus)}";
        }
        catch (CryptographicException)
        {
            return null;
        }
    }

    /// <summary>Constant-time compare of two signer identities.</summary>
    internal static bool SameSigner(string a, string b) =>
        CryptographicOperations.FixedTimeEquals(System.Text.Encoding.UTF8.GetBytes(a), System.Text.Encoding.UTF8.GetBytes(b));
}
