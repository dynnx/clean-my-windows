using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using Spruce.Core.SpaceLens;
using Xunit.Abstractions;

namespace Spruce.Windows.IntegrationTests;

/// <summary>
/// docs/POLISH_PLAN.md phase 5, Space Lens' MFT reader on the runner's real C: drive: it must list exactly what the
/// directory walk lists (paths, sizes, allocated sizes, file ids, hard links, junctions left out), finish quickly over
/// System32, and give a tree of the whole drive that fits the helper's reply.
/// </summary>
public sealed partial class MftReaderTests(ITestOutputHelper output)
{
    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool FlushFileBuffers(SafeFileHandle file);

    /// <summary>Asks NTFS to write its cached metadata, so the table on the disk shows the files just made. Test code
    /// only (it needs write access to the volume); the reader itself opens the volume read-only.</summary>
    private static void FlushVolume(string drive)
    {
        using var h = NativeFileHandles.CreateFile(@"\\.\" + drive[..2], NativeFileHandles.GENERIC_READ | 0x40000000,
            NativeFileHandles.FILE_SHARE_READ | NativeFileHandles.FILE_SHARE_WRITE, 0, NativeFileHandles.OPEN_EXISTING, 0, 0);
        if (!h.IsInvalid) FlushFileBuffers(h);
    }

    private static List<(string Path, long Size, long? Allocated, UInt128? Id)> Rows(IEnumerable<LensFile> files) =>
        files.Select(f => (f.Path.ToUpperInvariant(), f.SizeBytes, f.AllocatedBytes, f.FileId)).Order().ToList();

    [WindowsAdminFact]
    public void The_file_table_lists_what_the_directory_walk_lists()
    {
        using var t = new TempDir();
        var root = t.Dir("lens");
        var rng = new Random(23);
        var sizes = new[] { 0, 1, 3, 600, 700, 900, 4095, 4096, 4097, 65_536, 100_000, 1_048_576 + 13 };
        for (var i = 0; i < 300; i++)
            t.File($@"lens\d{rng.Next(6)}\s{rng.Next(3)}\f{i}.bin", new byte[sizes[i % sizes.Length]]);
        t.File(@"lens\A very long file name that needs a short name too.txt", new byte[5000]);
        t.File(@"lens\root.txt", [1, 2, 3]);
        var many = t.Dir("lens", "many");                                // enough names to need an index allocation
        for (var i = 0; i < 1500; i++) File.WriteAllBytes(Path.Combine(many, $"file-with-a-longish-name-{i:D5}.dat"), new byte[i % 50]);
        var a = t.File(@"lens\links\a.bin", FileSystemTests.RandomBytes(20_000));
        NativeTestOps.CreateHardLink(t.Combine("lens", "links", "a-link.bin"), a);
        Directory.CreateDirectory(t.Combine("lens", "elsewhere"));
        NativeTestOps.CreateHardLink(t.Combine("lens", "elsewhere", "a-second-link.bin"), a);
        var outside = t.Dir("outside");
        File.WriteAllBytes(Path.Combine(outside, "big.bin"), new byte[300_000]);
        NativeTestOps.CreateJunction(Path.Combine(root, "via-junction"), outside);
        File.WriteAllBytes(t.Combine("lens", "with-stream.txt") + ":extra", new byte[50_000]); // an alternate stream: not counted
        File.WriteAllBytes(t.Combine("lens", "with-stream.txt"), new byte[10]);

        var walked = Rows(WinDirectoryReader.Walk(root, default));
        Assert.Equal(300 + 2 + 1500 + 3 + 1, walked.Count);

        // The table on the disk lags the files just written by a moment: flush, then compare (a few tries).
        List<(string Path, long Size, long? Allocated, UInt128? Id)> fromTable = [];
        var watch = Stopwatch.StartNew();
        for (var attempt = 0; attempt < 6; attempt++)
        {
            FlushVolume(root[..3]);
            fromTable = Rows(WinMftReader.Walk(root, null, default));
            if (fromTable.SequenceEqual(walked)) break;
            Thread.Sleep(2000);
        }
        output.WriteLine($"MFT read of {root[..3]} for {walked.Count} files: {watch.ElapsedMilliseconds} ms (last attempt included)");
        foreach (var d in walked.Except(fromTable).Take(10)) output.WriteLine("walk only:  " + d);
        foreach (var d in fromTable.Except(walked).Take(10)) output.WriteLine("table only: " + d);
        Assert.Equal(walked, fromTable);
        Assert.DoesNotContain(fromTable, f => f.Path.Contains("VIA-JUNCTION", StringComparison.Ordinal));
        Assert.Equal(3, fromTable.Count(f => f.Path.Contains("LINK", StringComparison.Ordinal) || f.Path.EndsWith(@"\A.BIN", StringComparison.Ordinal)));

        var walkTree = new DirectoryTreeBuilder(new WinFileSystem()).Build(root);
        var tableTree = new DirectoryTreeBuilder(new WinFileSystem(), new WinMftLensSource()).Build(root);
        Assert.Equal(walkTree.FileCount, tableTree.FileCount);
        Assert.Equal(walkTree.SizeBytes, tableTree.SizeBytes);
    }

    [WindowsAdminFact]
    public void System32_from_the_file_table_matches_the_walk_within_a_few_percent()
    {
        var sys32 = Environment.GetFolderPath(Environment.SpecialFolder.System);
        var w = Stopwatch.StartNew();
        var walked = WinDirectoryReader.Walk(sys32, default).ToList();
        var walkTree = new DirectoryTreeBuilder(new WinFileSystem(), new ListSource(walked)).Build(sys32);
        var walkMs = w.ElapsedMilliseconds;
        w.Restart();
        var table = WinMftReader.Walk(sys32, null, default).ToList();
        var tableTree = new DirectoryTreeBuilder(new WinFileSystem(), new ListSource(table)).Build(sys32);
        var tableMs = w.ElapsedMilliseconds;
        static long Logical(List<LensFile> files) => files.DistinctBy(f => f.FileId).Sum(f => f.SizeBytes);
        output.WriteLine($"System32 walk: {walkTree.FileCount} files, {Logical(walked):N0} bytes, {walkTree.SizeBytes:N0} on disk, {walkMs} ms");
        output.WriteLine($"System32 MFT:  {tableTree.FileCount} files, {Logical(table):N0} bytes, {tableTree.SizeBytes:N0} on disk, {tableMs} ms (whole table read)");
        Assert.True(walkTree.FileCount > 1000);
        // The walk can't open a few folders (SYSTEM-only, e.g. LogFiles\WMI\RtBackup); the table sees them. Within 3%.
        Assert.InRange(tableTree.FileCount, walkTree.FileCount * 0.97, walkTree.FileCount * 1.03);
        // Files only one side lists: the table's extras sit in the folders the walk can't open; both lists are tiny.
        var walkPaths = walked.Select(f => f.Path.ToUpperInvariant()).ToHashSet();
        var tablePaths = table.Select(f => f.Path.ToUpperInvariant()).ToHashSet();
        var tableOnly = table.Where(f => !walkPaths.Contains(f.Path.ToUpperInvariant())).ToList();
        var walkOnly = walked.Where(f => !tablePaths.Contains(f.Path.ToUpperInvariant())).ToList();
        foreach (var g in tableOnly.GroupBy(f => Path.GetDirectoryName(f.Path)).Take(10))
            output.WriteLine($"table only: {g.Count()} files, {g.Sum(f => f.SizeBytes):N0} bytes in {g.Key}");
        foreach (var f in walkOnly.Take(10)) output.WriteLine($"walk only: {f.Path}");
        Assert.True(tableOnly.Count <= walked.Count / 100, $"{tableOnly.Count} files only in the table");
        Assert.True(walkOnly.Count <= walked.Count / 100, $"{walkOnly.Count} files only in the walk");
        var shared = table.Where(f => walkPaths.Contains(f.Path.ToUpperInvariant())).ToList();
        Assert.InRange(Logical(shared), Logical(walked) * 0.97, Logical(walked) * 1.03);
        // Space on disk is not compared here: for WOF-compressed system files the directory listing reports 0 under one
        // hard link and the full length under another (stale duplicated entries), while the table counts the clusters
        // of the WofCompressedData stream, where the data really is. The temp-tree test above compares it exactly.
        Assert.True(tableTree.SizeBytes > 0);
    }

    private sealed class ListSource(List<LensFile> files) : ISpaceLensSource
    {
        public IEnumerable<LensFile> Walk(string root, CancellationToken ct) => files;
    }

    [WindowsAdminFact]
    public void The_whole_drive_from_the_file_table_fits_the_helpers_reply()
    {
        var drive = Path.GetPathRoot(Environment.GetFolderPath(Environment.SpecialFolder.Windows))!;
        var w = Stopwatch.StartNew();
        var index = WinMftReader.ReadIndex(drive, null, default);
        var readMs = w.ElapsedMilliseconds;
        var tree = new DirectoryTreeBuilder(new WinFileSystem(), new WinMftLensSource()).Build(drive, new SpaceLensOptions { TopN = 12, MaxDepth = 8 });
        var buildMs = w.ElapsedMilliseconds - readMs;
        var bytes = LensTreeCodec.Encode(tree, 2_500_000);
        var back = LensTreeCodec.Decode(bytes, drive);
        output.WriteLine($"{drive}: {index.RecordCount:N0} records read in {readMs} ms; tree of {tree.FileCount:N0} files, " +
                         $"{tree.SizeBytes:N0} bytes built in {buildMs} ms; {bytes.Length:N0} bytes packed");
        Assert.Equal(tree.SizeBytes, back.SizeBytes);
        Assert.Equal(tree.FileCount, back.FileCount);
        var used = new DriveInfo(drive).TotalSize - new DriveInfo(drive).TotalFreeSpace;
        output.WriteLine($"{drive}: {used:N0} bytes in use according to Windows");
        Assert.True(tree.SizeBytes > used / 4, "the table should account for most of the drive");
    }

    [WindowsFact]
    public void A_drive_that_is_not_ntfs_or_not_local_is_refused_with_the_fallback_exception()
    {
        // A folder reached through a network path, or a missing one: never read from a table.
        Assert.ThrowsAny<Spruce.Core.SpaceLens.Ntfs.MftException>(() => WinMftReader.Walk(@"C:\no-such-folder-" + Guid.NewGuid().ToString("N"), null, default));
        Assert.ThrowsAny<Spruce.Core.SpaceLens.Ntfs.MftException>(() => WinMftReader.Walk(@"\\localhost\C$\Windows", null, default));
    }
}
