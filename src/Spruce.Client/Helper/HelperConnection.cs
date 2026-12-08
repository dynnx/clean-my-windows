using System.Text.RegularExpressions;
using Spruce.Ipc;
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
}

/// <summary>The helper isn't installed, isn't running, or refused this app.</summary>
public sealed class HelperUnavailableException(string message, Exception? inner = null) : InvalidOperationException(message, inner);

public sealed class HelperConnection : IHelperConnection
{
    private readonly Func<CancellationToken, Task<(HelperClient Client, HelloResult Hello)>> _connect;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private HelperClient? _client;
    private HelloResult? _hello;
    private bool _disposed;

    public HelperConnection(Func<CancellationToken, Task<(HelperClient Client, HelloResult Hello)>> connect) => _connect = connect;

    /// <summary>The real named pipe (\\.\pipe\CleanMyWindows.Helper.v1), checked on Windows: owned by SYSTEM or Administrators
    /// and served by the CleanMyWindowsHelper service's process. Debug builds only: SPRUCE_DEV_HELPER=1 drops the second check
    /// for a helper run by hand (Helper/DevHelper.cs); Release builds have no such switch.</summary>
    public static HelperConnection ForPipe(ClientOptions options) =>
        new(ct =>
        {
#if DEBUG
            if (DevHelper.Enabled) return DevHelper.ConnectClientAsync(options, ct);
#endif
            return NamedPipeTransport.ConnectClientAsync(options.ClientVersion, options.ConnectTimeout, ct, options.PipeName);
        });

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
            try
            {
                var (client, hello) = await _connect(ct).ConfigureAwait(false);
                _client = client;
                _hello = hello;
                return client;
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch (Exception e) when (e is HelperException or IOException or TimeoutException or UnauthorizedAccessException or OperationCanceledException)
            {
                throw HelperErrors.Unavailable(e);
            }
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
    public const string UnavailableText =
        "The Clean My Windows helper isn't running, so Clean My Windows can't make changes right now. Reinstall Clean My Windows or start the \"Clean My Windows Helper\" service.";

    public static HelperUnavailableException Unavailable(Exception inner) => new(UnavailableText, inner);

    public static InvalidOperationException ToUser(HelperException e) => e.Code switch
    {
        IpcErrorCode.Busy => new InvalidOperationException("Clean My Windows is already making another change. Try again when it finishes.", e),
        IpcErrorCode.RestorePointFailed => new RestorePointFailedException(
            "Windows couldn't make a restore point, so nothing was changed. Turn on System Protection for your system drive and try again.", e),
        IpcErrorCode.Expired => new InvalidOperationException("These results are too old to act on. Scan again first.", e),
        IpcErrorCode.RateLimited or IpcErrorCode.TooManyInFlight => new InvalidOperationException("Clean My Windows is busy. Try again in a moment.", e),
        IpcErrorCode.VersionMismatch => new HelperUnavailableException("The Clean My Windows helper is a different version. Reinstall Clean My Windows to fix this.", e),
        IpcErrorCode.Unauthorized or IpcErrorCode.Disconnected or IpcErrorCode.HelloRequired => Unavailable(e),
        IpcErrorCode.Unsupported => new InvalidOperationException("This version of the Clean My Windows helper can't do that yet.", e),
        IpcErrorCode.Internal => new InvalidOperationException("Something went wrong in the Clean My Windows helper. Nothing more was changed.", e),
        IpcErrorCode.NotAllowed when ElevationReason(e.Message) is { } why => new ElevationRequiredException(why, e),
        _ => new InvalidOperationException(string.IsNullOrWhiteSpace(e.Message) ? "That didn't work." : e.Message, e),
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
        return why.Length > 0 ? why : "This change needs you to confirm as an administrator.";
    }

    [GeneratedRegex(@"\s*Run (Clean My Windows|Spruce) as administrator(,)? and try again\.?\s*$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex RunAsAdministrator();
}

/// <summary>A change needed a restore point and Windows couldn't make one. Nothing was changed.</summary>
public sealed class RestorePointFailedException(string message, Exception? inner = null) : InvalidOperationException(message, inner);
