using System.Collections.Concurrent;
using System.IO.Pipes;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Security.Principal;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Win32;
using Spruce.Core.Catalog;
using Spruce.Core.Journal;
using Spruce.Helper;
using Spruce.Ipc;
using Xunit.Abstractions;

namespace Spruce.Windows.IntegrationTests;

/// <summary>
/// The helper's named pipe, in process: the real PipeServerHost (pipe name, access list, FirstPipeInstance, accept loops),
/// the real ClientVerifier (kernel-reported client pid, process handle, image path, token) and the real HelperSession +
/// HelperOperations, talked to by HelperClient over the real NamedPipeTransport.
///
/// What this can't do, and how it is handled:
///  - The service runs as LocalSystem; here the server is the runner's elevated administrator. Its access list names
///    SYSTEM as owner, which an administrator may only assign with SeRestorePrivilege, so the test enables that
///    privilege in its own token first.
///  - The client's "served by the CleanMyWindowsHelper service" check (SCM process id) can't pass for an in-process server, so
///    the round trip connects with requirePrivilegedServer: false, and a separate test asserts that the real check
///    REFUSES this impostor server.
///  - The test host is not signed by Spruce's certificate, so the round trip uses the Debug-only dev bypass
///    (HKLM\SOFTWARE\Policies\Spruce\Helper AllowUnsignedClients = 1, read once when the verifier is built, then put
///    back at once). Release builds ignore that value, so those tests skip in Release. A separate test keeps the
///    signature check ON and asserts the unsigned helper refuses every client.
/// The pipe name is the production one (\\.\pipe\CleanMyWindows.Helper.v1): on a machine with CleanMyWindowsHelper installed and
/// running, the host refuses to start and these tests fail (never on the CI runner).
/// </summary>
public sealed class PipeTests(ITestOutputHelper output)
{
    private const string PolicyKey = @"SOFTWARE\Policies\Spruce\Helper";

    [WindowsPipeClientFact(devBypass: true)]
    public async Task Hello_round_trip_through_the_real_pipe_host_with_the_dev_bypass()
    {
        var audit = new RecordingAudit();
        await using var host = await TestHost.StartAsync(signatureCheck: false, helperExe: null, audit, output);

        await using var pipe = await NamedPipeTransport.ConnectAsync(TimeSpan.FromSeconds(10), default, IpcConstants.PipeName, requirePrivilegedServer: false);

        // The access list as the client sees it.
        var acl = pipe.GetAccessControl();
        var system = new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null);
        var network = new SecurityIdentifier(WellKnownSidType.NetworkSid, null);
        var interactive = new SecurityIdentifier(WellKnownSidType.InteractiveSid, null);
        Assert.Equal(system, acl.GetOwner(typeof(SecurityIdentifier)));
        var rules = acl.GetAccessRules(true, true, typeof(SecurityIdentifier)).Cast<PipeAccessRule>().ToList();
        Assert.Contains(rules, r => r.IdentityReference.Equals(network) && r.AccessControlType == AccessControlType.Deny);
        var inter = Assert.Single(rules, r => r.IdentityReference.Equals(interactive));
        Assert.Equal(AccessControlType.Allow, inter.AccessControlType);
        Assert.Equal((PipeAccessRights)0, inter.PipeAccessRights & (PipeAccessRights.CreateNewInstance | PipeAccessRights.ChangePermissions | PipeAccessRights.TakeOwnership));

        await using var client = new HelperClient(pipe, ownsStream: false);
        var hello = await Accepted(client, audit);
        Assert.Equal(IpcConstants.ProtocolVersion, hello.ProtocolVersion);
        Assert.Equal("0.0.0-integration-helper", hello.HelperVersion);
        Assert.Contains("holdings", hello.Capabilities);
        Assert.True(hello.Elevated);

        // A second request through the real HelperOperations / CoreEngineAdapter (an empty journal in a temp folder).
        var runs = await client.ListRunsAsync().WaitAsync(TimeSpan.FromSeconds(15));
        Assert.Empty(runs.Runs);

        // The verifier identified this very process, from the kernel's pid and its token.
        var open = Assert.Single(audit.Entries, e => e.Op == "connect" && e.Phase == "open");
        Assert.Equal(Environment.ProcessId, open.Client.ProcessId);
        Assert.Equal(TestEnv.CurrentUserSid, open.Client.UserSid);
        Assert.True(open.Client.IsAdmin);
        Assert.Equal(Environment.ProcessPath, open.Client.ImagePath, StringComparer.OrdinalIgnoreCase);
    }

    [WindowsPipeClientFact(devBypass: true)]
    public async Task Client_refuses_a_pipe_not_served_by_the_helper_service()
    {
        await using var host = await TestHost.StartAsync(signatureCheck: false, helperExe: null, new RecordingAudit(), output);

        // This in-process server owns the pipe as SYSTEM (so the owner check passes) but is not the CleanMyWindowsHelper service.
        var e = await Assert.ThrowsAsync<HelperException>(() =>
            NamedPipeTransport.ConnectClientAsync("0.0.0-integration", TimeSpan.FromSeconds(10), default));
        Assert.Equal(IpcErrorCode.Unauthorized, e.Code);
        output.WriteLine(e.Message);
    }

    [WindowsPipeClientFact]
    public async Task Signature_check_on_with_an_unsigned_helper_refuses_every_client()
    {
        var audit = new RecordingAudit();
        // The unsigned Spruce.Helper.dll stands in for the helper's own image: no signer, so no client can match it.
        await using var host = await TestHost.StartAsync(signatureCheck: true, helperExe: typeof(PipeServerHost).Assembly.Location, audit, output);

        await using var pipe = await NamedPipeTransport.ConnectAsync(TimeSpan.FromSeconds(10), default, IpcConstants.PipeName, requirePrivilegedServer: false);
        await using var client = new HelperClient(pipe, ownsStream: false);
        var e = await Assert.ThrowsAsync<HelperException>(() => client.HelloAsync("0.0.0-integration").WaitAsync(TimeSpan.FromSeconds(15)));
        Assert.Equal(IpcErrorCode.Unauthorized, e.Code);
        // Refused for the reason under test, not an earlier check (an unreadable account once made this pass vacuously).
        var rejected = Assert.Single(audit.Entries, a => a.Op == "connect" && a.Phase == "rejected");
        output.WriteLine("rejected: " + rejected.Detail);
        Assert.Contains("Helper is unsigned", rejected.Detail);
        Assert.Equal(Environment.ProcessId, rejected.Client.ProcessId);
        Assert.Equal(TestEnv.CurrentUserSid, rejected.Client.UserSid);
    }

    [WindowsPipeClientFact]
    public async Task Signature_check_on_accepts_a_client_signed_like_the_helper()
    {
        // Real WinVerifyTrust + signer thumbprint compare: the test host's own (Microsoft-signed) image plays both the
        // helper's image and the client's, so their signers match.
        var self = Environment.ProcessPath!;
        if (!IsAuthenticodeSigned(self))
        {
            output.WriteLine($"{self} is not Authenticode-signed here: the positive signature path is not exercised.");
            return;
        }
        var audit = new RecordingAudit();
        await using var host = await TestHost.StartAsync(signatureCheck: true, helperExe: self, audit, output);

        await using var pipe = await NamedPipeTransport.ConnectAsync(TimeSpan.FromSeconds(10), default, IpcConstants.PipeName, requirePrivilegedServer: false);
        await using var client = new HelperClient(pipe, ownsStream: false);
        var hello = await Accepted(client, audit);
        Assert.Equal(IpcConstants.ProtocolVersion, hello.ProtocolVersion);
    }

    /// <summary>Hello that is expected to be accepted. A refusal fails with the verifier's own reason (from the audit
    /// log) instead of the bare "may not use the Spruce helper" the client is told.</summary>
    private async Task<HelloResult> Accepted(HelperClient client, RecordingAudit audit)
    {
        try
        {
            return await client.HelloAsync("0.0.0-integration").WaitAsync(TimeSpan.FromSeconds(15));
        }
        catch (HelperException e)
        {
            var reasons = string.Join(" | ", audit.Entries.Where(a => a.Phase == "rejected").Select(a => a.Detail));
            output.WriteLine($"refused: {e.Message} verifier: {reasons}");
            Assert.Fail($"The helper refused this client ({e.Code}). Verifier: {reasons}");
            throw;
        }
    }

    [WindowsNetworkLogonFact]
    public async Task A_network_logon_is_refused_at_the_pipe()
    {
        // The access list denies NETWORK before Administrators is even looked at, so an elevated administrator over SSH
        // gets nowhere near the verifier: the client is told so in plain words, and the helper sees no connection.
        var audit = new RecordingAudit();
        await using var host = await TestHost.StartAsync(signatureCheck: true, helperExe: null, audit, output);

        var e = await Assert.ThrowsAsync<HelperException>(() =>
            NamedPipeTransport.ConnectAsync(TimeSpan.FromSeconds(10), default, IpcConstants.PipeName, requirePrivilegedServer: false));
        Assert.Equal(IpcErrorCode.Unauthorized, e.Code);
        Assert.Contains("remote shells such as SSH are refused", e.Message);
        output.WriteLine(e.Message);
        Assert.DoesNotContain(audit.Entries, a => a.Op == "connect");
    }

    private static bool IsAuthenticodeSigned(string path)
    {
        try
        {
#pragma warning disable SYSLIB0057 // the same API the helper uses to read the signer
            using var signer = X509Certificate.CreateFromSignedFile(path);
#pragma warning restore SYSLIB0057
            return true;
        }
        catch (CryptographicException) { return false; }
    }

    // ---- the in-process host ----

    private sealed class TestHost : IAsyncDisposable
    {
        private readonly PipeServerHost _host;
        private readonly TestLifetime _lifetime;
        private readonly TempDir _journal;

        private TestHost(PipeServerHost host, TestLifetime lifetime, TempDir journal)
        {
            _host = host;
            _lifetime = lifetime;
            _journal = journal;
        }

        public static async Task<TestHost> StartAsync(bool signatureCheck, string? helperExe, RecordingAudit audit, ITestOutputHelper output)
        {
            Assert.True(NativeTestOps.EnablePrivilege("SeRestorePrivilege"), "SeRestorePrivilege is needed to give the pipe its SYSTEM owner");
            var journal = new TempDir();
            var state = new HelperState(new CatalogBundle(Array.Empty<TweakDefinition>(), Array.Empty<JunkRule>()),
                new UndoJournal(journal.Path), "0.0.0-integration-helper");
            var installRoot = Path.GetDirectoryName(Environment.ProcessPath)!;
            ClientVerifier verifier;
            using (Policy(allowUnsigned: !signatureCheck))
                verifier = new ClientVerifier(installRoot, helperExe, NullLogger<ClientVerifier>.Instance);
            Assert.Equal(signatureCheck, verifier.RequiresSignature);
            output.WriteLine($"client image {Environment.ProcessPath}; install root {installRoot}; signature check {verifier.RequiresSignature}");

            var lifetime = new TestLifetime();
            var host = new PipeServerHost(NullLogger<PipeServerHost>.Instance, state, verifier, new HelperServerContext(audit), lifetime);
            await host.StartAsync(CancellationToken.None);
            await Task.Delay(200);
            if (lifetime.StopRequested || host.ExecuteTask is { IsCompleted: true })
            {
                var why = host.ExecuteTask?.Exception?.GetBaseException().Message ?? "the pipe name is taken (is CleanMyWindowsHelper installed?)";
                await host.StopAsync(CancellationToken.None);
                journal.Dispose();
                Assert.Fail("PipeServerHost did not start: " + why);
            }
            return new TestHost(host, lifetime, journal);
        }

        public async ValueTask DisposeAsync()
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(20));
            await _host.StopAsync(cts.Token);
            _host.Dispose();
            _journal.Dispose();
            Assert.False(_lifetime.StopRequested, "the host asked the application to stop");
        }
    }

    /// <summary>Sets (or clears) the Debug-only AllowUnsignedClients policy for the duration, then restores exactly
    /// what was there: the value, and the keys if this created them.</summary>
    private static IDisposable Policy(bool allowUnsigned)
    {
        var createdKeys = new List<string>();
        foreach (var k in new[] { @"SOFTWARE\Policies\Spruce", PolicyKey })
        {
            using var existing = Registry.LocalMachine.OpenSubKey(k, writable: false);
            if (existing is null) createdKeys.Add(k);
        }
        using var key = Registry.LocalMachine.CreateSubKey(PolicyKey, writable: true);
        var prior = key.GetValue("AllowUnsignedClients");
        var priorKind = prior is null ? RegistryValueKind.Unknown : key.GetValueKind("AllowUnsignedClients");
        if (allowUnsigned) key.SetValue("AllowUnsignedClients", 1, RegistryValueKind.DWord);
        else key.DeleteValue("AllowUnsignedClients", throwOnMissingValue: false);
        return new Restore(() =>
        {
            using (var k = Registry.LocalMachine.OpenSubKey(PolicyKey, writable: true))
            {
                if (k is not null)
                {
                    if (prior is null) k.DeleteValue("AllowUnsignedClients", throwOnMissingValue: false);
                    else k.SetValue("AllowUnsignedClients", prior, priorKind);
                }
            }
            for (var i = createdKeys.Count - 1; i >= 0; i--)
                Registry.LocalMachine.DeleteSubKey(createdKeys[i], throwOnMissingSubKey: false);
        });
    }

    private sealed class Restore(Action undo) : IDisposable
    {
        public void Dispose() => undo();
    }

    private sealed class TestLifetime : IHostApplicationLifetime
    {
        private readonly CancellationTokenSource _started = new(), _stopping = new(), _stopped = new();
        public CancellationToken ApplicationStarted => _started.Token;
        public CancellationToken ApplicationStopping => _stopping.Token;
        public CancellationToken ApplicationStopped => _stopped.Token;
        public bool StopRequested { get; private set; }
        public void StopApplication() => StopRequested = true;
    }

    internal sealed class RecordingAudit : IHelperAuditLog
    {
        private readonly ConcurrentQueue<AuditEntry> _entries = new();
        public IReadOnlyList<AuditEntry> Entries => _entries.ToArray();
        public void Record(AuditEntry entry) => _entries.Enqueue(entry);
    }
}
