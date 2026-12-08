using Spruce.Client;

namespace Spruce.Client.Tests;

/// <summary>Which runs get the OfflineHelperConnection: only a helper that can't come up by itself. The installer's
/// delayed-automatic service is often still stopped when the app starts at sign-in, so it keeps the real connection.</summary>
public class HelperStartTypeTests
{
    [Theory]
    [InlineData(HelperState.NotInstalled, HelperStartType.Unknown, true)]
    [InlineData(HelperState.Stopped, HelperStartType.Disabled, true)]
    [InlineData(HelperState.Stopped, HelperStartType.Manual, true)]
    [InlineData(HelperState.Stopped, HelperStartType.Automatic, false)] // delayed start, right after sign-in
    [InlineData(HelperState.Stopped, HelperStartType.Unknown, false)]   // couldn't read it: keep checking
    [InlineData(HelperState.Pending, HelperStartType.Automatic, false)]
    [InlineData(HelperState.Unreachable, HelperStartType.Manual, false)]
    [InlineData(HelperState.Running, HelperStartType.Automatic, false)]
    public void Only_a_helper_that_cant_come_up_by_itself_is_offline(HelperState state, HelperStartType startType, bool offline)
    {
        Assert.Equal(offline, HelperAvailability.StaysOffline(state, startType));
    }

    [Fact]
    public void Start_type_of_a_missing_service_is_unknown()
    {
        Assert.Equal(HelperStartType.Unknown, HelperAvailability.QueryStartType("CleanMyWindowsNoSuchService-" + Guid.NewGuid().ToString("N")));
    }

    [Theory]
    [InlineData(HelperState.NotInstalled)]
    [InlineData(HelperState.Stopped)]
    [InlineData(HelperState.Pending)]
    [InlineData(HelperState.Unreachable)]
    public void Banner_no_longer_claims_example_data(HelperState state)
    {
        var text = HelperAvailability.Evaluate(state, null, new IOException()).BannerText;
        Assert.False(string.IsNullOrWhiteSpace(text));
        Assert.DoesNotContain("example data", text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Demo mode", text, StringComparison.OrdinalIgnoreCase);
    }
}
