using System.Buffers;
using System.Buffers.Binary;

namespace Spruce.Ipc;

/// <summary>Framing: 4-byte little-endian signed length, then that many bytes of UTF-8 JSON.
/// Length must be 1..maxBytes. A reader never allocates more than maxBytes, whatever the prefix says.</summary>
public static class FrameCodec
{
    /// <summary>Reads one frame body. Returns null on a clean end of stream (before any header byte).
    /// Throws <see cref="IpcProtocolException"/>: FrameTooLarge (stream is then desynchronised: close it) or MalformedFrame.</summary>
    public static async ValueTask<byte[]?> ReadFrameAsync(Stream stream, int maxBytes, CancellationToken ct)
    {
        var header = new byte[IpcConstants.HeaderBytes];
        var got = await stream.ReadAtLeastAsync(header, header.Length, throwOnEndOfStream: false, ct).ConfigureAwait(false);
        if (got == 0) return null;
        if (got < header.Length)
            throw new IpcProtocolException(IpcErrorCode.MalformedFrame, "Stream ended inside a frame header.");

        var length = BinaryPrimitives.ReadInt32LittleEndian(header);
        if (length <= 0)
            throw new IpcProtocolException(IpcErrorCode.MalformedFrame, $"Invalid frame length {length}.");
        if (length > maxBytes)
            throw new IpcProtocolException(IpcErrorCode.FrameTooLarge, $"Frame of {length} bytes is over the {maxBytes}-byte limit.");

        var body = new byte[length];
        got = await stream.ReadAtLeastAsync(body, length, throwOnEndOfStream: false, ct).ConfigureAwait(false);
        if (got < length)
            throw new IpcProtocolException(IpcErrorCode.MalformedFrame, "Stream ended inside a frame body.");
        return body;
    }

    /// <summary>Writes header and body in one write, then flushes. Callers serialise writes (one writer at a time).</summary>
    public static async ValueTask WriteFrameAsync(Stream stream, ReadOnlyMemory<byte> body, int maxBytes, CancellationToken ct)
    {
        if (body.Length == 0) throw new ArgumentException("Empty frame.", nameof(body));
        if (body.Length > maxBytes)
            throw new IpcProtocolException(IpcErrorCode.FrameTooLarge, $"Refusing to send a {body.Length}-byte frame (limit {maxBytes}).");

        var total = IpcConstants.HeaderBytes + body.Length;
        var buffer = ArrayPool<byte>.Shared.Rent(total);
        try
        {
            BinaryPrimitives.WriteInt32LittleEndian(buffer, body.Length);
            body.Span.CopyTo(buffer.AsSpan(IpcConstants.HeaderBytes));
            await stream.WriteAsync(buffer.AsMemory(0, total), ct).ConfigureAwait(false);
            await stream.FlushAsync(ct).ConfigureAwait(false);
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    public static ValueTask WriteMessageAsync(Stream stream, HelperMessage message, int maxBytes, CancellationToken ct) =>
        WriteFrameAsync(stream, IpcSerializer.Serialize(message), maxBytes, ct);
}
