using System.Buffers.Binary;
using System.Text;
using System.Text.Json;

namespace Spruce.Ipc.Tests;

public class FramingTests
{
    public static TheoryData<HelperMessage> AllMessages() => new()
    {
        new HelloRequest(1, "0.1.0") { Id = 1 },
        new DetectTweaksRequest(["privacy.telemetry", "taskbar.widgets"]) { Id = 2 },
        new ApplyTweaksRequest([new TweakChange("privacy.telemetry", true), new TweakChange("uac.off", false)], ExpertMode: true) { Id = 3 },
        new UndoRunRequest("run-20261207-1") { Id = 4 },
        new UndoTweakRequest("run-20261207-1", "privacy.telemetry") { Id = 5 },
        new ListRunsRequest { Id = 6 },
        new ScanJunkRequest(["junk.windows-temp"]) { Id = 7 },
        new CleanJunkRequest("AbCdEfGhIjKlMnOpQrStUv", ["i1", "i2"]) { Id = 8 },
        new RunMaintenanceRequest("maint.flush-dns") { Id = 9 },
        new CreateRestorePointRequest { Id = 10 },
        new DefenderStatusRequest { Id = 11 },
        new DefenderScanRequest(DefenderScanType.Full) { Id = 12 },
        new RemoveThreatsRequest { Id = 13 },
        new RemoveAppxRequest(["Microsoft.BingNews"]) { Id = 14 },
        new ReinstallAppxRequest(["Microsoft.BingNews"]) { Id = 15 },
        new TrimStandbyMemoryRequest { Id = 16 },
        new CancelRequest(7) { Id = 17 },
        new ProgressMessage(0.5, "scanning", @"C:\Windows\Temp\x.tmp") { Id = 7 },
        new ProgressMessage(null, null, null) { Id = 7 },
        new ErrorMessage(IpcErrorCode.Busy, "busy") { Id = 3 },
        new ResultMessage(new HelloResult(1, "0.1.0", ["tweaks"], true)) { Id = 1 },
        new ResultMessage(new TweakStatesResult([new TweakState("a.b", TweakStatus.Partial, null)])) { Id = 2 },
        new ResultMessage(new RunResult("run-1", [new TweakOutcome("a.b", false, "denied")], RestartKind.SignOut, true)) { Id = 3 },
        new ResultMessage(new UndoResult("run-1", 3, 1, [new TweakOutcome("a.b", false, "access denied")])) { Id = 4 },
        new ResultMessage(new RunResult("", [], RestartKind.None, false, Cancelled: true)) { Id = 3 },
        new ApplyTweaksRequest([new TweakChange("a.b", true)], false, ContinueWithoutRestorePoint: true) { Id = 18 },
        new ResultMessage(new RunListResult([new RunSummary("run-1", DateTimeOffset.UnixEpoch, "tweaks", 3, false)])) { Id = 6 },
        new ResultMessage(new JunkScanResult("AbCdEfGhIjKlMnOpQrStUv", DateTimeOffset.UnixEpoch, [new JunkItem("i1", "junk.windows-temp", "Temp", "System junk", JunkItemStatus.AppRunning, 1234, 5, true, [@"C:\Windows\Temp"], "Close Chrome to clean this")])) { Id = 7 },
        new ResultMessage(new CleanResult(1234, 5, 1, ["i2"])) { Id = 8 },
        new ResultMessage(new CleanResult(1234, 5, 1, [], "20261207-101500-a1b2c3")) { Id = 8 },
        new ResultMessage(new MaintenanceResult("maint.flush-dns", true, 0, "ok", RestartKind.None)) { Id = 9 },
        new ResultMessage(new RestorePointResult(false, true, DateTimeOffset.UnixEpoch)) { Id = 10 },
        new ResultMessage(new DefenderStatusResult(true, true, null, "1.1", null)) { Id = 11 },
        new ResultMessage(new DefenderThreatsResult([new ThreatInfo(9, "EICAR", "Severe", ["file:C:\\x"], true)])) { Id = 12 },
        new ResultMessage(new AppxResult([new AppxOutcome("Microsoft.BingNews", true, null)])) { Id = 14 },
        new ResultMessage(new OkResult(true, null)) { Id = 16 },
        new ListHoldingsRequest { Id = 19 },
        new RestoreHoldingRequest("20261207-101500-a1b2c3") { Id = 20 },
        new RestoreHoldingRequest("20261207-101500-a1b2c3", ["h0", "h3"]) { Id = 21 },
        new ResultMessage(new HoldingListResult([new HoldingInfo("20261207-101500-a1b2c3", DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch.AddDays(7),
            3, 4096, [new HeldItemInfo("h0", @"C:\Windows\Temp\x.tmp", 1024), new HeldItemInfo("h1", null, 3072)], ItemsTruncated: true)])) { Id = 19 },
        new ResultMessage(new HoldingRestoreResult("20261207-101500-a1b2c3", 1, 1, 0, 1, [new HeldItemOutcome("h3", "Something is at the original place again.")])) { Id = 21 },
    };

    [Theory]
    [MemberData(nameof(AllMessages))]
    public async Task Every_message_round_trips_through_a_frame(HelperMessage message)
    {
        using var ms = new MemoryStream();
        await FrameCodec.WriteMessageAsync(ms, message, IpcConstants.MaxFrameBytes, default);

        ms.Position = 0;
        var len = BinaryPrimitives.ReadInt32LittleEndian(ms.ToArray().AsSpan(0, 4));
        Assert.Equal(ms.Length - 4, len);

        var frame = await FrameCodec.ReadFrameAsync(ms, IpcConstants.MaxFrameBytes, default);
        var back = IpcSerializer.Deserialize(frame!);

        Assert.Equal(message.GetType(), back.GetType());
        Assert.Equal(Encoding.UTF8.GetString(IpcSerializer.Serialize(message)), Encoding.UTF8.GetString(IpcSerializer.Serialize(back)));
        Assert.Null(await FrameCodec.ReadFrameAsync(ms, IpcConstants.MaxFrameBytes, default)); // clean EOF after the frame
    }

    [Fact]
    public void Wire_format_uses_op_discriminator_camelCase_and_string_enums()
    {
        var json = Encoding.UTF8.GetString(IpcSerializer.Serialize(new DefenderScanRequest(DefenderScanType.Quick) { Id = 5 }));
        using var doc = JsonDocument.Parse(json);
        Assert.Equal("defenderScan", doc.RootElement.GetProperty("op").GetString());
        Assert.Equal(5, doc.RootElement.GetProperty("id").GetInt64());
        Assert.Equal("quick", doc.RootElement.GetProperty("kind").GetString());

        var result = Encoding.UTF8.GetString(IpcSerializer.Serialize(new ErrorMessage(IpcErrorCode.FrameTooLarge, "x") { Id = 0 }));
        Assert.Contains("\"code\":\"frameTooLarge\"", result);
    }

    [Fact]
    public void Op_need_not_come_first()
    {
        var m = IpcSerializer.Deserialize("""{"id":3,"actionId":"maint.flush-dns","op":"runMaintenance"}"""u8);
        var r = Assert.IsType<RunMaintenanceRequest>(m);
        Assert.Equal(3, r.Id);
        Assert.Equal("maint.flush-dns", r.ActionId);
    }

    [Fact]
    public async Task Frame_one_byte_over_the_limit_is_rejected_without_reading_the_body()
    {
        const int limit = 1024;
        using var ms = new MemoryStream();
        var header = new byte[4];
        BinaryPrimitives.WriteInt32LittleEndian(header, limit + 1);
        ms.Write(header);
        ms.Write(new byte[limit + 1]);
        ms.Position = 0;

        var e = await Assert.ThrowsAsync<IpcProtocolException>(() => FrameCodec.ReadFrameAsync(ms, limit, default).AsTask());
        Assert.Equal(IpcErrorCode.FrameTooLarge, e.Code);
        Assert.Equal(4, ms.Position); // body untouched: nothing was allocated or read for it
    }

    [Fact]
    public async Task Huge_length_prefix_is_rejected()
    {
        using var ms = new MemoryStream([0xFF, 0xFF, 0xFF, 0x7F]);
        var e = await Assert.ThrowsAsync<IpcProtocolException>(() => FrameCodec.ReadFrameAsync(ms, IpcConstants.MaxFrameBytes, default).AsTask());
        Assert.Equal(IpcErrorCode.FrameTooLarge, e.Code);
    }

    [Theory]
    [InlineData(new byte[] { 0, 0, 0, 0 })]            // zero length
    [InlineData(new byte[] { 0xFF, 0xFF, 0xFF, 0xFF })] // negative length
    [InlineData(new byte[] { 5, 0 })]                   // truncated header
    [InlineData(new byte[] { 5, 0, 0, 0, (byte)'{' })]  // truncated body
    public async Task Broken_frames_are_malformed(byte[] bytes)
    {
        using var ms = new MemoryStream(bytes);
        var e = await Assert.ThrowsAsync<IpcProtocolException>(() => FrameCodec.ReadFrameAsync(ms, IpcConstants.MaxFrameBytes, default).AsTask());
        Assert.Equal(IpcErrorCode.MalformedFrame, e.Code);
    }

    [Fact]
    public async Task Writer_refuses_to_send_oversize_frames()
    {
        using var ms = new MemoryStream();
        var e = await Assert.ThrowsAsync<IpcProtocolException>(() => FrameCodec.WriteFrameAsync(ms, new byte[2048], 1024, default).AsTask());
        Assert.Equal(IpcErrorCode.FrameTooLarge, e.Code);
        Assert.Equal(0, ms.Length);
    }

    [Fact]
    public async Task Frames_split_across_many_small_reads_reassemble()
    {
        var body = IpcSerializer.Serialize(new ScanJunkRequest(["junk.a", "junk.b"]) { Id = 9 });
        using var ms = new MemoryStream();
        await FrameCodec.WriteFrameAsync(ms, body, IpcConstants.MaxFrameBytes, default);
        using var trickle = new TrickleStream(ms.ToArray());
        var frame = await FrameCodec.ReadFrameAsync(trickle, IpcConstants.MaxFrameBytes, default);
        Assert.Equal(body, frame);
    }

    /// <summary>Returns at most one byte per read, like a slow pipe.</summary>
    private sealed class TrickleStream(byte[] data) : MemoryStream(data)
    {
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default) =>
            base.ReadAsync(buffer[..Math.Min(1, buffer.Length)], ct);
    }
}
