using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Microsoft.Win32.SafeHandles;

namespace Spruce.Windows;

/// <summary>
/// Deletes and moves by handle, so a path checked by the cleaner is the path changed. Every operation:
///  1. opens the exact path with FILE_FLAG_OPEN_REPARSE_POINT (a link as the last component is opened, never followed);
///  2. asks Windows for the opened object's final path (GetFinalPathNameByHandle) and refuses unless it equals the
///     requested path: a folder above it that was swapped for a junction (or an object-manager symlink through
///     \RPC Control) resolves somewhere else and is caught here;
///  3. refuses reparse points, directories (for files) and files with more than one hard link;
///  4. deletes or renames through that same handle (SetFileInformationByHandle), which acts on the opened object
///     whatever happens to the path afterwards.
/// This is what closes the check-then-delete race when the SYSTEM helper cleans folders ordinary users can write to.
/// </summary>
[SupportedOSPlatform("windows10.0.19041.0")]
internal static partial class SafeFileOps
{
    private const uint DELETE = 0x00010000;
    private const uint SYNCHRONIZE = 0x00100000;
    private const uint GENERIC_READ = 0x80000000;
    private const uint FILE_READ_ATTRIBUTES = 0x0080;
    private const uint FILE_WRITE_ATTRIBUTES = 0x0100;
    private const uint FILE_SHARE_ALL = 0x1 | 0x2 | 0x4;
    private const uint FILE_SHARE_NONE = 0;
    private const uint OPEN_EXISTING = 3;
    private const uint FILE_FLAG_OPEN_REPARSE_POINT = 0x00200000;
    private const uint FILE_FLAG_BACKUP_SEMANTICS = 0x02000000;
    private const uint FILE_ATTRIBUTE_READONLY = 0x1;
    private const uint FILE_ATTRIBUTE_REPARSE_POINT = 0x400;

    private const int FileBasicInfo = 0;
    private const int FileStandardInfo = 1;
    private const int FileRenameInfo = 3;
    private const int FileDispositionInfo = 4;
    private const int FileDispositionInfoEx = 21;

    private const uint FILE_DISPOSITION_FLAG_DELETE = 0x1;
    private const uint FILE_DISPOSITION_FLAG_POSIX_SEMANTICS = 0x2;
    private const uint FILE_DISPOSITION_FLAG_IGNORE_READONLY_ATTRIBUTE = 0x10;

    [StructLayout(LayoutKind.Sequential)]
    private struct FILE_BASIC_INFO
    {
        public long CreationTime;
        public long LastAccessTime;
        public long LastWriteTime;
        public long ChangeTime;
        public uint FileAttributes;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct FILE_STANDARD_INFO
    {
        public long AllocationSize;
        public long EndOfFile;
        public uint NumberOfLinks;
        public byte DeletePending;
        public byte Directory;
    }

    [LibraryImport("kernel32.dll", EntryPoint = "CreateFileW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    private static partial SafeFileHandle CreateFile(string fileName, uint desiredAccess, uint shareMode, nint securityAttributes,
        uint creationDisposition, uint flagsAndAttributes, nint templateFile);

    [LibraryImport("kernel32.dll", EntryPoint = "GetFinalPathNameByHandleW", SetLastError = true)]
    private static unsafe partial uint GetFinalPathNameByHandle(SafeFileHandle file, char* path, uint length, uint flags);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static unsafe partial bool GetFileInformationByHandleEx(SafeFileHandle file, int infoClass, void* info, uint size);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static unsafe partial bool SetFileInformationByHandle(SafeFileHandle file, int infoClass, void* info, uint size);

    /// <summary>Opens <paramref name="fullPath"/> for deletion and checks it is still exactly that object.
    /// Returns null (and closes the handle) when anything does not match.</summary>
    private static unsafe SafeFileHandle? OpenVerified(string fullPath, bool directory, bool alsoRead)
    {
        var access = DELETE | SYNCHRONIZE | FILE_READ_ATTRIBUTES | FILE_WRITE_ATTRIBUTES | (alsoRead ? GENERIC_READ : 0);
        var flags = FILE_FLAG_OPEN_REPARSE_POINT | (directory ? FILE_FLAG_BACKUP_SEMANTICS : 0);
        // A file is opened with no sharing at all: if any program still has it open (a running app's cache or temp file,
        // even one opened with FILE_SHARE_DELETE so it could be deleted or renamed under it), this fails with a sharing
        // violation and the file is left as "in use". While Spruce holds the handle nobody else can open it either.
        // A directory keeps full sharing (Explorer or a shell window looking at it doesn't make it in use).
        var h = CreateFile(@"\\?\" + fullPath, access, directory ? FILE_SHARE_ALL : FILE_SHARE_NONE, 0, OPEN_EXISTING, flags, 0);
        if (h.IsInvalid) { h.Dispose(); return null; }
        try
        {
            var final = FinalPath(h);
            if (final is null || !string.Equals(final, fullPath, StringComparison.OrdinalIgnoreCase)) { h.Dispose(); return null; }

            FILE_BASIC_INFO basic;
            FILE_STANDARD_INFO std;
            if (!GetFileInformationByHandleEx(h, FileBasicInfo, &basic, (uint)sizeof(FILE_BASIC_INFO))
                || !GetFileInformationByHandleEx(h, FileStandardInfo, &std, (uint)sizeof(FILE_STANDARD_INFO)))
            { h.Dispose(); return null; }

            var isDir = std.Directory != 0;
            if (isDir != directory) { h.Dispose(); return null; }
            // A file: never a link, never a name shared with another file. A directory may be a junction: deleting the
            // handle opened with OPEN_REPARSE_POINT removes the junction itself, never its target.
            if (!directory && ((basic.FileAttributes & FILE_ATTRIBUTE_REPARSE_POINT) != 0 || std.NumberOfLinks > 1)) { h.Dispose(); return null; }
            return h;
        }
        catch
        {
            h.Dispose();
            throw;
        }
    }

    private static unsafe string? FinalPath(SafeFileHandle h)
    {
        var buffer = new char[32768];
        uint n;
        fixed (char* p = buffer) n = GetFinalPathNameByHandle(h, p, (uint)buffer.Length, 0); // normalized, DOS volume name
        if (n == 0 || n >= buffer.Length) return null;
        var s = new string(buffer, 0, (int)n);
        if (s.StartsWith(@"\\?\UNC\", StringComparison.OrdinalIgnoreCase)) return null; // never through a share
        if (s.StartsWith(@"\\?\", StringComparison.Ordinal)) s = s[4..];
        return s.TrimEnd('\\');
    }

    private static unsafe bool DeleteByHandle(SafeFileHandle h)
    {
        var ex = FILE_DISPOSITION_FLAG_DELETE | FILE_DISPOSITION_FLAG_POSIX_SEMANTICS | FILE_DISPOSITION_FLAG_IGNORE_READONLY_ATTRIBUTE;
        if (SetFileInformationByHandle(h, FileDispositionInfoEx, &ex, sizeof(uint))) return true;
        // File systems without the Ex class (FAT, older builds): clear read-only through the handle, then classic delete.
        FILE_BASIC_INFO basic;
        if (GetFileInformationByHandleEx(h, FileBasicInfo, &basic, (uint)sizeof(FILE_BASIC_INFO)) && (basic.FileAttributes & FILE_ATTRIBUTE_READONLY) != 0)
        {
            var clear = new FILE_BASIC_INFO { FileAttributes = basic.FileAttributes & ~FILE_ATTRIBUTE_READONLY };
            if (clear.FileAttributes == 0) clear.FileAttributes = 0x80; // FILE_ATTRIBUTE_NORMAL
            SetFileInformationByHandle(h, FileBasicInfo, &clear, (uint)sizeof(FILE_BASIC_INFO));
        }
        byte del = 1;
        return SetFileInformationByHandle(h, FileDispositionInfo, &del, 1);
    }

    /// <summary>True when the file at <paramref name="fullPath"/> was deleted (or verified gone). False when it is in
    /// use, access is denied, or the path no longer leads to that same plain file.</summary>
    public static bool TryDeleteFile(string fullPath)
    {
        if (!File.Exists(fullPath)) return !Directory.Exists(fullPath) && !PathExistsAsLink(fullPath);
        using var h = OpenVerified(fullPath, directory: false, alsoRead: false);
        return h is not null && DeleteByHandle(h);
    }

    /// <summary>Removes an empty directory (or a junction itself) at exactly this path. False when not empty or not verified.</summary>
    public static bool TryDeleteEmptyDirectory(string fullPath)
    {
        if (!Directory.Exists(fullPath)) return !File.Exists(fullPath);
        using var h = OpenVerified(fullPath, directory: true, alsoRead: false);
        return h is not null && DeleteByHandle(h); // the file system refuses a non-empty directory
    }

    /// <summary>Moves a verified plain file to <paramref name="dest"/> (whose folder exists). Same volume: renamed through
    /// the handle. Other volume: copied from the handle, then the source deleted through the handle.</summary>
    public static bool TryMoveFile(string fullPath, string dest)
    {
        var sameVolume = string.Equals(Path.GetPathRoot(fullPath), Path.GetPathRoot(dest), StringComparison.OrdinalIgnoreCase);
        using var h = OpenVerified(fullPath, directory: false, alsoRead: !sameVolume);
        if (h is null) return false;
        if (sameVolume) return RenameByHandle(h, dest);

        try
        {
            // RandomAccess reads through the verified handle without taking ownership of it (a FileStream would close it).
            using var dst = new FileStream(dest, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            var buffer = new byte[1 << 20];
            long offset = 0;
            int read;
            while ((read = RandomAccess.Read(h, buffer, offset)) > 0)
            {
                dst.Write(buffer, 0, read);
                offset += read;
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            try { File.Delete(dest); } catch (Exception d) when (d is IOException or UnauthorizedAccessException) { }
            return false;
        }
        if (DeleteByHandle(h)) return true;
        try { File.Delete(dest); } catch (Exception d) when (d is IOException or UnauthorizedAccessException) { }
        return false;
    }

    private static unsafe bool RenameByHandle(SafeFileHandle h, string dest)
    {
        // FILE_RENAME_INFO: Flags/ReplaceIfExists (4) + pad (4) + RootDirectory (pointer) + FileNameLength (4) + FileName.
        var name = @"\\?\" + dest;
        var nameOffset = 8 + IntPtr.Size + 4;
        var size = nameOffset + (name.Length + 1) * sizeof(char);
        var buffer = (byte*)NativeMemory.AllocZeroed((nuint)size);
        try
        {
            *(uint*)buffer = 0; // never replace an existing file
            *(nint*)(buffer + 8) = 0;
            *(uint*)(buffer + 8 + IntPtr.Size) = (uint)(name.Length * sizeof(char));
            fixed (char* src = name) Buffer.MemoryCopy(src, buffer + nameOffset, (long)name.Length * sizeof(char), (long)name.Length * sizeof(char));
            return SetFileInformationByHandle(h, FileRenameInfo, buffer, (uint)size);
        }
        finally
        {
            NativeMemory.Free(buffer);
        }
    }

    private static bool PathExistsAsLink(string fullPath)
    {
        try { return (File.GetAttributes(fullPath) & FileAttributes.ReparsePoint) != 0; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }
}
