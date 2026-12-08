using System.Buffers.Binary;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Microsoft.Win32.SafeHandles;
using Spruce.Core.SpaceLens;
using Spruce.Core.SpaceLens.Ntfs;
using static Spruce.Windows.NativeFileHandles;

namespace Spruce.Windows;

/// <summary>
/// Space Lens' fast source on a local NTFS volume, like WizTree: instead of listing every folder it reads the volume's
/// file table ($MFT) straight from the disk and builds the folder tree from it. Needs an administrator (the raw
/// volume is opened, read-only), so the app asks the helper for it (lensVolume). The volume handle is opened with
/// GENERIC_READ only and nothing but reads and FSCTL_GET_NTFS_VOLUME_DATA are sent on it: the reader never writes.
/// Gives the same files a directory walk of the root gives (<see cref="ISpaceLensSource"/>). Anything it doesn't
/// expect throws <see cref="MftException"/>, and the caller walks the folders instead.
/// </summary>
[SupportedOSPlatform("windows10.0.19041.0")]
public sealed class WinMftLensSource(IProgress<double>? progress = null) : ISpaceLensSource
{
    public IEnumerable<LensFile> Walk(string root, CancellationToken ct) => WinMftReader.Walk(root, progress, ct);
}

[SupportedOSPlatform("windows10.0.19041.0")]
internal static unsafe partial class WinMftReader
{
    private const uint FSCTL_GET_NTFS_VOLUME_DATA = 0x00090064;
    private const uint DRIVE_FIXED = 3;
    private const int FileIdInfo = 18;
    private const int ChunkBytes = 4 * 1024 * 1024;
    /// <summary>Records read mid-write (fixups don't match) are skipped; more than this many and the read is abandoned.</summary>
    internal const int MaxTornRecords = 32;

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool DeviceIoControl(SafeFileHandle device, uint code, void* inBuffer, uint inSize, void* outBuffer, uint outSize,
        out uint returned, nint overlapped);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool ReadFile(SafeFileHandle file, byte* buffer, uint toRead, out uint read, NativeOverlapped* overlapped);

    [LibraryImport("kernel32.dll", EntryPoint = "GetDriveTypeW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial uint GetDriveType(string root);

    [LibraryImport("kernel32.dll", EntryPoint = "GetVolumeInformationW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetVolumeInformation(string root, char* volumeName, uint volumeNameSize, out uint serial,
        out uint maxComponent, out uint flags, char* fileSystemName, uint fileSystemNameSize);

    internal readonly record struct VolumeData(ulong Serial, int BytesPerSector, int BytesPerCluster, int BytesPerRecord, long MftValidDataLength, long MftStartLcn);

    /// <summary>The root's drive ("C:\"), its record number and the path to report it under. Throws
    /// <see cref="MftUnavailableException"/> when it isn't a folder on a local NTFS drive letter.</summary>
    internal static (string Drive, long Record) Locate(string root)
    {
        using var h = CreateFile(@"\\?\" + root.TrimEnd('\\') + @"\", FILE_READ_ATTRIBUTES, FILE_SHARE_ALL, 0, OPEN_EXISTING, FILE_FLAG_BACKUP_SEMANTICS, 0);
        if (h.IsInvalid) throw new MftUnavailableException("The folder can't be opened.", new Win32Exception(Marshal.GetLastPInvokeError()));
        if (!TryGetInfo(h, out _, out var std) || std.Directory == 0) throw new MftUnavailableException("Not a folder.");
        var final = FinalPath(h) ?? throw new MftUnavailableException("Windows can't say where the folder is.");
        if (final.Length < 2 || !char.IsAsciiLetter(final[0]) || final[1] != ':')
            throw new MftUnavailableException("The folder isn't on a drive letter.");
        var drive = char.ToUpperInvariant(final[0]) + @":\";
        Span<byte> info = stackalloc byte[24]; // FILE_ID_INFO: ULONGLONG VolumeSerialNumber; FILE_ID_128 FileId
        fixed (byte* p = info)
            if (!GetFileInformationByHandleEx(h, FileIdInfo, p, (uint)info.Length))
                throw new MftUnavailableException("The folder's file id can't be read.", new Win32Exception(Marshal.GetLastPInvokeError()));
        var id = BinaryPrimitives.ReadUInt128LittleEndian(info[8..]);
        if (id >> 64 != 0) throw new MftUnavailableException("The file id isn't an NTFS file reference.");
        return (drive, NtfsRecord.RecordOf((ulong)id));
    }

    /// <summary>Opens the drive's volume for reading after checking it is a fixed NTFS disk.</summary>
    internal static SafeFileHandle OpenVolume(string drive, out VolumeData data)
    {
        if (GetDriveType(drive) != DRIVE_FIXED) throw new MftUnavailableException($"{drive} isn't a local fixed disk.");
        var fs = stackalloc char[64];
        if (!GetVolumeInformation(drive, null, 0, out _, out _, out _, fs, 64))
            throw new MftUnavailableException($"{drive}'s file system can't be read.", new Win32Exception(Marshal.GetLastPInvokeError()));
        var fsName = new string(fs);
        if (!string.Equals(fsName, "NTFS", StringComparison.OrdinalIgnoreCase))
            throw new MftUnavailableException($"{drive} is {fsName}, not NTFS.");

        var h = CreateFile(@"\\.\" + drive[..2], GENERIC_READ, FILE_SHARE_READ | FILE_SHARE_WRITE, 0, OPEN_EXISTING, 0, 0);
        if (h.IsInvalid) throw new MftUnavailableException($"{drive} can't be opened for reading.", new Win32Exception(Marshal.GetLastPInvokeError()));
        try
        {
            Span<byte> buf = stackalloc byte[128];
            uint got;
            bool ok;
            fixed (byte* p = buf) ok = DeviceIoControl(h, FSCTL_GET_NTFS_VOLUME_DATA, null, 0, p, (uint)buf.Length, out got, 0);
            if (!ok || got < 96)
                throw new MftUnavailableException($"{drive}'s NTFS volume data can't be read.", new Win32Exception(Marshal.GetLastPInvokeError()));
            data = ParseVolumeData(buf);
            return h;
        }
        catch
        {
            h.Dispose();
            throw;
        }
    }

    /// <summary>NTFS_VOLUME_DATA_BUFFER: VolumeSerialNumber 0, BytesPerSector 40, BytesPerCluster 44,
    /// BytesPerFileRecordSegment 48, MftValidDataLength 56, MftStartLcn 64.</summary>
    internal static VolumeData ParseVolumeData(ReadOnlySpan<byte> b)
    {
        var d = new VolumeData(
            BinaryPrimitives.ReadUInt64LittleEndian(b),
            (int)BinaryPrimitives.ReadUInt32LittleEndian(b[40..]),
            (int)BinaryPrimitives.ReadUInt32LittleEndian(b[44..]),
            (int)BinaryPrimitives.ReadUInt32LittleEndian(b[48..]),
            BinaryPrimitives.ReadInt64LittleEndian(b[56..]),
            BinaryPrimitives.ReadInt64LittleEndian(b[64..]));
        if (d.BytesPerSector is < 512 or > 65536 || !IsPow2(d.BytesPerSector)
            || d.BytesPerCluster < d.BytesPerSector || d.BytesPerCluster > 2 * 1024 * 1024 || !IsPow2(d.BytesPerCluster)
            || d.BytesPerRecord is < 1024 or > 65536 || !IsPow2(d.BytesPerRecord)
            || d.MftValidDataLength <= 0 || d.MftStartLcn <= 0)
            throw new MftFormatException("The NTFS volume data is out of range.");
        return d;
    }

    private static bool IsPow2(int v) => v > 0 && (v & (v - 1)) == 0;

    /// <summary>Reads exactly <paramref name="buffer"/>.Length bytes at <paramref name="offset"/> (sector aligned).</summary>
    private static void ReadAt(SafeFileHandle volume, long offset, Span<byte> buffer)
    {
        var done = 0;
        while (done < buffer.Length)
        {
            var ov = new NativeOverlapped { OffsetLow = (int)(offset + done), OffsetHigh = (int)((offset + done) >> 32) };
            uint read;
            bool ok;
            fixed (byte* p = buffer[done..]) ok = ReadFile(volume, p, (uint)(buffer.Length - done), out read, &ov);
            if (!ok) throw new MftUnavailableException("Reading the volume failed.", new Win32Exception(Marshal.GetLastPInvokeError()));
            if (read == 0) throw new MftFormatException("The volume ended inside the file table.");
            done += (int)read;
        }
    }

    /// <summary>Every file at or below <paramref name="root"/>, from the file table.</summary>
    public static IEnumerable<LensFile> Walk(string root, IProgress<double>? progress, CancellationToken ct)
    {
        var full = Path.GetFullPath(root);
        var (drive, rootRecord) = Locate(full);
        var index = ReadIndex(drive, progress, ct);
        return index.Files(rootRecord, full, ct);
    }

    /// <summary>Reads the whole file table of <paramref name="drive"/> into an <see cref="MftIndex"/>.</summary>
    internal static MftIndex ReadIndex(string drive, IProgress<double>? progress, CancellationToken ct)
    {
        using var volume = OpenVolume(drive, out var vd);
        var recordBytes = vd.BytesPerRecord;
        var sectorRound = Math.Max(recordBytes, vd.BytesPerSector);

        // Record 0 is $MFT itself: its unnamed $DATA run list says where the rest of the table is.
        var first = new byte[sectorRound];
        ReadAt(volume, vd.MftStartLcn * vd.BytesPerCluster, first);
        var rec0 = first.AsSpan(0, recordBytes);
        if (NtfsFixup.Apply(rec0) != NtfsFixup.Result.Ok) throw new MftFormatException("$MFT's own record can't be read.");
        var info = new NtfsRecordInfo();
        NtfsRecord.Parse(rec0, 0, info);
        if (!info.InUse || !info.HasData || info.DataResident) throw new MftFormatException("$MFT has no non-resident $DATA.");
        var runs = NtfsRunList.Decode(rec0.Slice(info.DataRunsOffset, info.DataRunsLength));
        long clusters = 0;
        foreach (var r in runs)
        {
            if (r.IsSparse) throw new MftFormatException("$MFT has a sparse run.");
            clusters += r.Length;
        }
        if (clusters != info.DataLastVcn - info.DataStartVcn + 1)
            throw new MftFormatException("$MFT's run list doesn't match its VCN range.");
        var tableBytes = Math.Min(vd.MftValidDataLength, info.DataSize);
        if (clusters * vd.BytesPerCluster < tableBytes)
            // The rest of the run list sits in an extension record ($MFT itself has an attribute list): very fragmented
            // tables only. Not followed; the directory walk is used.
            throw new MftUnavailableException("$MFT is spread over more pieces than its first record lists.");

        var recordCount = tableBytes / recordBytes;
        var index = new MftIndex(recordCount);
        var buffer = new byte[ChunkBytes + recordBytes];
        var carry = 0;
        long number = 0;
        var torn = 0;
        long tableRead = 0;
        foreach (var run in runs)
        {
            var runBytes = run.Length * vd.BytesPerCluster;
            long runDone = 0;
            while (runDone < runBytes && tableRead < tableBytes)
            {
                ct.ThrowIfCancellationRequested();
                var want = (int)Math.Min(ChunkBytes, runBytes - runDone);
                var remaining = tableBytes - tableRead;
                if (want > remaining) want = (int)((remaining + vd.BytesPerSector - 1) / vd.BytesPerSector * vd.BytesPerSector);
                ReadAt(volume, run.Lcn * vd.BytesPerCluster + runDone, buffer.AsSpan(carry, want));
                runDone += want;
                tableRead += want;
                var have = carry + want;
                var at = 0;
                while (have - at >= recordBytes && number < recordCount)
                {
                    var rec = buffer.AsSpan(at, recordBytes);
                    switch (NtfsFixup.Apply(rec))
                    {
                        case NtfsFixup.Result.Ok:
                            NtfsRecord.Parse(rec, number, info);
                            index.Add(number, rec, info);
                            break;
                        case NtfsFixup.Result.Torn:
                            if (++torn > MaxTornRecords) throw new MftFormatException($"More than {MaxTornRecords} records changed while they were read.");
                            break;
                    }
                    at += recordBytes;
                    number++;
                }
                carry = have - at;
                if (carry > 0) buffer.AsSpan(at, carry).CopyTo(buffer);
                progress?.Report(Math.Min(1, (double)number / recordCount));
            }
        }
        if (number < recordCount) throw new MftFormatException($"Read {number} of {recordCount} records.");
        return index;
    }
}
