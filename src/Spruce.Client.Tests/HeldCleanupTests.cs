using Spruce.Client.Services;
using Spruce.Client.State;
using Spruce.Ipc;
using M = Spruce.Presentation.Models;

namespace Spruce.Client.Tests;

/// <summary>"Undo cleanup" for files held on either side: the user's own hold and the helper's (listHoldings /
/// restoreHolding), joined into one row and one history entry per cleanup.</summary>
public class HeldCleanupTests
{
    private static readonly DateTimeOffset T = new(2026, 12, 7, 12, 0, 0, TimeSpan.Zero);

    private static HoldingInfo Hold(string runId, int items = 3, long bytes = 3000, int hoursAgo = 0) =>
        new(runId, T.AddHours(-hoursAgo), T.AddDays(7).AddHours(-hoursAgo), items, bytes, [], false);

    [Theory]
    [InlineData("20261207-120000-abcdef", "20261207-120000-abcdef", null)]
    [InlineData("h:20261207-120000-a1b2c3", null, "20261207-120000-a1b2c3")]
    [InlineData("l:20261207-120000-abcdef|h:20261207-120001-a1b2c3", "20261207-120000-abcdef", "20261207-120001-a1b2c3")]
    public void Held_ref_round_trips(string id, string? local, string? helper)
    {
        Assert.True(HeldRef.TryParse(id, out var l, out var h));
        Assert.Equal(local, l);
        Assert.Equal(helper, h);
        Assert.Equal(id, HeldRef.Make(l, h));
    }

    [Theory]
    [InlineData("")]
    [InlineData("h:")]
    [InlineData("l:a|x:b")]
    [InlineData("h:a|h:b")]
    public void Held_ref_rejects_junk(string id) => Assert.False(HeldRef.TryParse(id, out _, out _));

    [Fact]
    public void One_cleanup_is_one_row_and_other_holds_stand_alone()
    {
        var local = new List<M.HeldCleanup>
        {
            new("L1", T.AddMinutes(1), 1000, 2, T.AddDays(7)),
            new("L2", T.AddHours(-5), 500, 1, T.AddDays(7)),
        };
        var helper = new List<HoldingInfo> { Hold("H1"), Hold("H2", hoursAgo: 2), Hold("H3", items: 0) };
        var history = new List<LocalHistoryRecord>
        {
            new("c1", T, M.ModuleId.Cleanup, "Cleanup", "", UndoKind.HeldCleanup, HeldRef.Make("L1", "H1")),
            new("c0", T, M.ModuleId.Cleanup, "Cleanup", "", UndoKind.HeldCleanup, HeldRef.Make("L9", "H2")), // its local half is gone
        };

        var rows = CleanupHolds.Combine(local, helper, history);

        Assert.Equal(["l:L1|h:H1", "h:H2", "L2"], rows.Select(r => r.Id));
        var joined = rows[0];
        Assert.Equal(4000, joined.Bytes);
        Assert.Equal(5, joined.ItemCount);
        Assert.Equal(T, joined.CleanedAt);
    }

    [Fact]
    public async Task Restore_of_a_helper_hold_goes_through_the_helper_and_marks_the_history()
    {
        await using var env = new TestEnv();
        env.Helper.Handle = (r, _) => Task.FromResult<HelperResult>(r switch
        {
            ListHoldingsRequest => new HoldingListResult([Hold("H1")]),
            RestoreHoldingRequest x => new HoldingRestoreResult(x.RunId, 3, 0, 0, 0, []),
            _ => throw new HelperException(IpcErrorCode.Unsupported, "no"),
        });
        var entry = env.Rt.Record(M.ModuleId.Cleanup, "Cleanup", "", UndoKind.HeldCleanup, "h:H1");
        var clean = new ClientCleanService(env.Rt);

        var held = Assert.Single(await clean.GetHeldAsync(default));
        Assert.Equal("h:H1", held.Id);
        await clean.RestoreAsync(held.Id, default);

        var req = env.Helper.Single<RestoreHoldingRequest>();
        Assert.Equal("H1", req.RunId);
        Assert.Null(req.ItemIds);
        Assert.True(env.Rt.History.Find(entry.Id)!.Undone);
    }

    [Fact]
    public async Task Files_that_cant_go_back_stay_held_and_are_reported()
    {
        await using var env = new TestEnv();
        env.Helper.Handle = (r, _) => Task.FromResult<HelperResult>(r is RestoreHoldingRequest x
            ? new HoldingRestoreResult(x.RunId, 1, 1, 1, 2, [new HeldItemOutcome("1", "Something is in its place.")])
            : throw new HelperException(IpcErrorCode.Unsupported, "no"));
        var entry = env.Rt.Record(M.ModuleId.Cleanup, "Cleanup", "", UndoKind.HeldCleanup, "h:H1");

        var e = await Assert.ThrowsAnyAsync<InvalidOperationException>(() => new ClientHistoryService(env.Rt).UndoAsync(entry.Id, default));

        Assert.Contains("2 files couldn't go back", e.Message);
        Assert.False(env.Rt.History.Find(entry.Id)!.Undone);
    }

    [Fact]
    public async Task A_hold_the_helper_no_longer_has_is_gone()
    {
        await using var env = new TestEnv();
        env.Helper.Handle = (_, _) => throw new HelperException(IpcErrorCode.NotFound, "No such hold.");

        var e = await Assert.ThrowsAnyAsync<InvalidOperationException>(() => new ClientCleanService(env.Rt).RestoreAsync("h:H1", default));
        Assert.Equal("That cleanup is no longer held.", e.Message);
    }

    [Fact]
    public async Task Both_halves_go_back_and_a_half_already_gone_is_skipped()
    {
        await using var env = new TestEnv();
        env.Helper.Handle = (r, _) => Task.FromResult<HelperResult>(r is RestoreHoldingRequest x
            ? new HoldingRestoreResult(x.RunId, 2, 0, 0, 0, [])
            : throw new HelperException(IpcErrorCode.Unsupported, "no"));
        var entry = env.Rt.Record(M.ModuleId.Cleanup, "Cleanup", "", UndoKind.HeldCleanup, HeldRef.Make("20261201-000000-abcdef", "H1"));

        // The local half was already restored (its folder is gone): the helper's still goes back.
        await new ClientHistoryService(env.Rt).UndoAsync(entry.Id, default);

        Assert.Equal("H1", env.Helper.Single<RestoreHoldingRequest>().RunId);
        Assert.True(env.Rt.History.Find(entry.Id)!.Undone);
    }

    [Fact]
    public async Task Cleaning_system_junk_links_the_helpers_new_hold_to_the_history_entry()
    {
        await using var env = new TestEnv();
        env.Helper.Handle = (r, _) => Task.FromResult<HelperResult>(r switch
        {
            ScanJunkRequest => new JunkScanResult("tok-0123456789abcdef", T.AddMinutes(30),
                [new JunkItem("i1", "junk.windows-temp", "Windows temporary files", "System junk", JunkItemStatus.Ready, 5_000, 10, true, [], null)]),
            CleanJunkRequest => new CleanResult(5_000, 10, 0, [], HoldRunId: "NEW"),
            ListHoldingsRequest => new HoldingListResult([Hold("OLD", hoursAgo: 30), Hold("NEW", items: 10, bytes: 5_000)]),
            RestoreHoldingRequest x => new HoldingRestoreResult(x.RunId, 10, 0, 0, 0, []),
            _ => throw new HelperException(IpcErrorCode.Unsupported, "no"),
        });
        var scan = new ClientScanService(env.Rt);
        await scan.ScanAsync(M.ModuleId.Cleanup, new ListProgress<M.ScanProgress>(), default);

        var sum = await scan.RunAsync(M.ModuleId.Cleanup, ["h:i1"], new ListProgress<M.RunProgress>(), default);

        var rec = env.Rt.History.Find(sum.HistoryEntryId!)!;
        Assert.Equal(UndoKind.HeldCleanup, rec.UndoKind);
        Assert.Equal("h:NEW", rec.UndoArg);
        var rows = await new ClientCleanService(env.Rt).GetHeldAsync(default);
        Assert.Equal(["h:NEW", "h:OLD"], rows.Select(h => h.Id));

        await new ClientHistoryService(env.Rt).UndoAsync(rec.Id, default);
        Assert.Equal("NEW", env.Helper.Single<RestoreHoldingRequest>().RunId);
    }

    [Fact]
    public async Task An_admins_cleanup_links_its_own_hold_not_a_newer_one_from_another_account()
    {
        await using var env = new TestEnv();
        env.Helper.Handle = (r, _) => Task.FromResult<HelperResult>(r switch
        {
            ScanJunkRequest => new JunkScanResult("tok-0123456789abcdef", T.AddMinutes(30),
                [new JunkItem("i1", "junk.windows-temp", "Windows temporary files", "System junk", JunkItemStatus.Ready, 5_000, 10, true, [], null)]),
            CleanJunkRequest => new CleanResult(5_000, 10, 0, [], HoldRunId: "MINE"),
            // Administrators list every account's holds: another user's cleanup finished just after ours, so it is newer.
            ListHoldingsRequest => new HoldingListResult([Hold("MINE", items: 10, bytes: 5_000), Hold("THEIRS", items: 4, hoursAgo: -1)]),
            RestoreHoldingRequest x => new HoldingRestoreResult(x.RunId, 10, 0, 0, 0, []),
            _ => throw new HelperException(IpcErrorCode.Unsupported, "no"),
        });
        var scan = new ClientScanService(env.Rt);
        await scan.ScanAsync(M.ModuleId.Cleanup, new ListProgress<M.ScanProgress>(), default);

        var sum = await scan.RunAsync(M.ModuleId.Cleanup, ["h:i1"], new ListProgress<M.RunProgress>(), default);

        var rec = env.Rt.History.Find(sum.HistoryEntryId!)!;
        Assert.Equal("h:MINE", rec.UndoArg);
        await new ClientHistoryService(env.Rt).UndoAsync(rec.Id, default);
        Assert.Equal("MINE", env.Helper.Single<RestoreHoldingRequest>().RunId);
    }

    [Fact]
    public async Task A_helper_clean_that_names_no_hold_gets_no_undo_link()
    {
        await using var env = new TestEnv();
        env.Helper.Handle = (r, _) => Task.FromResult<HelperResult>(r switch
        {
            ScanJunkRequest => new JunkScanResult("tok-0123456789abcdef", T.AddMinutes(30),
                [new JunkItem("i1", "junk.windows-temp", "Windows temporary files", "System junk", JunkItemStatus.Ready, 5_000, 10, true, [], null)]),
            CleanJunkRequest => new CleanResult(5_000, 10, 0, []),
            ListHoldingsRequest => new HoldingListResult([Hold("SOMEONE", items: 10, bytes: 5_000)]),
            _ => throw new HelperException(IpcErrorCode.Unsupported, "no"),
        });
        var scan = new ClientScanService(env.Rt);
        await scan.ScanAsync(M.ModuleId.Cleanup, new ListProgress<M.ScanProgress>(), default);

        var sum = await scan.RunAsync(M.ModuleId.Cleanup, ["h:i1"], new ListProgress<M.RunProgress>(), default);

        var rec = env.Rt.History.Find(sum.HistoryEntryId!)!;
        Assert.Equal(UndoKind.None, rec.UndoKind);
        Assert.Null(rec.UndoArg);
    }

    [Fact]
    public async Task Helper_down_lists_only_the_users_own_holds()
    {
        await using var env = new TestEnv();
        env.Helper.Down = true;
        Assert.Empty(await new ClientCleanService(env.Rt).GetHeldAsync(default));
    }
}
