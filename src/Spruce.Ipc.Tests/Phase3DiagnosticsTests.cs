namespace Spruce.Ipc.Tests;

/// <summary>Phase 3: trace ids from the client to the helper's audit log, the catalog hash in the hello, exportDiagnostics.</summary>
public sealed class Phase3DiagnosticsTests
{
    [Fact]
    public async Task Every_request_carries_a_trace_id_into_the_audit_log_and_the_handler()
    {
        string? seen = null;
        var (h, client) = await Harness.StartAsync(new DelegateHandler((_, _) =>
        {
            seen = IpcTrace.Current;
            return Task.FromResult<HelperResult>(new OkResult(true, null));
        }));
        await using (h)
        await using (client)
        {
            using (IpcTrace.Begin("trace-abc-123"))
                await client.TrimStandbyMemoryAsync().WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Equal("trace-abc-123", seen);
            Assert.Contains(h.Audit.Entries, e => e.Op == "trimStandbyMemory" && e.Phase == "end" && e.TraceId == "trace-abc-123");

            // Without an ambient id the client makes one up, so every request can be followed.
            await client.TrimStandbyMemoryAsync().WaitAsync(TimeSpan.FromSeconds(5));
            Assert.True(IpcTrace.IsValid(seen));
            Assert.NotEqual("trace-abc-123", seen);
        }
    }

    [Fact]
    public async Task A_helper_error_carries_the_trace_id_for_the_logs_but_not_in_its_message()
    {
        var (h, client) = await Harness.StartAsync(new DelegateHandler((_, _) => throw new HelperException(IpcErrorCode.Failed, "nope")));
        await using (h)
        await using (client)
        {
            using var _ = IpcTrace.Begin("t-1");
            var e = await Assert.ThrowsAsync<HelperException>(() => client.TrimStandbyMemoryAsync().WaitAsync(TimeSpan.FromSeconds(5)));
            Assert.Equal("t-1", e.TraceId);
            Assert.Equal("nope", e.Message);
            Assert.Contains("t-1", e.ToString(), StringComparison.Ordinal);
        }
    }

    [Theory]
    [InlineData("has space")]
    [InlineData("a/b")]
    [InlineData("")]
    public void A_bad_trace_id_is_refused(string trace) =>
        Assert.Equal("Invalid traceId.", RequestValidator.Validate(new ListRunsRequest { Id = 1, TraceId = trace }));

    [Fact]
    public void Trace_id_is_left_out_of_the_wire_when_absent()
    {
        var json = System.Text.Encoding.UTF8.GetString(IpcSerializer.Serialize(new ListRunsRequest { Id = 1 }));
        Assert.DoesNotContain("traceId", json, StringComparison.Ordinal);
        var back = (ListRunsRequest)IpcSerializer.Deserialize(IpcSerializer.Serialize(new ListRunsRequest { Id = 1, TraceId = "x1" }));
        Assert.Equal("x1", back.TraceId);
    }

    [Fact]
    public void Hello_and_diagnostics_round_trip()
    {
        var hello = (HelloRequest)IpcSerializer.Deserialize(IpcSerializer.Serialize(new HelloRequest(1, "1.0", "ab12") { Id = 1 }));
        Assert.Equal("ab12", hello.CatalogHash);
        // An older client's hello (no hash) is still valid.
        Assert.Null(((HelloRequest)IpcSerializer.Deserialize("""{"op":"hello","id":1,"protocolVersion":1,"clientVersion":"x"}"""u8)).CatalogHash);
        Assert.Equal("Invalid catalogHash.", RequestValidator.Validate(new HelloRequest(1, "1.0", "not hex!") { Id = 1 }));

        var result = (ResultMessage)IpcSerializer.Deserialize(IpcSerializer.Serialize(new ResultMessage(new DiagnosticsResult([1, 2, 3])) { Id = 2 }));
        Assert.Equal([1, 2, 3], ((DiagnosticsResult)result.Result).Zip);
        Assert.Equal(OpAccess.AdminOnly, OpInfo.Access(new ExportDiagnosticsRequest()));
        Assert.False(OpInfo.IsMutating(new ExportDiagnosticsRequest()));
        Assert.Null(RequestValidator.Validate(new ExportDiagnosticsRequest { Id = 3 }));
    }

    [Fact]
    public void Catalog_hash_follows_the_files()
    {
        var dir = Directory.CreateTempSubdirectory("cmw-catalog-");
        try
        {
            Directory.CreateDirectory(Path.Combine(dir.FullName, "tweaks"));
            File.WriteAllText(Path.Combine(dir.FullName, "tweaks", "a.json"), "{}");
            var first = CatalogHash.TryCompute(dir.FullName);
            Assert.NotNull(first);
            Assert.Equal(32, first!.Length);
            Assert.Equal(first, CatalogHash.TryCompute(dir.FullName));
            File.WriteAllText(Path.Combine(dir.FullName, "tweaks", "a.json"), "{ }");
            Assert.True(CatalogHash.Differ(first, CatalogHash.TryCompute(dir.FullName)));
            Assert.Null(CatalogHash.TryCompute(Path.Combine(dir.FullName, "missing")));
            Assert.False(CatalogHash.Differ(null, first));
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task A_helper_with_another_catalog_is_refused_with_the_repair_sentence()
    {
        var handler = new HashHandler("00ff");
        var h = new Harness(handler);
        var client = new HelperClient(h.ClientSide, ownsStream: false);
        await using (h)
        await using (client)
        {
            var before = CatalogHandshake.LocalHash;
            CatalogHandshake.LocalHash = "11ee";
            try
            {
                var e = await Assert.ThrowsAsync<HelperException>(() => client.HelloAsync("1.0").WaitAsync(TimeSpan.FromSeconds(5)));
                Assert.Equal(IpcErrorCode.VersionMismatch, e.Code);
                Assert.Equal(CatalogHandshake.RepairMessage, e.Message);
                Assert.True(CatalogHandshake.IsMismatch(e));
                Assert.True(CatalogHandshake.MismatchSeen);
                Assert.Equal("11ee", handler.Received);
            }
            finally
            {
                CatalogHandshake.LocalHash = before;
            }
        }
    }

    private sealed class HashHandler(string hash) : IHelperHandler
    {
        public string? Received { get; private set; }

        public Task<HelperResult> HandleAsync(HelperRequest request, RequestContext context)
        {
            Received = (request as HelloRequest)?.CatalogHash;
            return Task.FromResult<HelperResult>(new HelloResult(IpcConstants.ProtocolVersion, "test", ["tweaks"], false, hash));
        }
    }
}
