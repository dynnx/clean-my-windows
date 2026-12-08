using System.Collections.Concurrent;
using System.Text.Json;
using System.Threading.Channels;

namespace Spruce.Ipc;

/// <summary>Server side of one connection: reads requests, enforces the rules, runs handlers concurrently and
/// pushes progress, results and errors back over a single ordered writer.
/// Rules: hello first; request shape (<see cref="RequestValidator"/>); a per-connection rate limit; a cap on
/// requests in flight; one changing operation at a time across the whole helper; every request journaled.
/// Limits against a client that holds a connection without using it (SYSTEM's memory and the helper's few pipe
/// instances): replies waiting to be written are capped (<see cref="SessionOptions.MaxQueuedReplies"/>), each write
/// has a time limit (<see cref="SessionOptions.WriteTimeout"/>), and a connection with nothing running that sends
/// nothing for <see cref="SessionOptions.IdleTimeout"/> is closed. Any of these closes the connection; the client
/// reconnects on its next call.</summary>
public sealed class HelperSession
{
    private sealed record InFlight(CancellationTokenSource Cts);

    private readonly Stream _stream;
    private readonly IHelperHandler _handler;
    private readonly HelperServerContext _server;
    private readonly ClientIdentity _client;
    private readonly SessionOptions _options;
    private readonly Channel<HelperMessage> _outbound = Channel.CreateUnbounded<HelperMessage>(new UnboundedChannelOptions { SingleReader = true });
    private readonly ConcurrentDictionary<long, InFlight> _inFlight = new();
    private readonly ConcurrentDictionary<long, Task> _running = new();
    private long _runSeq;
    private readonly TokenBucket _bucket;
    private int _queuedProgress;
    private int _queuedReplies;
    private bool _helloDone;
    private CancellationTokenSource? _session;
    private ITimer? _idleTimer;

    public HelperSession(Stream stream, IHelperHandler handler, HelperServerContext server, ClientIdentity client, SessionOptions? options = null)
    {
        _stream = stream;
        _handler = handler;
        _server = server;
        _client = client;
        _options = options ?? new SessionOptions();
        _bucket = new TokenBucket(_options.RateBurst, _options.RatePerSecond, server.Time);
    }

    /// <summary>Sends one connection-level error (id 0) and returns. Used by the transport to refuse a client it could not verify.</summary>
    public static async Task RejectAsync(Stream stream, IpcErrorCode code, string message, CancellationToken ct)
    {
        try
        {
            await FrameCodec.WriteMessageAsync(stream, new ErrorMessage(code, message), IpcConstants.MaxFrameBytes, ct).ConfigureAwait(false);
        }
        catch (IOException) { }
    }

    /// <summary>Runs until the client disconnects, breaks the framing, or <paramref name="ct"/> fires.
    /// Returns only after every handler it started has finished (so the change gate is never left held).</summary>
    public async Task RunAsync(CancellationToken ct)
    {
        using var session = CancellationTokenSource.CreateLinkedTokenSource(ct);
        _session = session;
        var writer = Task.Run(() => WriteLoopAsync(session));
        _server.Audit.Record(new AuditEntry(_server.Time.GetUtcNow(), _client, 0, "connect", "open", null));
        try
        {
            await ReadLoopAsync(session.Token).ConfigureAwait(false);
        }
        finally
        {
            if (_idleTimer is { } idle) await idle.DisposeAsync().ConfigureAwait(false);
            foreach (var f in _inFlight.Values) TryCancel(f.Cts);
            try { await Task.WhenAll(_running.Values).ConfigureAwait(false); } catch (Exception) { /* each run reports its own errors */ }
            _outbound.Writer.TryComplete();
            try { await writer.ConfigureAwait(false); } catch (Exception) { }
            session.Cancel();
            _server.Audit.Record(new AuditEntry(_server.Time.GetUtcNow(), _client, 0, "connect", "close", null));
        }
    }

    private async Task ReadLoopAsync(CancellationToken sessionToken)
    {
        using var helloTimer = new CancellationTokenSource(_options.HelloTimeout, _server.Time);
        using var helloLinked = CancellationTokenSource.CreateLinkedTokenSource(sessionToken, helloTimer.Token);
        var consecutiveRejections = 0;

        while (!sessionToken.IsCancellationRequested)
        {
            byte[]? frame;
            try
            {
                frame = await FrameCodec.ReadFrameAsync(_stream, _options.MaxRequestFrameBytes, _helloDone ? sessionToken : helloLinked.Token).ConfigureAwait(false);
            }
            catch (IpcProtocolException e)
            {
                // Oversize or broken framing: the byte stream can't be trusted any more. Say why, then hang up.
                Reply(new ErrorMessage(e.Code, e.Message));
                Audit(0, "frame", "rejected", e.Code.ToString());
                return;
            }
            catch (OperationCanceledException) when (helloTimer.IsCancellationRequested && !_helloDone)
            {
                Reply(new ErrorMessage(IpcErrorCode.HelloRequired, "No hello received in time."));
                return;
            }
            catch (Exception e) when (e is IOException or OperationCanceledException or ObjectDisposedException)
            {
                return;
            }
            if (frame is null) return;
            KeepAlive();

            HelperMessage message;
            try
            {
                message = IpcSerializer.Deserialize(frame);
            }
            catch (IpcProtocolException e)
            {
                Reply(new ErrorMessage(e.Code, e.Message) { Id = e.RequestId });
                Audit(e.RequestId, "parse", "rejected", e.Code.ToString());
                continue;
            }

            if (!_bucket.TryTake())
            {
                Reply(new ErrorMessage(IpcErrorCode.RateLimited, "Too many requests.") { Id = message.Id });
                if (++consecutiveRejections >= _options.MaxConsecutiveRejections)
                {
                    Audit(message.Id, "rate", "disconnected", null);
                    return;
                }
                continue;
            }
            consecutiveRejections = 0;

            if (message is not HelperRequest request)
            {
                Reply(new ErrorMessage(IpcErrorCode.BadRequest, $"\"{OpInfo.OpName(message)}\" is sent by the helper, not to it.") { Id = message.Id });
                continue;
            }

            await AcceptAsync(request).ConfigureAwait(false);
        }
    }

    private async Task AcceptAsync(HelperRequest request)
    {
        var op = OpInfo.OpName(request);
        if (RequestValidator.Validate(request) is { } problem)
        {
            Fail(request, op, IpcErrorCode.BadRequest, problem);
            return;
        }

        if (request is HelloRequest hello)
        {
            if (_helloDone) { Fail(request, op, IpcErrorCode.BadRequest, "Hello was already sent."); return; }
            if (hello.ProtocolVersion != IpcConstants.ProtocolVersion)
            {
                Fail(request, op, IpcErrorCode.VersionMismatch, $"Helper speaks protocol {IpcConstants.ProtocolVersion}, client sent {hello.ProtocolVersion}.");
                return;
            }
            // Run inline so nothing else is accepted until hello has succeeded.
            if (await ExecuteAsync(request, op, mutating: false, new CancellationTokenSource()).ConfigureAwait(false))
            {
                _helloDone = true;
                StartIdleTimer();
            }
            return;
        }

        if (!_helloDone) { Fail(request, op, IpcErrorCode.HelloRequired, "Send hello first."); return; }

        if (request is CancelRequest cancel)
        {
            var found = _inFlight.TryGetValue(cancel.TargetId, out var target);
            if (found) TryCancel(target!.Cts);
            Audit(request.Id, op, "ok", $"target={cancel.TargetId} found={found}", request.TraceId);
            Reply(new ResultMessage(new OkResult(found, found ? null : "No such request in flight.")) { Id = request.Id });
            return;
        }

        if (_inFlight.ContainsKey(request.Id)) { Fail(request, op, IpcErrorCode.BadRequest, "That request id is already in flight."); return; }
        if (_inFlight.Count >= _options.MaxInFlight) { Fail(request, op, IpcErrorCode.TooManyInFlight, "Too many requests in flight."); return; }

        var mutating = OpInfo.IsMutating(request);
        if (mutating && !_server.MutationGate.Wait(0))
        {
            Fail(request, op, IpcErrorCode.Busy, "Another change is running. Try again when it finishes.");
            return;
        }

        var cts = new CancellationTokenSource();
        if (!_inFlight.TryAdd(request.Id, new InFlight(cts)))
        {
            if (mutating) _server.MutationGate.Release();
            cts.Dispose();
            Fail(request, op, IpcErrorCode.BadRequest, "That request id is already in flight.");
            return;
        }
        // Track the run until it ends (a long-lived tray connection must not accumulate finished tasks).
        var seq = Interlocked.Increment(ref _runSeq);
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _running[seq] = done.Task;
        _ = Task.Run(async () =>
        {
            try { await ExecuteAsync(request, op, mutating, cts).ConfigureAwait(false); }
            finally
            {
                _running.TryRemove(seq, out _);
                done.SetResult();
            }
        });
    }

    /// <summary>Runs the handler and replies. Returns true on success.</summary>
    private async Task<bool> ExecuteAsync(HelperRequest request, string op, bool mutating, CancellationTokenSource cts)
    {
        var progress = new SessionProgress(this, request.Id);
        Audit(request.Id, op, "start", SafeJson(request), request.TraceId);
        // The handler (and the helper's log lines it causes) run under the client's trace id.
        IpcTrace.Current = request.TraceId;
        HelperMessage reply;
        string outcome;
        try
        {
            var result = await _handler.HandleAsync(request, new RequestContext(_client, progress, cts.Token)).ConfigureAwait(false);
            reply = new ResultMessage(result) { Id = request.Id };
            outcome = "ok";
        }
        catch (OperationCanceledException) when (cts.IsCancellationRequested)
        {
            reply = new ErrorMessage(IpcErrorCode.Cancelled, "Cancelled.") { Id = request.Id };
            outcome = "cancelled";
        }
        catch (HelperException e)
        {
            reply = new ErrorMessage(e.Code, e.Message) { Id = request.Id };
            outcome = "error:" + e.Code;
        }
        catch (Exception e)
        {
            reply = new ErrorMessage(IpcErrorCode.Internal, "Internal helper error. Details are in the helper journal.") { Id = request.Id };
            outcome = "fault:" + e;
        }
        finally
        {
            progress.Close();
            _inFlight.TryRemove(request.Id, out _);
            if (mutating) _server.MutationGate.Release();
            cts.Dispose();
        }
        Audit(request.Id, op, "end", outcome, request.TraceId);
        Reply(reply);
        KeepAlive(); // a long run that just ended counts as activity: the idle clock starts now
        return reply is ResultMessage;
    }

    // ---- idle connections ----

    private void StartIdleTimer()
    {
        if (_options.IdleTimeout <= TimeSpan.Zero || _options.IdleTimeout == Timeout.InfiniteTimeSpan) return;
        _idleTimer = _server.Time.CreateTimer(_ => OnIdle(), null, _options.IdleTimeout, Timeout.InfiniteTimeSpan);
    }

    private void KeepAlive()
    {
        try { _idleTimer?.Change(_options.IdleTimeout, Timeout.InfiniteTimeSpan); }
        catch (ObjectDisposedException) { }
    }

    /// <summary>Nothing arrived for IdleTimeout. A connection with work still running is kept (a DISM job can take hours
    /// and the client is waiting for its result); one with nothing running is closed, freeing its pipe instance.</summary>
    private void OnIdle()
    {
        if (!_inFlight.IsEmpty) { KeepAlive(); return; }
        Audit(0, "idle", "disconnected", $"nothing received for {_options.IdleTimeout.TotalSeconds:0} s");
        if (_session is { } s) TryCancel(s);
    }

    private void Fail(HelperRequest request, string op, IpcErrorCode code, string message)
    {
        Audit(request.Id, op, "rejected", code + ": " + message, request.TraceId);
        Reply(new ErrorMessage(code, message) { Id = request.Id });
    }

    private int _overflowed;

    private void Reply(HelperMessage message)
    {
        if (message is ProgressMessage)
        {
            _outbound.Writer.TryWrite(message);
            return;
        }
        if (Interlocked.Increment(ref _queuedReplies) > _options.MaxQueuedReplies)
        {
            // The client isn't reading its replies: hang up rather than queue without bound. Said once in the audit log.
            Interlocked.Decrement(ref _queuedReplies);
            if (Interlocked.Exchange(ref _overflowed, 1) == 0) Audit(message.Id, "queue", "disconnected", $"{_options.MaxQueuedReplies} replies unread");
            if (_session is { } s) TryCancel(s);
            return;
        }
        if (!_outbound.Writer.TryWrite(message)) Interlocked.Decrement(ref _queuedReplies); // writer already finished
    }

    private void Audit(long id, string op, string phase, string? detail, string? traceId = null) =>
        _server.Audit.Record(new AuditEntry(_server.Time.GetUtcNow(), _client, id, op, phase, detail, traceId));

    private static string SafeJson(HelperRequest r)
    {
        try { return JsonSerializer.Serialize<HelperMessage>(r, IpcSerializer.Options); }
        catch (Exception) { return r.GetType().Name; }
    }

    private static void TryCancel(CancellationTokenSource cts)
    {
        try { cts.Cancel(); } catch (ObjectDisposedException) { }
    }

    private async Task WriteLoopAsync(CancellationTokenSource session)
    {
        try
        {
            await foreach (var message in _outbound.Reader.ReadAllAsync().ConfigureAwait(false))
            {
                if (message is ProgressMessage) Interlocked.Decrement(ref _queuedProgress);
                else Interlocked.Decrement(ref _queuedReplies);
                var body = IpcSerializer.Serialize(message);
                if (body.Length > IpcConstants.MaxFrameBytes)
                    body = IpcSerializer.Serialize(new ErrorMessage(IpcErrorCode.Failed, "Result is too large to send.") { Id = message.Id });
                // A client that stops reading fills the pipe and the write blocks: bounded by WriteTimeout, and ended at
                // once when the session is torn down (unread replies past the cap, the service stopping).
                using var writeTimer = new CancellationTokenSource(_options.WriteTimeout, _server.Time);
                using var write = CancellationTokenSource.CreateLinkedTokenSource(writeTimer.Token, session.Token);
                await FrameCodec.WriteFrameAsync(_stream, body, IpcConstants.MaxFrameBytes, write.Token).ConfigureAwait(false);
            }
        }
        catch (Exception e) when (e is IOException or ObjectDisposedException or OperationCanceledException)
        {
            // Client went away: stop reading too, which cancels whatever is still running.
            try { session.Cancel(); } catch (ObjectDisposedException) { }
        }
    }

    private sealed class SessionProgress(HelperSession owner, long id) : IProgress<OperationProgress>
    {
        private readonly Lock _lock = new();
        private long _lastSent;
        private string? _lastStage;
        private bool _closed;

        public void Close()
        {
            lock (_lock) _closed = true;
        }

        public void Report(OperationProgress value)
        {
            var time = owner._server.Time;
            lock (_lock)
            {
                if (_closed) return;
                if (ProgressStages.IsOutput(value.Stage))
                {
                    // Console lines: never throttled or merged (a dropped report would lose lines), and they don't count as
                    // a stage change for the ordinary progress next to them. Bounded by the same queue limit.
                    if (string.IsNullOrEmpty(value.Detail)) return;
                    if (Interlocked.Increment(ref owner._queuedProgress) > owner._options.MaxQueuedProgress)
                    {
                        Interlocked.Decrement(ref owner._queuedProgress);
                        return;
                    }
                    owner.Reply(new ProgressMessage(null, value.Stage, Clip(value.Detail, ProgressStages.MaxOutputDetail)) { Id = id });
                    return;
                }
                var now = time.GetTimestamp();
                var final = value.Fraction >= 1.0;
                var stageChanged = !string.Equals(value.Stage, _lastStage, StringComparison.Ordinal);
                if (!final && !stageChanged && _lastSent != 0 && time.GetElapsedTime(_lastSent, now) < owner._options.ProgressInterval)
                    return;
                if (Interlocked.Increment(ref owner._queuedProgress) > owner._options.MaxQueuedProgress)
                {
                    Interlocked.Decrement(ref owner._queuedProgress);
                    return;
                }
                _lastSent = now;
                _lastStage = value.Stage;
                var fraction = value.Fraction is { } f ? Math.Clamp(double.IsFinite(f) ? f : 0, 0, 1) : (double?)null;
                owner.Reply(new ProgressMessage(fraction, Clip(value.Stage, 64), Clip(value.Detail, 512)) { Id = id });
            }
        }

        private static string? Clip(string? s, int max) => s is null || s.Length <= max ? s : s[..max];
    }
}
