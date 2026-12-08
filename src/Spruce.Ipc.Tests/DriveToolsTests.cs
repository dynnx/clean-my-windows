using Spruce.Core.Abstractions;
using Spruce.Core.Catalog;
using Spruce.Helper;

namespace Spruce.Ipc.Tests;

/// <summary>Brief 2: the drive tools (optimizeDrive, scheduleCheckDisk) take one drive letter and nothing else, only an
/// elevated administrator may use them, and the helper accepts only a local fixed NTFS or ReFS drive. Also the Expert
/// junk rule (Prefetch): the helper scans it only with Expert mode on.</summary>
public sealed class DriveToolsTests
{
    [Fact]
    public void Requests_carry_one_drive_letter_and_nothing_else()
    {
        Assert.Null(RequestValidator.Validate(new OptimizeDriveRequest("C") { Id = 1 }));
        Assert.Null(RequestValidator.Validate(new OptimizeDriveRequest("d", StreamOutput: true) { Id = 1 }));
        Assert.Null(RequestValidator.Validate(new ScheduleCheckDiskRequest("E") { Id = 1 }));
        foreach (var bad in new[] { "", "C:", @"C:\", "CD", "1", @"\\server\share", @"C:\Users", "*", "C /X", "é" })
        {
            Assert.Equal("Invalid drive.", RequestValidator.Validate(new OptimizeDriveRequest(bad) { Id = 1 }));
            Assert.Equal("Invalid drive.", RequestValidator.Validate(new ScheduleCheckDiskRequest(bad) { Id = 1 }));
        }
    }

    [Fact]
    public void Only_an_elevated_administrator_may_use_them_one_at_a_time()
    {
        HelperRequest[] ops = [new OptimizeDriveRequest("C"), new ScheduleCheckDiskRequest("C")];
        foreach (var op in ops)
        {
            Assert.Equal(OpAccess.ElevatedAdminOnly, OpInfo.Access(op));
            Assert.True(OpInfo.IsMutating(op), OpInfo.OpName(op));
        }
    }

    [Fact]
    public void Requests_round_trip_on_the_wire()
    {
        Assert.Equal("optimizeDrive", OpInfo.OpName(new OptimizeDriveRequest("C")));
        Assert.Equal("scheduleCheckDisk", OpInfo.OpName(new ScheduleCheckDiskRequest("C")));
        var o = Assert.IsType<OptimizeDriveRequest>(IpcSerializer.Deserialize("""{"op":"optimizeDrive","id":3,"drive":"D","streamOutput":true}"""u8));
        Assert.Equal("D", o.Drive);
        Assert.True(o.StreamOutput);
        // An older client leaves streamOutput out.
        Assert.False(Assert.IsType<OptimizeDriveRequest>(IpcSerializer.Deserialize("""{"op":"optimizeDrive","id":3,"drive":"D"}"""u8)).StreamOutput);
        Assert.Equal("E", Assert.IsType<ScheduleCheckDiskRequest>(IpcSerializer.Deserialize("""{"op":"scheduleCheckDisk","id":4,"drive":"E"}"""u8)).Drive);
    }

    private static readonly DriveInfoLite[] Drives =
    [
        new(@"C:\", null, 1000, 100, true, true, "NTFS", true),
        new(@"D:\", "Games", 2000, 900, false, false, "ReFS", false),
        new(@"E:\", "Old", 64, 32, false, false, "FAT32", null),
        new(@"F:\", "Unknown", 64, 32, false, false, null, null),
    ];

    [Fact]
    public void Helper_accepts_only_a_local_fixed_ntfs_or_refs_drive()
    {
        Assert.Equal('C', HelperPolicy.CheckDrive("c", Drives));
        Assert.Equal('D', HelperPolicy.CheckDrive("D", Drives));
        Assert.Equal(IpcErrorCode.Unsupported, Assert.Throws<HelperException>(() => HelperPolicy.CheckDrive("E", Drives)).Code);
        Assert.Equal(IpcErrorCode.Unsupported, Assert.Throws<HelperException>(() => HelperPolicy.CheckDrive("F", Drives)).Code);
        // Not in the local fixed list (a network share, a USB stick, a DVD, nothing at all).
        Assert.Equal(IpcErrorCode.NotFound, Assert.Throws<HelperException>(() => HelperPolicy.CheckDrive("Z", Drives)).Code);
        Assert.Equal(IpcErrorCode.BadRequest, Assert.Throws<HelperException>(() => HelperPolicy.CheckDrive("C:", Drives)).Code);
    }

    [Fact]
    public void Expert_junk_rules_need_expert_mode()
    {
        var prefetch = new JunkRule { Id = "junk.prefetch", Name = "Prefetch files", Group = "System junk", Description = "x", Risk = Risk.Expert, NeedsAdmin = true };
        var temp = new JunkRule { Id = "junk.windows-temp", Name = "Windows temporary files", Group = "System junk", Description = "x", Risk = Risk.Safe, NeedsAdmin = true };
        Assert.Null(HelperPolicy.ExpertJunkRefusal([temp], expertMode: false));
        Assert.Contains("Prefetch files", HelperPolicy.ExpertJunkRefusal([temp, prefetch], expertMode: false));
        Assert.Null(HelperPolicy.ExpertJunkRefusal([temp, prefetch], expertMode: true));

        Assert.True(Assert.IsType<ScanJunkRequest>(IpcSerializer.Deserialize("""{"op":"scanJunk","id":5,"ruleIds":["junk.prefetch"],"expertMode":true}"""u8)).ExpertMode);
        // An older client leaves expertMode out: Expert rules are refused.
        Assert.False(Assert.IsType<ScanJunkRequest>(IpcSerializer.Deserialize("""{"op":"scanJunk","id":5,"ruleIds":["junk.temp"]}"""u8)).ExpertMode);
    }
}
