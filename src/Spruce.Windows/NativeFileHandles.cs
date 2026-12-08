using System.Buffers;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Microsoft.Win32.SafeHandles;

namespace Spruce.Windows;

/// <summary>
/// The handle-level file helpers SafeFileOps (cleanup, in Spruce.Windows) and the helper's HeldFileMover (putting held
/// files back) both use: opening by path, reading an opened object's basic and standard information, and asking Windows
/// for its final path. One copy, so both sides check "is this exactly the object at that path" the same way.
/// </summary>
[SupportedOSPlatform("windows10.0.19041.0")]
internal static unsafe partial class NativeFileHandles
{
    public const uint DELETE = 0x00010000;
    public const uint SYNCHRONIZE = 0x00100000;
    public const uint GENERIC_READ = 0x80000000;
    public const uint FILE_LIST_DIRECTORY = 0x0001;
    public const uint FILE_READ_ATTRIBUTES = 0x0080;
    public const uint FILE_WRITE_ATTRIBUTES = 0x0100;
    public const uint FILE_SHARE_READ = 0x1;
    public const uint FILE_SHARE_WRITE = 0x2;
    public const uint FILE_SHARE_DELETE = 0x4;
    public const uint FILE_SHARE_ALL = FILE_SHARE_READ | FILE_SHARE_WRITE | FILE_SHARE_DELETE;
    public const uint FILE_SHARE_NONE = 0;
    public const uint OPEN_EXISTING = 3;
    public const uint FILE_FLAG_OPEN_REPARSE_POINT = 0x00200000;
    public const uint FILE_FLAG_BACKUP_SEMANTICS = 0x02000000;
    public const uint FILE_ATTRIBUTE_READONLY = 0x1;
    public const uint FILE_ATTRIBUTE_REPARSE_POINT = 0x400;

    public const int FileBasicInfo = 0;
    public const int FileStandardInfo = 1;

    /// <summary>MAX_PATH * 2: room for almost every final path, on the stack. Longer paths grow on demand.</summary>
    internal const int InitialPathChars = 520;

    /// <summary>The longest path Windows can return (UNICODE_STRING limit), so a growing buffer is bounded.</summary>
    private const int MaxPathChars = 32768;

    [StructLayout(LayoutKind.Sequential)]
    public struct FILE_BASIC_INFO
    {
        public long CreationTime;
        public long LastAccessTime;
        public long LastWriteTime;
        public long ChangeTime;
        public uint FileAttributes;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct FILE_STANDARD_INFO
    {
        public long AllocationSize;
        public long EndOfFile;
        public uint NumberOfLinks;
        public byte DeletePending;
        public byte Directory;
    }

    [LibraryImport("kernel32.dll", EntryPoint = "CreateFileW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    public static partial SafeFileHandle CreateFile(string fileName, uint desiredAccess, uint shareMode, nint securityAttributes,
        uint creationDisposition, uint flagsAndAttributes, nint templateFile);

    [LibraryImport("kernel32.dll", EntryPoint = "GetFinalPathNameByHandleW", SetLastError = true)]
    private static partial uint GetFinalPathNameByHandle(SafeFileHandle file, char* path, uint length, uint flags);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool GetFileInformationByHandleEx(SafeFileHandle file, int infoClass, void* info, uint size);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool SetFileInformationByHandle(SafeFileHandle file, int infoClass, void* info, uint size);

    /// <summary>Basic (attributes) and standard (directory flag, link count) information of an opened object.</summary>
    public static bool TryGetInfo(SafeFileHandle h, out FILE_BASIC_INFO basic, out FILE_STANDARD_INFO std)
    {
        FILE_BASIC_INFO b = default;
        FILE_STANDARD_INFO s = default;
        var ok = GetFileInformationByHandleEx(h, FileBasicInfo, &b, (uint)sizeof(FILE_BASIC_INFO))
                 && GetFileInformationByHandleEx(h, FileStandardInfo, &s, (uint)sizeof(FILE_STANDARD_INFO));
        basic = ok ? b : default;
        std = ok ? s : default;
        return ok;
    }

    public static bool IsReparsePoint(in FILE_BASIC_INFO basic) => (basic.FileAttributes & FILE_ATTRIBUTE_REPARSE_POINT) != 0;

    /// <summary>The opened object's final path (normalized, DOS volume name) without the \\?\ prefix or a trailing
    /// backslash. Null when Windows can't say, or the object is reached through a network share (never trusted).</summary>
    public static string? FinalPath(SafeFileHandle h) => FinalPath(h, InitialPathChars);

    /// <summary><see cref="FinalPath(SafeFileHandle)"/> starting from a buffer of <paramref name="initialChars"/> (tests
    /// use a tiny one to exercise the growing path). The first try uses the stack; a longer path rents a buffer of the
    /// size Windows asks for, a few times at most (the path can change between calls).</summary>
    internal static string? FinalPath(SafeFileHandle h, int initialChars)
    {
        initialChars = Math.Clamp(initialChars, 1, InitialPathChars);
        Span<char> stack = stackalloc char[InitialPathChars];
        var buffer = stack[..initialChars];
        char[]? rented = null;
        try
        {
            for (var attempt = 0; attempt < 4; attempt++)
            {
                uint n;
                fixed (char* p = buffer) n = GetFinalPathNameByHandle(h, p, (uint)buffer.Length, 0);
                if (n == 0) return null;
                if (n < buffer.Length) return Clean(buffer[..(int)n]);
                // Too small: n is the size needed, terminating null included.
                if (n > MaxPathChars) return null;
                if (rented is not null) ArrayPool<char>.Shared.Return(rented);
                rented = ArrayPool<char>.Shared.Rent((int)n);
                buffer = rented;
            }
            return null;
        }
        finally
        {
            if (rented is not null) ArrayPool<char>.Shared.Return(rented);
        }
    }

    private static string? Clean(ReadOnlySpan<char> s)
    {
        if (s.StartsWith(@"\\?\UNC\", StringComparison.OrdinalIgnoreCase)) return null; // never through a share
        if (s.StartsWith(@"\\?\", StringComparison.Ordinal)) s = s[4..];
        return s.TrimEnd('\\').ToString();
    }

    /// <summary>The opened object's final path is exactly <paramref name="expected"/> (case-insensitive, trailing
    /// backslash ignored).</summary>
    public static bool SameObjectAs(SafeFileHandle h, string expected) =>
        FinalPath(h) is { } final && string.Equals(final, expected.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);
}
