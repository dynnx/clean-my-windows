using Spruce.Core.Abstractions;
using Spruce.Core.Clutter;
using Spruce.Core.IO;
using Spruce.Core.SpaceLens;
using Spruce.Core.Tests.Fakes;

namespace Spruce.Core.Tests;

/// <summary>docs/POLISH_PLAN.md phase 5: Space Lens counts each file once (hard links), shows allocated size, and walks
/// top-level folders in parallel; Duplicates confirms bytes and never offers a hard link as a copy.</summary>
public sealed class Phase5LensAndDuplicatesTests
{
    private readonly FakeSystem _sys = new();

    private static byte[] Bytes(int length, int seed)
    {
        var b = new byte[length];
        new Random(seed).NextBytes(b);
        return b;
    }

    private sealed class ListSource(params LensFile[] files) : ISpaceLensSource
    {
        public IEnumerable<LensFile> Walk(string root, CancellationToken ct) => files;
    }

    private static IEnumerable<(string Path, long Size, long Files)> Flatten(DirectoryNode n) =>
        new[] { (n.Path + (n.IsOther ? "|other" : ""), n.SizeBytes, n.FileCount) }.Concat(n.Children.SelectMany(Flatten));

    // ── Space Lens ──

    [Fact]
    public void Hard_links_are_counted_once_and_sizes_are_what_the_disk_holds()
    {
        _sys.Files.AddDirectory(@"C:\W");
        var source = new ListSource(
            new LensFile(@"C:\W\WinSxS\amd64_x\kernel.dll", 1000, 4096, 7),
            new LensFile(@"C:\W\System32\kernel.dll", 1000, 4096, 7),       // the same file under another name
            new LensFile(@"C:\W\System32\small.ini", 10, 0, 8),             // resident in the MFT: no clusters
            new LensFile(@"C:\W\Temp\compressed.log", 100_000, 8192, 9),    // NTFS-compressed
            new LensFile(@"C:\W\Temp\unknown.bin", 300),                    // source can't say: logical size
            new LensFile(@"C:\W\Temp\no-id-1.bin", 5, 5, 0),                // id 0: no id, never merged
            new LensFile(@"C:\W\Temp\no-id-2.bin", 5, 5, 0));

        var tree = new DirectoryTreeBuilder(_sys.Files, source).Build(@"C:\W");

        Assert.Equal(4096 + 0 + 8192 + 300 + 5 + 5, tree.SizeBytes);
        Assert.Equal(6, tree.FileCount);
        Assert.Equal(4096, tree.Children.Single(c => c.Name == "WinSxS").SizeBytes);  // first name met keeps it
        Assert.Equal(0, tree.Children.Single(c => c.Name == "System32").SizeBytes);
        Assert.Equal(1, tree.Children.Single(c => c.Name == "System32").FileCount);
        Assert.Equal(8192 + 300 + 10, tree.Children.Single(c => c.Name == "Temp").SizeBytes);
    }

    [Fact]
    public void Files_outside_the_root_from_a_source_are_ignored()
    {
        _sys.Files.AddDirectory(@"C:\W");
        var tree = new DirectoryTreeBuilder(_sys.Files, new ListSource(
            new LensFile(@"C:\W\a", 10), new LensFile(@"C:\Other\b", 10), new LensFile(@"C:\W", 10), new LensFile(@"C:\W\..\x", 10))).Build(@"C:\W");
        Assert.Equal(10, tree.SizeBytes);
    }

    [Fact]
    public void The_parallel_walk_builds_the_same_tree_as_one_listing_and_skips_links()
    {
        var rng = new Random(3);
        for (var i = 0; i < 400; i++)
            _sys.Files.AddFile($@"C:\Data\d{rng.Next(12)}\s{rng.Next(5)}\x{rng.Next(3)}\f{i}.bin", rng.Next(1, 100_000));
        _sys.Files.AddFile(@"C:\Data\root.txt", 77);
        _sys.Files.AddFile(@"C:\Data\linked\inside.bin", 1_000_000);
        _sys.Files.MakeLink(@"C:\Data\linked");          // a junction among the top-level folders: not walked
        _sys.Files.AddFile(@"C:\Data\d1\deeplink\x.bin", 2_000_000);
        _sys.Files.MakeLink(@"C:\Data\d1\deeplink");

        var options = new SpaceLensOptions { TopN = 5, MaxDepth = 3 };
        var sequential = new DirectoryTreeBuilder(_sys.Files, new FileSystemLensSource(_sys.Files)).Build(@"C:\Data", options);
        var parallel = new DirectoryTreeBuilder(_sys.Files, new FileSystemLensSource(_sys.Files, _sys.Files, parallelism: 4)).Build(@"C:\Data", options);
        var byDefault = new DirectoryTreeBuilder(_sys.Files).Build(@"C:\Data", options);

        Assert.Equal(Flatten(sequential), Flatten(parallel));
        Assert.Equal(Flatten(sequential), Flatten(byDefault));
        Assert.Equal(401, parallel.FileCount);
        Assert.DoesNotContain(Flatten(parallel), n => n.Path.Contains("linked", StringComparison.Ordinal) || n.Path.Contains("deeplink", StringComparison.Ordinal));
    }

    [Fact]
    public void Ordered_parallel_keeps_item_order_and_bounds_the_work()
    {
        var running = 0;
        var most = 0;
        var items = Enumerable.Range(0, 40).ToList();
        var results = OrderedParallel.Map(items, (i, _) =>
        {
            var now = Interlocked.Increment(ref running);
            lock (items) most = Math.Max(most, now);
            Thread.Sleep(40 - i);       // later items finish first
            Interlocked.Decrement(ref running);
            return i * 2;
        }, 3, default).ToList();

        Assert.Equal(items.Select(i => i * 2), results);
        Assert.InRange(most, 1, 3);
    }

    [Fact]
    public void Ordered_parallel_passes_errors_on_and_stopping_early_cancels_the_rest()
    {
        Assert.Throws<InvalidOperationException>(() =>
            OrderedParallel.Map(new[] { 1, 2, 3 }, (i, _) => i == 2 ? throw new InvalidOperationException("x") : i, 2, default).ToList());

        var started = 0;
        var cancelled = 0;
        // Item 0 waits until item 1 is running, so stopping after the first result always has work in flight to cancel
        // (on a slow runner item 1 could otherwise not have started yet).
        using var secondRunning = new ManualResetEventSlim();
        var first = OrderedParallel.Map(Enumerable.Range(0, 50).ToList(), (i, ct) =>
        {
            Interlocked.Increment(ref started);
            if (i == 0) secondRunning.Wait(TimeSpan.FromSeconds(5));
            if (i == 1) secondRunning.Set();
            if (i > 0)
                try { Task.Delay(5000, ct).Wait(); }
                catch (AggregateException) { Interlocked.Increment(ref cancelled); }
            return i;
        }, 2, default).First();
        Assert.Equal(0, first);
        SpinWait.SpinUntil(() => Volatile.Read(ref cancelled) >= 1, TimeSpan.FromSeconds(5));
        Assert.True(cancelled >= 1);
        Assert.True(started < 50);

        using var cts = new CancellationTokenSource();
        cts.Cancel();
        Assert.ThrowsAny<OperationCanceledException>(() => OrderedParallel.Map(new[] { 1 }, (i, _) => i, 1, cts.Token).ToList());
    }

    // ── Duplicates ──

    private const string Docs = @"C:\Users\bob\Documents\Dupes";

    [Fact]
    public void Hard_links_are_not_duplicates()
    {
        var content = Bytes(5000, 1);
        _sys.Files.AddFile($@"{Docs}\a.bin", content: content);
        _sys.Files.AddFile($@"{Docs}\a-link.bin", content: content);
        _sys.Files.FileIds[$@"{Docs}\a.bin"] = 41;
        _sys.Files.FileIds[$@"{Docs}\a-link.bin"] = 41;   // the same file under two names

        Assert.Empty(new DuplicateFinder(_sys.Files, _sys.Files).Find([Docs]).Groups);

        // A real copy beside them: one group of two (the link pair counts as one file).
        _sys.Files.AddFile($@"{Docs}\z-copy.bin", content: content);
        _sys.Files.FileIds[$@"{Docs}\z-copy.bin"] = 42;
        var g = Assert.Single(new DuplicateFinder(_sys.Files, _sys.Files).Find([Docs]).Groups);
        Assert.Equal([$@"{Docs}\a-link.bin", $@"{Docs}\z-copy.bin"], g.Files.Select(f => f.Path));
        Assert.Equal(5000, g.WastedBytes);
    }

    [Fact]
    public void The_same_id_on_two_volumes_is_two_files()
    {
        var content = Bytes(5000, 1);
        _sys.Files.AddFile($@"{Docs}\a.bin", content: content);
        _sys.Files.AddFile($@"{Docs}\b.bin", content: content);
        var finder = new DuplicateFinder(_sys.Files, new VolumeReader(_sys.Files));
        Assert.Single(finder.Find([Docs]).Groups);
    }

    /// <summary>Same file id, different volume serial for each path.</summary>
    private sealed class VolumeReader(FakeFileSystem fs) : IFileReader, IFileIdProbe
    {
        public Stream? OpenRead(string path) => fs.OpenRead(path);
        public FileIdentity? IdentityOf(string path) => new FileIdentity((ulong)path.Length, 5);
    }

    /// <summary>Serves the fake's bytes, but from the <paramref name="changeAfter"/>-th open of <paramref name="path"/> on
    /// serves other bytes of the same length: what a hash collision (or a file rewritten after hashing) looks like.</summary>
    private sealed class ShiftingReader(FakeFileSystem fs, string path, int changeAfter) : IFileReader
    {
        private int _opens;
        public Stream? OpenRead(string p)
        {
            var s = fs.OpenRead(p);
            if (s is null || !WinPath.AreSame(p, path) || ++_opens <= changeAfter) return s;
            var bytes = new byte[s.Length];
            s.ReadExactly(bytes);
            bytes[^1] ^= 0xFF;
            return new MemoryStream(bytes);
        }
    }

    [Fact]
    public void Candidates_are_confirmed_byte_by_byte_before_they_are_offered()
    {
        var content = Bytes(5000, 7);
        _sys.Files.AddFile($@"{Docs}\a.bin", content: content);
        _sys.Files.AddFile($@"{Docs}\b.bin", content: content);
        _sys.Files.AddFile($@"{Docs}\c.bin", content: content);

        // b hashes like the others but its bytes differ when compared: it is not offered.
        var r = new DuplicateFinder(_sys.Files, new ShiftingReader(_sys.Files, $@"{Docs}\b.bin", changeAfter: 1)).Find([Docs]);
        var g = Assert.Single(r.Groups);
        Assert.Equal([$@"{Docs}\a.bin", $@"{Docs}\c.bin"], g.Files.Select(f => f.Path));

        // Large files too (edge hash, full hash, then the compare).
        var big = Bytes(300 * 1024, 8);
        _sys.Files.AddFile(@"C:\Users\bob\Documents\Big\x.bin", content: big);
        _sys.Files.AddFile(@"C:\Users\bob\Documents\Big\y.bin", content: big);
        var bigReport = new DuplicateFinder(_sys.Files, new ShiftingReader(_sys.Files, @"C:\Users\bob\Documents\Big\y.bin", changeAfter: 2))
            .Find([@"C:\Users\bob\Documents\Big"]);
        Assert.Empty(bigReport.Groups);
        Assert.Single(new DuplicateFinder(_sys.Files, _sys.Files).Find([@"C:\Users\bob\Documents\Big"]).Groups);
    }

    [Fact]
    public void A_file_that_cannot_be_read_for_the_compare_is_left_out()
    {
        var content = Bytes(5000, 9);
        _sys.Files.AddFile($@"{Docs}\a.bin", content: content);
        _sys.Files.AddFile($@"{Docs}\b.bin", content: content);
        var reader = new LockAfterReader(_sys.Files, $@"{Docs}\b.bin", opens: 1);
        Assert.Empty(new DuplicateFinder(_sys.Files, reader).Find([Docs]).Groups);
    }

    private sealed class LockAfterReader(FakeFileSystem fs, string path, int opens) : IFileReader
    {
        private int _n;
        public Stream? OpenRead(string p) => WinPath.AreSame(p, path) && ++_n > opens ? null : fs.OpenRead(p);
    }
}
