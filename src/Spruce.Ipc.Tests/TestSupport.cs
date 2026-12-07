using System.Collections.Concurrent;
using System.IO.Pipelines;

namespace Spruce.Ipc.Tests;

/// <summary>One side of an in-memory full-duplex pipe.</summary>
internal sealed class DuplexStream(Stream readSide, Stream writeSide) : Stream
{
    public static (DuplexStream A, DuplexStream B) CreatePair()
    {
        var ab = new Pipe();
        var ba = new Pipe();
        return (new DuplexStream(ba.Reader.AsStream(), ab.Writer.AsStream()),
                new DuplexStream(ab.Reader.AsStream(), ba.Writer.AsStream()));
    }

    public override bool CanRead => true;
    public override bool CanWrite => true;
    public override bool CanSeek => false;
    public override long Length => throw new NotSupportedException();
    public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
    public override void Flush() => writeSide.Flush();
    public override Task FlushAsync(CancellationToken ct) => writeSide.FlushAsync(ct);
    public override int Read(byte[] buffer, int offset, int count) => readSide.Read(buffer, offset, count);
    public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default) => readSide.ReadAsync(buffer, ct);
    public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken ct) => readSide.ReadAsync(buffer, offset, count, ct);
    public override void Write(byte[] buffer, int offset, int count) => writeSide.Write(buffer, offset, count);
    public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken ct = default) => writeSide.WriteAsync(buffer, ct);
    public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken ct) => writeSide.WriteAsync(buffer, offset, count, ct);
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            writeSide.Dispose();
            readSide.Dispose();
        }
        base.Dispose(disposing);
    }
}

internal sealed class RecordingAudit : IHelperAuditLog
{
    public ConcurrentQueue<AuditEntry> Entries { get; } = new();
    public void Record(AuditEntry entry) => Entries.Enqueue(entry);
}

/// <summary>Handler whose behaviour each test supplies. Hello is answered automatically.</summary>
internal sealed class DelegateHandler(Func<HelperRequest, RequestContext, Task<HelperResult>> body) : IHelperHandler
{
    public Task<HelperResult> HandleAsync(HelperRequest request, RequestContext context) => request is HelloRequest
        ? Task.FromResult<HelperResult>(new HelloResult(IpcConstants.ProtocolVersion, "test", ["tweaks", "junk"], false))
        : body(request, context);
}

/// <summary>Progress sink that records synchronously, in arrival order.</summary>
internal sealed class SyncProgress(ConcurrentQueue<ProgressMessage> sink) : IProgress<ProgressMessage>
{
    public void Report(ProgressMessage value) => sink.Enqueue(value);
}

/// <summary>Async barrier: every participant waits until all have arrived, then the next phase starts.</summary>
internal sealed class AsyncBarrier(int participants)
{
    private readonly Lock _lock = new();
    private int _arrived;
    private TaskCompletionSource _phase = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public Task SignalAndWaitAsync()
    {
        lock (_lock)
        {
            var phase = _phase;
            if (++_arrived == participants)
            {
                _arrived = 0;
                _phase = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                phase.SetResult();
            }
            return phase.Task;
        }
    }
}

/// <summary>A running session on one end of an in-memory pipe, with the other end exposed.</summary>
internal sealed class Harness : IAsyncDisposable
{
    public DuplexStream ClientSide { get; }
    public Task ServerTask { get; }
    public RecordingAudit Audit { get; } = new();
    public HelperServerContext Server { get; }
    private readonly CancellationTokenSource _stop = new();

    public Harness(IHelperHandler handler, SessionOptions? options = null, HelperServerContext? shared = null)
    {
        var (client, server) = DuplexStream.CreatePair();
        ClientSide = client;
        Server = shared ?? new HelperServerContext(Audit);
        var session = new HelperSession(server, handler, Server, new ClientIdentity(4242, @"C:\Program Files\Spruce\Spruce.exe", "tester"),
            options ?? new SessionOptions { ProgressInterval = TimeSpan.Zero });
        ServerTask = Task.Run(async () =>
        {
            try { await session.RunAsync(_stop.Token); }
            finally { await server.DisposeAsync(); }
        });
    }

    public static async Task<(Harness Harness, HelperClient Client)> StartAsync(IHelperHandler handler, SessionOptions? options = null, HelperServerContext? shared = null)
    {
        var h = new Harness(handler, options, shared);
        var client = new HelperClient(h.ClientSide, ownsStream: false);
        await client.HelloAsync("1.0-test").WaitAsync(TimeSpan.FromSeconds(5));
        return (h, client);
    }

    // ---- raw frame access for protocol-abuse tests ----

    public Task SendRawAsync(string json) =>
        FrameCodec.WriteFrameAsync(ClientSide, System.Text.Encoding.UTF8.GetBytes(json), IpcConstants.MaxFrameBytes, CancellationToken.None).AsTask();

    public async Task<HelperMessage?> ReadAsync()
    {
        var frame = await FrameCodec.ReadFrameAsync(ClientSide, IpcConstants.MaxFrameBytes, CancellationToken.None).AsTask().WaitAsync(TimeSpan.FromSeconds(5));
        return frame is null ? null : IpcSerializer.Deserialize(frame);
    }

    public async Task HelloRawAsync()
    {
        await SendRawAsync("""{"op":"hello","id":1,"protocolVersion":1,"clientVersion":"raw"}""");
        var reply = await ReadAsync();
        Assert.IsType<ResultMessage>(reply);
    }

    public async ValueTask DisposeAsync()
    {
        _stop.Cancel();
        await ClientSide.DisposeAsync();
        try { await ServerTask.WaitAsync(TimeSpan.FromSeconds(5)); } catch (Exception) { }
        _stop.Dispose();
    }
}
