using Microsoft.Win32.SafeHandles;
using Spruce.Core.Clutter;
using Spruce.Core.IO;
using Spruce.Core.SpaceLens;

namespace Spruce.Windows.IntegrationTests;

/// <summary>
/// docs/POLISH_PLAN.md phase 5 on a real NTFS volume: the shared final-path helper (stack buffer that grows), the
/// directory reader behind Space Lens (allocated sizes, file ids, junctions not entered, hard links counted once,
/// top-level folders in parallel), file identities for Duplicates, and holding refusing folders.
/// </summary>
public sealed class Phase5Tests
{
    private readonly WinFileSystem _fs = new();

    private static SafeFileHandle Open(string path, bool directory = false) =>
        NativeFileHandles.CreateFile(@"\\?\" + path, NativeFileHandles.FILE_READ_ATTRIBUTES, NativeFileHandles.FILE_SHARE_ALL, 0,
            NativeFileHandles.OPEN_EXISTING, NativeFileHandles.FILE_FLAG_OPEN_REPARSE_POINT | (directory ? NativeFileHandles.FILE_FLAG_BACKUP_SEMANTICS : 0), 0);

    // ── shared native helpers ──

    [WindowsFact]
    public void Final_path_grows_its_buffer_for_long_paths()
    {
        using var t = new TempDir();
        var deep = t.Path;
        while (deep.Length < 700) deep = Path.Combine(deep, new string('d', 60));
        Directory.CreateDirectory(deep);
        var file = Path.Combine(deep, "f.bin");
        File.WriteAllBytes(file, [1, 2, 3]);
        Assert.True(file.Length > NativeFileHandles.InitialPathChars);

        using var h = Open(file);
        Assert.False(h.IsInvalid);
        Assert.Equal(file, NativeFileHandles.FinalPath(h), StringComparer.OrdinalIgnoreCase);
        Assert.Equal(file, NativeFileHandles.FinalPath(h, initialChars: 4), StringComparer.OrdinalIgnoreCase); // grows from tiny
        Assert.True(NativeFileHandles.SameObjectAs(h, file + "\\"));
        Assert.False(NativeFileHandles.SameObjectAs(h, file + "x"));

        // The cleaner still deletes by handle at such a path.
        Assert.True(_fs.TryDeleteFile(file));
        Assert.False(File.Exists(file));
    }

    [WindowsFact]
    public void Final_path_through_a_junction_is_the_target()
    {
        using var t = new TempDir();
        var target = t.Dir("target");
        File.WriteAllBytes(Path.Combine(target, "x.bin"), [1]);
        var link = t.Combine("link");
        NativeTestOps.CreateJunction(link, target);

        using var h = NativeFileHandles.CreateFile(@"\\?\" + Path.Combine(link, "x.bin"), NativeFileHandles.FILE_READ_ATTRIBUTES,
            NativeFileHandles.FILE_SHARE_ALL, 0, NativeFileHandles.OPEN_EXISTING, 0, 0);
        Assert.Equal(Path.Combine(target, "x.bin"), NativeFileHandles.FinalPath(h), StringComparer.OrdinalIgnoreCase);
        Assert.False(NativeFileHandles.SameObjectAs(h, Path.Combine(link, "x.bin")));
    }

    // ── holding: files only ──

    [WindowsFact]
    public void Holding_refuses_a_folder_and_a_junction()
    {
        using var t = new TempDir();
        var folder = t.Dir("folder");
        File.WriteAllBytes(Path.Combine(folder, "a.tmp"), [1, 2]);
        var target = t.Dir("target");
        var link = t.Combine("link");
        NativeTestOps.CreateJunction(link, target);

        Assert.False(_fs.TryMoveToHolding(folder, t.Combine("hold", "run"), out var held));
        Assert.Null(held);
        Assert.False(_fs.TryMoveToHolding(link, t.Combine("hold", "run"), out _));
        Assert.True(File.Exists(Path.Combine(folder, "a.tmp")));
        Assert.True(NativeTestOps.IsReparsePoint(link));
        Assert.True(_fs.TryMoveToHolding(Path.Combine(folder, "a.tmp"), t.Combine("hold", "run"), out held)); // a file still goes
        Assert.True(File.Exists(held));
    }

    // ── Space Lens on the real disk ──

    [WindowsFact]
    public void Space_lens_counts_hard_links_once_shows_allocated_size_and_skips_junctions()
    {
        using var t = new TempDir();
        var data = FileSystemTests.RandomBytes(10_000);
        var a = t.File(@"one\a.bin", data);
        NativeTestOps.CreateHardLink(t.Combine("two", "a-link.bin").Also(p => Directory.CreateDirectory(Path.GetDirectoryName(p)!)), a);
        t.File(@"two\tiny.txt", [1, 2, 3]);                         // small enough to live in the MFT record: 0 allocated
        var outside = t.Dir("outside");
        File.WriteAllBytes(Path.Combine(outside, "big.bin"), FileSystemTests.RandomBytes(500_000));
        var lensRoot = t.Dir("lens");
        Directory.Move(t.Combine("one"), Path.Combine(lensRoot, "one"));
        Directory.Move(t.Combine("two"), Path.Combine(lensRoot, "two"));
        NativeTestOps.CreateJunction(Path.Combine(lensRoot, "via-junction"), outside);

        var files = _fs.Walk(lensRoot, default).ToList();
        Assert.Equal(3, files.Count);                               // both names of a, tiny; nothing behind the junction
        Assert.DoesNotContain(files, f => f.Path.Contains("via-junction", StringComparison.OrdinalIgnoreCase));
        var ids = files.Where(f => f.Path.EndsWith(".bin", StringComparison.Ordinal)).Select(f => f.FileId).Distinct().ToList();
        Assert.Single(ids);
        Assert.NotEqual(UInt128.Zero, ids[0]!.Value);
        var aFile = files.First(f => f.Path.EndsWith("a.bin", StringComparison.Ordinal));
        Assert.Equal(10_000, aFile.SizeBytes);
        Assert.True(aFile.AllocatedBytes is >= 10_000 and < 10_000 + 65_536, $"allocated {aFile.AllocatedBytes}");

        var tree = new DirectoryTreeBuilder(_fs).Build(lensRoot);
        Assert.Equal(2, tree.FileCount);                            // a counted once
        Assert.Equal(files.Where(f => f.Path.EndsWith("a.bin", StringComparison.Ordinal) || f.Path.EndsWith("tiny.txt", StringComparison.Ordinal))
            .Sum(f => f.DiskBytes), tree.SizeBytes);
        Assert.DoesNotContain(tree.Children, c => c.Name == "via-junction");
    }

    [WindowsFact]
    public void The_parallel_directory_walk_finds_what_the_dotnet_listing_finds()
    {
        using var t = new TempDir();
        var rng = new Random(11);
        for (var i = 0; i < 600; i++)
            t.File($@"r\d{rng.Next(9)}\s{rng.Next(4)}\f{i}.bin", new byte[rng.Next(0, 5000)]);
        t.File(@"r\root.txt", [1]);
        var root = t.Combine("r");

        var walked = _fs.Walk(root, default).Select(f => (f.Path.ToUpperInvariant(), f.SizeBytes)).Order().ToList();
        var listed = _fs.EnumerateFiles(root, "*", recursive: true).Select(f => (f.Path.ToUpperInvariant(), f.SizeBytes)).Order().ToList();
        Assert.Equal(listed, walked);
        Assert.Equal(601, walked.Count);

        // Directory reads in a 64 KB buffer: a folder with more names than fit in one read is listed whole.
        var many = t.Dir("many");
        for (var i = 0; i < 2500; i++) File.WriteAllBytes(Path.Combine(many, $"file-with-a-longish-name-{i:D5}.dat"), []);
        Assert.Equal(2500, _fs.Walk(many, default).Count());
    }

    // ── Duplicates ──

    [WindowsFact]
    public void Duplicates_collapse_hard_links_and_report_real_copies()
    {
        using var t = new TempDir();
        var data = FileSystemTests.RandomBytes(4000);
        var a = t.File(@"d\a.bin", data);
        NativeTestOps.CreateHardLink(t.Combine("d", "a-link.bin"), a);
        var root = t.Combine("d");

        Assert.Equal(_fs.IdentityOf(a), _fs.IdentityOf(t.Combine("d", "a-link.bin")));
        Assert.NotNull(_fs.IdentityOf(a));
        Assert.Null(_fs.IdentityOf(t.Combine("d", "missing.bin")));
        Assert.Empty(new DuplicateFinder(_fs, PhysicalFileReader.Instance).Find([root]).Groups);

        t.File(@"d\copy.bin", data);
        var g = Assert.Single(new DuplicateFinder(_fs, PhysicalFileReader.Instance).Find([root]).Groups);
        Assert.Equal(2, g.Files.Count);
        Assert.Contains(g.Files, f => f.Path.EndsWith("copy.bin", StringComparison.Ordinal));
    }
}

internal static class TestExtensions
{
    public static T Also<T>(this T value, Action<T> act)
    {
        act(value);
        return value;
    }
}
