namespace Spruce.Core.SpaceLens.Ntfs;

/// <summary>
/// The file table as Space Lens needs it, built record by record (<see cref="Add"/>) and then turned into the same
/// <see cref="LensFile"/>s a directory walk of one folder gives (<see cref="Files"/>).
/// Extension records (those whose $ATTRIBUTE_LIST lives in another record) are folded into their base record: their
/// names and their first $DATA piece count for it, so files with attribute lists come out whole without the list
/// itself being read. Records below 24 are NTFS's own metafiles ($MFT, $Bitmap, $Extend...) and never listed, nor
/// is anything inside them. Names in the DOS namespace alone (8.3 short names) are left out; a file with several hard
/// links is listed once per link, with one file id, so the tree builder counts it once. Space on disk is the unnamed
/// stream's clusters plus, for a WOF-compressed system file, those of its WofCompressedData stream.
/// </summary>
public sealed class MftIndex
{
    /// <summary>Records 0-23: $MFT, $MFTMirr, $LogFile, $Volume, $AttrDef, the root (5), $Bitmap, $Boot, $BadClus,
    /// $Secure, $UpCase, $Extend and reserved records.</summary>
    public const long FirstUserRecord = 24;
    public const long RootRecord = 5;

    private const byte InUse = 1, Directory = 2, Reparse = 4, HasData = 8, IsBase = 16;
    private const int CharChunk = 1 << 20;

    private readonly long _count;
    private readonly byte[] _flags;
    private readonly ushort[] _sequence;
    private readonly long[] _size;
    private readonly long[] _allocated;
    private readonly int[] _firstName;
    private NameEntry[] _names = new NameEntry[1024];
    private int _nameCount;
    private readonly List<char[]> _chars = [];
    private int _charUsed = CharChunk;

    private struct NameEntry
    {
        public long Parent;
        public int Next;
        public int CharAt;     // chunk * CharChunk + offset
        public ushort Chars;
        public ushort ParentSequence;
    }

    public MftIndex(long recordCount)
    {
        if (recordCount <= RootRecord || recordCount > int.MaxValue)
            throw new MftFormatException($"A file table of {recordCount} records is out of range.");
        _count = recordCount;
        _flags = new byte[recordCount];
        _sequence = new ushort[recordCount];
        _size = new long[recordCount];
        _allocated = new long[recordCount];
        _firstName = new int[recordCount];
        Array.Fill(_firstName, -1);
    }

    public long RecordCount => _count;

    /// <summary>Adds one parsed record (<paramref name="info"/> from <paramref name="record"/>, the fixed-up bytes).</summary>
    public void Add(long number, ReadOnlySpan<byte> record, NtfsRecordInfo info)
    {
        if (number < 0 || number >= _count) throw new MftFormatException($"Record {number} is outside the file table.");
        if (!info.InUse) return;
        var target = info.BaseRecord != 0 ? info.BaseRecord : number;
        if (target >= _count) throw new MftFormatException($"Record {number} extends record {target}, outside the file table.");
        if (info.BaseRecord == 0)
        {
            _flags[target] |= (byte)(InUse | IsBase | (info.IsDirectory ? Directory : 0));
            _sequence[target] = info.Sequence;
        }
        if (info.IsReparsePoint) _flags[target] |= Reparse;
        if (info.HasData)
        {
            if ((_flags[target] & HasData) != 0) throw new MftFormatException($"Record {target} has its unnamed $DATA twice.");
            _flags[target] |= HasData;
            _size[target] = info.DataSize;
            _allocated[target] += info.DataAllocated;
        }
        _allocated[target] += info.WofAllocated;
        foreach (var n in info.Names)
        {
            if (n.IsDosOnly) continue;
            AddName(target, n.ParentRecord, n.ParentSequence, NtfsRecord.NameOf(record, n));
        }
    }

    private void AddName(long record, long parent, ushort parentSequence, ReadOnlySpan<char> name)
    {
        // The same link can show up twice (a Win32 name and a POSIX name that are equal): keep one.
        for (var i = _firstName[record]; i >= 0; i = _names[i].Next)
            if (_names[i].Parent == parent && NameSpan(i).SequenceEqual(name)) return;
        if (_charUsed + name.Length > CharChunk)
        {
            _chars.Add(new char[CharChunk]);
            _charUsed = 0;
        }
        var chunk = _chars.Count - 1;
        name.CopyTo(_chars[chunk].AsSpan(_charUsed));
        if (_nameCount == _names.Length) Array.Resize(ref _names, _names.Length * 2);
        _names[_nameCount] = new NameEntry
        {
            Parent = parent,
            ParentSequence = parentSequence,
            CharAt = chunk * CharChunk + _charUsed,
            Chars = (ushort)name.Length,
            Next = _firstName[record],
        };
        _firstName[record] = _nameCount++;
        _charUsed += name.Length;
    }

    private ReadOnlySpan<char> NameSpan(int i) =>
        _chars[_names[i].CharAt / CharChunk].AsSpan(_names[i].CharAt % CharChunk, _names[i].Chars);

    /// <summary>The NTFS file id of a record (sequence number in the top 16 bits), as Windows reports it.</summary>
    public UInt128 FileIdOf(long record) => ((ulong)_sequence[record] << 48) | (ulong)record;

    /// <summary>Every file at or below the folder <paramref name="rootRecord"/>, with paths starting at
    /// <paramref name="rootPath"/>; the rules of <see cref="ISpaceLensSource"/>: no folder that is a reparse point is
    /// entered below the root, one entry per hard link. Files come in record order.</summary>
    public IEnumerable<LensFile> Files(long rootRecord, string rootPath, CancellationToken ct = default)
    {
        if (rootRecord < 0 || rootRecord >= _count || (_flags[rootRecord] & (InUse | Directory | IsBase)) != (InUse | Directory | IsBase))
            throw new MftFormatException($"The folder's record {rootRecord} is not an in-use folder.");
        var state = new sbyte[_count]; // 0 unknown, 1 entered, -1 not
        var paths = new Dictionary<long, string> { [rootRecord] = rootPath };
        state[rootRecord] = 1;
        var chain = new List<long>();
        for (long r = FirstUserRecord; r < _count; r++)
        {
            if ((r & 0xFFFF) == 0) ct.ThrowIfCancellationRequested();
            var f = _flags[r];
            if ((f & (InUse | IsBase)) != (InUse | IsBase) || (f & Directory) != 0) continue;
            for (var i = _firstName[r]; i >= 0; i = _names[i].Next)
            {
                var n = _names[i];
                if (!IsCurrent(n.Parent, n.ParentSequence) || !Entered(n.Parent, state, chain)) continue;
                yield return new LensFile(Join(PathOf(n.Parent, paths, chain), NameSpan(i)), _size[r], _allocated[r], FileIdOf(r));
            }
        }
    }

    /// <summary>The name's parent reference still points at the same folder (a stale name points at a reused record).</summary>
    private bool IsCurrent(long parent, ushort sequence) =>
        parent >= 0 && parent < _count && (_flags[parent] & (InUse | IsBase)) == (InUse | IsBase) && _sequence[parent] == sequence;

    /// <summary>The folder's parent: its first name's parent (folders have one link). -1 when it has no usable name.</summary>
    private long ParentOf(long dir)
    {
        var i = _firstName[dir];
        if (i < 0) return -1;
        var n = _names[i];
        return IsCurrent(n.Parent, n.ParentSequence) ? n.Parent : -1;
    }

    /// <summary>Is <paramref name="dir"/> the root or a folder below it that the walk enters?</summary>
    private bool Entered(long dir, sbyte[] state, List<long> chain)
    {
        chain.Clear();
        var x = dir;
        sbyte result;
        while (true)
        {
            if (state[x] != 0) { result = state[x]; break; }
            var f = _flags[x];
            if (x < FirstUserRecord || (f & Directory) == 0 || (f & Reparse) != 0) { state[x] = -1; result = -1; break; }
            chain.Add(x);
            if (chain.Count > 4096) throw new MftFormatException($"Folder record {dir} sits in a parent loop.");
            var p = ParentOf(x);
            if (p < 0) { result = -1; break; }
            x = p;
        }
        foreach (var c in chain) state[c] = result;
        return result > 0;
    }

    /// <summary>Full path of an entered folder, built down from the nearest folder whose path is known.</summary>
    private string PathOf(long dir, Dictionary<long, string> paths, List<long> chain)
    {
        if (paths.TryGetValue(dir, out var known)) return known;
        chain.Clear();
        var x = dir;
        while (!paths.TryGetValue(x, out known))
        {
            chain.Add(x);
            x = ParentOf(x);
            if (x < 0 || chain.Count > 4096) throw new MftFormatException($"Folder record {dir} lost its way to the root.");
        }
        for (var c = chain.Count - 1; c >= 0; c--)
        {
            known = Join(known, NameSpan(_firstName[chain[c]]));
            paths[chain[c]] = known;
        }
        return known;
    }

    private static string Join(string dir, ReadOnlySpan<char> name) =>
        dir.EndsWith('\\') ? string.Concat(dir, name) : string.Concat(dir, "\\", name);
}
