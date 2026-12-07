using System.IO.Pipes;

namespace Spruce.Ipc.Tests;

/// <summary>Runs the real named-pipe transport. On macOS/Linux .NET maps named pipes to Unix domain sockets,
/// so this covers the transport code path; the Windows access list and caller checks live in Spruce.Helper.</summary>
public class NamedPipeTests
{
    [Fact]
    public async Task Client_and_session_talk_over_a_real_named_pipe()
    {
        var name = "Spruce.Helper.test." + Guid.NewGuid().ToString("N")[..12];
        var audit = new RecordingAudit();
        var shared = new HelperServerContext(audit);
        await using var server = new NamedPipeServerStream(name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);

        var serverTask = Task.Run(async () =>
        {
            await server.WaitForConnectionAsync();
            var session = new HelperSession(server, new DelegateHandler((r, c) =>
            {
                c.Progress.Report(new OperationProgress(0.5, "scanning", "half"));
                return Task.FromResult<HelperResult>(new RunListResult([new RunSummary("run-1", DateTimeOffset.UnixEpoch, "tweaks", 2, false)]));
            }), shared, ClientIdentity.Unknown, new SessionOptions { ProgressInterval = TimeSpan.Zero });
            await session.RunAsync(CancellationToken.None);
        });

        var (client, hello) = await NamedPipeTransport.ConnectClientAsync("0.1.0", TimeSpan.FromSeconds(5), default, name, requirePrivilegedServer: false);
        Assert.Equal(IpcConstants.ProtocolVersion, hello.ProtocolVersion);

        var progress = new System.Collections.Concurrent.ConcurrentQueue<ProgressMessage>();
        var runs = await client.SendAsync<RunListResult>(new ListRunsRequest(), new SyncProgress(progress), default).WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal("run-1", Assert.Single(runs.Runs).RunId);
        Assert.Equal("half", Assert.Single(progress).Detail);

        await client.DisposeAsync();
        await serverTask.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Contains(audit.Entries, e => e.Op == "connect" && e.Phase == "close");
    }

    [Fact]
    public async Task Connect_times_out_when_no_helper_is_listening()
    {
        var name = "Spruce.Helper.absent." + Guid.NewGuid().ToString("N")[..12];
        await Assert.ThrowsAsync<TimeoutException>(() =>
            NamedPipeTransport.ConnectAsync(TimeSpan.FromMilliseconds(200), default, name, requirePrivilegedServer: false));
    }
}
