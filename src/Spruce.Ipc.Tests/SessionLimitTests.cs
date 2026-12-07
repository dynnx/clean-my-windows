namespace Spruce.Ipc.Tests;

/// <summary>Safety review 3 (2026-12-07), privilege #6: connections that hold the helper without using it.</summary>
public class SessionLimitTests
{
    private static Task<HelperResult> Ok(HelperRequest r, RequestContext c) => Task.FromResult<HelperResult>(new OkResult(true, null));
    private static Task<HelperResult> Runs(HelperRequest r, RequestContext c) => Task.FromResult<HelperResult>(new RunListResult([]));

    [Fact]
    public async Task Client_that_never_reads_is_disconnected()
    {
        var options = new SessionOptions
        {
            ProgressInterval = TimeSpan.Zero, RateBurst = 100_000, RatePerSecond = 100_000,
            WriteTimeout = TimeSpan.FromMilliseconds(300), MaxQueuedReplies = 64,
        };
        await using var h = new Harness(new DelegateHandler(Ok), options);
        await h.HelloRawAsync();

        // Each refused request queues an error reply nobody reads. The in-memory pipe stops taking writes after 64 KB.
        var pad = new string('x', 2000);
        var sender = Task.Run(async () =>
        {
            try
            {
                for (var i = 0; i < 5000 && !h.ServerTask.IsCompleted; i++)
                    await h.SendRawAsync($$"""{"op":"nope{{pad}}","id":{{i + 10}}}""");
            }
            catch (Exception) { /* the server hung up */ }
        });
        var finished = await Task.WhenAny(h.ServerTask, Task.Delay(TimeSpan.FromSeconds(20)));
        Assert.Same(h.ServerTask, finished);
        Assert.Contains(h.Audit.Entries, e => e.Op == "connect" && e.Phase == "close");
        await sender.WaitAsync(TimeSpan.FromSeconds(5)).ContinueWith(_ => { });
    }

    [Fact]
    public async Task Unread_replies_past_the_cap_close_the_connection_even_while_writes_still_go_through()
    {
        // Writes never time out here; the cap alone must end it.
        var options = new SessionOptions
        {
            ProgressInterval = TimeSpan.Zero, RateBurst = 100_000, RatePerSecond = 100_000,
            WriteTimeout = TimeSpan.FromMinutes(10), MaxQueuedReplies = 8,
        };
        await using var h = new Harness(new DelegateHandler(Ok), options);
        await h.HelloRawAsync();
        var pad = new string('x', 4000);
        var sender = Task.Run(async () =>
        {
            try
            {
                for (var i = 0; i < 5000 && !h.ServerTask.IsCompleted; i++)
                    await h.SendRawAsync($$"""{"op":"nope{{pad}}","id":{{i + 10}}}""");
            }
            catch (Exception) { }
        });
        var finished = await Task.WhenAny(h.ServerTask, Task.Delay(TimeSpan.FromSeconds(20)));
        Assert.Same(h.ServerTask, finished);
        Assert.Single(h.Audit.Entries, e => e.Op == "queue" && e.Phase == "disconnected");
        await sender.WaitAsync(TimeSpan.FromSeconds(5)).ContinueWith(_ => { });
    }

    [Fact]
    public async Task Idle_connection_is_closed_after_hello()
    {
        var options = new SessionOptions { ProgressInterval = TimeSpan.Zero, IdleTimeout = TimeSpan.FromMilliseconds(300) };
        var (h, client) = await Harness.StartAsync(new DelegateHandler(Runs), options);
        await using var _ = h;
        await client.ListRunsAsync().WaitAsync(TimeSpan.FromSeconds(5));
        var finished = await Task.WhenAny(h.ServerTask, Task.Delay(TimeSpan.FromSeconds(10)));
        Assert.Same(h.ServerTask, finished);
        Assert.Contains(h.Audit.Entries, e => e.Op == "idle" && e.Phase == "disconnected");
    }

    [Fact]
    public async Task A_connection_waiting_on_a_long_request_is_not_idle()
    {
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        async Task<HelperResult> Slow(HelperRequest r, RequestContext c)
        {
            await release.Task.WaitAsync(c.CancellationToken);
            return new RunListResult([]);
        }
        var options = new SessionOptions { ProgressInterval = TimeSpan.Zero, IdleTimeout = TimeSpan.FromMilliseconds(200) };
        var (h, client) = await Harness.StartAsync(new DelegateHandler(Slow), options);
        await using var _ = h;
        var call = client.ListRunsAsync();
        await Task.Delay(TimeSpan.FromMilliseconds(900));
        Assert.False(h.ServerTask.IsCompleted, "closed while a request was still running");
        release.SetResult();
        Assert.Empty((await call.WaitAsync(TimeSpan.FromSeconds(5))).Runs);
        // Once it has finished, the idle clock runs again.
        var finished = await Task.WhenAny(h.ServerTask, Task.Delay(TimeSpan.FromSeconds(10)));
        Assert.Same(h.ServerTask, finished);
    }
}
