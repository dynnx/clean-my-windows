using Spruce.Helper;

namespace Spruce.Ipc.Tests;

/// <summary>listHoldings / restoreHolding: shape checks, wire format, session rules, and the helper's hold rules
/// (owner check, manifest and path checks) from the linked Spruce.Helper/HoldingRules.cs.</summary>
public class HoldingTests
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);
    private const string RunId = "20261207-101500-a1b2c3";
    private const string Alice = "S-1-5-21-1000-1000-1000-1001";
    private const string Bob = "S-1-5-21-1000-1000-1000-1002";

    private static ClientIdentity User(string? sid, bool admin = false) => new(42, @"C:\Program Files\Spruce\Spruce.exe", "u", sid, admin);

    // ---- validation ----

    [Fact]
    public void Requests_are_checked()
    {
        Assert.Null(RequestValidator.Validate(new ListHoldingsRequest { Id = 1 }));
        Assert.Null(RequestValidator.Validate(new RestoreHoldingRequest(RunId) { Id = 1 }));
        Assert.Null(RequestValidator.Validate(new RestoreHoldingRequest(RunId, []) { Id = 1 }));
        Assert.Null(RequestValidator.Validate(new RestoreHoldingRequest(RunId, ["h0", "f12"]) { Id = 1 }));

        Assert.NotNull(RequestValidator.Validate(new RestoreHoldingRequest(RunId) { Id = 0 }));
        Assert.NotNull(RequestValidator.Validate(new RestoreHoldingRequest("") { Id = 1 }));
        Assert.NotNull(RequestValidator.Validate(new RestoreHoldingRequest("..") { Id = 1 }));
        Assert.NotNull(RequestValidator.Validate(new RestoreHoldingRequest(@"..\..\Windows") { Id = 1 }));
        Assert.NotNull(RequestValidator.Validate(new RestoreHoldingRequest(@"C:\ProgramData\Spruce\holding\x") { Id = 1 }));
        Assert.NotNull(RequestValidator.Validate(new RestoreHoldingRequest("*") { Id = 1 }));
        Assert.NotNull(RequestValidator.Validate(new RestoreHoldingRequest(RunId, [@"C\Windows\Temp\x.tmp"]) { Id = 1 }));
        Assert.NotNull(RequestValidator.Validate(new RestoreHoldingRequest(RunId, ["h0", ""]) { Id = 1 }));
        Assert.NotNull(RequestValidator.Validate(new RestoreHoldingRequest(RunId, Enumerable.Range(0, 2001).Select(i => "h" + i).ToList()) { Id = 1 }));
    }

    [Fact]
    public void Op_table_knows_the_new_ops()
    {
        Assert.True(OpInfo.IsMutating(new RestoreHoldingRequest(RunId)));
        Assert.False(OpInfo.IsMutating(new ListHoldingsRequest()));
        Assert.Equal(OpAccess.OwnOrAdmin, OpInfo.Access(new ListHoldingsRequest()));
        Assert.Equal(OpAccess.OwnOrAdmin, OpInfo.Access(new RestoreHoldingRequest(RunId)));
        Assert.Equal(OpAccess.OwnOrAdmin, OpInfo.Access(new UndoRunRequest("r")));
        Assert.Equal(OpAccess.AdminOnly, OpInfo.Access(new RunMaintenanceRequest("maint.sfc")));
        Assert.Equal(OpAccess.AnyCaller, OpInfo.Access(new ScanJunkRequest(["junk.a"])));
        Assert.Equal("listHoldings", OpInfo.OpName(new ListHoldingsRequest()));
        Assert.Equal("restoreHolding", OpInfo.OpName(new RestoreHoldingRequest(RunId)));
    }

    // ---- wire format ----

    [Fact]
    public void Item_ids_are_optional_on_the_wire()
    {
        var absent = Assert.IsType<RestoreHoldingRequest>(IpcSerializer.Deserialize("""{"op":"restoreHolding","id":3,"runId":"20261207-101500-a1b2c3"}"""u8));
        Assert.Null(absent.ItemIds);
        var nulled = Assert.IsType<RestoreHoldingRequest>(IpcSerializer.Deserialize("""{"op":"restoreHolding","id":3,"runId":"r1","itemIds":null}"""u8));
        Assert.Null(nulled.ItemIds);
        var some = Assert.IsType<RestoreHoldingRequest>(IpcSerializer.Deserialize("""{"op":"restoreHolding","id":3,"runId":"r1","itemIds":["h1"]}"""u8));
        Assert.Equal(new[] { "h1" }, some.ItemIds!);
        Assert.IsType<ListHoldingsRequest>(IpcSerializer.Deserialize("""{"op":"listHoldings","id":4}"""u8));
    }

    [Theory]
    [InlineData("""{"op":"restoreHolding","id":5}""")]                               // runId missing
    [InlineData("""{"op":"restoreHolding","id":5,"runId":null}""")]                  // null for non-nullable
    [InlineData("""{"op":"restoreHolding","id":5,"runId":"r1","itemIds":"h1"}""")]   // wrong type
    public void Bad_restore_bodies_are_malformed(string json)
    {
        var e = Assert.Throws<IpcProtocolException>(() => IpcSerializer.Deserialize(System.Text.Encoding.UTF8.GetBytes(json)));
        Assert.Equal(IpcErrorCode.MalformedJson, e.Code);
        Assert.Equal(5, e.RequestId);
    }

    [Fact]
    public void Results_use_their_own_kinds()
    {
        var json = System.Text.Encoding.UTF8.GetString(IpcSerializer.Serialize(new ResultMessage(new HoldingListResult([])) { Id = 1 }));
        Assert.Contains("\"kind\":\"holdingList\"", json);
        json = System.Text.Encoding.UTF8.GetString(IpcSerializer.Serialize(new ResultMessage(new HoldingRestoreResult("r", 0, 0, 0, 0, [])) { Id = 1 }));
        Assert.Contains("\"kind\":\"holdingRestore\"", json);
    }

    // ---- session ----

    [Fact]
    public async Task Client_calls_reach_the_handler_and_come_back()
    {
        RestoreHoldingRequest? seen = null;
        var handler = new DelegateHandler((r, c) =>
        {
            switch (r)
            {
                case ListHoldingsRequest:
                    return Task.FromResult<HelperResult>(new HoldingListResult([new HoldingInfo(RunId, DateTimeOffset.UnixEpoch,
                        DateTimeOffset.UnixEpoch.AddDays(7), 1, 10, [new HeldItemInfo("h0", null, 10)], false)]));
                case RestoreHoldingRequest restore:
                    seen = restore;
                    c.Progress.Report(new OperationProgress(0.5, "restoring"));
                    return Task.FromResult<HelperResult>(new HoldingRestoreResult(restore.RunId, 1, 0, 0, 0, []));
                default:
                    return Task.FromResult<HelperResult>(new OkResult(true, null));
            }
        });
        var (h, client) = await Harness.StartAsync(handler);
        await using var _ = h; await using var __ = client;

        var list = await client.ListHoldingsAsync().WaitAsync(Timeout);
        var hold = Assert.Single(list.Holdings);
        Assert.Equal(RunId, hold.RunId);
        Assert.Null(Assert.Single(hold.Items).OriginalPath);

        var progress = new System.Collections.Concurrent.ConcurrentQueue<ProgressMessage>();
        var restored = await client.RestoreHoldingAsync(RunId, ["h0"], new SyncProgress(progress)).WaitAsync(Timeout);
        Assert.Equal(1, restored.Restored);
        Assert.Equal(0, restored.Remaining);
        Assert.Equal(new[] { "h0" }, seen!.ItemIds!);
        Assert.Contains(progress, p => p.Stage == "restoring");
    }

    [Fact]
    public async Task A_bad_run_id_never_reaches_the_handler()
    {
        var called = false;
        await using var h = new Harness(new DelegateHandler((r, c) => { called = true; return Task.FromResult<HelperResult>(new OkResult(true, null)); }));
        await h.HelloRawAsync();
        await h.SendRawAsync("""{"op":"restoreHolding","id":2,"runId":"..\\..\\Windows\\System32"}""");
        var e = Assert.IsType<ErrorMessage>(await h.ReadAsync());
        Assert.Equal(IpcErrorCode.BadRequest, e.Code);
        Assert.Equal(2, e.Id);
        Assert.False(called);
    }

    [Fact]
    public async Task Restore_waits_its_turn_but_listing_does_not()
    {
        var release = new TaskCompletionSource();
        var started = new TaskCompletionSource();
        var handler = new DelegateHandler(async (r, c) =>
        {
            if (r is RunMaintenanceRequest) { started.TrySetResult(); await release.Task; }
            if (r is ListHoldingsRequest) return new HoldingListResult([]);
            return new OkResult(true, null);
        });
        var (h, client) = await Harness.StartAsync(handler);
        await using var _ = h; await using var __ = client;

        var running = client.SendAsync<OkResult>(new RunMaintenanceRequest("maint.sfc"), null, default);
        await started.Task.WaitAsync(Timeout);

        var busy = await Assert.ThrowsAsync<HelperException>(() => client.RestoreHoldingAsync(RunId).WaitAsync(Timeout));
        Assert.Equal(IpcErrorCode.Busy, busy.Code);
        Assert.Empty((await client.ListHoldingsAsync().WaitAsync(Timeout)).Holdings);

        release.SetResult();
        await running.WaitAsync(Timeout);
    }

    // ---- owner rule (HoldingRules.MaySee: same as undo) ----

    [Fact]
    public void Owners_see_their_own_holds_and_admins_see_all()
    {
        Assert.True(HoldingRules.MaySee(Alice, User(Alice)));
        Assert.True(HoldingRules.MaySee(Alice, User(Alice.ToLowerInvariant())));
        Assert.False(HoldingRules.MaySee(Alice, User(Bob)));
        Assert.False(HoldingRules.MaySee(Alice, User(null)));
        Assert.True(HoldingRules.MaySee(Alice, User(Bob, admin: true)));
        // Owner unknown (a hold from before manifests): administrators only.
        Assert.False(HoldingRules.MaySee(null, User(Alice)));
        Assert.False(HoldingRules.MaySee(null, User(null)));
        Assert.True(HoldingRules.MaySee(null, User(Alice, admin: true)));
    }

    [Fact]
    public void Original_paths_go_to_administrators_only()
    {
        var items = new[] { new HoldManifestItem("h0", @"C:\Windows\Temp\a.tmp", @"C\Windows\Temp\a.tmp", 5) };
        var now = DateTimeOffset.UnixEpoch;
        Assert.Null(Assert.Single(HoldingRules.ToInfo(RunId, now, now, items, User(Alice)).Items).OriginalPath);
        Assert.Equal(@"C:\Windows\Temp\a.tmp", Assert.Single(HoldingRules.ToInfo(RunId, now, now, items, User(Bob, admin: true)).Items).OriginalPath);
    }

    [Fact]
    public void Listing_caps_items_but_totals_cover_all()
    {
        var items = Enumerable.Range(0, 450).Select(i => new HoldManifestItem("h" + i, $@"C:\Windows\Temp\{i}.tmp", $@"C\Windows\Temp\{i}.tmp", 2)).ToList();
        var created = new DateTimeOffset(2026, 12, 7, 10, 15, 0, TimeSpan.Zero);
        var info = HoldingRules.ToInfo(RunId, created, created, items, User(Alice, admin: true));
        Assert.Equal(450, info.ItemCount);
        Assert.Equal(900, info.TotalBytes);
        Assert.Equal(HoldingRules.MaxItemsListed, info.Items.Count);
        Assert.True(info.ItemsTruncated);
        Assert.Equal(created.AddDays(7), info.ExpiresUtc);
        Assert.False(HoldingRules.IsExpired(created, created.AddDays(6)));
        Assert.True(HoldingRules.IsExpired(created, created.AddDays(7)));
    }

    [Fact]
    public void Selecting_items_refuses_ids_from_elsewhere()
    {
        var items = new[]
        {
            new HoldManifestItem("h0", @"C:\Windows\Temp\a.tmp", @"C\Windows\Temp\a.tmp", 1),
            new HoldManifestItem("h1", @"C:\Windows\Temp\b.tmp", @"C\Windows\Temp\b.tmp", 1),
        };
        Assert.Equal(2, HoldingRules.Select(items, null).Count);
        Assert.Equal(2, HoldingRules.Select(items, []).Count);
        Assert.Equal("h1", Assert.Single(HoldingRules.Select(items, ["h1", "h1"])).Id);
        var e = Assert.Throws<HelperException>(() => HoldingRules.Select(items, ["h0", "h9"]));
        Assert.Equal(IpcErrorCode.NotFound, e.Code);
    }

    // ---- manifest and path checks ----

    [Fact]
    public void Manifest_round_trips()
    {
        var m = new HoldManifest(HoldingRules.CurrentVersion, Alice, DateTimeOffset.UnixEpoch,
            [new HoldManifestItem("h0", @"C:\Windows\Temp\x.tmp", @"C\Windows\Temp\x (2).tmp", 7)]);
        var back = HoldingRules.Parse(HoldingRules.Serialize(m));
        Assert.NotNull(back);
        Assert.Equal(Alice, back.OwnerSid);
        Assert.Equal(m.Items![0], back.Items![0]);

        var unsealed = HoldingRules.Parse(HoldingRules.Serialize(m with { Items = null }));
        Assert.NotNull(unsealed);
        Assert.Null(unsealed.Items);
    }

    [Theory]
    [InlineData(@"C:\Windows\System32\evil.dll", @"C\Windows\Temp\x.tmp")]          // held folder doesn't mirror the original's
    [InlineData(@"C:\Windows\Temp\..\System32\x.dll", @"C\Windows\Temp\x.tmp")]     // climbs
    [InlineData(@"\\server\share\x.tmp", @"UNC\server\share\x.tmp")]                // network
    [InlineData(@"C:\Windows\Temp\x.tmp:stream", @"C\Windows\Temp\x.tmp")]          // alternate data stream
    [InlineData(@"C:\Windows\Temp\x.tmp", @"C\Windows\Temp\..\..\x.tmp")]           // held path climbs out of the run
    [InlineData(@"C:\Windows\Temp\x.tmp", @"..\other-run\C\Windows\Temp\x.tmp")]
    [InlineData(@"\\?\C:\Windows\Temp\x.tmp", @"C\Windows\Temp\x.tmp")]             // device form
    public void Tampered_manifests_are_not_trusted(string original, string held)
    {
        var json = HoldingRules.Serialize(new HoldManifest(HoldingRules.CurrentVersion, Alice, DateTimeOffset.UnixEpoch,
            [new HoldManifestItem("h0", original, held, 1)]));
        Assert.Null(HoldingRules.Parse(json));
    }

    [Fact]
    public void Unknown_versions_and_junk_are_not_trusted()
    {
        Assert.Null(HoldingRules.Parse("not json"));
        Assert.Null(HoldingRules.Parse(HoldingRules.Serialize(new HoldManifest(99, Alice, DateTimeOffset.UnixEpoch, []))));
        Assert.Null(HoldingRules.Parse(HoldingRules.Serialize(new HoldManifest(1, Alice, DateTimeOffset.UnixEpoch,
            [new HoldManifestItem("../x", @"C:\a\b", @"C\a\b", 1)]))));
        Assert.Null(HoldingRules.Parse(HoldingRules.Serialize(new HoldManifest(1, Alice, DateTimeOffset.UnixEpoch,
            [new HoldManifestItem("h0", @"C:\a\b", @"C\a\b", -1)]))));
    }

    [Theory]
    [InlineData(@"C:\Windows\Temp\x.tmp", true)]
    [InlineData(@"d:\Data\x", true)]
    [InlineData(@"C:\", false)]
    [InlineData(@"C:", false)]
    [InlineData(@"C:x.tmp", false)]
    [InlineData(@"C:/Windows/x", false)]
    [InlineData(@"C:\Windows\\x", false)]
    [InlineData(@"C:\Windows\.\x", false)]
    [InlineData(@"C:\Windows\x.", false)]
    [InlineData(@"C:\Windows\x ", false)]
    [InlineData(@"C:\Windows\*.tmp", false)]
    [InlineData(@"\\?\C:\x", false)]
    [InlineData(@"\\.\PhysicalDrive0", false)]
    [InlineData("C:\\a\u0001b", false)]
    public void Only_plain_local_paths_go_back(string path, bool ok) => Assert.Equal(ok, HoldingRules.IsPlainLocalPath(path));

    [Theory]
    [InlineData(@"C\Windows\Temp\x.tmp", @"C:\Windows\Temp\x.tmp")]
    [InlineData(@"d\Logs\a.log", @"D:\Logs\a.log")]
    [InlineData(@"UNC\srv\share\x", null)]
    [InlineData(@"C", null)]
    [InlineData(@"CC\x", null)]
    [InlineData(@"C\..\x", null)]
    public void Original_is_read_from_the_held_layout(string rel, string? expected) => Assert.Equal(expected, HoldingRules.OriginalFromHeld(rel));

    [Fact]
    public void A_renamed_held_file_still_matches_its_folder()
    {
        Assert.True(HoldingRules.HeldMatchesOriginal(@"C\Windows\Temp\x (2).tmp", @"C:\Windows\Temp\x.tmp"));
        Assert.True(HoldingRules.HeldMatchesOriginal(@"c\windows\temp\x.tmp", @"C:\Windows\Temp\x.tmp"));
        Assert.False(HoldingRules.HeldMatchesOriginal(@"C\Windows\Temp\x.tmp", @"C:\Windows\x.tmp"));
        Assert.False(HoldingRules.HeldMatchesOriginal(@"D\Windows\Temp\x.tmp", @"C:\Windows\Temp\x.tmp"));
    }

    [Fact]
    public void Spruce_folders_are_recognised()
    {
        Assert.True(HoldingRules.IsSameOrUnder(@"C:\ProgramData\Spruce\journal\x", @"C:\ProgramData\Spruce"));
        Assert.True(HoldingRules.IsSameOrUnder(@"c:\programdata\spruce", @"C:\ProgramData\Spruce\"));
        Assert.False(HoldingRules.IsSameOrUnder(@"C:\ProgramData\SpruceOther\x", @"C:\ProgramData\Spruce"));
    }

    // ---- items read from disk (a hold without a sealed list) ----

    [Fact]
    public void Disk_item_ids_depend_only_on_the_files_own_place()
    {
        const string a = @"C\Windows\Temp\a.tmp", b = @"C\Windows\Temp\b.tmp", c = @"C\Windows\Temp\x\c.dll";
        var before = new[] { a, b, c }.Select(HoldingRules.DiskItemId).ToArray();
        // After restoring "a", the rest of the hold is read again: b and c keep the ids the caller was given.
        var after = new[] { b, c }.Select(HoldingRules.DiskItemId).ToArray();

        Assert.Equal(before[1..], after);
        Assert.Equal(3, before.Distinct().Count());
        Assert.All(before, id => Assert.True(RequestValidator.IsValidId(id), id));
        Assert.All(before, id => Assert.Matches("^f[0-9a-f]{16}$", id));
        Assert.Equal(HoldingRules.DiskItemId(a), HoldingRules.DiskItemId(a.ToLowerInvariant())); // Windows names ignore case
        Assert.NotEqual(HoldingRules.DiskItemId(a), HoldingRules.DiskItemId(@"D\Windows\Temp\a.tmp"));
    }

    [Fact]
    public void Disk_items_are_still_selected_by_id_after_part_of_the_hold_went_back()
    {
        HoldManifestItem Item(string rel) => new(HoldingRules.DiskItemId(rel), HoldingRules.OriginalFromHeld(rel)!, rel, 1);
        var first = new[] { Item(@"C\Windows\Temp\a.tmp"), Item(@"C\Windows\Temp\b.tmp"), Item(@"C\Windows\Temp\c.tmp") };
        var oldB = first[1].Id;
        var second = new[] { first[1], first[2] }.Select(i => Item(i.Held)).ToList();

        Assert.Equal(@"C:\Windows\Temp\b.tmp", Assert.Single(HoldingRules.Select(second, [oldB])).Original);
        var e = Assert.Throws<HelperException>(() => HoldingRules.Select(second, [first[0].Id]));
        Assert.Equal(IpcErrorCode.NotFound, e.Code);
    }

    [Theory]
    [InlineData(@"C:\ProgramData\Spruce\holding\r\C\Windows\Temp\x.tmp", @"C:\Windows\Temp\x.tmp", true)]
    [InlineData(@"c:\ProgramData\Spruce\holding\r\C\x.tmp", @"C:\x.tmp", true)]
    [InlineData(@"C:\ProgramData\Spruce\holding\r\D\Logs\x.log", @"D:\Logs\x.log", false)]
    [InlineData(@"D:\ProgramData\Spruce\holding\r\C\Windows\Temp\x.tmp", @"C:\Windows\Temp\x.tmp", false)]
    public void Files_go_back_only_on_the_drive_they_are_held_on(string held, string original, bool same) =>
        Assert.Equal(same, HoldingRules.OnSameDrive(held, original));
}
