using Spruce.Client.Helper;
using Spruce.Core.Tests.Fakes;
using Spruce.Ipc;

namespace Spruce.Client.Tests;

/// <summary>"Start helper" or the live re-check found the helper running with its own connection: the shared connection
/// forgets its last failed connect, so the next call tries the pipe instead of failing until the back-off ends.</summary>
public class HelperBackoffResetTests
{
    [Fact]
    public async Task Forgetting_the_failure_makes_the_next_call_try_the_pipe_again()
    {
        var clock = new FakeClock(DateTimeOffset.UnixEpoch);
        var connects = 0;
        await using var conn = new HelperConnection(_ =>
        {
            connects++;
            return Task.FromException<(HelperClient, HelloResult)>(new IOException("pipe not found"));
        }, clock);

        await Assert.ThrowsAsync<HelperUnavailableException>(() => conn.HelloAsync(default));
        await Assert.ThrowsAsync<HelperUnavailableException>(() => conn.HelloAsync(default));
        Assert.Equal(1, connects);                           // back-off armed: no second wait for the pipe

        await conn.ForgetFailureAsync();
        await Assert.ThrowsAsync<HelperUnavailableException>(() => conn.HelloAsync(default));
        Assert.Equal(2, connects);                           // tried again at once, well inside the back-off
    }

    [Fact]
    public async Task A_helper_that_came_up_is_used_right_after_the_failure_is_forgotten()
    {
        await using var helper = new FakeHelper { Down = true };
        var clock = new FakeClock(DateTimeOffset.UnixEpoch);
        await using var conn = helper.Connection(clock);

        await Assert.ThrowsAsync<HelperUnavailableException>(() => conn.HelloAsync(default));
        helper.Down = false;                                 // "Start helper" succeeded
        await conn.ForgetFailureAsync();
        Assert.Equal("9.9.9", (await conn.HelloAsync(default)).HelperVersion);
        Assert.Equal(1, helper.Connects);
    }

    [Fact]
    public async Task Offline_connection_ignores_forgetting()
    {
        var offline = new OfflineHelperConnection("no helper");
        await offline.ForgetFailureAsync();
        await Assert.ThrowsAsync<HelperUnavailableException>(() => offline.HelloAsync(default));
    }
}
