using System.Buffers.Binary;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace Spruce.Windows.IntegrationTests;

/// <summary>Raw Win32 calls the tests need to build hostile file system shapes: junctions (mount points, no privilege
/// needed), a junction set on an existing (possibly pinned) folder, hard links, long path names, and enabling a
/// privilege in this process's token.</summary>
internal static partial class NativeTestOps
{
    private const uint GENERIC_WRITE = 0x40000000;
    private const uint FILE_SHARE_ALL = 0x1 | 0x2 | 0x4;
    private const uint OPEN_EXISTING = 3;
    private const uint FILE_FLAG_OPEN_REPARSE_POINT = 0x00200000;
    private const uint FILE_FLAG_BACKUP_SEMANTICS = 0x02000000;
    private const uint FSCTL_SET_REPARSE_POINT = 0x000900A4;
    private const uint FSCTL_DELETE_REPARSE_POINT = 0x000900AC;
    private const uint IO_REPARSE_TAG_MOUNT_POINT = 0xA0000003;

    [LibraryImport("kernel32.dll", EntryPoint = "CreateFileW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    private static partial SafeFileHandle CreateFile(string fileName, uint desiredAccess, uint shareMode, nint securityAttributes,
        uint creationDisposition, uint flagsAndAttributes, nint templateFile);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static unsafe partial bool DeviceIoControl(SafeFileHandle device, uint code, void* inBuffer, uint inSize, void* outBuffer,
        uint outSize, out uint returned, nint overlapped);

    [LibraryImport("kernel32.dll", EntryPoint = "CreateHardLinkW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CreateHardLinkNative(string newName, string existing, nint securityAttributes);

    [LibraryImport("kernel32.dll", EntryPoint = "GetLongPathNameW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    private static unsafe partial uint GetLongPathName(string shortPath, char* buffer, uint length);

    /// <summary>The long form of an existing path. The runner's %TEMP% is "C:\Users\RUNNER~1\...", and every by-handle
    /// check compares against GetFinalPathNameByHandle, which always returns long names.</summary>
    public static unsafe string LongPath(string path)
    {
        var buffer = new char[32768];
        uint n;
        fixed (char* p = buffer) n = GetLongPathName(path, p, (uint)buffer.Length);
        if (n == 0 || n >= buffer.Length) throw new Win32Exception(Marshal.GetLastPInvokeError(), $"GetLongPathName({path})");
        return new string(buffer, 0, (int)n);
    }

    public static void CreateHardLink(string newName, string existing)
    {
        if (!CreateHardLinkNative(newName, existing, 0)) throw new Win32Exception(Marshal.GetLastPInvokeError(), $"CreateHardLink({newName})");
    }

    /// <summary>Creates <paramref name="link"/> (an empty folder) as a junction to <paramref name="target"/>.</summary>
    public static void CreateJunction(string link, string target)
    {
        Directory.CreateDirectory(link);
        SetJunction(link, target);
    }

    /// <summary>Turns an existing EMPTY folder into a junction to <paramref name="target"/>. Opens it with read/write/delete
    /// sharing, so this works on a folder another handle holds open without FILE_SHARE_DELETE (what an attacker with
    /// "create files" on the folder can do to a folder Spruce pinned). Returns false with the Win32 error when refused.</summary>
    public static unsafe bool TrySetJunction(string folder, string target, out int error)
    {
        error = 0;
        using var h = CreateFile(@"\\?\" + folder, GENERIC_WRITE, FILE_SHARE_ALL, 0, OPEN_EXISTING,
            FILE_FLAG_BACKUP_SEMANTICS | FILE_FLAG_OPEN_REPARSE_POINT, 0);
        if (h.IsInvalid) { error = Marshal.GetLastPInvokeError(); return false; }

        var substitute = @"\??\" + target.TrimEnd('\\');
        var print = target.TrimEnd('\\');
        var substituteBytes = substitute.Length * 2;
        var printBytes = print.Length * 2;
        var pathBufferBytes = substituteBytes + 2 + printBytes + 2;
        var dataLength = 8 + pathBufferBytes;
        var buffer = new byte[8 + dataLength];
        var span = buffer.AsSpan();
        BinaryPrimitives.WriteUInt32LittleEndian(span, IO_REPARSE_TAG_MOUNT_POINT);
        BinaryPrimitives.WriteUInt16LittleEndian(span[4..], (ushort)dataLength);
        BinaryPrimitives.WriteUInt16LittleEndian(span[8..], 0);                                // SubstituteNameOffset
        BinaryPrimitives.WriteUInt16LittleEndian(span[10..], (ushort)substituteBytes);         // SubstituteNameLength
        BinaryPrimitives.WriteUInt16LittleEndian(span[12..], (ushort)(substituteBytes + 2));   // PrintNameOffset
        BinaryPrimitives.WriteUInt16LittleEndian(span[14..], (ushort)printBytes);              // PrintNameLength
        Encoding.Unicode.GetBytes(substitute, span[16..]);
        Encoding.Unicode.GetBytes(print, span[(16 + substituteBytes + 2)..]);

        fixed (byte* p = buffer)
        {
            if (!DeviceIoControl(h, FSCTL_SET_REPARSE_POINT, p, (uint)buffer.Length, null, 0, out _, 0))
            {
                error = Marshal.GetLastPInvokeError();
                return false;
            }
        }
        return true;
    }

    public static void SetJunction(string folder, string target)
    {
        if (!TrySetJunction(folder, target, out var error)) throw new Win32Exception(error, $"FSCTL_SET_REPARSE_POINT({folder})");
    }

    /// <summary>Removes a mount-point reparse point from a folder, leaving a plain folder (with whatever it holds).</summary>
    public static unsafe bool TryRemoveJunction(string folder)
    {
        using var h = CreateFile(@"\\?\" + folder, GENERIC_WRITE, FILE_SHARE_ALL, 0, OPEN_EXISTING,
            FILE_FLAG_BACKUP_SEMANTICS | FILE_FLAG_OPEN_REPARSE_POINT, 0);
        if (h.IsInvalid) return false;
        var header = new byte[8];
        BinaryPrimitives.WriteUInt32LittleEndian(header, IO_REPARSE_TAG_MOUNT_POINT);
        fixed (byte* p = header) return DeviceIoControl(h, FSCTL_DELETE_REPARSE_POINT, p, (uint)header.Length, null, 0, out _, 0);
    }

    public static bool IsReparsePoint(string path)
    {
        try { return (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }

    // ---- privileges ----

    [StructLayout(LayoutKind.Sequential)]
    private struct LUID { public uint Low; public int High; }

    [StructLayout(LayoutKind.Sequential)]
    private struct TOKEN_PRIVILEGES { public uint Count; public LUID Luid; public uint Attributes; }

    [LibraryImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool OpenProcessToken(nint process, uint access, out nint token);

    [LibraryImport("advapi32.dll", EntryPoint = "LookupPrivilegeValueW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool LookupPrivilegeValue(string? system, string name, out LUID luid);

    [LibraryImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static unsafe partial bool AdjustTokenPrivileges(nint token, [MarshalAs(UnmanagedType.Bool)] bool disableAll, TOKEN_PRIVILEGES* newState,
        uint length, nint previous, nint returnLength);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CloseHandle(nint handle);

    /// <summary>Enables a privilege the token already holds (an elevated administrator holds SeRestorePrivilege, disabled).
    /// False when the token doesn't hold it.</summary>
    public static unsafe bool EnablePrivilege(string name)
    {
        const uint TOKEN_ADJUST_PRIVILEGES = 0x20, TOKEN_QUERY = 0x8, SE_PRIVILEGE_ENABLED = 0x2;
        const int ERROR_NOT_ALL_ASSIGNED = 1300;
        if (!OpenProcessToken(-1, TOKEN_ADJUST_PRIVILEGES | TOKEN_QUERY, out var token)) return false;
        try
        {
            if (!LookupPrivilegeValue(null, name, out var luid)) return false;
            var tp = new TOKEN_PRIVILEGES { Count = 1, Luid = luid, Attributes = SE_PRIVILEGE_ENABLED };
            if (!AdjustTokenPrivileges(token, false, &tp, (uint)sizeof(TOKEN_PRIVILEGES), 0, 0)) return false;
            return Marshal.GetLastPInvokeError() != ERROR_NOT_ALL_ASSIGNED;
        }
        finally
        {
            CloseHandle(token);
        }
    }
}
