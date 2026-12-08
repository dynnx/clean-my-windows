using Spruce.Client.Services;
using Spruce.Ipc;
using M = Spruce.Presentation.Models;

namespace Spruce.Client.Tests;

public class CleanupTests
{
    private const string Temp = @"C:\Users\bob\AppData\Local\Temp";
    private const string Chrome = @"C:\Users\bob\AppData\Local\Google\Chrome\User Data\Default\Cache";

    private static readonly DateTimeOffset Old = new(2026, 11, 1, 0, 0, 0, TimeSpan.Zero);

    private static void HelperJunk(TestEnv env, long size = 5_000_000)
    {
        env.Helper.Handle = (r, _) => Task.FromResult<HelperResult>(r switch
        {
            ScanJunkRequest s => new JunkScanResult("tok-0123456789abcdef", new DateTimeOffset(2026, 12, 7, 12, 30, 0, TimeSpan.Zero),
            [
                new JunkItem("i1", "junk.windows-temp", "Windows temporary files", "System junk", JunkItemStatus.Ready, size, 10, true, [], null),
                new JunkItem("i2", "junk.cbs-logs", "CBS logs", "Logs & crash reports", JunkItemStatus.Empty, 0, 0, false, [], null),
            ]),
            CleanJunkRequest => new CleanResult(size, 10, 0, []),
            _ => throw new HelperException(IpcErrorCode.Unsupported, "no"),
        });
    }

    [Fact]
    public async Task Scan_splits_user_rules_in_process_and_admin_rules_via_helper()
    {
        await using var env = new TestEnv();
        env.Sys.Files.AddFile(Temp + @"\old.tmp", 2_000_000, Old, Old);
        env.Sys.Files.AddFile(Temp + @"\fresh.tmp", 999, env.Sys.Clock.GetUtcNow(), env.Sys.Clock.GetUtcNow());
        HelperJunk(env);

        var scan = new ClientScanService(env.Rt);
        var r = await scan.ScanAsync(M.ModuleId.Cleanup, new ListProgress<M.ScanProgress>(), default);

        var scanReq = env.Helper.Single<ScanJunkRequest>();
        Assert.Contains("junk.windows-temp", scanReq.RuleIds);
        Assert.DoesNotContain("junk.user-temp", scanReq.RuleIds);

        var items = r.Categories.SelectMany(c => c.Items).ToList();
        var user = Assert.Single(items, i => i.Id == "u:junk.user-temp");
        Assert.Equal(2_000_000, user.SizeBytes);
        Assert.Contains(items, i => i.Id == "h:i1");
        Assert.DoesNotContain(items, i => i.Id == "h:i2");
        Assert.Equal(7_000_000, r.Cards.Single(c => c.Key == "junk").Value);
        Assert.Equal(["junk", "browsers", "recycle"], r.Cards.Select(c => c.Key));
    }

    [Fact]
    public async Task Run_cleans_helper_items_in_one_call_and_holds_user_files()
    {
        await using var env = new TestEnv();
        env.Sys.Files.AddFile(Temp + @"\old.tmp", 2_000_000, Old, Old);
        HelperJunk(env);
        var scan = new ClientScanService(env.Rt);
        await scan.ScanAsync(M.ModuleId.Cleanup, new ListProgress<M.ScanProgress>(), default);

        var progress = new ListProgress<M.RunProgress>();
        var sum = await scan.RunAsync(M.ModuleId.Cleanup, ["u:junk.user-temp", "h:i1"], progress, default);

        var clean = env.Helper.Single<CleanJunkRequest>();
        Assert.Equal("tok-0123456789abcdef", clean.ScanToken);
        Assert.Equal(["i1"], clean.ItemIds);
        // The helper's 5 MB were deleted; the user's 2 MB of temp files went to the 7-day hold: not freed yet.
        Assert.Equal(5_000_000, sum.FreedBytes);
        Assert.Equal(2_000_000, sum.HeldBytes);
        Assert.Equal(env.Sys.Clock.GetUtcNow().AddDays(7), sum.HeldUntil);
        Assert.Contains("5 MB freed now, 2 MB frees on", sum.Sub);
        Assert.Equal(["5 MB", "2 MB", "11"], sum.Stats.Select(s => s.Value).Take(3));
        Assert.Equal("freed now", sum.Stats[0].Label);
        Assert.StartsWith("frees on ", sum.Stats[1].Label);
        Assert.False(env.Sys.Files.FileExists(Temp + @"\old.tmp"));
        Assert.Contains(env.Sys.Files.AllFiles(), f => f.StartsWith(@"C:\Hold\", StringComparison.OrdinalIgnoreCase));
        Assert.NotNull(sum.HistoryEntryId);
        var rec = env.Rt.History.Find(sum.HistoryEntryId!);
        Assert.NotNull(rec);
        Assert.Equal(Spruce.Client.State.UndoKind.HeldCleanup, rec!.UndoKind);
        Assert.Contains(progress.Items, p => p.CardKey == "junk" && p.Fraction == 1);
    }

    [Fact]
    public async Task Helper_down_marks_admin_rules_unavailable_but_scan_still_works()
    {
        await using var env = new TestEnv();
        env.Helper.Down = true;
        env.Sys.Files.AddFile(Temp + @"\old.tmp", 2_000_000, Old, Old);

        var r = await new ClientScanService(env.Rt).ScanAsync(M.ModuleId.Cleanup, new ListProgress<M.ScanProgress>(), default);

        Assert.Contains("helper isn't running", r.Sub);
        Assert.Equal(2_000_000, r.Cards.Single(c => c.Key == "junk").Value);
        Assert.All(env.Rt.Cleanup.Last!.Entries.Where(e => e.Rule.NeedsAdmin), e => Assert.Equal(Core.Cleanup.JunkStatus.Unavailable, e.Status));
    }

    [Fact]
    public async Task Running_browser_becomes_a_note_not_a_row()
    {
        await using var env = new TestEnv();
        env.Helper.Down = true;
        env.Sys.Files.AddFile(Chrome + @"\data_1", 3_000_000, Old, Old);
        env.Sys.RunningApps.Running.Add("chrome");

        var r = await new ClientScanService(env.Rt).ScanAsync(M.ModuleId.Cleanup, new ListProgress<M.ScanProgress>(), default);

        Assert.DoesNotContain(r.Categories.SelectMany(c => c.Items), i => i.Id == "u:junk.chrome-cache");
        Assert.Contains("too", r.Cards.Single(c => c.Key == "browsers").Sub);
    }

    [Fact]
    public async Task Expired_helper_token_refuses_to_clean()
    {
        await using var env = new TestEnv();
        HelperJunk(env);
        var scan = new ClientScanService(env.Rt);
        await scan.ScanAsync(M.ModuleId.Cleanup, new ListProgress<M.ScanProgress>(), default);
        env.Sys.Clock.Advance(TimeSpan.FromHours(1));

        var e = await Assert.ThrowsAnyAsync<InvalidOperationException>(() =>
            scan.RunAsync(M.ModuleId.Cleanup, ["h:i1"], new ListProgress<M.RunProgress>(), default));
        Assert.Contains("Scan again", e.Message);
        Assert.Empty(env.Helper.Requests.OfType<CleanJunkRequest>());
    }

    [Fact]
    public void Card_and_hold_rules()
    {
        var rules = TestEnv.Catalog.Junk.ToDictionary(r => r.Id);
        Assert.Equal("recycle", CleanupEngine.CardFor(rules["junk.recycle-bin"]));
        Assert.Equal("browsers", CleanupEngine.CardFor(rules["junk.edge-cache"]));
        Assert.Equal("junk", CleanupEngine.CardFor(rules["junk.user-temp"]));
        Assert.True(CleanupEngine.ShouldHold(rules["junk.user-temp"]));
        Assert.False(CleanupEngine.ShouldHold(rules["junk.edge-cache"]));
        Assert.False(CleanupEngine.ShouldHold(rules["junk.thumbnail-cache"]));
        Assert.False(CleanupEngine.ShouldHold(rules["junk.recycle-bin"]));
        // The Spotify cache can hold downloaded songs: it is held for 7 days like temp files (catalog "hold": true).
        Assert.True(CleanupEngine.ShouldHold(rules["junk.spotify-cache"]));
        Assert.False(rules["junk.spotify-cache"].NeedsAdmin);
    }
}
