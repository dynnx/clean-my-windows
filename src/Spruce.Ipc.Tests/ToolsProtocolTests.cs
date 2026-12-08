using System.Collections.Concurrent;
using System.Text;

namespace Spruce.Ipc.Tests;

/// <summary>My Tools ops on the wire: shapes, validation, who may call them, and the maintenance console stream.</summary>
public class ToolsProtocolTests
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    private static T RoundTrip<T>(T message) where T : HelperMessage =>
        Assert.IsType<T>(IpcSerializer.Deserialize(IpcSerializer.Serialize(message)));

    [Fact]
    public void New_requests_and_results_round_trip()
    {
        Assert.Equal(DnsChoice.Quad9, RoundTrip(new SetDnsRequest(DnsChoice.Quad9) { Id = 1 }).Provider);
        Assert.Equal(40, RoundTrip(new SetCoreParkingRequest(40) { Id = 1 }).MinCoresPercent);
        var hosts = RoundTrip(new WriteHostsRequest([new HostsEntryData("0.0.0.0", "ads.example", true, "note"), new HostsEntryData("::1", "h", false)]) { Id = 1 });
        Assert.Equal(2, hosts.Entries.Count);
        Assert.Null(hosts.Entries[1].Comment);
        var fix = RoundTrip(new FixRegistryRequest("tok_tok_tok_tok_tok_", ["r0", "r3"], true) { Id = 1 });
        Assert.Equal(["r0", "r3"], fix.ItemIds);
        Assert.True(fix.ExpertMode);
        Assert.True(RoundTrip(new DeleteOldShadowCopiesRequest(true) { Id = 1 }).ExpertMode);
        Assert.IsType<ScanRegistryRequest>(RoundTrip(new ScanRegistryRequest { Id = 1 }));
        Assert.IsType<ListShadowCopiesRequest>(RoundTrip(new ListShadowCopiesRequest { Id = 1 }));
        Assert.True(RoundTrip(new RunMaintenanceRequest("maint.sfc", true) { Id = 1 }).StreamOutput);

        var scan = (RegistryScanResult)RoundTrip(new ResultMessage(new RegistryScanResult("tok", DateTimeOffset.UnixEpoch,
            [new RegistryIssueData("r0", RegistryIssueType.BrokenAppPath, "x.exe", @"C:\x.exe")]))).Result;
        Assert.Equal(RegistryIssueType.BrokenAppPath, Assert.Single(scan.Issues).Kind);
        Assert.Equal("run1", ((ToolRunResult)RoundTrip(new ResultMessage(new ToolRunResult("run1", 2, 0))).Result).RunId);
        Assert.Equal(3, ((ShadowCopyDeleteResult)RoundTrip(new ResultMessage(new ShadowCopyDeleteResult(3, 0, 1))).Result).Deleted);
        Assert.True(Assert.Single(((ShadowCopyListResult)RoundTrip(new ResultMessage(new ShadowCopyListResult(
            [new ShadowCopyData("{x}", "C:", DateTimeOffset.UnixEpoch, true)]))).Result).Copies).IsNewest);
        Assert.Equal(@"C:\b", ((RegistryFixResultData)RoundTrip(new ResultMessage(new RegistryFixResultData("r", 1, 0, @"C:\b"))).Result).BackupFolder);
    }

    [Fact]
    public void Older_clients_run_maintenance_without_the_stream_field()
    {
        var r = Assert.IsType<RunMaintenanceRequest>(IpcSerializer.Deserialize(Encoding.UTF8.GetBytes("""{"op":"runMaintenance","id":2,"actionId":"maint.sfc"}""")));
        Assert.False(r.StreamOutput);
    }

    [Fact]
    public void A_dns_provider_outside_the_fixed_list_is_malformed()
    {
        var e = Assert.Throws<IpcProtocolException>(() => IpcSerializer.Deserialize(Encoding.UTF8.GetBytes("""{"op":"setDns","id":2,"provider":"10.0.0.1"}""")));
        Assert.Equal(IpcErrorCode.MalformedJson, e.Code);
        Assert.NotNull(RequestValidator.Validate(new SetDnsRequest((DnsChoice)42) { Id = 1 }));
    }

    [Theory]
    [InlineData(-1, false)]
    [InlineData(0, true)]
    [InlineData(100, true)]
    [InlineData(101, false)]
    public void Core_parking_takes_a_percentage(int value, bool ok) =>
        Assert.Equal(ok, RequestValidator.Validate(new SetCoreParkingRequest(value) { Id = 1 }) is null);

    public static TheoryData<string, string, string?> BadHosts => new()
    {
        { "1.2.3.4;calc", "a.example", null },
        { "1.2.3.4 ", "a.example", null },
        { "", "a.example", null },
        { "0.0.0.0", "a b", null },
        { "0.0.0.0", "a#b", null },
        { "0.0.0.0", "a\nb", null },
        { "0.0.0.0", "-a", null },
        { "0.0.0.0", "a.example", "two\r\nlines" },
        { "0.0.0.0", "a.example", new string('x', 201) },
    };

    [Theory]
    [MemberData(nameof(BadHosts))]
    public void Hosts_entries_that_could_break_the_file_are_refused(string address, string host, string? comment) =>
        Assert.NotNull(RequestValidator.Validate(new WriteHostsRequest([new HostsEntryData(address, host, true, comment)]) { Id = 1 }));

    [Fact]
    public void Hosts_lists_are_limited_and_an_empty_list_is_allowed()
    {
        Assert.Null(RequestValidator.Validate(new WriteHostsRequest([]) { Id = 1 }));
        Assert.Null(RequestValidator.Validate(new WriteHostsRequest([new HostsEntryData("2606:4700:4700::1111", "one.one", true, "fine")]) { Id = 1 }));
        var many = Enumerable.Range(0, 2001).Select(i => new HostsEntryData("0.0.0.0", $"h{i}.example", true)).ToList();
        Assert.NotNull(RequestValidator.Validate(new WriteHostsRequest(many) { Id = 1 }));
    }

    [Fact]
    public void Registry_fix_needs_a_scan_token_and_ids()
    {
        Assert.NotNull(RequestValidator.Validate(new FixRegistryRequest("short", ["r0"], true) { Id = 1 }));
        Assert.NotNull(RequestValidator.Validate(new FixRegistryRequest("tok_tok_tok_tok_tok_", [], true) { Id = 1 }));
        Assert.NotNull(RequestValidator.Validate(new FixRegistryRequest("tok_tok_tok_tok_tok_", [@"HKLM\SOFTWARE"], true) { Id = 1 }));
        Assert.Null(RequestValidator.Validate(new FixRegistryRequest("tok_tok_tok_tok_tok_", ["r0"], true) { Id = 1 }));
    }

    [Fact]
    public void Changes_are_serialised_and_need_an_elevated_administrator()
    {
        HelperRequest[] changes = [new SetDnsRequest(DnsChoice.Google), new SetCoreParkingRequest(100), new WriteHostsRequest([]),
            new FixRegistryRequest("tok_tok_tok_tok_tok_", ["r0"], true), new DeleteOldShadowCopiesRequest(true)];
        foreach (var c in changes)
        {
            Assert.True(OpInfo.IsMutating(c), OpInfo.OpName(c));
            Assert.Equal(OpAccess.ElevatedAdminOnly, OpInfo.Access(c));
        }
        Assert.False(OpInfo.IsMutating(new ScanRegistryRequest()));
        Assert.Equal(OpAccess.ElevatedAdminOnly, OpInfo.Access(new ScanRegistryRequest()));
        Assert.False(OpInfo.IsMutating(new ListShadowCopiesRequest()));
        Assert.Equal(OpAccess.AdminOnly, OpInfo.Access(new ListShadowCopiesRequest()));
    }

    [Fact]
    public async Task Console_output_is_never_throttled_but_ordinary_progress_still_is()
    {
        var (h, client) = await Harness.StartAsync(new DelegateHandler((r, c) =>
        {
            for (var i = 0; i < 40; i++)
            {
                c.Progress.Report(new OperationProgress(null, ProgressStages.Output, $"line {i}"));
                c.Progress.Report(new OperationProgress(i / 40.0, "running", "SFC"));
            }
            c.Progress.Report(new OperationProgress(null, ProgressStages.OutputError, "an error line"));
            return Task.FromResult<HelperResult>(new MaintenanceResult("maint.sfc", true, 0, "done", RestartKind.None));
        }), new SessionOptions { ProgressInterval = TimeSpan.FromSeconds(30) });
        await using var _ = h;
        await using var __ = client;
        var seen = new ConcurrentQueue<ProgressMessage>();
        await client.RunMaintenanceAsync("maint.sfc", new SyncProgress(seen), streamOutput: true).WaitAsync(Timeout);
        var lines = seen.Where(p => p.Stage == ProgressStages.Output).Select(p => p.Detail).ToList();
        Assert.Equal(Enumerable.Range(0, 40).Select(i => $"line {i}"), lines);
        Assert.Contains(seen, p => p is { Stage: ProgressStages.OutputError, Detail: "an error line" });
        Assert.Single(seen, p => p.Stage == "running"); // the interval still applies to ordinary progress
        Assert.Contains(h.Audit.Entries, e => e.Op == "runMaintenance" && e.Phase == "start" && e.Detail!.Contains("\"streamOutput\":true"));
    }

    [Fact]
    public async Task Bad_tool_requests_are_refused_before_the_handler_runs()
    {
        var ran = 0;
        var (h, client) = await Harness.StartAsync(new DelegateHandler((_, _) =>
        {
            Interlocked.Increment(ref ran);
            return Task.FromResult<HelperResult>(new ToolRunResult("", 0, 0));
        }));
        await using var _ = h;
        await using var __ = client;
        var e = await Assert.ThrowsAsync<HelperException>(() => client.SetCoreParkingAsync(250).WaitAsync(Timeout));
        Assert.Equal(IpcErrorCode.BadRequest, e.Code);
        e = await Assert.ThrowsAsync<HelperException>(() => client.WriteHostsAsync([new HostsEntryData("0.0.0.0", "evil\r\n1.2.3.4 bank.example", true)]).WaitAsync(Timeout));
        Assert.Equal(IpcErrorCode.BadRequest, e.Code);
        Assert.Equal(0, ran);
        Assert.Equal("", (await client.SetDnsAsync(DnsChoice.Cloudflare).WaitAsync(Timeout)).RunId);
        Assert.Equal(1, ran);
    }
}
