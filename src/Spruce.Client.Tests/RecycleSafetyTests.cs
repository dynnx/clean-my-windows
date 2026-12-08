using Spruce.Client.Platform;
using Spruce.Client.Services;
using Spruce.Core.Abstractions;
using M = Spruce.Presentation.Models;

namespace Spruce.Client.Tests;

/// <summary>Polish plan 0.1 and 0.2: every recycle path goes through the user delete guard, the scans mark refused
/// items, a batch that would overflow the Recycle Bin is refused before anything moves, and only real moves count.</summary>
public sealed class RecycleSafetyTests
{
    private const long Gb = 1024L * 1024 * 1024;

    // ---- 0.1: the guard on every path ----

    [Fact]
    public async Task Space_lens_refuses_protected_folders_even_when_listed()
    {
        await using var env = new TestEnv();
        foreach (var p in new[] { @"C:\Users\bob\Documents", @"C:\Users\bob\AppData", @"C:\Program Files\Contoso", @"C:\Users\bob" })
            env.Rt.LensListed.Add(p, 1000);
        var svc = new ClientSpaceLensService(env.Rt);

        foreach (var p in new[] { @"C:\Users\bob\Documents", @"C:\Users\bob\AppData", @"C:\Program Files\Contoso", @"C:\Users\bob" })
        {
            var e = await Assert.ThrowsAnyAsync<InvalidOperationException>(() => svc.RemoveAsync([p], default));
            Assert.StartsWith("Clean My Windows won't remove that.", e.Message);
        }
        Assert.Empty(env.Recycle.Moved);
    }

    [Fact]
    public async Task Space_lens_removes_a_listed_folder_inside_Documents()
    {
        await using var env = new TestEnv();
        env.Rt.LensListed.Add(@"C:\Users\bob\Documents\Old projects", 5000);
        var bytes = await new ClientSpaceLensService(env.Rt).RemoveAsync([@"C:\Users\bob\Documents\Old projects"], default);
        Assert.Equal(5000, bytes);
        Assert.Equal([@"C:\Users\bob\Documents\Old projects"], env.Recycle.Moved);
    }

    [Fact]
    public async Task Clutter_refuses_a_listed_known_folder_root_with_the_reason()
    {
        await using var env = new TestEnv();
        env.Rt.ClutterListed.Add(@"C:\Users\bob\Downloads", 5000);
        var e = await Assert.ThrowsAnyAsync<InvalidOperationException>(() =>
            new ClientClutterService(env.Rt).MoveToRecycleBinAsync(["f:C:\\Users\\bob\\Downloads"], default));
        Assert.Contains("Downloads", e.Message);
        Assert.Empty(env.Recycle.Moved);
    }

    [Fact]
    public async Task Redirected_known_folders_from_the_shell_are_refused()
    {
        await using var env = new TestEnv();
        env.Rt.KnownFolderSource = () => [@"D:\Data\Documents"];
        env.Rt.LensListed.Add(@"D:\Data", 5000);
        await Assert.ThrowsAnyAsync<InvalidOperationException>(() => new ClientSpaceLensService(env.Rt).RemoveAsync([@"D:\Data"], default));
        Assert.Empty(env.Recycle.Moved);
    }

    [Fact]
    public async Task Space_lens_map_marks_refused_nodes_with_the_reason()
    {
        await using var env = new TestEnv();
        env.Sys.Files.AddFile(@"C:\Users\bob\Documents\a.mkv", 2000);
        env.Sys.Files.AddFile(@"C:\Users\bob\Videos\Trips\b.mkv", 1000);

        var node = await new ClientSpaceLensService(env.Rt).ScanAsync(@"C:\Users\bob", null, default);

        Assert.NotNull(node.NotRemovableReason);                                   // a profile
        var docs = node.Children.Single(c => c.Name == "Documents");
        Assert.NotNull(docs.NotRemovableReason);                                   // a Known Folder root
        Assert.Null(docs.Children.Single().NotRemovableReason);                    // a file inside it
        var trips = node.Children.Single(c => c.Name == "Videos").Children.Single();
        Assert.Null(trips.NotRemovableReason);                                     // a folder inside Videos
    }

    [Fact]
    public void Clutter_scan_unticks_refused_items_and_gives_the_reason()
    {
        var fs = new Core.Tests.Fakes.FakeFileSystem();
        var cats = new List<M.ReviewCategory>
        {
            new("c", "Cat", "large",
            [
                new M.ReviewItem("f:C:\\Users\\bob\\Videos\\big.mkv", "big.mkv", Selected: true),
                new M.ReviewItem("f:C:\\pagefile.sys", "pagefile.sys", Selected: true),
            ]),
        };

        var marked = ClientClutterService.MarkRefused(cats, new Core.Cleanup.UserDeleteGuard(fs));

        var items = marked.Single().Items;
        Assert.True(items[0].Selected);
        Assert.Null(items[0].NotRemovableReason);
        Assert.False(items[1].Selected);
        Assert.NotNull(items[1].NotRemovableReason);
    }

    [Fact]
    public async Task Leftovers_in_protected_folders_are_marked_and_unticked()
    {
        await using var env = new TestEnv();
        var app = new InstalledApp("app1", "Contoso", "Contoso", "1.0", null, null, null, InstalledAppKind.Win32, "x", null, null, null);
        env.Sys.InstalledApps.Apps.Add(app);
        env.Sys.InstalledApps.LeftoversById["app1"] =
        [
            new Leftover(@"C:\Users\bob\AppData\Roaming", LeftoverKind.Folder, 10),
            new Leftover(@"C:\Users\bob\AppData\Roaming\Contoso\settings.ini", LeftoverKind.File, 10),
        ];
        var svc = new ClientAppsService(env.Rt);
        await svc.GetInstalledAsync(default);

        var list = await svc.GetLeftoversAsync("app1", default);

        Assert.NotNull(list[0].NotRemovableReason);
        Assert.False(list[0].Selected);
        Assert.Null(list[1].NotRemovableReason);
    }

    // ---- 0.2: Recycle Bin capacity and honest counts ----

    [Fact]
    public void Batch_check_is_per_drive_and_counts_what_the_bin_already_holds()
    {
        var mover = new FakeRecycleMover();
        mover.Bins[@"C:\"] = new RecycleBinState(@"C:\", 8 * Gb, 10 * Gb);
        mover.Bins[@"D:\"] = new RecycleBinState(@"D:\", 0, 10 * Gb);

        Assert.Null(RecycleBatch.Refusal(mover, [(@"C:\Users\bob\a.mkv", 1 * Gb), (@"D:\b.mkv", 9 * Gb)]));
        Assert.Null(RecycleBatch.Refusal(mover, [(@"C:\Users\bob\a.mkv", 2 * Gb)]));            // exactly fills it
        var why = RecycleBatch.Refusal(mover, [(@"C:\Users\bob\a.mkv", 1 * Gb), (@"C:\Users\bob\b.mkv", 2 * Gb)]);
        Assert.NotNull(why);
        Assert.Contains("C:", why);
        Assert.Contains("Empty the Recycle Bin first, or choose fewer items", why);
        Assert.NotNull(RecycleBatch.Refusal(mover, [(@"D:\a", 6 * Gb), (@"D:\b", 6 * Gb)]));  // two items that fit alone
        Assert.Null(RecycleBatch.Refusal(mover, [(@"E:\unknown-bin", 500 * Gb)]));             // no state: per-item check decides
    }

    [Fact]
    public async Task Clutter_refuses_the_whole_batch_before_moving_anything_when_the_bin_would_overflow()
    {
        await using var env = new TestEnv();
        env.Recycle.Bins[@"C:\"] = new RecycleBinState(@"C:\", 9 * Gb, 10 * Gb);
        env.Rt.ClutterListed.Add(@"C:\Users\bob\Videos\a.mkv", 600L * 1024 * 1024);
        env.Rt.ClutterListed.Add(@"C:\Users\bob\Videos\b.mkv", 600L * 1024 * 1024);

        var e = await Assert.ThrowsAnyAsync<InvalidOperationException>(() => new ClientClutterService(env.Rt)
            .MoveToRecycleBinAsync(["f:C:\\Users\\bob\\Videos\\a.mkv", "f:C:\\Users\\bob\\Videos\\b.mkv"], default));

        Assert.Contains("Empty the Recycle Bin first", e.Message);
        Assert.Empty(env.Recycle.Moved);
    }

    [Fact]
    public async Task My_Clutter_run_counts_only_files_that_really_moved()
    {
        await using var env = new TestEnv();
        var old = new DateTimeOffset(2026, 6, 1, 0, 0, 0, TimeSpan.Zero);
        env.Sys.Files.AddFile(@"C:\Users\bob\Downloads\a-setup.exe", 1000, old, old);
        env.Sys.Files.AddFile(@"C:\Users\bob\Downloads\b-setup.exe", 2000, old, old);
        env.Sys.Files.AddFile(@"C:\Users\bob\Downloads\c-setup.exe", 4000, old, old);
        env.Recycle.Fail.Add(@"C:\Users\bob\Downloads\b-setup.exe");
        var scan = new ClientScanService(env.Rt);
        await scan.ScanAsync(M.ModuleId.Clutter, new ListProgress<M.ScanProgress>(), default);

        var sum = await scan.RunAsync(M.ModuleId.Clutter,
            ["f:C:\\Users\\bob\\Downloads\\a-setup.exe", "f:C:\\Users\\bob\\Downloads\\b-setup.exe", "f:C:\\Users\\bob\\Downloads\\c-setup.exe"],
            new ListProgress<M.RunProgress>(), default);

        Assert.Equal(5000, sum.FreedBytes);
        Assert.StartsWith("2 files", sum.Sub, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Clean_run_counts_only_files_that_really_moved()
    {
        await using var env = new TestEnv();
        env.Rt.ClutterListed.Add(@"C:\Users\bob\Videos\a.mkv", 1000);
        env.Rt.ClutterListed.Add(@"C:\Users\bob\Videos\b.mkv", 2000);
        env.Rt.ClutterListed.Add(@"C:\Users\bob\Videos\c.mkv", 4000);
        env.Recycle.Fail.Add(@"C:\Users\bob\Videos\b.mkv");

        var outcome = ClientClutterService.Recycle(env.Rt, env.Rt.ClutterListed,
            ["f:C:\\Users\\bob\\Videos\\a.mkv", "f:C:\\Users\\bob\\Videos\\b.mkv", "f:C:\\Users\\bob\\Videos\\c.mkv"], default);

        Assert.Equal(2, outcome.Moved);
        Assert.Equal(1, outcome.Failed);
        Assert.Equal(5000, outcome.Bytes);
    }
}
