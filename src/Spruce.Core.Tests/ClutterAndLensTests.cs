using Spruce.Core.Clutter;
using Spruce.Core.SpaceLens;
using Spruce.Core.Tests.Fakes;

namespace Spruce.Core.Tests;

public sealed class ClutterAndLensTests
{
    private readonly FakeSystem _sys = new();
    private const string Pics = @"C:\Users\bob\Pictures";

    private static byte[] Bytes(int length, int seed)
    {
        var b = new byte[length];
        new Random(seed).NextBytes(b);
        return b;
    }

    [Fact]
    public void Duplicates_group_by_size_then_edges_then_full_hash_and_keep_newest()
    {
        var content = Bytes(1000, 1);
        var t0 = _sys.Clock.Now.AddDays(-30);
        _sys.Files.AddFile($@"{Pics}\a.jpg", content: content, write: t0);
        _sys.Files.AddFile($@"{Pics}\copy\a (1).jpg", content: content, write: t0.AddDays(5));   // newest
        _sys.Files.AddFile(@"C:\Users\bob\Downloads\a.jpg", content: content, write: t0.AddDays(1));
        _sys.Files.AddFile($@"{Pics}\same-size-other.jpg", content: Bytes(1000, 2));
        _sys.Files.AddFile($@"{Pics}\unique.jpg", content: Bytes(777, 3));
        _sys.Files.AddFile($@"{Pics}\locked.jpg", content: content);
        _sys.Files.Locked.Add($@"{Pics}\locked.jpg");

        // 300 KB: two identical, one sharing both 64 KB edges but differing in the middle.
        var big = Bytes(300 * 1024, 4);
        var bigTwin = (byte[])big.Clone();
        var bigImpostor = (byte[])big.Clone();
        bigImpostor[150 * 1024] ^= 0xFF;
        _sys.Files.AddFile(@"C:\Users\bob\Videos\v1.mp4", content: big);
        _sys.Files.AddFile(@"C:\Users\bob\Videos\v2.mp4", content: bigTwin, write: _sys.Clock.Now);
        _sys.Files.AddFile(@"C:\Users\bob\Videos\v3.mp4", content: bigImpostor);

        var report = new DuplicateFinder(_sys.Files, _sys.Files).Find([@"%USERPROFILE%"]);

        Assert.Equal(2, report.Groups.Count);
        var small = report.Groups.Single(g => g.FileSize == 1000);
        Assert.Equal(3, small.Files.Count);
        Assert.Equal($@"{Pics}\copy\a (1).jpg", small.KeepPath);
        Assert.Equal(2000, small.WastedBytes);
        var vids = report.Groups.Single(g => g.FileSize == 300 * 1024);
        Assert.Equal([@"C:\Users\bob\Videos\v1.mp4", @"C:\Users\bob\Videos\v2.mp4"], vids.Files.Select(f => f.Path));
        Assert.Equal(@"C:\Users\bob\Videos\v2.mp4", vids.KeepPath);
        Assert.Equal(3, report.ExtraCopies);
    }

    /// <summary>A 9×8 thumbnail whose dHash equals the given 64-bit pattern.</summary>
    private static byte[] ThumbFor(ulong pattern)
    {
        var px = new byte[72];
        for (var y = 0; y < 8; y++)
        {
            int v = 128;
            px[y * 9] = (byte)v;
            for (var x = 0; x < 8; x++)
            {
                var bit = (pattern >> (y * 8 + x)) & 1;
                v += bit == 1 ? -1 : 1;
                px[y * 9 + x + 1] = (byte)v;
            }
        }
        return px;
    }

    [Fact]
    public void DHash_matches_the_definition()
    {
        foreach (var p in new ulong[] { 0, ulong.MaxValue, 0xDEADBEEFCAFEBABE, 1 })
            Assert.Equal(p, SimilarImages.DHash(ThumbFor(p)));
        Assert.Equal(64, SimilarImages.Distance(0, ulong.MaxValue));
    }

    [Fact]
    public void Similar_images_group_within_hamming_five_and_keep_the_largest()
    {
        const ulong baseHash = 0x0F0F_3333_5555_AAAAUL;
        var near = baseHash ^ 0b1_1111UL;                    // 5 bits away: joins
        var chained = baseHash ^ 0b11UL ^ (0b11UL << 40);     // 4 from base, 5 from near: joins (within 5 of both)
        var far = baseHash ^ 0x0000_FFFF_FFFF_0000UL;         // 32 bits away: its own
        var farTwin = far ^ 0b1UL;
        var add = (string name, ulong h, long size) =>
        {
            _sys.Files.AddFile($@"{Pics}\{name}", size);
            _sys.Images.Thumbs[$@"{Pics}\{name}"] = ThumbFor(h);
        };
        add("IMG_0001.jpg", baseHash, 3_000_000);
        add("IMG_0002.jpg", near, 3_400_000);
        add("IMG_0003.HEIC", chained, 2_000_000);
        add("beach.png", far, 900_000);
        add("beach-edit.png", farTwin, 950_000);
        add("lonely.jpg", ~baseHash, 1_000_000);
        _sys.Files.AddFile($@"{Pics}\notes.txt", 10);                  // not an image
        _sys.Files.AddFile($@"{Pics}\broken.jpg", 10);                 // decoder returns null

        var report = new SimilarImages(_sys.Files, _sys.Images).Find([Pics]);

        Assert.Equal(2, report.Groups.Count);
        var burst = report.Groups.Single(g => g.Files.Count == 3);
        Assert.Equal($@"{Pics}\IMG_0002.jpg", burst.KeepPath);
        Assert.Equal(5_000_000, burst.RemovableBytes);
        var beach = report.Groups.Single(g => g.Files.Count == 2);
        Assert.Equal($@"{Pics}\beach-edit.png", beach.KeepPath);
        Assert.Equal(5, report.PhotoCount);

        var strict = new SimilarImages(_sys.Files, _sys.Images).Find([Pics], maxDistance: 1);
        Assert.Equal(2, Assert.Single(strict.Groups).Files.Count);
    }

    [Fact]
    public void Large_and_old_files_use_the_thresholds()
    {
        var now = _sys.Clock.Now;
        _sys.Files.AddFile(@"C:\Users\bob\Videos\movie.mkv", 4L << 30, now.AddDays(-2), now.AddDays(-1));          // large
        _sys.Files.AddFile(@"C:\Users\bob\Documents\old.zip", 20L << 20, now.AddDays(-500), now.AddDays(-400));    // old
        _sys.Files.AddFile(@"C:\Users\bob\Documents\ancient-big.iso", 200L << 20, now.AddDays(-800), now.AddDays(-800)); // both
        _sys.Files.AddFile(@"C:\Users\bob\Documents\old-small.txt", 1000, now.AddDays(-900), now.AddDays(-900));   // too small
        _sys.Files.AddFile(@"C:\Users\bob\Documents\recent.pdf", 50L << 20, now.AddDays(-900), now.AddDays(-3));   // opened lately

        var r = new LargeOldFinder(_sys.Files, _sys.Clock).Find([@"%USERPROFILE%"]);
        Assert.Equal(["movie.mkv", "ancient-big.iso", "old.zip"], r.Items.Select(i => i.File.Path.Split('\\').Last()));
        Assert.Equal(LargeOldReason.Large | LargeOldReason.Old, r.Items[1].Reason);
        Assert.Equal(LargeOldReason.Old, r.Items[2].Reason);
        Assert.Equal(FileKind.Video, r.Items[0].Kind);
    }

    [Fact]
    public void Downloads_are_summarised()
    {
        var now = _sys.Clock.Now;
        const string dl = @"C:\Users\bob\Downloads";
        _sys.Files.AddFile($@"{dl}\ChromeSetup.exe", 1_500_000, now.AddDays(-200), now.AddDays(-200));
        _sys.Files.AddFile($@"{dl}\project.zip", 30_000_000, now.AddDays(-5), now.AddDays(-5));
        _sys.Files.AddFile($@"{dl}\Win11_24H2.iso", 5_800_000_000, now.AddDays(-120), now.AddDays(-120));
        _sys.Files.AddFile($@"{dl}\invoice.pdf", 200_000, now.AddDays(-1), now.AddDays(-1));

        var r = new DownloadsAnalyzer(_sys.Files, _sys.Clock).Analyze();
        Assert.Equal(4, r.FileCount);
        Assert.Equal(5_831_700_000, r.TotalBytes);
        Assert.Equal(FileKind.DiskImage, r.Categories[0].Kind);
        Assert.Equal(2, r.OldFiles.Count);
        Assert.Single(r.Installers);
        Assert.Single(r.Archives);
    }

    [Fact]
    public void Space_lens_rolls_sizes_up_and_folds_small_children()
    {
        _sys.Files.AddFile(@"C:\Games\Big\data.pak", 1000);
        _sys.Files.AddFile(@"C:\Games\Big\more\data2.pak", 500);
        _sys.Files.AddFile(@"C:\Games\Small1\a", 30);
        _sys.Files.AddFile(@"C:\Games\Small2\a", 20);
        _sys.Files.AddFile(@"C:\Games\Small3\a", 10);
        _sys.Files.AddFile(@"C:\Games\readme.txt", 40);

        var tree = new DirectoryTreeBuilder(_sys.Files).Build(@"C:\Games", new SpaceLensOptions { TopN = 2 });

        Assert.Equal(1600, tree.SizeBytes);
        Assert.Equal(6, tree.FileCount);
        Assert.Equal(["Big", "readme.txt", "3 other items"], tree.Children.Select(c => c.Name));
        var big = tree.Children[0];
        Assert.True(big.IsDirectory);
        Assert.Equal(1500, big.SizeBytes);
        Assert.Equal(["data.pak", "more"], big.Children.Select(c => c.Name));
        Assert.Equal(500, big.Children[1].SizeBytes);
        var other = tree.Children[2];
        Assert.True(other.IsOther);
        Assert.Equal(60, other.SizeBytes);
        Assert.Equal(3, other.FileCount);
        Assert.Equal(tree.SizeBytes, tree.Children.Sum(c => c.SizeBytes));

        var shallow = new DirectoryTreeBuilder(_sys.Files).Build(@"C:\Games", new SpaceLensOptions { MaxDepth = 1 });
        Assert.All(shallow.Children, c => Assert.Empty(c.Children));
        Assert.Equal(1500, shallow.Children.Single(c => c.Name == "Big").SizeBytes);
    }
}
