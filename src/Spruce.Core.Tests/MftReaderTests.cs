using System.Buffers.Binary;
using System.Text;
using Spruce.Core.SpaceLens;
using Spruce.Core.SpaceLens.Ntfs;
using Spruce.Core.Tests.Fakes;

namespace Spruce.Core.Tests;

/// <summary>docs/POLISH_PLAN.md phase 5, the MFT reader's pure parts on synthetic records: update sequence fixups, run
/// lists, the attribute walk, the index that turns records into Space Lens files, and the tree codec the helper uses
/// to send a whole drive's tree. The reading of a real volume is in Spruce.Windows.IntegrationTests.</summary>
public sealed class MftReaderTests
{
    private const int RecordSize = 1024;

    // ── a tiny NTFS record writer ──

    private sealed class Rec
    {
        private readonly List<byte[]> _attrs = [];
        public long Number { get; init; }
        public ushort Sequence { get; init; } = 1;
        public bool InUse { get; init; } = true;
        public bool Directory { get; init; }
        public long Base { get; init; }
        public ushort BaseSequence { get; init; } = 1;

        public Rec Std(uint attributes = 0x20) { var v = new byte[72]; BinaryPrimitives.WriteUInt32LittleEndian(v.AsSpan(32), attributes); return Resident(0x10, v); }

        public Rec Name(long parent, string name, byte ns = NtfsName.Win32AndDos, ushort parentSeq = 1)
        {
            var chars = Encoding.Unicode.GetBytes(name);
            var v = new byte[66 + chars.Length];
            BinaryPrimitives.WriteUInt64LittleEndian(v, (ulong)parent | ((ulong)parentSeq << 48));
            v[64] = (byte)name.Length;
            v[65] = ns;
            chars.CopyTo(v, 66);
            return Resident(0x30, v);
        }

        public Rec Data(byte[] content, string? streamName = null) => Resident(0x80, content, streamName);

        public Rec Reparse() => Resident(0xC0, new byte[16]);

        public Rec AttrList() => Resident(0x20, new byte[32]);

        public Rec NonResidentData(long size, long allocated, byte[] runs, long startVcn = 0, long lastVcn = -2, long? compressedTotal = null, bool sparse = false)
        {
            var header = compressedTotal is null ? 64 : 72;
            var len = Align8(header + runs.Length + 1);
            var a = new byte[len];
            BinaryPrimitives.WriteUInt32LittleEndian(a, 0x80);
            BinaryPrimitives.WriteUInt32LittleEndian(a.AsSpan(4), (uint)len);
            a[8] = 1;
            BinaryPrimitives.WriteUInt16LittleEndian(a.AsSpan(12), (ushort)(compressedTotal is null ? 0 : sparse ? 0x8000 : 1));
            BinaryPrimitives.WriteInt64LittleEndian(a.AsSpan(16), startVcn);
            BinaryPrimitives.WriteInt64LittleEndian(a.AsSpan(24), lastVcn == -2 ? Math.Max(0, (allocated + 4095) / 4096 - 1) : lastVcn);
            BinaryPrimitives.WriteUInt16LittleEndian(a.AsSpan(32), (ushort)header);
            BinaryPrimitives.WriteInt64LittleEndian(a.AsSpan(40), allocated);
            BinaryPrimitives.WriteInt64LittleEndian(a.AsSpan(48), size);
            BinaryPrimitives.WriteInt64LittleEndian(a.AsSpan(56), size);
            if (compressedTotal is { } c) BinaryPrimitives.WriteInt64LittleEndian(a.AsSpan(64), c);
            runs.CopyTo(a, header);
            _attrs.Add(a);
            return this;
        }

        public Rec Raw(byte[] attribute) { _attrs.Add(attribute); return this; }

        private Rec Resident(uint type, byte[] value, string? name = null)
        {
            var nameBytes = name is null ? [] : Encoding.Unicode.GetBytes(name);
            var valueAt = Align8(24 + nameBytes.Length);
            var len = Align8(valueAt + value.Length);
            var a = new byte[len];
            BinaryPrimitives.WriteUInt32LittleEndian(a, type);
            BinaryPrimitives.WriteUInt32LittleEndian(a.AsSpan(4), (uint)len);
            a[9] = (byte)(name?.Length ?? 0);
            BinaryPrimitives.WriteUInt16LittleEndian(a.AsSpan(10), 24);
            BinaryPrimitives.WriteUInt32LittleEndian(a.AsSpan(16), (uint)value.Length);
            BinaryPrimitives.WriteUInt16LittleEndian(a.AsSpan(20), (ushort)valueAt);
            nameBytes.CopyTo(a, 24);
            value.CopyTo(a, valueAt);
            _attrs.Add(a);
            return this;
        }

        /// <summary>The record as NTFS writes it to the disk (update sequence applied).</summary>
        public byte[] Bytes(ushort usn = 0x1234, bool withEnd = true)
        {
            var r = new byte[RecordSize];
            "FILE"u8.CopyTo(r);
            BinaryPrimitives.WriteUInt16LittleEndian(r.AsSpan(4), 0x30);
            BinaryPrimitives.WriteUInt16LittleEndian(r.AsSpan(6), RecordSize / 512 + 1);
            BinaryPrimitives.WriteUInt16LittleEndian(r.AsSpan(16), Sequence);
            BinaryPrimitives.WriteUInt16LittleEndian(r.AsSpan(18), 1);
            BinaryPrimitives.WriteUInt16LittleEndian(r.AsSpan(20), 0x38);
            BinaryPrimitives.WriteUInt16LittleEndian(r.AsSpan(22), (ushort)((InUse ? 1 : 0) | (Directory ? 2 : 0)));
            BinaryPrimitives.WriteUInt32LittleEndian(r.AsSpan(28), RecordSize);
            if (Base != 0) BinaryPrimitives.WriteUInt64LittleEndian(r.AsSpan(32), (ulong)Base | ((ulong)BaseSequence << 48));
            BinaryPrimitives.WriteUInt32LittleEndian(r.AsSpan(0x2C), (uint)Number);
            var at = 0x38;
            foreach (var a in _attrs) { a.CopyTo(r, at); at += a.Length; }
            if (withEnd) { BinaryPrimitives.WriteUInt32LittleEndian(r.AsSpan(at), 0xFFFFFFFF); at += 8; }
            BinaryPrimitives.WriteUInt32LittleEndian(r.AsSpan(24), (uint)at);
            // Update sequence: save each stride's last two bytes in the array, stamp the number there.
            BinaryPrimitives.WriteUInt16LittleEndian(r.AsSpan(0x30), usn);
            for (var i = 0; i < RecordSize / 512; i++)
            {
                var end = (i + 1) * 512 - 2;
                r[0x32 + i * 2] = r[end];
                r[0x33 + i * 2] = r[end + 1];
                BinaryPrimitives.WriteUInt16LittleEndian(r.AsSpan(end), usn);
            }
            return r;
        }

        private static int Align8(int v) => (v + 7) & ~7;
    }

    private static NtfsRecordInfo Parse(Rec rec)
    {
        var bytes = rec.Bytes();
        Assert.Equal(NtfsFixup.Result.Ok, NtfsFixup.Apply(bytes));
        var info = new NtfsRecordInfo();
        NtfsRecord.Parse(bytes, rec.Number, info);
        return info;
    }

    // ── fixups ──

    [Fact]
    public void Fixups_restore_the_last_bytes_of_every_stride()
    {
        var content = new byte[600];
        for (var i = 0; i < content.Length; i++) content[i] = (byte)(i * 7);
        var bytes = new Rec { Number = 30 }.Std().Name(5, "f.bin").Data(content).Bytes();
        Assert.Equal(0x34, bytes[510]);                                   // the sequence number sits there on the disk
        Assert.Equal(NtfsFixup.Result.Ok, NtfsFixup.Apply(bytes));
        var info = new NtfsRecordInfo();
        NtfsRecord.Parse(bytes, 30, info);
        Assert.True(info.HasData && info.DataResident);
        Assert.Equal(600, info.DataSize);
        Assert.Equal(600, info.DataAllocated);                            // resident: the size rounded up to 8, as Windows reports it
    }

    [Fact]
    public void A_record_changed_while_it_was_read_is_torn_and_a_blank_one_is_no_record()
    {
        var bytes = new Rec { Number = 30 }.Std().Bytes();
        bytes[1022] ^= 0xFF;                                              // the second stride no longer ends in the number
        Assert.Equal(NtfsFixup.Result.Torn, NtfsFixup.Apply(bytes));
        Assert.Equal(NtfsFixup.Result.NotARecord, NtfsFixup.Apply(new byte[RecordSize]));
        var baad = new Rec().Bytes();
        "BAAD"u8.CopyTo(baad);
        Assert.Equal(NtfsFixup.Result.NotARecord, NtfsFixup.Apply(baad));
    }

    [Fact]
    public void An_impossible_update_sequence_array_throws()
    {
        var bytes = new Rec().Bytes();
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(6), 9);   // nine entries for two strides
        Assert.Throws<MftFormatException>(() => NtfsFixup.Apply(bytes));
        bytes = new Rec().Bytes();
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(4), 600);  // array outside the first stride
        Assert.Throws<MftFormatException>(() => NtfsFixup.Apply(bytes));
        Assert.Throws<MftFormatException>(() => NtfsFixup.Apply(new byte[700]));
    }

    // ── run lists ──

    [Fact]
    public void Run_lists_decode_relative_signed_offsets_and_sparse_runs()
    {
        byte[] runs =
        [
            0x21, 0x18, 0x34, 0x56,       // 0x18 clusters at 0x5634
            0x11, 0x05, 0xF0,             // 5 clusters at 0x5634 - 16
            0x01, 0x08,                   // 8 sparse clusters
            0x32, 0x00, 0x01, 0x00, 0x00, 0x01, // 256 clusters at +0x10000 (a 3-byte offset)
            0x00, 0xAA,                   // end (bytes after it are ignored)
        ];
        var list = NtfsRunList.Decode(runs);
        Assert.Equal([new DataRun(0x5634, 0x18), new DataRun(0x5624, 5), new DataRun(-1, 8), new DataRun(0x15624, 0x100)], list);
        Assert.True(list[2].IsSparse);
        Assert.Equal(-1, NtfsRunList.ReadSigned([0xFF]));
        Assert.Equal(0x7F, NtfsRunList.ReadSigned([0x7F]));
        Assert.Equal(-2, NtfsRunList.ReadSigned([0xFE, 0xFF]));
        Assert.Equal(0x8000, NtfsRunList.ReadSigned([0x00, 0x80, 0x00]));
    }

    [Fact]
    public void Broken_run_lists_throw()
    {
        Assert.Throws<MftFormatException>(() => NtfsRunList.Decode([0x09, 1, 2, 3, 4, 5, 6, 7, 8, 9])); // 9-byte length
        Assert.Throws<MftFormatException>(() => NtfsRunList.Decode([0x21, 0x10, 0x01]));               // offset cut off
        Assert.Throws<MftFormatException>(() => NtfsRunList.Decode([0x11, 0x00, 0x05]));               // zero length
        Assert.Throws<MftFormatException>(() => NtfsRunList.Decode([0x11, 0x04, 0xF0]));               // starts before cluster 0
        Assert.Throws<MftFormatException>(() => NtfsRunList.Decode([0x10, 0x05]));                     // no length field
    }

    // ── attribute walk ──

    [Fact]
    public void The_attribute_walk_reads_names_data_sizes_and_reparse_points()
    {
        var info = Parse(new Rec { Number = 40, Sequence = 7 }
            .Std(0x20 | 0x400)
            .Name(24, "LONGFI~1.TXT", NtfsName.Dos)
            .Name(24, "long file name.txt", NtfsName.Win32)
            .Data([1, 2, 3], streamName: "Zone.Identifier")           // an alternate stream: not counted
            .NonResidentData(10_000, 12_288, [0x11, 0x03, 0x40]));
        Assert.True(info.InUse);
        Assert.False(info.IsDirectory);
        Assert.Equal(7, info.Sequence);
        Assert.True(info.IsReparsePoint);
        Assert.Equal(2, info.Names.Count);
        Assert.True(info.Names[0].IsDosOnly);
        Assert.Equal(24, info.Names[1].ParentRecord);
        Assert.True(info.HasData && !info.DataResident);
        Assert.Equal(10_000, info.DataSize);
        Assert.Equal(12_288, info.DataAllocated);
        var bytes = new Rec { Number = 40, Sequence = 7 }.Std(0x20 | 0x400).Name(24, "LONGFI~1.TXT", NtfsName.Dos)
            .Name(24, "long file name.txt", NtfsName.Win32).Data([1, 2, 3], "Zone.Identifier").NonResidentData(10_000, 12_288, [0x11, 0x03, 0x40]).Bytes();
        NtfsFixup.Apply(bytes);
        Assert.Equal("long file name.txt", NtfsRecord.NameOf(bytes, info.Names[1]).ToString());
        Assert.Equal([new DataRun(0x40, 3)], NtfsRunList.Decode(bytes.AsSpan(info.DataRunsOffset, info.DataRunsLength)));
    }

    [Fact]
    public void Compressed_streams_count_their_compressed_total_wof_files_their_data_stream_and_later_pieces_carry_no_size()
    {
        var info = Parse(new Rec { Number = 41 }.Std().Name(24, "c.log").NonResidentData(1_000_000, 1_048_576, [0x11, 0x10, 0x20], compressedTotal: 65_536));
        Assert.Equal(65_536, info.DataAllocated);
        Assert.Equal(1_000_000, info.DataSize);
        // A WOF-compressed system file: the unnamed stream is sparse with nothing allocated; the data is in WofCompressedData.
        var wof = Parse(new Rec { Number = 41 }.Std(0x20 | 0x400).Name(24, "wof.dll").Reparse()
            .NonResidentData(1_000_000, 1_048_576, [0x02, 0x00, 0x01], compressedTotal: 0, sparse: true)
            .Data(new byte[500], streamName: "WofCompressedData"));
        Assert.Equal(0, wof.DataAllocated);
        Assert.Equal(504, wof.WofAllocated);
        Assert.Equal(1_000_000, wof.DataSize);

        var ext = Parse(new Rec { Number = 42, Base = 41 }.NonResidentData(0, 0, [0x11, 0x10, 0x40], startVcn: 16, lastVcn: 31));
        Assert.False(ext.HasData);
        Assert.Equal(41, ext.BaseRecord);
    }

    [Fact]
    public void Inconsistent_records_throw()
    {
        // No end marker.
        var noEnd = new Rec { Number = 30 }.Std().Name(5, "x").Bytes(withEnd: false);
        NtfsFixup.Apply(noEnd);
        Assert.Throws<MftFormatException>(() => NtfsRecord.Parse(noEnd, 30, new NtfsRecordInfo()));
        // An attribute whose length runs past the bytes in use.
        var bad = new byte[24];
        BinaryPrimitives.WriteUInt32LittleEndian(bad, 0x80);
        BinaryPrimitives.WriteUInt32LittleEndian(bad.AsSpan(4), 4000);
        Assert.Throws<MftFormatException>(() => Parse(new Rec { Number = 30 }.Raw(bad)));
        // The record says it is another record.
        var bytes = new Rec { Number = 30 }.Std().Bytes();
        NtfsFixup.Apply(bytes);
        Assert.Throws<MftFormatException>(() => NtfsRecord.Parse(bytes, 31, new NtfsRecordInfo()));
        // A $FILE_NAME whose name runs out of its value.
        var name = new Rec { Number = 30 }.Name(5, "abc").Bytes();
        NtfsFixup.Apply(name);
        name[0x38 + 24 + 64] = 200;
        Assert.Throws<MftFormatException>(() => NtfsRecord.Parse(name, 30, new NtfsRecordInfo()));
        // Two unnamed $DATA streams.
        Assert.Throws<MftFormatException>(() => Parse(new Rec { Number = 30 }.Data([1]).Data([2])));
    }

    [Fact]
    public void A_free_record_is_not_parsed_further()
    {
        var info = Parse(new Rec { Number = 30, InUse = false }.Raw(new byte[24]));   // garbage, but free
        Assert.False(info.InUse);
        Assert.Empty(info.Names);
    }

    // ── the index ──

    private static MftIndex Index(int count, params Rec[] records)
    {
        var index = new MftIndex(count);
        var info = new NtfsRecordInfo();
        foreach (var r in records)
        {
            var bytes = r.Bytes();
            Assert.Equal(NtfsFixup.Result.Ok, NtfsFixup.Apply(bytes));
            NtfsRecord.Parse(bytes, r.Number, info);
            index.Add(r.Number, bytes, info);
        }
        return index;
    }

    private static Rec Dir(long n, long parent, string name, ushort seq = 1, ushort parentSeq = 1) =>
        new Rec { Number = n, Directory = true, Sequence = seq }.Std(0x10).Name(parent, name, parentSeq: parentSeq);
    private static Rec File(long n, long parent, string name, int size) => new Rec { Number = n }.Std().Name(parent, name).NonResidentData(size, (size + 4095) / 4096 * 4096, [0x11, 0x01, 0x30]);

    private static Rec[] Volume() =>
    [
        new Rec { Number = 5, Directory = true, Sequence = 5 }.Std(0x16).Name(5, ".", parentSeq: 5),
        new Rec { Number = 11, Directory = true, Sequence = 11 }.Std(0x16).Name(5, "$Extend", parentSeq: 5),
        new Rec { Number = 23, Directory = false }.Std().Name(11, "$UsnJrnl", parentSeq: 11).NonResidentData(5000, 8192, [0x11, 0x02, 0x50]),
        Dir(24, 5, "Users", parentSeq: 5),
        new Rec { Number = 25 }.Std().Name(24, "BIGFIL~1.BIN", NtfsName.Dos).Name(24, "big file.bin", NtfsName.Win32)
            .NonResidentData(10_000, 12_288, [0x11, 0x03, 0x40]),
        Dir(26, 24, "Other"),
        // One file, two hard links (the second in the POSIX namespace, as CreateHardLink makes them).
        new Rec { Number = 27, Sequence = 3 }.Std().Name(24, "a.bin").Name(26, "a-link.bin", NtfsName.Posix).Data(new byte[300]),
        // A junction below Users: never entered.
        new Rec { Number = 28, Directory = true }.Std(0x10 | 0x400).Name(24, "junction").Reparse(),
        File(29, 28, "behind.bin", 5000),
        // A file whose names and data sit in an extension record (its base has an $ATTRIBUTE_LIST).
        new Rec { Number = 30 }.Std().AttrList(),
        new Rec { Number = 31, Base = 30 }.Name(26, "spread.bin").NonResidentData(70_000, 73_728, [0x11, 0x12, 0x60]),
        // A name whose parent record was reused since (sequence 1, the folder is now sequence 2): stale.
        Dir(32, 24, "Reused", seq: 2),
        new Rec { Number = 33 }.Std().Name(32, "stale.bin", parentSeq: 1).Data([1]),
        // A file inside a metafile folder ($Extend): not listed.
        new Rec { Number = 34 }.Std().Name(11, "$Quota", parentSeq: 11).Data([1]),
        // A free record that still holds a name.
        new Rec { Number = 35, InUse = false }.Std().Name(24, "deleted.bin").Data([1]),
        // A symbolic link to a file: listed, as the directory walk lists it.
        new Rec { Number = 36 }.Std(0x20 | 0x400).Name(24, "link.txt").Reparse(),
    ];

    [Fact]
    public void The_index_lists_what_a_directory_walk_lists()
    {
        var index = Index(64, Volume());
        var files = index.Files(MftIndex.RootRecord, @"C:\").ToList();
        Assert.Equal(
            new[] { @"C:\Users\big file.bin", @"C:\Users\a.bin", @"C:\Users\Other\a-link.bin", @"C:\Users\Other\spread.bin", @"C:\Users\link.txt" }.Order(),
            files.Select(f => f.Path).Order());

        var big = files.Single(f => f.Path.EndsWith("big file.bin", StringComparison.Ordinal));
        Assert.Equal(10_000, big.SizeBytes);
        Assert.Equal(12_288, big.AllocatedBytes);
        Assert.Equal((UInt128)25 | ((UInt128)1 << 48), big.FileId);

        var links = files.Where(f => f.Path.EndsWith("a.bin", StringComparison.Ordinal) || f.Path.EndsWith("a-link.bin", StringComparison.Ordinal)).ToList();
        Assert.Equal(2, links.Count);
        Assert.Single(links.Select(f => f.FileId).Distinct());
        Assert.All(links, f => Assert.Equal(304, f.AllocatedBytes));   // resident data: 300 rounded up to 8

        var spread = files.Single(f => f.Path.EndsWith("spread.bin", StringComparison.Ordinal));
        Assert.Equal(70_000, spread.SizeBytes);
        Assert.Equal(73_728, spread.AllocatedBytes);

        // The tree builder counts the hard-linked file once.
        var tree = new DirectoryTreeBuilder(new FakeFileSystem().Also(fs => fs.AddDirectory(@"C:\")), new ListSource(files)).Build(@"C:\");
        Assert.Equal(4, tree.FileCount);
        Assert.Equal(12_288 + 304 + 73_728 + 0, tree.SizeBytes);
    }

    [Fact]
    public void A_subtree_root_lists_only_below_it_with_its_own_path()
    {
        var index = Index(64, Volume());
        var files = index.Files(26, @"D:\Mounted\Other").Select(f => f.Path).Order().ToList();
        Assert.Equal([@"D:\Mounted\Other\a-link.bin", @"D:\Mounted\Other\spread.bin"], files);
    }

    [Fact]
    public void A_parent_loop_or_a_missing_root_throws()
    {
        var index = Index(64, [.. Volume(), Dir(40, 41, "x"), Dir(41, 40, "y"), File(42, 40, "lost.bin", 10)]);
        Assert.Throws<MftFormatException>(() => index.Files(MftIndex.RootRecord, @"C:\").ToList());
        Assert.Throws<MftFormatException>(() => Index(64, Volume()).Files(25, @"C:\Users\big file.bin").ToList()); // a file, not a folder
        Assert.Throws<MftFormatException>(() => new MftIndex(3));
        Assert.Throws<MftFormatException>(() => Index(30, new Rec { Number = 29, Base = 31 }.Name(5, "x")));          // extends a record past the end
    }

    [Fact]
    public void Data_given_twice_for_one_file_throws()
    {
        Assert.Throws<MftFormatException>(() => Index(64,
            new Rec { Number = 30 }.Std().Name(5, "x").Data([1]),
            new Rec { Number = 31, Base = 30 }.NonResidentData(10, 4096, [0x11, 0x01, 0x30])));
    }

    // ── the tree codec ──

    private sealed class ListSource(IEnumerable<LensFile> files) : ISpaceLensSource
    {
        public IEnumerable<LensFile> Walk(string root, CancellationToken ct) => files;
    }

    private static DirectoryNode SampleTree(int files = 400)
    {
        var fs = new FakeFileSystem();
        fs.AddDirectory(@"C:\");
        var rng = new Random(5);
        var list = Enumerable.Range(0, files)
            .Select(i => new LensFile($@"C:\d{rng.Next(20)}\s{rng.Next(15)}\t{rng.Next(3)}\f{i}.bin", rng.Next(1, 1_000_000), null, (UInt128)(i + 1)))
            .ToList();
        return new DirectoryTreeBuilder(fs, new ListSource(list)).Build(@"C:\", new SpaceLensOptions { TopN = 12, MaxDepth = 8 });
    }

    private static void SameTree(DirectoryNode a, DirectoryNode b, int depth = int.MaxValue)
    {
        Assert.Equal(a.Name, b.Name);
        Assert.Equal(a.Path, b.Path);
        Assert.Equal(a.IsDirectory, b.IsDirectory);
        Assert.Equal(a.IsOther, b.IsOther);
        Assert.Equal(a.SizeBytes, b.SizeBytes);
        Assert.Equal(a.FileCount, b.FileCount);
        if (depth == 0) { Assert.Empty(b.Children); return; }
        Assert.Equal(a.Children.Count, b.Children.Count);
        for (var i = 0; i < a.Children.Count; i++) SameTree(a.Children[i], b.Children[i], depth - 1);
    }

    [Fact]
    public void The_tree_codec_round_trips_a_built_tree()
    {
        var tree = SampleTree();
        var bytes = LensTreeCodec.Encode(tree, 4_000_000);
        SameTree(tree, LensTreeCodec.Decode(bytes, @"C:\"));
        Assert.Contains(tree.Children, c => c.IsOther);                   // "N other items" buckets survive too
    }

    [Fact]
    public void The_tree_codec_drops_the_deepest_levels_to_fit()
    {
        var tree = SampleTree(3000);
        var full = LensTreeCodec.Encode(tree, int.MaxValue);
        var oneLevel = LensTreeCodec.Encode(tree, int.MaxValue, maxDepth: 1);
        Assert.True(oneLevel.Length < full.Length);
        var cut = LensTreeCodec.Decode(LensTreeCodec.Encode(tree, oneLevel.Length), @"C:\");
        SameTree(tree, cut, depth: 1);                                    // sizes and counts stay whole
        Assert.Throws<InvalidOperationException>(() => LensTreeCodec.Encode(tree, 10));
    }

    [Fact]
    public void The_tree_codec_refuses_malformed_bytes_and_names_that_are_not_one_segment()
    {
        Assert.Throws<InvalidDataException>(() => LensTreeCodec.Decode([1, 2, 3, 4, 5], @"C:\"));
        var good = LensTreeCodec.Encode(SampleTree(50), int.MaxValue);
        Assert.Throws<InvalidDataException>(() => LensTreeCodec.Decode(good[..(good.Length / 2)], @"C:\"));

        foreach (var name in new[] { @"..", @"a\b", "", "c:" })
        {
            var root = new DirectoryNode { Name = @"C:\", Path = @"C:\", IsDirectory = true, SizeBytes = 1, FileCount = 1 };
            root.Children = [new DirectoryNode { Name = name, Path = @"C:\x", IsDirectory = false, SizeBytes = 1, FileCount = 1 }];
            Assert.Throws<InvalidDataException>(() => LensTreeCodec.Decode(LensTreeCodec.Encode(root, int.MaxValue), @"C:\"));
        }
        var fileRoot = new DirectoryNode { Name = "f", Path = @"C:\f", IsDirectory = false };
        Assert.Throws<InvalidDataException>(() => LensTreeCodec.Decode(LensTreeCodec.Encode(fileRoot, int.MaxValue), @"C:\"));
    }
}

internal static class MftTestExtensions
{
    public static T Also<T>(this T value, Action<T> act)
    {
        act(value);
        return value;
    }
}
