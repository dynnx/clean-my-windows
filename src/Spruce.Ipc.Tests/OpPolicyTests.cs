namespace Spruce.Ipc.Tests;

/// <summary>Per-op rules changed after the 2026-12-07 helper safety review.</summary>
public sealed class OpPolicyTests
{
    [Fact]
    public void A_defender_scan_does_not_hold_the_change_lock()
    {
        // A full scan takes hours and any caller may start one; it runs on the helper's own one-scan lock instead.
        Assert.False(OpInfo.IsMutating(new DefenderScanRequest(DefenderScanType.Full)));
        Assert.True(OpInfo.IsMutating(new RemoveThreatsRequest()));
    }

    [Fact]
    public void Maintenance_is_for_administrators()
    {
        Assert.Equal(OpAccess.AdminOnly, OpInfo.Access(new RunMaintenanceRequest("maint.flush-dns")));
    }

    [Fact]
    public void Client_identity_is_not_elevated_unless_said_so()
    {
        var admin = new ClientIdentity(1, null, null, "S-1-5-21-1", IsAdmin: true);
        Assert.False(admin.IsElevated);
    }
}
