namespace Spruce.Ipc.Tests;

/// <summary>lensVolume (polish plan phase 5, the MFT reader through the helper): one drive letter and nothing else,
/// elevated administrators only, and the tree comes back as bytes.</summary>
public sealed class LensVolumeTests
{
    [Fact]
    public void The_request_carries_one_drive_letter_and_nothing_else()
    {
        Assert.Null(RequestValidator.Validate(new LensVolumeRequest("C") { Id = 1 }));
        Assert.Null(RequestValidator.Validate(new LensVolumeRequest("d") { Id = 1 }));
        foreach (var bad in new[] { "", "C:", @"C:\", "CD", "1", @"\\server\share", @"C:\Users", "*" })
            Assert.Equal("Invalid drive.", RequestValidator.Validate(new LensVolumeRequest(bad) { Id = 1 }));
    }

    [Fact]
    public void Only_an_elevated_administrator_may_read_a_whole_drive()
    {
        Assert.Equal(OpAccess.ElevatedAdminOnly, OpInfo.Access(new LensVolumeRequest("C")));
        Assert.False(OpInfo.IsMutating(new LensVolumeRequest("C")));
    }

    [Fact]
    public void Request_and_result_round_trip_on_the_wire()
    {
        Assert.Equal("lensVolume", OpInfo.OpName(new LensVolumeRequest("C")));
        var m = IpcSerializer.Deserialize("""{"op":"lensVolume","id":3,"drive":"C"}"""u8);
        Assert.Equal("C", Assert.IsType<LensVolumeRequest>(m).Drive);

        var reply = new ResultMessage(new LensTreeResult([1, 2, 3, 250], 42, 1234)) { Id = 3 };
        var back = Assert.IsType<ResultMessage>(IpcSerializer.Deserialize(IpcSerializer.Serialize(reply)));
        var tree = Assert.IsType<LensTreeResult>(back.Result);
        Assert.Equal([1, 2, 3, 250], tree.Tree);
        Assert.Equal(42, tree.Files);
        Assert.Equal(1234, tree.ElapsedMs);
    }
}
