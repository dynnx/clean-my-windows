using Spruce.Presentation.Infrastructure;

namespace Spruce.Presentation.Tests;

public class QuietCheckTests
{
    [Theory]
    [InlineData(QuietCheck.NotPresent, false)]
    [InlineData(QuietCheck.Busy, true)]
    [InlineData(QuietCheck.RunningD3DFullScreen, true)]
    [InlineData(QuietCheck.PresentationMode, true)]
    [InlineData(QuietCheck.AcceptsNotifications, false)]
    [InlineData(QuietCheck.QuietTime, true)]
    [InlineData(QuietCheck.App, false)]
    public void Quiet_states(int state, bool quiet) => Assert.Equal(quiet, QuietCheck.IsQuietState(state));

    [Fact]
    public void Asks_Windows_at_most_every_five_seconds()
    {
        long now = 1000;
        int calls = 0;
        int state = QuietCheck.QuietTime;
        var q = new QuietCheck(() => { calls++; return state; }, () => now);
        Assert.True(q.IsQuiet);
        state = QuietCheck.AcceptsNotifications;
        now += 4999;
        Assert.True(q.IsQuiet);
        Assert.Equal(1, calls);
        now += 1;
        Assert.False(q.IsQuiet);
        Assert.Equal(2, calls);
    }

    [Fact]
    public void A_failed_query_is_not_quiet()
    {
        long now = 0;
        Assert.False(new QuietCheck(() => null, () => now).IsQuiet);
        Assert.False(new QuietCheck(() => throw new InvalidOperationException(), () => now).IsQuiet);
    }

    [Fact]
    public void Clock_going_back_asks_again()
    {
        long now = 10_000;
        int calls = 0;
        var q = new QuietCheck(() => { calls++; return QuietCheck.Busy; }, () => now);
        Assert.True(q.IsQuiet);
        now = 5;
        Assert.True(q.IsQuiet);
        Assert.Equal(2, calls);
    }
}
