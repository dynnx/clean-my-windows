namespace Spruce.Ipc;

/// <summary>Who is on the other end of a connection, as established by the transport before any request is read.
/// UserSid is the caller's account (from its token): the helper uses it so per-user settings land in that user's hive.
/// IsAdmin: the account is a member of Administrators (elevated or not), read from its token by the transport. Anything
/// that changes the machine for every user requires it.</summary>
/// <summary>IsAdmin: the account is in Administrators (an unelevated admin included: checked on its linked full token,
/// never inferred from a split token alone, since Backup Operators and other privileged groups get split tokens too).
/// IsElevated: the client process itself runs with that full token (it went through a UAC prompt). Expert changes and
/// skipping the restore point need IsElevated: an unelevated admin process can be driven by any program at the same
/// integrity level, so without it the helper would be a silent UAC bypass.</summary>
public sealed record ClientIdentity(int ProcessId, string? ImagePath, string? UserName, string? UserSid = null, bool IsAdmin = false, bool IsElevated = false)
{
    public static readonly ClientIdentity Unknown = new(0, null, null);
}

/// <summary>Progress as a handler reports it; the session adds the request id and throttles.</summary>
public readonly record struct OperationProgress(double? Fraction, string? Stage = null, string? Detail = null);

/// <summary>Everything a handler gets besides the request itself.</summary>
public sealed record RequestContext(ClientIdentity Client, IProgress<OperationProgress> Progress, CancellationToken CancellationToken);

/// <summary>Implements the operations. The session has already checked the request shape, hello, rate and the
/// one-change-at-a-time rule. Throw <see cref="HelperException"/> to reply with a specific error code.</summary>
public interface IHelperHandler
{
    Task<HelperResult> HandleAsync(HelperRequest request, RequestContext context);
}

/// <summary>One line in the helper's journal. Detail holds the request JSON (ids only, never secrets) or the outcome.
/// TraceId is the client's trace id for the request (<see cref="HelperRequest.TraceId"/>), when it sent one.</summary>
public sealed record AuditEntry(DateTimeOffset TimeUtc, ClientIdentity Client, long RequestId, string Op, string Phase, string? Detail,
    string? TraceId = null);

public interface IHelperAuditLog
{
    void Record(AuditEntry entry);
}

public sealed class NullAuditLog : IHelperAuditLog
{
    public static readonly NullAuditLog Instance = new();
    public void Record(AuditEntry entry) { }
}

/// <summary>State shared by every connection of one helper process.</summary>
public sealed class HelperServerContext(IHelperAuditLog audit, TimeProvider? time = null)
{
    /// <summary>Held while a changing operation runs. Only one at a time, across all clients.</summary>
    public SemaphoreSlim MutationGate { get; } = new(1, 1);
    public IHelperAuditLog Audit { get; } = audit;
    public TimeProvider Time { get; } = time ?? TimeProvider.System;
}

public sealed record SessionOptions
{
    public int MaxRequestFrameBytes { get; init; } = IpcConstants.MaxRequestFrameBytes;
    public int MaxInFlight { get; init; } = 8;
    /// <summary>Token bucket: burst size and steady requests per second.</summary>
    public int RateBurst { get; init; } = 30;
    public double RatePerSecond { get; init; } = 10;
    /// <summary>After this many rate-limit rejections in a row the connection is closed.</summary>
    public int MaxConsecutiveRejections { get; init; } = 50;
    /// <summary>Hello must arrive within this time or the connection is closed.</summary>
    public TimeSpan HelloTimeout { get; init; } = TimeSpan.FromSeconds(10);
    /// <summary>Minimum gap between progress events for one request (final 100% and stage changes always go out).</summary>
    public TimeSpan ProgressInterval { get; init; } = TimeSpan.FromMilliseconds(50);
    /// <summary>Outbound queue length; progress beyond it is dropped (results never are).</summary>
    public int MaxQueuedProgress { get; init; } = 256;
    /// <summary>Results and errors waiting to be written. A client that keeps sending but stops reading would otherwise
    /// grow the helper's (SYSTEM's) memory without limit; past this the connection is closed.</summary>
    public int MaxQueuedReplies { get; init; } = 512;
    /// <summary>One frame write may take this long; a client that stops reading is disconnected, freeing its slot.</summary>
    public TimeSpan WriteTimeout { get; init; } = TimeSpan.FromSeconds(30);
    /// <summary>After hello, a connection with nothing running that sends nothing for this long is closed, freeing one of
    /// the helper's few pipe instances. The client reconnects on its next call. Infinite or zero = never.</summary>
    public TimeSpan IdleTimeout { get; init; } = TimeSpan.FromMinutes(15);
}

/// <summary>Token bucket used per connection.</summary>
public sealed class TokenBucket(int burst, double perSecond, TimeProvider time)
{
    private double _tokens = burst;
    private long _last = time.GetTimestamp();
    private readonly Lock _lock = new();

    public bool TryTake()
    {
        lock (_lock)
        {
            var now = time.GetTimestamp();
            _tokens = Math.Min(burst, _tokens + time.GetElapsedTime(_last, now).TotalSeconds * perSecond);
            _last = now;
            if (_tokens < 1) return false;
            _tokens -= 1;
            return true;
        }
    }
}
