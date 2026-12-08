namespace Spruce.Ipc;

/// <summary>Error codes carried by <see cref="ErrorMessage"/>. Sent as camelCase strings.</summary>
public enum IpcErrorCode
{
    /// <summary>Request was well-formed JSON but broke a rule (bad id format, too many ids, id &lt;= 0, duplicate id).</summary>
    BadRequest,
    /// <summary>The "op" value is not one this helper knows.</summary>
    UnknownOp,
    /// <summary>Frame body is not valid JSON for its op.</summary>
    MalformedJson,
    /// <summary>Length prefix above the limit. The connection is closed after this error (the stream can no longer be trusted).</summary>
    FrameTooLarge,
    /// <summary>Length prefix of zero, or the stream ended inside a frame.</summary>
    MalformedFrame,
    /// <summary>First request on a connection must be hello.</summary>
    HelloRequired,
    VersionMismatch,
    /// <summary>Client process failed the identity check. Sent once, then the connection is closed.</summary>
    Unauthorized,
    RateLimited,
    /// <summary>Another changing operation is running (one at a time, across all clients).</summary>
    Busy,
    TooManyInFlight,
    /// <summary>An id is not in the catalog, a run id or scan token is unknown, or an item id is not part of the scan.</summary>
    NotFound,
    /// <summary>Scan token older than its time limit, or already used.</summary>
    Expired,
    /// <summary>Allowed op, refused target (Expert item without Expert mode, protected Store app).</summary>
    NotAllowed,
    /// <summary>This helper build cannot do that op yet.</summary>
    Unsupported,
    Cancelled,
    /// <summary>A restore point was required and Windows could not make one. Nothing was changed.
    /// Ask the user, then resend with continueWithoutRestorePoint = true.</summary>
    RestorePointFailed,
    /// <summary>The operation ran and failed.</summary>
    Failed,
    /// <summary>Unexpected fault inside the helper. Details go to the helper journal, not the client.</summary>
    Internal,
    /// <summary>Client side only: the connection closed before a reply arrived.</summary>
    Disconnected,
}

/// <summary>Thrown on the client when the helper answers with an error, and inside the helper to reply with a specific code.</summary>
public class HelperException(IpcErrorCode code, string message) : Exception(message)
{
    public IpcErrorCode Code { get; } = code;

    /// <summary>The trace id of the request this error answered (client side), for the logs. Never shown to people.</summary>
    public string? TraceId { get; set; }

    public override string ToString() => TraceId is null ? base.ToString() : $"{base.ToString()}{Environment.NewLine}   (helper trace {TraceId})";
}

/// <summary>Framing or parsing failure. <see cref="RequestId"/> is filled when it could be read from the broken frame.</summary>
public sealed class IpcProtocolException(IpcErrorCode code, string message, long requestId = 0) : HelperException(code, message)
{
    public long RequestId { get; } = requestId;
}
