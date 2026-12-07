using System.Buffers.Binary;
using System.Collections.Concurrent;

namespace Spruce.Ipc.Tests;

public class SessionTests
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    private static Task<HelperResult> Echo(HelperRequest r, RequestContext c) => r switch
    {
        DetectTweaksRequest d => Task.FromResult<HelperResult>(new TweakStatesResult(d.TweakIds.Select(i => new TweakState(i, TweakStatus.Off, null)).ToList())),
        ListRunsRequest => Task.FromResult<HelperResult>(new RunListResult([])),
        _ => Task.FromResult<HelperResult>(new OkResult(true, OpInfo.OpName(r))),
    };

    [Fact]
    public async Task Hello_then_request_works_end_to_end()
    {
        var (h, client) = await Harness.StartAsync(new DelegateHandler(Echo));
        await using var _ = h;
        await using var __ = client;

        var states = await client.DetectTweaksAsync(["privacy.telemetry"]).WaitAsync(Timeout);
        Assert.Equal("privacy.telemetry", Assert.Single(states.States).Id);
        Assert.Contains(h.Audit.Entries, e => e.Op == "detectTweaks" && e.Phase == "end" && e.Detail == "ok" && e.Client.ProcessId == 4242);
        Assert.Contains(h.Audit.Entries, e => e.Op == "detectTweaks" && e.Phase == "start" && e.Detail!.Contains("privacy.telemetry"));
    }

    [Fact]
    public async Task Requests_before_hello_are_refused()
    {
        await using var h = new Harness(new DelegateHandler(Echo));
        await h.SendRawAsync("""{"op":"listRuns","id":3}""");
        var e = Assert.IsType<ErrorMessage>(await h.ReadAsync());
        Assert.Equal(IpcErrorCode.HelloRequired, e.Code);
        Assert.Equal(3, e.Id);

        await h.HelloRawAsync();
        await h.SendRawAsync("""{"op":"listRuns","id":4}""");
        Assert.IsType<RunListResult>(Assert.IsType<ResultMessage>(await h.ReadAsync()).Result);

        await h.SendRawAsync("""{"op":"hello","id":5,"protocolVersion":1,"clientVersion":"again"}""");
        Assert.Equal(IpcErrorCode.BadRequest, Assert.IsType<ErrorMessage>(await h.ReadAsync()).Code);
    }

    [Fact]
    public async Task Wrong_protocol_version_is_refused()
    {
        await using var h = new Harness(new DelegateHandler(Echo));
        await h.SendRawAsync("""{"op":"hello","id":1,"protocolVersion":2,"clientVersion":"future"}""");
        Assert.Equal(IpcErrorCode.VersionMismatch, Assert.IsType<ErrorMessage>(await h.ReadAsync()).Code);
    }

    [Fact]
    public async Task Silent_client_is_dropped_after_the_hello_timeout()
    {
        await using var h = new Harness(new DelegateHandler(Echo), new SessionOptions { HelloTimeout = TimeSpan.FromMilliseconds(100) });
        var e = Assert.IsType<ErrorMessage>(await h.ReadAsync());
        Assert.Equal(IpcErrorCode.HelloRequired, e.Code);
        Assert.Equal(0, e.Id);
        Assert.Null(await h.ReadAsync()); // closed
    }

    [Fact]
    public async Task Malformed_json_and_unknown_op_get_errors_and_the_connection_stays_usable()
    {
        await using var h = new Harness(new DelegateHandler(Echo));
        await h.HelloRawAsync();

        await h.SendRawAsync("{ this is not json");
        var e1 = Assert.IsType<ErrorMessage>(await h.ReadAsync());
        Assert.Equal(IpcErrorCode.MalformedJson, e1.Code);

        await h.SendRawAsync("""{"op":"runScript","id":7,"script":"format c:"}""");
        var e2 = Assert.IsType<ErrorMessage>(await h.ReadAsync());
        Assert.Equal(IpcErrorCode.UnknownOp, e2.Code);
        Assert.Equal(7, e2.Id);

        await h.SendRawAsync("""{"op":"scanJunk","id":8}""");
        var e3 = Assert.IsType<ErrorMessage>(await h.ReadAsync());
        Assert.Equal(IpcErrorCode.MalformedJson, e3.Code);
        Assert.Equal(8, e3.Id);

        await h.SendRawAsync("""{"op":"result","id":9,"result":{"kind":"ok","ok":true,"detail":null}}""");
        Assert.Equal(IpcErrorCode.BadRequest, Assert.IsType<ErrorMessage>(await h.ReadAsync()).Code);

        await h.SendRawAsync("""{"op":"scanJunk","id":10,"ruleIds":["C:\\Windows"]}""");
        Assert.Equal(IpcErrorCode.BadRequest, Assert.IsType<ErrorMessage>(await h.ReadAsync()).Code);

        await h.SendRawAsync("""{"op":"listRuns","id":11}""");
        Assert.IsType<ResultMessage>(await h.ReadAsync());
        Assert.False(h.ServerTask.IsCompleted);
    }

    [Fact]
    public async Task Oversize_request_frame_closes_the_connection()
    {
        await using var h = new Harness(new DelegateHandler(Echo), new SessionOptions { MaxRequestFrameBytes = 1024, ProgressInterval = TimeSpan.Zero });
        await h.HelloRawAsync();

        var header = new byte[4];
        BinaryPrimitives.WriteInt32LittleEndian(header, 1025);
        await h.ClientSide.WriteAsync(header);
        await h.ClientSide.FlushAsync();

        var e = Assert.IsType<ErrorMessage>(await h.ReadAsync());
        Assert.Equal(IpcErrorCode.FrameTooLarge, e.Code);
        Assert.Equal(0, e.Id);
        Assert.Null(await h.ReadAsync());
        await h.ServerTask.WaitAsync(Timeout);
        Assert.Contains(h.Audit.Entries, a => a.Op == "frame" && a.Phase == "rejected");
    }

    [Fact]
    public async Task Pending_client_calls_fail_when_the_server_hangs_up()
    {
        var (h, client) = await Harness.StartAsync(new DelegateHandler(async (r, c) =>
        {
            await Task.Delay(System.Threading.Timeout.Infinite, c.CancellationToken);
            return new OkResult(true, null);
        }));
        await using var __ = client;

        var call = client.ListRunsAsync();
        await h.DisposeAsync(); // service stopping: session cancels its handlers and the pipe closes
        var e = await Assert.ThrowsAsync<HelperException>(() => call.WaitAsync(Timeout));
        Assert.Equal(IpcErrorCode.Disconnected, e.Code);
    }

    [Fact]
    public async Task Many_requests_in_flight_get_their_own_progress_and_results_interleaved()
    {
        const int n = 6;
        const int steps = 4;
        var barrier = new AsyncBarrier(n);
        var (h, client) = await Harness.StartAsync(new DelegateHandler(async (r, c) =>
        {
            var d = (DetectTweaksRequest)r;
            for (var s = 0; s < steps; s++)
            {
                c.Progress.Report(new OperationProgress((s + 1) / (double)steps, "step" + s, d.TweakIds[0]));
                await barrier.SignalAndWaitAsync();
            }
            return new TweakStatesResult([new TweakState(d.TweakIds[0], TweakStatus.On, null)]);
        }), new SessionOptions { ProgressInterval = TimeSpan.Zero, MaxInFlight = n });
        await using var _ = h;
        await using var __ = client;

        var global = new ConcurrentQueue<ProgressMessage>();
        var perCall = Enumerable.Range(0, n).Select(_ => new ConcurrentQueue<ProgressMessage>()).ToArray();
        var calls = Enumerable.Range(0, n).Select(i =>
        {
            var both = new FanOut(perCall[i], global);
            return client.DetectTweaksAsync(["t" + i], both);
        }).ToArray();

        var results = await Task.WhenAll(calls).WaitAsync(Timeout);

        for (var i = 0; i < n; i++)
        {
            Assert.Equal("t" + i, Assert.Single(results[i].States).Id);
            var mine = perCall[i].ToArray();
            Assert.Equal(steps, mine.Length);
            Assert.All(mine, p => Assert.Equal("t" + i, p.Detail));
            Assert.Equal(Enumerable.Range(0, steps).Select(s => "step" + s), mine.Select(p => p.Stage));
        }

        // The barrier forces every call's step 0 before any step 1: progress from different requests shares the wire.
        var order = global.ToArray();
        Assert.Equal(n * steps, order.Length);
        Assert.Equal(n, order.Take(n).Select(p => p.Id).Distinct().Count());
        Assert.All(order.Take(n), p => Assert.Equal("step0", p.Stage));
    }

    private sealed class FanOut(ConcurrentQueue<ProgressMessage> a, ConcurrentQueue<ProgressMessage> b) : IProgress<ProgressMessage>
    {
        public void Report(ProgressMessage value)
        {
            a.Enqueue(value);
            b.Enqueue(value);
        }
    }

    [Fact]
    public async Task Cancelling_a_call_cancels_the_handler_and_frees_the_change_gate()
    {
        var handlerCancelled = new TaskCompletionSource();
        var started = new TaskCompletionSource();
        var (h, client) = await Harness.StartAsync(new DelegateHandler(async (r, c) =>
        {
            if (r is ApplyTweaksRequest)
            {
                started.SetResult();
                try { await Task.Delay(System.Threading.Timeout.Infinite, c.CancellationToken); }
                catch (OperationCanceledException) { handlerCancelled.SetResult(); throw; }
            }
            return new OkResult(true, null);
        }));
        await using var _ = h;
        await using var __ = client;

        using var cts = new CancellationTokenSource();
        var call = client.ApplyTweaksAsync([new TweakChange("privacy.telemetry", true)], false, null, cts.Token);
        await started.Task.WaitAsync(Timeout);
        cts.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => call.WaitAsync(Timeout));
        await handlerCancelled.Task.WaitAsync(Timeout);

        // Gate released: another change can run now.
        var deadline = DateTime.UtcNow + Timeout;
        while (h.Server.MutationGate.CurrentCount == 0 && DateTime.UtcNow < deadline) await Task.Delay(10);
        var ok = await client.TrimStandbyMemoryAsync().WaitAsync(Timeout);
        Assert.True(ok.Ok);
        Assert.Contains(h.Audit.Entries, e => e.Op == "applyTweaks" && e.Phase == "end" && e.Detail == "cancelled");
        Assert.Contains(h.Audit.Entries, e => e.Op == "cancel" && e.Detail!.Contains("found=True"));
    }

    [Fact]
    public async Task Cancel_for_an_unknown_request_is_answered_not_found()
    {
        await using var h = new Harness(new DelegateHandler(Echo));
        await h.HelloRawAsync();
        await h.SendRawAsync("""{"op":"cancel","id":2,"targetId":999}""");
        var ok = Assert.IsType<OkResult>(Assert.IsType<ResultMessage>(await h.ReadAsync()).Result);
        Assert.False(ok.Ok);
    }

    [Fact]
    public async Task Only_one_change_runs_at_a_time_across_connections()
    {
        var release = new TaskCompletionSource();
        var started = new TaskCompletionSource();
        var shared = new HelperServerContext(new RecordingAudit());
        IHelperHandler handler = new DelegateHandler(async (r, c) =>
        {
            if (r is RunMaintenanceRequest) { started.TrySetResult(); await release.Task; }
            if (r is ListRunsRequest) return new RunListResult([]);
            return new OkResult(true, null);
        });
        var (h1, c1) = await Harness.StartAsync(handler, shared: shared);
        var (h2, c2) = await Harness.StartAsync(handler, shared: shared);
        await using var _1 = h1; await using var _2 = h2; await using var _3 = c1; await using var _4 = c2;

        var first = c1.SendAsync<OkResult>(new RunMaintenanceRequest("maint.sfc"), null, default);
        await started.Task.WaitAsync(Timeout);

        var busy = await Assert.ThrowsAsync<HelperException>(() => c2.TrimStandbyMemoryAsync().WaitAsync(Timeout));
        Assert.Equal(IpcErrorCode.Busy, busy.Code);
        var busySame = await Assert.ThrowsAsync<HelperException>(() => c1.CleanJunkAsync("AbCdEfGhIjKlMnOpQrSt", ["i1"]).WaitAsync(Timeout));
        Assert.Equal(IpcErrorCode.Busy, busySame.Code);

        // Read-only ops still run while a change is in progress.
        Assert.Empty((await c2.ListRunsAsync().WaitAsync(Timeout)).Runs);

        release.SetResult();
        Assert.True((await first.WaitAsync(Timeout)).Ok);
        Assert.True((await c2.TrimStandbyMemoryAsync().WaitAsync(Timeout)).Ok);
    }

    [Fact]
    public async Task Rate_limit_rejects_bursts()
    {
        var (h, client) = await Harness.StartAsync(new DelegateHandler(Echo),
            new SessionOptions { RateBurst = 4, RatePerSecond = 0.001, ProgressInterval = TimeSpan.Zero });
        await using var _ = h;
        await using var __ = client;

        // hello used one token; 3 left.
        var calls = Enumerable.Range(0, 6).Select(_ => client.ListRunsAsync()).ToArray();
        var outcomes = await Task.WhenAll(calls.Select(async t =>
        {
            try { await t; return (IpcErrorCode?)null; }
            catch (HelperException e) { return e.Code; }
        })).WaitAsync(Timeout);
        Assert.Equal(3, outcomes.Count(o => o is null));
        Assert.Equal(3, outcomes.Count(o => o == IpcErrorCode.RateLimited));
    }

    [Fact]
    public async Task Too_many_in_flight_is_refused()
    {
        var release = new TaskCompletionSource();
        var (h, client) = await Harness.StartAsync(new DelegateHandler(async (r, c) => { await release.Task; return new RunListResult([]); }),
            new SessionOptions { MaxInFlight = 2, ProgressInterval = TimeSpan.Zero });
        await using var _ = h;
        await using var __ = client;

        var a = client.ListRunsAsync();
        var b = client.ListRunsAsync();
        var c = client.ListRunsAsync();
        var e = await Assert.ThrowsAsync<HelperException>(() => c.WaitAsync(Timeout));
        Assert.Equal(IpcErrorCode.TooManyInFlight, e.Code);
        release.SetResult();
        await Task.WhenAll(a, b).WaitAsync(Timeout);
    }

    [Fact]
    public async Task Handler_faults_do_not_leak_details_to_the_client()
    {
        var (h, client) = await Harness.StartAsync(new DelegateHandler((r, c) =>
            r is TrimStandbyMemoryRequest ? throw new InvalidOperationException("secret path C:\\x") :
            r is RunMaintenanceRequest ? throw new HelperException(IpcErrorCode.NotFound, "No such action.") :
            Echo(r, c)));
        await using var _ = h;
        await using var __ = client;

        var internalErr = await Assert.ThrowsAsync<HelperException>(() => client.TrimStandbyMemoryAsync().WaitAsync(Timeout));
        Assert.Equal(IpcErrorCode.Internal, internalErr.Code);
        Assert.DoesNotContain("secret", internalErr.Message);
        Assert.Contains(h.Audit.Entries, e => e.Detail is { } d && d.Contains("secret path"));

        var notFound = await Assert.ThrowsAsync<HelperException>(() => client.RunMaintenanceAsync("maint.nope").WaitAsync(Timeout));
        Assert.Equal(IpcErrorCode.NotFound, notFound.Code);

        // connection still fine
        Assert.Empty((await client.ListRunsAsync().WaitAsync(Timeout)).Runs);
    }

    [Fact]
    public async Task Progress_is_throttled_but_the_final_step_always_arrives()
    {
        var (h, client) = await Harness.StartAsync(new DelegateHandler((r, c) =>
        {
            for (var i = 1; i <= 1000; i++) c.Progress.Report(new OperationProgress(i / 1000.0, "scanning"));
            return Task.FromResult<HelperResult>(new OkResult(true, null));
        }), new SessionOptions { ProgressInterval = TimeSpan.FromSeconds(30) });
        await using var _ = h;
        await using var __ = client;

        var seen = new ConcurrentQueue<ProgressMessage>();
        await client.SendAsync<OkResult>(new ScanJunkRequest(["junk.a"]), new SyncProgress(seen), default).WaitAsync(Timeout);
        var all = seen.ToArray();
        Assert.Equal(2, all.Length); // first report (stage change) and the final 100%
        Assert.Equal(1.0, all[^1].Fraction);
    }

    [Fact]
    public async Task Rejected_client_gets_one_unauthorized_error()
    {
        var (client, server) = DuplexStream.CreatePair();
        await HelperSession.RejectAsync(server, IpcErrorCode.Unauthorized, "Not a Clean My Windows app.", default);
        await server.DisposeAsync();

        var helper = new HelperClient(client);
        await helper.Completion.WaitAsync(Timeout);
        var fault = Assert.IsType<HelperException>(helper.Fault);
        Assert.Equal(IpcErrorCode.Unauthorized, fault.Code);
        var e = await Assert.ThrowsAsync<HelperException>(() => helper.ListRunsAsync().WaitAsync(Timeout));
        Assert.Equal(IpcErrorCode.Unauthorized, e.Code);
        await helper.DisposeAsync();
    }
}
