using System.Text.RegularExpressions;
using Spruce.Ipc;
using Spruce.Presentation.Infrastructure;
using Spruce.Presentation.Services;

namespace Spruce.Client.Helper;

/// <summary>One shared connection to Spruce.Helper. Connects on first use, and again after the helper restarts.
/// Every call goes through <see cref="CallAsync{T}"/>, which turns transport and helper errors into plain
/// <see cref="HelperUnavailableException"/> / <see cref="InvalidOperationException"/> messages the view-models can show.</summary>
public interface IHelperConnection : IAsyncDisposable
{
    /// <summary>Runs one helper call. A dropped connection is reopened on the next call (never retried mid-call,
    /// because a changing operation may already have run).</summary>
    Task<T> CallAsync<T>(Func<HelperClient, CancellationToken, Task<T>> call, CancellationToken ct);

    /// <summary>The helper's hello (capabilities, version). Connects if needed.</summary>
    Task<HelloResult> HelloAsync(CancellationToken ct);

    /// <summary>Forgets the last failed connect, so the next call tries the pipe at once instead of failing until the
    /// back-off ends. Called when the app has just seen the helper running (it was started, or a re-check found it).</summary>
    Task ForgetFailureAsync(CancellationToken ct = default);
}

/// <summary>The helper isn't installed, isn't running, or refused this app.</summary>
public sealed class HelperUnavailableException(string message, Exception? inner = null) : HelperNeededException(message, inner);

/// <summary>The helper is known to be missing (not installed, or stopped) for this run of the app: every call fails at
/// once with <see cref="HelperUnavailableException"/> instead of waiting for a pipe that isn't there. Reads fall back to
/// what this process can see; changes that need the helper open the helper sheet. A started helper is picked up by the
/// restart that the sheet offers.</summary>
public sealed class OfflineHelperConnection(string message) : IHelperConnection
{
    public Task<T> CallAsync<T>(Func<HelperClient, CancellationToken, Task<T>> call, CancellationToken ct) =>
        Task.FromException<T>(new HelperUnavailableException(message));

    public Task<HelloResult> HelloAsync(CancellationToken ct) => Task.FromException<HelloResult>(new HelperUnavailableException(message));

    public Task ForgetFailureAsync(CancellationToken ct = default) => Task.CompletedTask;

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}

/// <summary>The live connection. After a failed connect it waits <see cref="RetryAfter"/> before trying again: calls in
/// that time fail at once with the same <see cref="HelperUnavailableException"/> instead of each waiting for the pipe's
/// timeout. The first call after it tries again, so a helper that comes up later is picked up without a restart.</summary>
public sealed class HelperConnection : IHelperConnection
{
    /// <summary>How long calls fail at once after a failed connect.</summary>
    public static readonly TimeSpan RetryAfter = TimeSpan.FromSeconds(20);

    private readonly Func<CancellationToken, Task<(HelperClient Client, HelloResult Hello)>> _connect;
    private readonly TimeProvider _time;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private HelperClient? _client;
    private HelloResult? _hello;
    private HelperUnavailableException? _lastFailure;
    private DateTimeOffset _retryAt;
    private bool _disposed;

    public HelperConnection(Func<CancellationToken, Task<(HelperClient Client, HelloResult Hello)>> connect, TimeProvider? time = null)
    {
        _connect = connect;
        _time = time ?? TimeProvider.System;
    }

    /// <summary>The real named pipe (\\.\pipe\CleanMyWindows.Helper.v1), checked on Windows: owned by SYSTEM or Administrators
    /// and served by the CleanMyWindowsHelper service's process. Debug builds only: SPRUCE_DEV_HELPER=1 drops the second check
    /// for a helper run by hand (Helper/DevHelper.cs); Release builds have no such switch.</summary>
    public static HelperConnection ForPipe(ClientOptions options, TimeProvider? time = null) =>
        new(ct =>
        {
#if DEBUG
            if (DevHelper.Enabled) return DevHelper.ConnectClientAsync(options, ct);
#endif
            return NamedPipeTransport.ConnectClientAsync(options.ClientVersion, options.ConnectTimeout, ct, options.PipeName);
        }, time);

    public async Task<HelloResult> HelloAsync(CancellationToken ct)
    {
        await GetClientAsync(ct).ConfigureAwait(false);
        return _hello!;
    }

    public async Task<T> CallAsync<T>(Func<HelperClient, CancellationToken, Task<T>> call, CancellationToken ct)
    {
        var client = await GetClientAsync(ct).ConfigureAwait(false);
        try
        {
            return await call(client, ct).ConfigureAwait(false);
        }
        catch (HelperException e) when (e.Code is IpcErrorCode.Disconnected or IpcErrorCode.Unauthorized)
        {
            await DropAsync(client).ConfigureAwait(false);
            throw HelperErrors.Unavailable(e);
        }
        catch (HelperException e)
        {
            throw HelperErrors.ToUser(e);
        }
    }

    private async Task<HelperClient> GetClientAsync(CancellationToken ct)
    {
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_client is { } c && !c.Completion.IsCompleted) return c;
            if (_client is { } old)
            {
                _client = null;
                await old.DisposeAsync().ConfigureAwait(false);
            }
            // A connect failed a moment ago: fail at once rather than wait for the pipe again.
            if (_lastFailure is { } last && _time.GetUtcNow() < _retryAt)
                throw new HelperUnavailableException(last.Message, last.InnerException);
            try
            {
                var (client, hello) = await _connect(ct).ConfigureAwait(false);
                _client = client;
                _hello = hello;
                _lastFailure = null;
                return client;
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch (Exception e) when (e is HelperException or IOException or TimeoutException or UnauthorizedAccessException or OperationCanceledException)
            {
                var failure = HelperErrors.Unavailable(e);
                _lastFailure = failure;
                _retryAt = _time.GetUtcNow() + RetryAfter;
                throw failure;
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>Waits for a connect in progress (its failure is forgotten too), then clears the back-off.</summary>
    public async Task ForgetFailureAsync(CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            _lastFailure = null;
            _retryAt = default;
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task DropAsync(HelperClient client)
    {
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (ReferenceEquals(_client, client)) _client = null;
        }
        finally
        {
            _gate.Release();
        }
        await client.DisposeAsync().ConfigureAwait(false);
    }

    public async ValueTask DisposeAsync()
    {
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (_disposed) return;
            _disposed = true;
            if (_client is { } c) await c.DisposeAsync().ConfigureAwait(false);
            _client = null;
        }
        finally
        {
            _gate.Release();
        }
    }
}

/// <summary>Turns helper error codes into sentences for the UI. The helper's own message is kept when it is already
/// written for people (NotAllowed, NotFound, Failed).</summary>
public static partial class HelperErrors
{
    public static string UnavailableText => L.T("HelperErrUnavailable");

    public static HelperUnavailableException Unavailable(Exception inner) => new(UnavailableText, inner);

    public static InvalidOperationException ToUser(HelperException e) => e.Code switch
    {
        IpcErrorCode.Busy => new InvalidOperationException(L.T("HelperErrBusy"), e),
        IpcErrorCode.RestorePointFailed => new RestorePointFailedException(L.T("HelperErrRestorePoint"), e),
        IpcErrorCode.Expired => new InvalidOperationException(L.T("CleanResultsTooOld"), e),
        IpcErrorCode.RateLimited or IpcErrorCode.TooManyInFlight => new InvalidOperationException(L.T("HelperErrRateLimited"), e),
        IpcErrorCode.VersionMismatch => new HelperUnavailableException(L.T("HelperErrVersionMismatch"), e),
        IpcErrorCode.Unauthorized or IpcErrorCode.Disconnected or IpcErrorCode.HelloRequired => Unavailable(e),
        IpcErrorCode.Unsupported => new InvalidOperationException(L.T("HelperErrUnsupported"), e),
        IpcErrorCode.Internal => new InvalidOperationException(L.T("HelperErrInternal"), e),
        IpcErrorCode.NotAllowed when ElevationReason(e.Message) is { } why => new ElevationRequiredException(why, e),
        _ => new InvalidOperationException(string.IsNullOrWhiteSpace(e.Message) ? L.T("HelperErrDidntWork") : e.Message, e),
    };
}

public static partial class HelperErrors
{
    /// <summary>The helper's "needs elevation" refusals (HelperPolicy.NeedsElevation*: machine-wide tweaks and their
    /// undo, maintenance, junk that is deleted rather than held, removing threats) all end in "Run Clean My Windows as
    /// administrator and try again." Returns the sentence before that (why it's needed), or null for any other refusal
    /// (a standard account's "only an administrator can change this" stays a plain NotAllowed).</summary>
    public static string? ElevationReason(string? message)
    {
        if (string.IsNullOrWhiteSpace(message)) return null;
        var m = RunAsAdministrator().Match(message);
        if (!m.Success) return null;
        var why = message[..m.Index].Trim();
        return why.Length > 0 ? why : L.T("HelperErrConfirmAdmin");
    }

    [GeneratedRegex(@"\s*Run (Clean My Windows|Spruce) as administrator(,)? and try again\.?\s*$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex RunAsAdministrator();
}

/// <summary>A change needed a restore point and Windows couldn't make one. Nothing was changed.</summary>
public sealed class RestorePointFailedException(string message, Exception? inner = null) : InvalidOperationException(message, inner);
