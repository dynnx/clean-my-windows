using System.Runtime.Versioning;
using Spruce.Core.Abstractions;

namespace Spruce.Windows;

/// <summary>
/// The Recycle Bin of the account this process runs as, on all drives (SHQueryRecycleBinW / SHEmptyRecycleBinW).
/// Must run in the signed-in user's process: from the LocalSystem helper it would see SYSTEM's own bin.
/// </summary>
[SupportedOSPlatform("windows10.0.19041.0")]
public sealed class WinRecycleBin : IRecycleBin
{
    private const int S_OK = 0;

    public (long SizeBytes, long ItemCount) Query()
    {
        int hr;
        long size, items;
        if (IntPtr.Size == 8)
        {
            var info = new Native.SHQUERYRBINFO64 { cbSize = (uint)System.Runtime.InteropServices.Marshal.SizeOf<Native.SHQUERYRBINFO64>() };
            hr = Native.SHQueryRecycleBin64(null, ref info);
            (size, items) = (info.i64Size, info.i64NumItems);
        }
        else
        {
            var info = new Native.SHQUERYRBINFO32 { cbSize = (uint)System.Runtime.InteropServices.Marshal.SizeOf<Native.SHQUERYRBINFO32>() };
            hr = Native.SHQueryRecycleBin32(null, ref info);
            (size, items) = (info.i64Size, info.i64NumItems);
        }
        return hr == S_OK ? (Math.Max(0, size), Math.Max(0, items)) : (0, 0);
    }

    /// <summary>Every <c>$I*</c> index file in this account's <c>$Recycle.Bin\&lt;SID&gt;</c> folder on each ready fixed or
    /// removable drive, with the deletion time from inside the file (its write time when the file can't be read). Null
    /// when a drive's folder exists but can't be listed: the caller then can't vouch for the bin's contents.</summary>
    public IReadOnlyList<RecycleBinEntry>? ListEntries()
    {
        string? sid;
        try { sid = System.Security.Principal.WindowsIdentity.GetCurrent().User?.Value; }
        catch (System.Security.SecurityException) { return null; }
        if (sid is null) return null;

        var list = new List<RecycleBinEntry>();
        DriveInfo[] drives;
        try { drives = DriveInfo.GetDrives(); }
        catch (IOException) { return null; }
        catch (UnauthorizedAccessException) { return null; }
        var options = new EnumerationOptions { AttributesToSkip = 0, IgnoreInaccessible = false, RecurseSubdirectories = false, MatchType = MatchType.Win32 };
        foreach (var d in drives)
        {
            try
            {
                if (d.DriveType is not (DriveType.Fixed or DriveType.Removable) || !d.IsReady) continue;
                var dir = Path.Combine(d.RootDirectory.FullName, "$Recycle.Bin", sid);
                if (!Directory.Exists(dir)) continue;
                var root = d.RootDirectory.FullName;
                foreach (var file in Directory.EnumerateFiles(dir, "$I*", options))
                    list.Add(new RecycleBinEntry(Path.Combine(root, Path.GetFileName(file)), DeletionTime(file)));
            }
            catch (IOException) { return null; }
            catch (UnauthorizedAccessException) { return null; }
        }
        return list;
    }

    /// <summary>The deletion time inside a <c>$I</c> file (Windows Vista+ format, versions 1 and 2: 8-byte version, 8-byte
    /// size, 8-byte FILETIME), or its last write time when it can't be read.</summary>
    private static DateTimeOffset DeletionTime(string indexFile)
    {
        try
        {
            Span<byte> head = stackalloc byte[24];
            using var fs = new FileStream(indexFile, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            if (fs.ReadAtLeast(head, 24, throwOnEndOfStream: false) == 24 && ParseDeletionTime(head) is { } t) return t;
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        return new DateTimeOffset(File.GetLastWriteTimeUtc(indexFile), TimeSpan.Zero);
    }

    /// <summary>Reads the deletion FILETIME from the first 24 bytes of a <c>$I</c> file; null when the header isn't one.</summary>
    internal static DateTimeOffset? ParseDeletionTime(ReadOnlySpan<byte> head)
    {
        if (head.Length < 24) return null;
        var version = System.Buffers.Binary.BinaryPrimitives.ReadInt64LittleEndian(head);
        if (version is not (1 or 2)) return null;
        var fileTime = System.Buffers.Binary.BinaryPrimitives.ReadInt64LittleEndian(head[16..]);
        if (fileTime <= 0) return null;
        try { return DateTimeOffset.FromFileTime(fileTime).ToUniversalTime(); }
        catch (ArgumentOutOfRangeException) { return null; }
    }

    public bool Empty()
    {
        var hr = Native.SHEmptyRecycleBin(IntPtr.Zero, null,
            Native.SHERB_NOCONFIRMATION | Native.SHERB_NOPROGRESSUI | Native.SHERB_NOSOUND);
        if (hr == S_OK) return true;
        // An already empty bin returns an error HRESULT (E_UNEXPECTED); that still counts as done.
        return Query().ItemCount == 0;
    }
}
