using System.Collections.Concurrent;

namespace Spruce.Ipc;

/// <summary>Client side of the protocol over any duplex <see cref="Stream"/> (a named pipe in the app, an in-memory pipe in tests).
/// Many requests can be in flight at once; replies and progress are matched by request id.
/// Cancelling a call's token sends a cancel request to the helper and ends the call at once with
/// <see cref="OperationCanceledException"/>.</summary>
public sealed class HelperClient : IAsyncDisposable
{
    private sealed record Pending(TaskCompletionSource<HelperResult> Reply, IProgress<ProgressMessage>? Progress, string? TraceId);

    private readonly Stream _stream;
    private readonly bool _ownsStream;
    private readonly ConcurrentDictionary<long, Pending> _pending = new();
    private readonly SemaphoreSlim _writeLock = new(1, 1);
    private readonly CancellationTokenSource _closing = new();
    private readonly Task _readLoop;
    private long _nextId;
    private int _disposed;

    public HelperClient(Stream stream, bool ownsStream = true)
    {
        _stream = stream ?? throw new ArgumentNullException(nameof(stream));
        _ownsStream = ownsStream;
        _readLoop = Task.Run(ReadLoopAsync);
    }

    /// <summary>Completes when the connection has closed (helper went away, protocol error, or dispose).</summary>
    public Task Completion => _readLoop;

    /// <summary>Set when the read loop stopped because of an error.</summary>
    public Exception? Fault { get; private set; }

    // ---- Typed calls ----

    /// <summary>Hello, with this process's catalog hash (<see cref="CatalogHandshake.LocalHash"/>). A helper that loaded a
    /// different catalog is refused here (HelperException VersionMismatch, <see cref="CatalogHandshake.RepairMessage"/>),
    /// whichever side noticed first.</summary>
    public async Task<HelloResult> HelloAsync(string clientVersion, CancellationToken ct = default)
    {
        var local = CatalogHandshake.LocalHash;
        HelloResult hello;
        try
        {
            hello = await SendAsync<HelloResult>(new HelloRequest(IpcConstants.ProtocolVersion, clientVersion, local), null, ct).ConfigureAwait(false);
        }
        catch (HelperException e) when (CatalogHandshake.IsMismatch(e))
        {
            CatalogHandshake.MismatchSeen = true;
            throw;
        }
        if (CatalogHash.Differ(local, hello.CatalogHash))
        {
            CatalogHandshake.MismatchSeen = true;
            throw new HelperException(IpcErrorCode.VersionMismatch, CatalogHandshake.RepairMessage);
        }
        return hello;
    }

    public Task<TweakStatesResult> DetectTweaksAsync(IReadOnlyList<string> tweakIds, IProgress<ProgressMessage>? progress = null, CancellationToken ct = default) =>
        SendAsync<TweakStatesResult>(new DetectTweaksRequest(tweakIds), progress, ct);

    public Task<RunResult> ApplyTweaksAsync(IReadOnlyList<TweakChange> changes, bool expertMode, IProgress<ProgressMessage>? progress = null,
        CancellationToken ct = default, bool continueWithoutRestorePoint = false) =>
        SendAsync<RunResult>(new ApplyTweaksRequest(changes, expertMode, continueWithoutRestorePoint), progress, ct);

    public Task<UndoResult> UndoRunAsync(string runId, IProgress<ProgressMessage>? progress = null, CancellationToken ct = default) =>
        SendAsync<UndoResult>(new UndoRunRequest(runId), progress, ct);

    public Task<UndoResult> UndoTweakAsync(string runId, string tweakId, IProgress<ProgressMessage>? progress = null, CancellationToken ct = default) =>
        SendAsync<UndoResult>(new UndoTweakRequest(runId, tweakId), progress, ct);

    /// <summary>Optimises one drive (defrag.exe X: /O /U /V); <paramref name="streamOutput"/> sends its console lines as
    /// progress (stage output).</summary>
    public Task<MaintenanceResult> OptimizeDriveAsync(string drive, IProgress<ProgressMessage>? progress = null, CancellationToken ct = default,
        bool streamOutput = false) =>
        SendAsync<MaintenanceResult>(new OptimizeDriveRequest(drive, streamOutput), progress, ct);

    /// <summary>Marks one drive for a check at the next restart (fsutil dirty set X:).</summary>
    public Task<MaintenanceResult> ScheduleCheckDiskAsync(string drive, CancellationToken ct = default) =>
        SendAsync<MaintenanceResult>(new ScheduleCheckDiskRequest(drive), null, ct);

    public Task<RunListResult> ListRunsAsync(CancellationToken ct = default) =>
        SendAsync<RunListResult>(new ListRunsRequest(), null, ct);

    public Task<JunkScanResult> ScanJunkAsync(IReadOnlyList<string> ruleIds, IProgress<ProgressMessage>? progress = null, CancellationToken ct = default,
        bool expertMode = false) =>
        SendAsync<JunkScanResult>(new ScanJunkRequest(ruleIds, expertMode), progress, ct);

    public Task<CleanResult> CleanJunkAsync(string scanToken, IReadOnlyList<string> itemIds, IProgress<ProgressMessage>? progress = null, CancellationToken ct = default) =>
        SendAsync<CleanResult>(new CleanJunkRequest(scanToken, itemIds), progress, ct);

    /// <summary><paramref name="streamOutput"/>: the job's console output arrives as progress with stage
    /// <see cref="ProgressStages.Output"/> (helpers that list "maintenanceOutput").</summary>
    public Task<MaintenanceResult> RunMaintenanceAsync(string actionId, IProgress<ProgressMessage>? progress = null, CancellationToken ct = default,
        bool streamOutput = false) =>
        SendAsync<MaintenanceResult>(new RunMaintenanceRequest(actionId, streamOutput), progress, ct);

    public Task<RestorePointResult> CreateRestorePointAsync(IProgress<ProgressMessage>? progress = null, CancellationToken ct = default) =>
        SendAsync<RestorePointResult>(new CreateRestorePointRequest(), progress, ct);

    public Task<DefenderStatusResult> DefenderStatusAsync(CancellationToken ct = default) =>
        SendAsync<DefenderStatusResult>(new DefenderStatusRequest(), null, ct);

    public Task<DefenderThreatsResult> DefenderScanAsync(DefenderScanType kind, IProgress<ProgressMessage>? progress = null, CancellationToken ct = default) =>
        SendAsync<DefenderThreatsResult>(new DefenderScanRequest(kind), progress, ct);

    public Task<OkResult> RemoveThreatsAsync(CancellationToken ct = default) =>
        SendAsync<OkResult>(new RemoveThreatsRequest(), null, ct);

    public Task<AppxResult> RemoveAppxAsync(IReadOnlyList<string> names, IProgress<ProgressMessage>? progress = null, CancellationToken ct = default) =>
        SendAsync<AppxResult>(new RemoveAppxRequest(names), progress, ct);

    public Task<AppxResult> ReinstallAppxAsync(IReadOnlyList<string> names, IProgress<ProgressMessage>? progress = null, CancellationToken ct = default) =>
        SendAsync<AppxResult>(new ReinstallAppxRequest(names), progress, ct);

    public Task<OkResult> TrimStandbyMemoryAsync(CancellationToken ct = default) =>
        SendAsync<OkResult>(new TrimStandbyMemoryRequest(), null, ct);

    /// <summary>The 7-day holds of files the helper cleaned: the caller's own, or every hold for an administrator.</summary>
    public Task<HoldingListResult> ListHoldingsAsync(CancellationToken ct = default) =>
        SendAsync<HoldingListResult>(new ListHoldingsRequest(), null, ct);

    /// <summary>Puts held files back. <paramref name="itemIds"/> null or empty = the whole hold.</summary>
    public Task<HoldingRestoreResult> RestoreHoldingAsync(string runId, IReadOnlyList<string>? itemIds = null,
        IProgress<ProgressMessage>? progress = null, CancellationToken ct = default) =>
        SendAsync<HoldingRestoreResult>(new RestoreHoldingRequest(runId, itemIds), progress, ct);

    /// <summary>Administrators only: the helper's logs, audit log, version and catalog hash as a zip.</summary>
    public Task<DiagnosticsResult> ExportDiagnosticsAsync(CancellationToken ct = default) =>
        SendAsync<DiagnosticsResult>(new ExportDiagnosticsRequest(), null, ct);

    /// <summary>Elevated administrators only: the Space Lens tree of a whole drive ("C"), from its NTFS file table.</summary>
    public Task<LensTreeResult> LensVolumeAsync(string drive, IProgress<ProgressMessage>? progress = null, CancellationToken ct = default) =>
        SendAsync<LensTreeResult>(new LensVolumeRequest(drive), progress, ct);

    // ---- My Tools ----

    public Task<ToolRunResult> SetDnsAsync(DnsChoice provider, IProgress<ProgressMessage>? progress = null, CancellationToken ct = default) =>
        SendAsync<ToolRunResult>(new SetDnsRequest(provider), progress, ct);

    public Task<ToolRunResult> SetCoreParkingAsync(int minCoresPercent, CancellationToken ct = default) =>
        SendAsync<ToolRunResult>(new SetCoreParkingRequest(minCoresPercent), null, ct);

    public Task<ToolRunResult> WriteHostsAsync(IReadOnlyList<HostsEntryData> entries, CancellationToken ct = default) =>
        SendAsync<ToolRunResult>(new WriteHostsRequest(entries), null, ct);

    public Task<RegistryScanResult> ScanRegistryAsync(IProgress<ProgressMessage>? progress = null, CancellationToken ct = default) =>
        SendAsync<RegistryScanResult>(new ScanRegistryRequest(), progress, ct);

    public Task<RegistryFixResultData> FixRegistryAsync(string scanToken, IReadOnlyList<string> itemIds, bool expertMode,
        IProgress<ProgressMessage>? progress = null, CancellationToken ct = default) =>
        SendAsync<RegistryFixResultData>(new FixRegistryRequest(scanToken, itemIds, expertMode), progress, ct);

    public Task<ShadowCopyListResult> ListShadowCopiesAsync(CancellationToken ct = default) =>
        SendAsync<ShadowCopyListResult>(new ListShadowCopiesRequest(), null, ct);

    public Task<ShadowCopyDeleteResult> DeleteOldShadowCopiesAsync(bool expertMode, IProgress<ProgressMessage>? progress = null, CancellationToken ct = default) =>
        SendAsync<ShadowCopyDeleteResult>(new DeleteOldShadowCopiesRequest(expertMode), progress, ct);

    // ---- Core ----

    /// <summary>Sends a request (its Id is assigned here) and waits for its result.
    /// Throws <see cref="HelperException"/> when the helper replies with an error or the connection drops.</summary>
    public async Task<TResult> SendAsync<TResult>(HelperRequest request, IProgress<ProgressMessage>? progress, CancellationToken ct)
        where TResult : HelperResult
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        if (request is CancelRequest) throw new ArgumentException("Cancel by cancelling the call's token.", nameof(request));
        ct.ThrowIfCancellationRequested();

        var id = Interlocked.Increment(ref _nextId);
        // Every request carries a trace id: the caller's (IpcTrace.Current or one set on the request), else a new one.
        var traceId = request.TraceId ?? IpcTrace.Current ?? IpcTrace.NewId();
        var pending = new Pending(new TaskCompletionSource<HelperResult>(TaskCreationOptions.RunContinuationsAsynchronously), progress, traceId);
        _pending[id] = pending;
        if (_readLoop.IsCompleted) FailPending(id, Disconnected());

        await using var reg = ct.CanBeCanceled
            ? ct.Register(() => OnCallerCancelled(id, ct))
            : default(CancellationTokenRegistration);

        try
        {
            await WriteAsync(request with { Id = id, TraceId = traceId }).ConfigureAwait(false);
        }
        catch (Exception e) when (e is IOException or ObjectDisposedException)
        {
            // The helper may have sent a connection-level error (e.g. Unauthorized) and closed the pipe before our write.
            // Let the read loop take that frame in first, so the caller gets the helper's reason, not a bare "closed".
            try { await _readLoop.WaitAsync(TimeSpan.FromSeconds(2)).ConfigureAwait(false); }
            catch (Exception) { /* timed out or faulted: fall back to whatever Fault says */ }
            FailPending(id, Disconnected());
        }

        var result = await pending.Reply.Task.ConfigureAwait(false);
        return result as TResult ?? throw new IpcProtocolException(IpcErrorCode.MalformedJson,
            $"Expected {typeof(TResult).Name}, helper sent {result.GetType().Name}.", id);
    }

    private void OnCallerCancelled(long id, CancellationToken ct)
    {
        if (!_pending.TryRemove(id, out var p)) return;
        p.Reply.TrySetCanceled(ct);
        // Tell the helper; its eventual "cancelled" error for this id is ignored because the id is no longer pending.
        _ = SendCancelAsync(id);
    }

    private async Task SendCancelAsync(long targetId)
    {
        try
        {
            var cancelId = Interlocked.Increment(ref _nextId);
            await WriteAsync(new CancelRequest(targetId) { Id = cancelId }).ConfigureAwait(false);
        }
        catch (Exception e) when (e is IOException or ObjectDisposedException or OperationCanceledException)
        {
            // Connection already gone: nothing to cancel.
        }
    }

    private async Task WriteAsync(HelperMessage message)
    {
        var body = IpcSerializer.Serialize(message);
        await _writeLock.WaitAsync(_closing.Token).ConfigureAwait(false);
        try
        {
            await FrameCodec.WriteFrameAsync(_stream, body, IpcConstants.MaxRequestFrameBytes, _closing.Token).ConfigureAwait(false);
        }
        finally
        {
            _writeLock.Release();
        }
    }

    private async Task ReadLoopAsync()
    {
        try
        {
            while (!_closing.IsCancellationRequested)
            {
                var frame = await FrameCodec.ReadFrameAsync(_stream, IpcConstants.MaxFrameBytes, _closing.Token).ConfigureAwait(false);
                if (frame is null) break;
                Dispatch(IpcSerializer.Deserialize(frame));
            }
        }
        catch (OperationCanceledException) when (_closing.IsCancellationRequested)
        {
        }
        catch (Exception e)
        {
            Fault = e;
        }
        finally
        {
            foreach (var id in _pending.Keys) FailPending(id, Fault as HelperException ?? Disconnected());
        }
    }

    private void Dispatch(HelperMessage message)
    {
        switch (message)
        {
            case ProgressMessage p:
                if (_pending.TryGetValue(p.Id, out var target) && target.Progress is { } progress)
                {
                    try { progress.Report(p); }
                    catch (Exception) { /* a faulty progress callback must not kill the connection */ }
                }
                break;
            case ResultMessage r:
                if (_pending.TryRemove(r.Id, out var ok)) ok.Reply.TrySetResult(r.Result);
                break;
            case ErrorMessage { Id: 0 } e:
                // Connection-level error (unauthorized, oversize frame): the helper closes the pipe next.
                Fault = new HelperException(e.Code, e.Message);
                break;
            case ErrorMessage e:
                if (_pending.TryRemove(e.Id, out var bad))
                {
                    if (e.Code == IpcErrorCode.Cancelled) bad.Reply.TrySetCanceled();
                    else bad.Reply.TrySetException(new HelperException(e.Code, e.Message) { TraceId = bad.TraceId });
                }
                break;
            default:
                throw new IpcProtocolException(IpcErrorCode.BadRequest, $"Helper sent a request message ({OpInfo.OpName(message)}).");
        }
    }

    private void FailPending(long id, Exception error)
    {
        if (!_pending.TryRemove(id, out var p)) return;
        if (error is HelperException { TraceId: null } h && !ReferenceEquals(h, Fault)) h.TraceId = p.TraceId;
        p.Reply.TrySetException(error);
    }

    private HelperException Disconnected() =>
        Fault as HelperException ?? new HelperException(IpcErrorCode.Disconnected, "The helper connection closed.");

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        _closing.Cancel();
        if (_ownsStream) await _stream.DisposeAsync().ConfigureAwait(false);
        try { await _readLoop.ConfigureAwait(false); } catch (Exception) { /* already recorded in Fault */ }
        _closing.Dispose();
        _writeLock.Dispose();
    }
}
