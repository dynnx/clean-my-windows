using Spruce.Client.Services;
using Spruce.Core.SpaceLens;
using Spruce.Ipc;
using M = Spruce.Presentation.Models;

namespace Spruce.Client.Tests;

/// <summary>Polish plan phase 5: an elevated Clean My Windows asks the helper for a whole drive's tree (read from the
/// NTFS file table); anything else, and any failure, walks the folders as before.</summary>
public sealed class SpaceLensFileTableTests
{
    private sealed class ListSource(IEnumerable<LensFile> files) : ISpaceLensSource
    {
        public IEnumerable<LensFile> Walk(string root, CancellationToken ct) => files;
    }

    private static byte[] HelperTree()
    {
        var fs = new Spruce.Core.Tests.Fakes.FakeFileSystem();
        fs.AddDirectory(@"C:\");
        var tree = new DirectoryTreeBuilder(fs, new ListSource(
        [
            new LensFile(@"C:\Windows\from-table.bin", 5000, 8192, 77),
            new LensFile(@"C:\Users\bob\video.mkv", 90_000, 90_112, 78),
        ])).Build(@"C:\");
        return LensTreeCodec.Encode(tree, 1_000_000);
    }

    private static IEnumerable<M.SpaceNode> All(M.SpaceNode n) => n.Children.SelectMany(All).Prepend(n);

    private static TestEnv Env()
    {
        var env = new TestEnv();
        env.Sys.Files.AddFile(@"C:\data\walked.bin", 1234);
        env.Helper.Capabilities.Add("lensVolume");
        env.Helper.Handle = (r, _) => r is LensVolumeRequest
            ? Task.FromResult<HelperResult>(new LensTreeResult(HelperTree(), 2, 10))
            : throw new HelperException(IpcErrorCode.Unsupported, "no");
        return env;
    }

    [Fact]
    public async Task An_elevated_app_maps_a_drive_from_the_helpers_file_table()
    {
        await using var env = Env();
        var progress = new ListProgress<M.ScanProgress>();
        var map = await new ClientSpaceLensService(env.Rt).ScanAsync(@"C:\", progress, default);

        Assert.Equal("C", env.Helper.Single<LensVolumeRequest>().Drive);
        Assert.Contains(All(map), n => n.Path == @"C:\Windows\from-table.bin");
        Assert.DoesNotContain(All(map), n => n.Path == @"C:\data\walked.bin");
        Assert.Equal(8192 + 90_112, map.SizeBytes);
        Assert.Equal(1, progress.Items.Last().Fraction);
        // What the map shows can be removed through the usual guard, as with a walked map.
        Assert.NotNull(All(map).Single(n => n.Path == @"C:\Windows").NotRemovableReason);
    }

    [Fact]
    public async Task A_helper_that_cannot_read_the_table_falls_back_to_the_walk()
    {
        await using var env = Env();
        env.Helper.Handle = (_, _) => throw new HelperException(IpcErrorCode.Unsupported, "The drive's file table can't be read: C:\\ is ReFS, not NTFS.");
        var map = await new ClientSpaceLensService(env.Rt).ScanAsync(@"C:\", null, default);
        Assert.Contains(All(map), n => n.Path == @"C:\data\walked.bin");
    }

    [Fact]
    public async Task A_garbled_tree_falls_back_to_the_walk()
    {
        await using var env = Env();
        env.Helper.Handle = (_, _) => Task.FromResult<HelperResult>(new LensTreeResult([1, 2, 3], 0, 0));
        var map = await new ClientSpaceLensService(env.Rt).ScanAsync(@"C:\", null, default);
        Assert.Contains(All(map), n => n.Path == @"C:\data\walked.bin");
    }

    [Fact]
    public async Task Not_elevated_a_folder_or_an_older_helper_never_asks()
    {
        await using (var env = Env())
        {
            env.Sys.Info.IsElevated = false;
            await new ClientSpaceLensService(env.Rt).ScanAsync(@"C:\", null, default);
            Assert.Empty(env.Helper.Requests.OfType<LensVolumeRequest>());
        }
        await using (var env = Env())
        {
            var map = await new ClientSpaceLensService(env.Rt).ScanAsync(@"C:\data", null, default);
            Assert.Empty(env.Helper.Requests.OfType<LensVolumeRequest>());
            Assert.Contains(All(map), n => n.Path == @"C:\data\walked.bin");
        }
        await using (var env = Env())
        {
            env.Helper.Capabilities.Remove("lensVolume");
            await new ClientSpaceLensService(env.Rt).ScanAsync(@"C:\", null, default);
            Assert.Empty(env.Helper.Requests.OfType<LensVolumeRequest>());
        }
    }
}
