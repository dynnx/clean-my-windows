using System.Buffers.Binary;

namespace Spruce.Core.SpaceLens.Ntfs;

/// <summary>Why the MFT reader stopped. The caller falls back to the directory walk for every one of them.</summary>
public class MftException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>Something in the file table doesn't add up (a header out of range, a run list that runs off its attribute,
/// a parent loop). The reader stops rather than guess.</summary>
public sealed class MftFormatException(string message) : MftException(message);

/// <summary>The volume can't be read this way: not NTFS, not a local fixed disk, not readable by this account, or a
/// layout this reader doesn't follow.</summary>
public sealed class MftUnavailableException(string message, Exception? inner = null) : MftException(message, inner);

/// <summary>NTFS update sequence fixups ("multi-sector protection"). Every 512-byte stride of a file record ends in the
/// update sequence number; the real last two bytes of each stride are kept in the update sequence array near the start
/// of the record. Applying the fixups checks the strides and puts those bytes back.</summary>
public static class NtfsFixup
{
    /// <summary>NTFS's fixed stride (NTFS_BLOCK_SIZE), whatever the disk's sector size.</summary>
    public const int Stride = 512;

    public enum Result
    {
        /// <summary>Fixups applied; the record can be parsed.</summary>
        Ok,
        /// <summary>No "FILE" signature: a never-used (zeroed) record or one NTFS marked "BAAD". Treated as unused.</summary>
        NotARecord,
        /// <summary>A stride doesn't end in the sequence number: the record was being written while it was read.</summary>
        Torn,
    }

    public static Result Apply(Span<byte> record)
    {
        if (record.Length < Stride || record.Length % Stride != 0)
            throw new MftFormatException($"A file record of {record.Length} bytes is not a whole number of 512-byte strides.");
        if (record[0] != 'F' || record[1] != 'I' || record[2] != 'L' || record[3] != 'E') return Result.NotARecord;
        var usaOffset = BinaryPrimitives.ReadUInt16LittleEndian(record[4..]);
        var usaCount = BinaryPrimitives.ReadUInt16LittleEndian(record[6..]);
        var strides = record.Length / Stride;
        if (usaCount != strides + 1)
            throw new MftFormatException($"Update sequence array has {usaCount} entries for a {record.Length}-byte record.");
        if (usaOffset < 0x28 || (usaOffset & 1) != 0 || usaOffset + usaCount * 2 > Stride - 2)
            throw new MftFormatException($"Update sequence array offset {usaOffset} is out of range.");
        var usn = BinaryPrimitives.ReadUInt16LittleEndian(record[usaOffset..]);
        for (var i = 0; i < strides; i++)
        {
            var end = (i + 1) * Stride - 2;
            if (BinaryPrimitives.ReadUInt16LittleEndian(record[end..]) != usn) return Result.Torn;
        }
        for (var i = 0; i < strides; i++)
        {
            var end = (i + 1) * Stride - 2;
            var saved = usaOffset + 2 + i * 2;
            record[end] = record[saved];
            record[end + 1] = record[saved + 1];
        }
        return Result.Ok;
    }
}

/// <summary>One run of a non-resident attribute: <see cref="Length"/> clusters starting at <see cref="Lcn"/>
/// (-1 = sparse, nothing on the disk).</summary>
public readonly record struct DataRun(long Lcn, long Length)
{
    public bool IsSparse => Lcn < 0;
}

/// <summary>Decodes an NTFS mapping pairs array (run list). Each run starts with a header byte: the low nibble is the
/// size of the length field, the high nibble the size of the offset field (0 = sparse run). The offset is signed and
/// relative to the previous run's LCN. A 0 header ends the list.</summary>
public static class NtfsRunList
{
    public static List<DataRun> Decode(ReadOnlySpan<byte> runs)
    {
        var list = new List<DataRun>();
        long lcn = 0;
        var i = 0;
        while (i < runs.Length)
        {
            var header = runs[i++];
            if (header == 0) return list;
            var lengthBytes = header & 0x0F;
            var offsetBytes = header >> 4;
            if (lengthBytes is 0 or > 8 || offsetBytes > 8)
                throw new MftFormatException($"Run header 0x{header:X2} has impossible field sizes.");
            if (i + lengthBytes + offsetBytes > runs.Length)
                throw new MftFormatException("A run runs past the end of its attribute.");
            var length = ReadSigned(runs.Slice(i, lengthBytes));
            i += lengthBytes;
            if (length <= 0) throw new MftFormatException($"A run has length {length}.");
            if (offsetBytes == 0)
            {
                list.Add(new DataRun(-1, length));
                continue;
            }
            var delta = ReadSigned(runs.Slice(i, offsetBytes));
            i += offsetBytes;
            lcn += delta;
            if (lcn < 0) throw new MftFormatException($"A run starts at cluster {lcn}.");
            list.Add(new DataRun(lcn, length));
        }
        return list; // ran to the end of the attribute without a 0 header: the attribute's length ends it
    }

    /// <summary>Little-endian, sign-extended from the top byte.</summary>
    internal static long ReadSigned(ReadOnlySpan<byte> bytes)
    {
        long v = 0;
        for (var b = bytes.Length - 1; b >= 0; b--) v = (v << 8) | bytes[b];
        if (bytes.Length < 8 && (bytes[^1] & 0x80) != 0) v |= -1L << (bytes.Length * 8);
        return v;
    }
}

/// <summary>One $FILE_NAME of a record: the parent folder (record and sequence number), the namespace (0 POSIX,
/// 1 Win32, 2 DOS, 3 Win32 and DOS) and where the UTF-16 name sits in the record.</summary>
public readonly record struct NtfsName(long ParentRecord, ushort ParentSequence, byte Namespace, int Offset, int Chars)
{
    public const byte Posix = 0, Win32 = 1, Dos = 2, Win32AndDos = 3;
    public bool IsDosOnly => Namespace == Dos;
}

/// <summary>What <see cref="NtfsRecord.Parse"/> found in one fixed-up file record. Reused from record to record.</summary>
public sealed class NtfsRecordInfo
{
    public bool InUse { get; internal set; }
    public bool IsDirectory { get; internal set; }
    public ushort Sequence { get; internal set; }
    public ushort LinkCount { get; internal set; }
    /// <summary>The base record this one extends (0 for a base record).</summary>
    public long BaseRecord { get; internal set; }
    public bool HasAttributeList { get; internal set; }
    /// <summary>A $REPARSE_POINT attribute is here, or $STANDARD_INFORMATION says FILE_ATTRIBUTE_REPARSE_POINT.</summary>
    public bool IsReparsePoint { get; internal set; }
    /// <summary>$STANDARD_INFORMATION's file attributes (null when the record has none: extension records).</summary>
    public uint? FileAttributes { get; internal set; }
    public List<NtfsName> Names { get; } = [];

    /// <summary>The first piece (starting VCN 0) of the unnamed $DATA stream is in this record.</summary>
    public bool HasData { get; internal set; }
    public bool DataResident { get; internal set; }
    /// <summary>The stream's size in bytes.</summary>
    public long DataSize { get; internal set; }
    /// <summary>Space on the disk: clusters allocated (the total really in use for compressed or sparse streams); for data
    /// kept inside the record, its size rounded up to 8 bytes, as Windows reports it.</summary>
    public long DataAllocated { get; internal set; }
    /// <summary>Clusters of the WofCompressedData stream (where a WOF-compressed file's data really is), in bytes.</summary>
    public long WofAllocated { get; internal set; }
    public long DataStartVcn { get; internal set; }
    public long DataLastVcn { get; internal set; }
    /// <summary>Where the stream's run list sits in the record (non-resident only).</summary>
    public int DataRunsOffset { get; internal set; }
    public int DataRunsLength { get; internal set; }

    internal void Clear()
    {
        InUse = IsDirectory = HasAttributeList = IsReparsePoint = HasData = DataResident = false;
        Sequence = LinkCount = 0;
        BaseRecord = 0;
        FileAttributes = null;
        Names.Clear();
        DataSize = DataAllocated = DataStartVcn = DataLastVcn = WofAllocated = 0;
        DataRunsOffset = DataRunsLength = 0;
    }
}

/// <summary>Walks the attributes of one file record (after <see cref="NtfsFixup.Apply"/>). Every offset and length is
/// checked against the record; anything out of range throws <see cref="MftFormatException"/>.</summary>
public static class NtfsRecord
{
    public const uint AttrStandardInformation = 0x10, AttrAttributeList = 0x20, AttrFileName = 0x30, AttrData = 0x80,
        AttrReparsePoint = 0xC0, AttrEnd = 0xFFFFFFFF;

    public const ushort FlagInUse = 0x1, FlagDirectory = 0x2;
    private const uint FileAttributeReparsePoint = 0x400;
    private const ushort AttrFlagCompressed = 0x0001, AttrFlagSparse = 0x8000;

    /// <summary>The UTF-16 name of <paramref name="name"/> in <paramref name="record"/> (NTFS stores it little-endian).</summary>
    public static ReadOnlySpan<char> NameOf(ReadOnlySpan<byte> record, in NtfsName name) =>
        System.Runtime.InteropServices.MemoryMarshal.Cast<byte, char>(record.Slice(name.Offset, name.Chars * 2));

    private static bool IsWofStream(ReadOnlySpan<byte> utf16Name) =>
        System.Runtime.InteropServices.MemoryMarshal.Cast<byte, char>(utf16Name).SequenceEqual("WofCompressedData");

    /// <summary>48-bit record number of a file reference.</summary>
    public static long RecordOf(ulong reference) => (long)(reference & 0xFFFF_FFFF_FFFFUL);
    public static ushort SequenceOf(ulong reference) => (ushort)(reference >> 48);

    /// <summary>Parses <paramref name="record"/> (record number <paramref name="number"/>) into <paramref name="into"/>.</summary>
    public static void Parse(ReadOnlySpan<byte> record, long number, NtfsRecordInfo into)
    {
        into.Clear();
        var usaOffset = BinaryPrimitives.ReadUInt16LittleEndian(record[4..]);
        var usaCount = BinaryPrimitives.ReadUInt16LittleEndian(record[6..]);
        into.Sequence = BinaryPrimitives.ReadUInt16LittleEndian(record[16..]);
        into.LinkCount = BinaryPrimitives.ReadUInt16LittleEndian(record[18..]);
        var firstAttr = BinaryPrimitives.ReadUInt16LittleEndian(record[20..]);
        var flags = BinaryPrimitives.ReadUInt16LittleEndian(record[22..]);
        var bytesInUse = BinaryPrimitives.ReadUInt32LittleEndian(record[24..]);
        var bytesAllocated = BinaryPrimitives.ReadUInt32LittleEndian(record[28..]);
        var baseRef = BinaryPrimitives.ReadUInt64LittleEndian(record[32..]);
        into.InUse = (flags & FlagInUse) != 0;
        into.IsDirectory = (flags & FlagDirectory) != 0;
        into.BaseRecord = RecordOf(baseRef);
        if (!into.InUse) return; // free records keep old contents; nothing in them counts

        if (bytesAllocated != record.Length)
            throw new MftFormatException($"Record {number} says it is {bytesAllocated} bytes, the volume says {record.Length}.");
        if (bytesInUse > record.Length || bytesInUse < firstAttr + 4)
            throw new MftFormatException($"Record {number} uses {bytesInUse} bytes.");
        if (firstAttr < usaOffset + usaCount * 2 || (firstAttr & 7) != 0)
            throw new MftFormatException($"Record {number}'s first attribute is at {firstAttr}.");
        // NTFS 3.1 records carry their own number at 0x2C (the update sequence array starts at 0x30 or later).
        if (usaOffset >= 0x30 && BinaryPrimitives.ReadUInt32LittleEndian(record[0x2C..]) != (uint)number)
            throw new MftFormatException($"Record {number} says it is record {BinaryPrimitives.ReadUInt32LittleEndian(record[0x2C..])}.");

        var at = (int)firstAttr;
        var end = (int)bytesInUse;
        while (true)
        {
            if (at + 4 > end) throw new MftFormatException($"Record {number} has no end marker.");
            var type = BinaryPrimitives.ReadUInt32LittleEndian(record[at..]);
            if (type == AttrEnd) return;
            if (at + 16 > end) throw new MftFormatException($"Record {number} has a cut-off attribute.");
            var length = BinaryPrimitives.ReadUInt32LittleEndian(record[(at + 4)..]);
            if (length < 24 || (length & 7) != 0 || at + length > end)
                throw new MftFormatException($"Record {number} has an attribute of length {length} at {at}.");
            Attribute(record.Slice(at, (int)length), at, type, number, into);
            at += (int)length;
        }
    }

    private static void Attribute(ReadOnlySpan<byte> attr, int attrAt, uint type, long number, NtfsRecordInfo into)
    {
        var nonResident = attr[8] != 0;
        var nameChars = attr[9];
        var nameOffset = BinaryPrimitives.ReadUInt16LittleEndian(attr[10..]);
        var attrFlags = BinaryPrimitives.ReadUInt16LittleEndian(attr[12..]);
        if (nameChars > 0 && nameOffset + nameChars * 2 > attr.Length)
            throw new MftFormatException($"Record {number} has an attribute name outside its attribute.");

        ReadOnlySpan<byte> value = default;
        var valueAt = 0;
        if (!nonResident)
        {
            var valueLength = BinaryPrimitives.ReadUInt32LittleEndian(attr[16..]);
            var valueOffset = BinaryPrimitives.ReadUInt16LittleEndian(attr[20..]);
            if (valueOffset < 24 || valueOffset + (long)valueLength > attr.Length)
                throw new MftFormatException($"Record {number} has a resident value outside its attribute.");
            value = attr.Slice(valueOffset, (int)valueLength);
            valueAt = attrAt + valueOffset;
        }
        else if (attr.Length < 64)
            throw new MftFormatException($"Record {number} has a non-resident attribute of {attr.Length} bytes.");

        switch (type)
        {
            case AttrStandardInformation:
                if (nonResident || value.Length < 48) throw new MftFormatException($"Record {number} has a malformed $STANDARD_INFORMATION.");
                var fa = BinaryPrimitives.ReadUInt32LittleEndian(value[32..]);
                into.FileAttributes = fa;
                if ((fa & FileAttributeReparsePoint) != 0) into.IsReparsePoint = true;
                break;
            case AttrAttributeList:
                into.HasAttributeList = true; // its entries live in extension records, which are read on their own
                break;
            case AttrReparsePoint:
                into.IsReparsePoint = true;
                break;
            case AttrFileName:
                if (nonResident || value.Length < 66) throw new MftFormatException($"Record {number} has a malformed $FILE_NAME.");
                var chars = value[64];
                if (66 + chars * 2 > value.Length || chars == 0) throw new MftFormatException($"Record {number} has a $FILE_NAME name outside its value.");
                var parent = BinaryPrimitives.ReadUInt64LittleEndian(value);
                var ns = value[65];
                if (ns > NtfsName.Win32AndDos) throw new MftFormatException($"Record {number} has a name in namespace {ns}.");
                into.Names.Add(new NtfsName(RecordOf(parent), SequenceOf(parent), ns, valueAt + 66, chars));
                break;
            case AttrData:
                if (nameChars != 0)
                {
                    // Alternate streams are not counted, except the one holding a WOF-compressed file's real data
                    // (Windows' system-file compression, CompactOS): its unnamed stream is sparse and takes no clusters.
                    if (IsWofStream(attr.Slice(nameOffset, nameChars * 2)))
                    {
                        if (!nonResident) into.WofAllocated += (value.Length + 7) & ~7;
                        else if (BinaryPrimitives.ReadInt64LittleEndian(attr[16..]) == 0)
                            into.WofAllocated += Math.Max(0, BinaryPrimitives.ReadInt64LittleEndian(attr[((attrFlags & (AttrFlagCompressed | AttrFlagSparse)) != 0 && attr.Length >= 72 ? 64 : 40)..]));
                    }
                    break;
                }
                if (!nonResident)
                {
                    if (into.HasData) throw new MftFormatException($"Record {number} has two unnamed $DATA streams.");
                    into.HasData = true;
                    into.DataResident = true;
                    into.DataSize = value.Length;
                    into.DataAllocated = (value.Length + 7) & ~7; // what Windows reports for data kept in the record
                    break;
                }
                var startVcn = BinaryPrimitives.ReadInt64LittleEndian(attr[16..]);
                var lastVcn = BinaryPrimitives.ReadInt64LittleEndian(attr[24..]);
                if (startVcn < 0 || lastVcn < startVcn - 1)
                    throw new MftFormatException($"Record {number} has a $DATA piece from VCN {startVcn} to {lastVcn}.");
                if (startVcn != 0) break; // a later piece of a stream whose sizes sit in its first piece
                if (into.HasData) throw new MftFormatException($"Record {number} has two unnamed $DATA streams.");
                var runsOffset = BinaryPrimitives.ReadUInt16LittleEndian(attr[32..]);
                var allocated = BinaryPrimitives.ReadInt64LittleEndian(attr[40..]);
                var size = BinaryPrimitives.ReadInt64LittleEndian(attr[48..]);
                if (allocated < 0 || size < 0 || runsOffset < 64 || runsOffset > attr.Length)
                    throw new MftFormatException($"Record {number} has a malformed non-resident $DATA.");
                // Compressed and sparse streams also carry a "total allocated": the clusters really in use.
                if ((attrFlags & (AttrFlagCompressed | AttrFlagSparse)) != 0)
                {
                    if (attr.Length < 72 || runsOffset < 72) throw new MftFormatException($"Record {number} has a compressed $DATA without its total.");
                    allocated = BinaryPrimitives.ReadInt64LittleEndian(attr[64..]);
                    if (allocated < 0) throw new MftFormatException($"Record {number} has a negative compressed size.");
                }
                into.HasData = true;
                into.DataResident = false;
                into.DataSize = size;
                into.DataAllocated = allocated;
                into.DataStartVcn = startVcn;
                into.DataLastVcn = lastVcn;
                into.DataRunsOffset = attrAt + runsOffset;
                into.DataRunsLength = attr.Length - runsOffset;
                break;
        }
    }
}
