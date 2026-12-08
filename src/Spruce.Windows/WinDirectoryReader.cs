using System.Buffers;
using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Microsoft.Win32.SafeHandles;
using Spruce.Core.IO;
using Spruce.Core.SpaceLens;
using static Spruce.Windows.NativeFileHandles;

namespace Spruce.Windows;

/// <summary>
/// Space Lens' Windows source and file identities. A folder is read with GetFileInformationByHandleEx
/// (FileIdExtdDirectoryInfo, or FileIdBothDirectoryInfo where that isn't supported), which gives every entry's size,
/// allocated size and file id in the listing itself, without opening each file. Folders that are reparse points
/// (junctions, symlinks, mount points) are never entered; folders that can't be read are skipped. The root's
/// top-level folders are walked in parallel (<see cref="OrderedParallel"/>), results in name order.
/// </summary>
[SupportedOSPlatform("windows10.0.19041.0")]
internal static class WinDirectoryReader
{
    private const int FileIdBothDirectoryInfo = 10;
    private const int FileIdInfo = 18;
    private const int FileIdExtdDirectoryInfo = 19;
    private const int ERROR_NO_MORE_FILES = 18;
    private const int ERROR_INVALID_PARAMETER = 87;
    private const int ERROR_NOT_SUPPORTED = 50;
    private const int ERROR_INVALID_LEVEL = 124;
    private const int ListBufferBytes = 64 * 1024;

    /// <summary>Top-level folders walked at once.</summary>
    internal static int Parallelism { get; set; } = Math.Clamp(Environment.ProcessorCount, 2, 4);

    internal readonly record struct Entry(string Name, uint Attributes, long Size, long Allocated, UInt128 FileId)
    {
        public bool IsDirectory => (Attributes & 0x10) != 0;
        public bool IsReparsePoint => (Attributes & FILE_ATTRIBUTE_REPARSE_POINT) != 0;
    }

    /// <summary>The entries of one folder ("." and ".." left out). <paramref name="followLink"/>: open the folder even
    /// when it is itself a link (only the root the user picked). False when it can't be opened or read.</summary>
    internal static unsafe bool TryList(string dir, List<Entry> into, bool followLink = false)
    {
        var flags = FILE_FLAG_BACKUP_SEMANTICS | (followLink ? 0 : FILE_FLAG_OPEN_REPARSE_POINT);
        using var h = CreateFile(@"\\?\" + dir, FILE_LIST_DIRECTORY | SYNCHRONIZE, FILE_SHARE_ALL, 0, OPEN_EXISTING, flags, 0);
        if (h.IsInvalid) return false;
        if (!followLink && (!TryGetInfo(h, out var basic, out var std) || IsReparsePoint(basic) || std.Directory == 0))
            return false; // swapped for a link since it was listed: not entered
        var buffer = ArrayPool<byte>.Shared.Rent(ListBufferBytes);
        try
        {
            var extended = true;
            var any = false;
            while (true)
            {
                bool ok;
                fixed (byte* p = buffer)
                    ok = GetFileInformationByHandleEx(h, extended ? FileIdExtdDirectoryInfo : FileIdBothDirectoryInfo, p, (uint)buffer.Length);
                if (!ok)
                {
                    var err = Marshal.GetLastPInvokeError();
                    if (err == ERROR_NO_MORE_FILES) return true;
                    if (extended && !any && err is ERROR_INVALID_PARAMETER or ERROR_NOT_SUPPORTED or ERROR_INVALID_LEVEL)
                    {
                        extended = false; // FAT, some network and older file systems
                        continue;
                    }
                    return any;
                }
                any = true;
                Parse(buffer, extended, into);
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    /// <summary>FILE_ID_EXTD_DIR_INFO: EndOfFile 40, AllocationSize 48, FileAttributes 56, FileNameLength 60, FileId 72
    /// (16 bytes), FileName 88. FILE_ID_BOTH_DIR_INFO: the same up to 60, FileId 96 (8 bytes), FileName 104.</summary>
    internal static void Parse(ReadOnlySpan<byte> buffer, bool extended, List<Entry> into)
    {
        var offset = 0;
        while (true)
        {
            var e = buffer[offset..];
            var next = BinaryPrimitives.ReadUInt32LittleEndian(e);
            var size = BinaryPrimitives.ReadInt64LittleEndian(e[40..]);
            var allocated = BinaryPrimitives.ReadInt64LittleEndian(e[48..]);
            var attributes = BinaryPrimitives.ReadUInt32LittleEndian(e[56..]);
            var nameBytes = (int)BinaryPrimitives.ReadUInt32LittleEndian(e[60..]);
            UInt128 id;
            int nameAt;
            if (extended)
            {
                id = BinaryPrimitives.ReadUInt128LittleEndian(e[72..]);
                nameAt = 88;
            }
            else
            {
                id = BinaryPrimitives.ReadUInt64LittleEndian(e[96..]);
                nameAt = 104;
            }
            var name = new string(MemoryMarshal.Cast<byte, char>(e.Slice(nameAt, nameBytes)));
            if (name is not "." and not "..") into.Add(new Entry(name, attributes, size, allocated, id));
            if (next == 0) return;
            offset += (int)next;
        }
    }

    /// <summary>Every file at or below <paramref name="root"/> (see the class summary).</summary>
    public static IEnumerable<LensFile> Walk(string root, CancellationToken ct)
    {
        var top = new List<Entry>();
        if (!TryList(root, top, followLink: true)) yield break;
        var folders = new List<string>();
        foreach (var e in top)
        {
            if (!e.IsDirectory) yield return File(root, e);
            else if (!e.IsReparsePoint) folders.Add(Join(root, e.Name));
        }
        folders.Sort(StringComparer.OrdinalIgnoreCase);
        foreach (var batch in OrderedParallel.Map(folders, WalkTree, Parallelism, ct))
            foreach (var f in batch) yield return f;
    }

    /// <summary>One folder and everything below it, depth first.</summary>
    internal static List<LensFile> WalkTree(string folder, CancellationToken ct)
    {
        var files = new List<LensFile>();
        var stack = new Stack<string>();
        stack.Push(folder);
        var entries = new List<Entry>();
        while (stack.Count > 0)
        {
            ct.ThrowIfCancellationRequested();
            var dir = stack.Pop();
            entries.Clear();
            if (!TryList(dir, entries)) continue;
            for (var i = entries.Count - 1; i >= 0; i--) // pushed in reverse, so folders are walked in listing order
            {
                var e = entries[i];
                if (e.IsDirectory) { if (!e.IsReparsePoint) stack.Push(Join(dir, e.Name)); }
            }
            foreach (var e in entries)
                if (!e.IsDirectory) files.Add(File(dir, e));
        }
        return files;
    }

    private static string Join(string dir, string name) => dir.EndsWith('\\') ? dir + name : dir + "\\" + name;

    private static LensFile File(string dir, in Entry e) => new(Join(dir, e.Name), e.Size, e.Allocated, e.FileId);

    /// <summary>The volume serial number and 128-bit file id (FileIdInfo) of the file at <paramref name="path"/>, opened
    /// for attributes only (a link is opened as itself; a cloud file is not downloaded).</summary>
    public static unsafe FileIdentity? IdentityOf(string path)
    {
        using var h = CreateFile(@"\\?\" + path, FILE_READ_ATTRIBUTES, FILE_SHARE_ALL, 0, OPEN_EXISTING,
            FILE_FLAG_BACKUP_SEMANTICS | FILE_FLAG_OPEN_REPARSE_POINT, 0);
        if (h.IsInvalid) return null;
        Span<byte> info = stackalloc byte[24]; // FILE_ID_INFO: ULONGLONG VolumeSerialNumber; FILE_ID_128 FileId
        fixed (byte* p = info)
            if (!GetFileInformationByHandleEx(h, FileIdInfo, p, (uint)info.Length)) return null;
        var volume = BinaryPrimitives.ReadUInt64LittleEndian(info);
        var id = BinaryPrimitives.ReadUInt128LittleEndian(info[8..]);
        return id == UInt128.Zero ? null : new FileIdentity(volume, id);
    }
}
