using System.IO.Pipes;
using System.Security.AccessControl;
using System.Security.Principal;
using Spruce.Ipc;

namespace Spruce.Helper;

/// <summary>
/// Listens on \\.\pipe\CleanMyWindows.Helper.v1 with a fixed access list, checks every caller with <see cref="ClientVerifier"/>,
/// and runs one <see cref="HelperSession"/> per accepted connection.
/// Access list: SYSTEM and Administrators full control; INTERACTIVE (people signed in at the console or over Remote
/// Desktop) read/write only, which excludes creating more instances of the pipe; NETWORK denied outright, so nothing
/// arriving over SMB gets in. The first instance is created with FILE_FLAG_FIRST_PIPE_INSTANCE: if anyone else already
/// owns the name, the service refuses to start instead of sharing it.
/// </summary>
internal sealed class PipeServerHost(
    ILogger<PipeServerHost> log,
    HelperState state,
    ClientVerifier verifier,
    HelperServerContext server,
    IHostApplicationLifetime lifetime) : BackgroundService
{
    /// <summary>Concurrent connections (UI, tray, Smart Care runner...). Small on purpose.</summary>
    public const int MaxInstances = 4;
    /// <summary>Verified connections one account may hold at once (UI + tray + one more), so one signed-in user can't
    /// take every slot from the others.</summary>
    public const int MaxPerAccount = 3;
    /// <summary>Rejected connections written to the audit log per minute; past it one summary line is written instead, so
    /// a connect/reject loop can't roll the log over and erase earlier evidence.</summary>
    public const int MaxRejectionAuditsPerMinute = 20;

    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, int> _perAccount = new(StringComparer.OrdinalIgnoreCase);
    private readonly Lock _rejectGate = new();
    private DateTimeOffset _rejectWindow;
    private int _rejectCount;
    private const int BufferBytes = 64 * 1024;

    private static readonly SessionOptions Options = new();

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        NamedPipeServerStream first;
        try
        {
            first = Create(firstInstance: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            log.LogCritical(e, "Pipe {Pipe} already exists: another process holds the name. Refusing to start.", IpcConstants.PipeName);
            lifetime.StopApplication();
            return;
        }

        log.LogInformation("Spruce.Helper {Version} listening on {Pipe} (signature check {Sig}, {Tweaks} tweaks, {Junk} junk rules)",
            state.Version, IpcConstants.PipeName, verifier.RequiresSignature ? "on" : "OFF", state.Tweaks.Count, state.JunkRules.Count);

        var loops = new List<Task> { AcceptLoopAsync(first, stoppingToken) };
        for (var i = 1; i < MaxInstances; i++) loops.Add(AcceptLoopAsync(null, stoppingToken));
        await Task.WhenAll(loops).ConfigureAwait(false);
    }

    private async Task AcceptLoopAsync(NamedPipeServerStream? pipe, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            pipe ??= Create(firstInstance: false);
            try
            {
                await pipe.WaitForConnectionAsync(ct).ConfigureAwait(false);
                await ServeAsync(pipe, ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
            }
            catch (Exception e)
            {
                log.LogError(e, "Pipe connection failed");
                await Task.Delay(TimeSpan.FromMilliseconds(250), CancellationToken.None).ConfigureAwait(false);
            }
            finally
            {
                await DrainThenDisconnectAsync(pipe).ConfigureAwait(false);
                await pipe.DisposeAsync().ConfigureAwait(false);
                pipe = null;
            }
        }
    }

    /// <summary>DisconnectNamedPipe throws away unread data, so give the client up to a second to read the last
    /// reply (an "unauthorized" or "helloRequired" error) first. Bounded, so a client that never reads can't hold the slot.</summary>
    private static async Task DrainThenDisconnectAsync(NamedPipeServerStream pipe)
    {
        try
        {
            if (!pipe.IsConnected) return;
            await Task.Run(pipe.WaitForPipeDrain).WaitAsync(TimeSpan.FromSeconds(1)).ConfigureAwait(false);
        }
        catch (Exception) { /* timeout or broken pipe: disconnect anyway */ }
        try { if (pipe.IsConnected) pipe.Disconnect(); } catch (Exception) { }
    }

    private async Task ServeAsync(NamedPipeServerStream pipe, CancellationToken ct)
    {
        var verdict = verifier.Verify(pipe);
        if (!verdict.Allowed)
        {
            AuditRejection(verdict.Identity, verdict.Reason);
            await HelperSession.RejectAsync(pipe, IpcErrorCode.Unauthorized, "This program may not use the Clean My Windows helper.", ct).ConfigureAwait(false);
            return;
        }

        var account = verdict.Identity.UserSid!;
        if (_perAccount.AddOrUpdate(account, 1, (_, n) => n + 1) > MaxPerAccount)
        {
            _perAccount.AddOrUpdate(account, 0, (_, n) => n - 1);
            AuditRejection(verdict.Identity, "too many connections from this account");
            await HelperSession.RejectAsync(pipe, IpcErrorCode.Busy, "Clean My Windows is already connected too many times. Close other Clean My Windows windows and try again.", ct).ConfigureAwait(false);
            return;
        }
        try
        {
            var sys = SystemFactory.Create(verdict.Identity.UserSid);
            var handler = new HelperOperations(state, sys, new CoreEngineAdapter(state, sys, SystemFactory.Create));
            await new HelperSession(pipe, handler, server, verdict.Identity, Options).RunAsync(ct).ConfigureAwait(false);
        }
        finally
        {
            _perAccount.AddOrUpdate(account, 0, (_, n) => Math.Max(0, n - 1));
        }
    }

    private void AuditRejection(ClientIdentity who, string reason)
    {
        var now = server.Time.GetUtcNow();
        string? detail = reason;
        lock (_rejectGate)
        {
            if (now - _rejectWindow >= TimeSpan.FromMinutes(1) || now < _rejectWindow)
            {
                if (_rejectCount > MaxRejectionAuditsPerMinute)
                    server.Audit.Record(new AuditEntry(now, ClientIdentity.Unknown, 0, "connect", "rejected",
                        $"{_rejectCount - MaxRejectionAuditsPerMinute} more rejected connections in the last minute (not logged one by one)"));
                _rejectWindow = now;
                _rejectCount = 0;
            }
            if (++_rejectCount > MaxRejectionAuditsPerMinute) detail = null;
        }
        if (detail is not null) server.Audit.Record(new AuditEntry(now, who, 0, "connect", "rejected", detail));
    }

    private static NamedPipeServerStream Create(bool firstInstance) =>
        NamedPipeServerStreamAcl.Create(
            IpcConstants.PipeName,
            PipeDirection.InOut,
            MaxInstances,
            PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous | PipeOptions.WriteThrough | (firstInstance ? PipeOptions.FirstPipeInstance : PipeOptions.None),
            BufferBytes,
            BufferBytes,
            BuildSecurity(),
            HandleInheritability.None);

    internal static PipeSecurity BuildSecurity()
    {
        var system = new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null);
        var admins = new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null);
        var interactive = new SecurityIdentifier(WellKnownSidType.InteractiveSid, null);
        var network = new SecurityIdentifier(WellKnownSidType.NetworkSid, null);

        var s = new PipeSecurity();
        s.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        s.SetOwner(system);
        s.AddAccessRule(new PipeAccessRule(network, PipeAccessRights.FullControl, AccessControlType.Deny));
        s.AddAccessRule(new PipeAccessRule(system, PipeAccessRights.FullControl, AccessControlType.Allow));
        s.AddAccessRule(new PipeAccessRule(admins, PipeAccessRights.FullControl, AccessControlType.Allow));
        // ReadWrite = data + attributes + read permissions; no CreateNewInstance, no ChangePermissions, no TakeOwnership.
        s.AddAccessRule(new PipeAccessRule(interactive, PipeAccessRights.ReadWrite | PipeAccessRights.Synchronize, AccessControlType.Allow));
        return s;
    }
}
