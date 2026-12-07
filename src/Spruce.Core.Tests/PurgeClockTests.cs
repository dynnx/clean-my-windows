using Spruce.Core.Cleanup;

namespace Spruce.Core.Tests;

public class PurgeClockTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "spruce-purgeclock-tests", Guid.NewGuid().ToString("N"));
    private string File_ => Path.Combine(_dir, "purge-clock.json");
    private static readonly DateTimeOffset T0 = new(2026, 12, 7, 12, 0, 0, TimeSpan.Zero);

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }

    [Fact]
    public void Normal_days_purge_and_record_the_time()
    {
        var c = new PurgeClock(File_);
        Assert.True(c.Check(T0).MayPurge);
        Assert.True(File.Exists(File_));
        Assert.True(c.Check(T0.AddDays(1)).MayPurge);
        Assert.True(c.Check(T0.AddDays(20)).MayPurge);
        Assert.False(c.HoldsBack(T0.AddDays(21)));
    }

    [Fact]
    public void A_jump_past_the_limit_holds_purging_back_for_the_grace_week()
    {
        var c = new PurgeClock(File_);
        c.Check(T0);
        var jumped = T0.AddDays(60);
        Assert.True(c.HoldsBack(jumped)); // seen before the purge pass runs
        var v = c.Check(jumped);
        Assert.False(v.MayPurge);
        Assert.Equal(jumped + PurgeClock.Grace, v.HoldUntil);
        // Passes during the grace week keep holding back, and don't restart it.
        Assert.False(c.Check(jumped.AddDays(3)).MayPurge);
        Assert.True(c.HoldsBack(jumped.AddDays(3)));
        Assert.True(c.Check(jumped + PurgeClock.Grace).MayPurge);
        Assert.False(c.HoldsBack(jumped + PurgeClock.Grace + TimeSpan.FromHours(1)));
    }

    [Fact]
    public void A_state_file_that_cannot_be_read_never_purges()
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllText(File_, "{ half");
        var c = new PurgeClock(File_);
        Assert.False(c.Check(T0).MayPurge);
        Assert.True(c.HoldsBack(T0));
    }

    [Fact]
    public void A_clock_moved_back_does_not_purge_early()
    {
        var c = new PurgeClock(File_);
        c.Check(T0);
        // Going back is harmless for purging (holds only look younger); it must not trip the jump check.
        Assert.True(c.Check(T0.AddDays(-2)).MayPurge);
    }
}
