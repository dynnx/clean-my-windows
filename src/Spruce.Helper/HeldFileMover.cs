using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace Spruce.Helper;

internal enum PutBackStatus { Restored, Occupied, Failed }

internal readonly record struct PutBack(PutBackStatus Status, string? Reason = null)
{
    public static readonly PutBack Done = new(PutBackStatus.Restored);
    public static PutBack Occupied() => new(PutBackStatus.Occupied, "Something is at the original place again, so the held copy stays held.");
    public static PutBack Fail(string reason) => new(PutBackStatus.Failed, reason);
}

/// <summary>
/// Moves one held file back to its original path, as SYSTEM, without ever following a link or replacing anything.
/// The original folder may sit in a place ordinary users can write to (Windows\Temp), so between "checked" and "moved"
/// a user could swap a folder on the way for a junction, or turn an empty folder Spruce just pinned into a mount point
/// (that needs only "create files" on it, which share modes don't stop). No step after the drive root therefore names
/// a full path again; everything goes through handles:
///  1. The drive root is opened by path. Every folder below it is opened (or created, when missing) with NtCreateFile
///     relative to the pinned handle of its parent, by its single name, with FILE_OPEN_REPARSE_POINT: a link at that
///     name is opened as itself and refused, and a relative open never re-reads the parent's path. Each folder must be a
///     plain directory (no reparse point) whose final path (GetFinalPathNameByHandle) is exactly the expected one, and
///     its handle stays open without FILE_SHARE_DELETE until the move is done, so it can't be renamed or deleted.
///  2. The held file is opened by handle (not a link, one hard link, final path is the held path) and renamed through
///     that handle with NtSetInformationFile(FileRenameInformation): RootDirectory is the pinned original folder, the
///     name is the leaf name only, and ReplaceIfExists is off. A mount point set on that folder after it was pinned is
///     not crossed (the rename target is resolved inside the handle's own directory), and if anything appeared at the
///     original name the rename fails and the file stays held.
///  3. Second safeguard: after the rename, the moved file's final path must be exactly the original path; if it isn't,
///     the file is renamed back into the hold (relative to the hold folder's handle) and the item fails.
/// A file held on another drive than the one it came from is not put back: a copy would be a new file owned by SYSTEM
/// with its destination's permissions instead of its own. The helper's hold (%ProgramData%) and its rules
/// (%SystemRoot%) are on the system drive, so this does not come up on a normal PC.
/// </summary>
internal static partial class HeldFileMover
{
    private const uint DELETE = 0x00010000;
    private const uint SYNCHRONIZE = 0x00100000;
    private const uint FILE_LIST_DIRECTORY = 0x0001;
    private const uint FILE_READ_ATTRIBUTES = 0x0080;
    private const uint FILE_SHARE_READ = 0x1;
    private const uint FILE_SHARE_WRITE = 0x2;
    private const uint OPEN_EXISTING = 3;
    private const uint FILE_ATTRIBUTE_REPARSE_POINT = 0x400;
    private const uint FILE_FLAG_OPEN_REPARSE_POINT = 0x00200000;
    private const uint FILE_FLAG_BACKUP_SEMANTICS = 0x02000000;

    // NtCreateFile
    private const uint FILE_OPEN = 1;
    private const uint FILE_CREATE = 2;
    private const uint FILE_DIRECTORY_FILE = 0x00000001;
    private const uint FILE_SYNCHRONOUS_IO_NONALERT = 0x00000020;
    private const uint FILE_OPEN_REPARSE_POINT = 0x00200000;
    private const uint OBJ_CASE_INSENSITIVE = 0x40;
    private const int FileRenameInformation = 10;

    private const int STATUS_OBJECT_NAME_INVALID = unchecked((int)0xC0000033);
    private const int STATUS_OBJECT_NAME_NOT_FOUND = unchecked((int)0xC0000034);
    private const int STATUS_OBJECT_NAME_COLLISION = unchecked((int)0xC0000035);

    private const int ERROR_FILE_NOT_FOUND = 2;
    private const int ERROR_PATH_NOT_FOUND = 3;

    private const int FileBasicInfo = 0;
    private const int FileStandardInfo = 1;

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

    [StructLayout(LayoutKind.Sequential)]
    private struct UNICODE_STRING
    {
        public ushort Length;
        public ushort MaximumLength;
        public nint Buffer;
    }

    [StructLayout(LayoutKind.Sequential)]
    private unsafe struct OBJECT_ATTRIBUTES
    {
        public uint Length;
        public nint RootDirectory;
        public UNICODE_STRING* ObjectName;
        public uint Attributes;
        public nint SecurityDescriptor;
        public nint SecurityQualityOfService;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct IO_STATUS_BLOCK
    {
        public nint Status;
        public nint Information;
    }

    /// <summary>FILE_RENAME_INFORMATION without its trailing FileName (which starts right after FileNameLength).</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct FILE_RENAME_INFORMATION
    {
        public uint ReplaceIfExists; // BOOLEAN in a ULONG-sized union with Flags
        public nint RootDirectory;
        public uint FileNameLength;
    }

    [LibraryImport("kernel32.dll", EntryPoint = "CreateFileW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    private static partial SafeFileHandle CreateFile(string fileName, uint desiredAccess, uint shareMode, nint securityAttributes,
        uint creationDisposition, uint flagsAndAttributes, nint templateFile);

    [LibraryImport("kernel32.dll", EntryPoint = "GetFileAttributesW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    private static partial uint GetFileAttributes(string path);

    [LibraryImport("kernel32.dll", EntryPoint = "GetFinalPathNameByHandleW", SetLastError = true)]
    private static unsafe partial uint GetFinalPathNameByHandle(SafeFileHandle file, char* path, uint length, uint flags);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static unsafe partial bool GetFileInformationByHandleEx(SafeFileHandle file, int infoClass, void* info, uint size);

    [LibraryImport("ntdll.dll")]
    private static unsafe partial int NtCreateFile(nint* fileHandle, uint desiredAccess, OBJECT_ATTRIBUTES* objectAttributes,
        IO_STATUS_BLOCK* ioStatusBlock, long* allocationSize, uint fileAttributes, uint shareAccess, uint createDisposition,
        uint createOptions, void* eaBuffer, uint eaLength);

    [LibraryImport("ntdll.dll")]
    private static unsafe partial int NtSetInformationFile(SafeFileHandle fileHandle, IO_STATUS_BLOCK* ioStatusBlock, void* fileInformation,
        uint length, int fileInformationClass);

    /// <summary>Test seam (Spruce.Windows.IntegrationTests only): called with the original folder's path after the whole
    /// folder chain is pinned and before the rename, so a test can race the folder (turn it into a junction) exactly
    /// there. Always null in the service; nothing else sets it.</summary>
    internal static Action<string>? AfterPinForTests;

    /// <summary>Puts <paramref name="heldPath"/> back at <paramref name="originalPath"/>. Both are full, plain local
    /// paths the caller has already validated (HoldingRules.IsPlainLocalPath).</summary>
    public static PutBack Restore(string heldPath, string originalPath)
    {
        if (!HoldingRules.OnSameDrive(heldPath, originalPath))
            return PutBack.Fail("This file is held on another drive than the one it came from, so Clean My Windows can't put it back with its own permissions. It stays held.");

        switch (Probe(originalPath))
        {
            case true: return PutBack.Occupied();
            case null: return PutBack.Fail("Clean My Windows couldn't check the original place.");
        }

        var parent = HoldingRules.ParentOf(originalPath);
        var heldParent = HoldingRules.ParentOf(heldPath);
        if (parent is null || heldParent is null) return PutBack.Fail("The original place is not a folder Clean My Windows can put files in.");
        var leaf = originalPath[(originalPath.LastIndexOf('\\') + 1)..];
        var heldLeaf = heldPath[(heldPath.LastIndexOf('\\') + 1)..];

        var chain = new List<SafeFileHandle>();
        try
        {
            // The hold folder is SYSTEM/Administrators-only; its handle is only used to move the file back on a mismatch.
            // Both are opened first, so no folder is recreated for a held file that is gone.
            using var holdFolder = OpenFolderByPath(heldParent);
            if (holdFolder is null) return PutBack.Fail("The held file is gone or changed.");
            using var source = OpenHeldFile(heldPath);
            if (source is null) return PutBack.Fail("The held file is gone or changed.");

            if (PinFolderChain(parent, chain) is { } refused) return refused;
            AfterPinForTests?.Invoke(parent);

            var status = RenameRelative(source, chain[^1], leaf);
            if (status == STATUS_OBJECT_NAME_COLLISION) return PutBack.Occupied();
            if (status < 0) return PutBack.Fail("Windows refused to move the file back (in use or access denied).");

            if (SameObjectAs(source, originalPath)) return PutBack.Done;
            // It landed somewhere other than the original path: take it straight back into the hold.
            RenameRelative(source, holdFolder, heldLeaf);
            return PutBack.Fail("The way back changed while Clean My Windows was moving the file, so it stays held.");
        }
        finally
        {
            foreach (var h in chain) h.Dispose();
        }
    }

    /// <summary>True: something (a file, folder or link, even a broken one) is at the path. False: nothing. Null: can't tell.
    /// Only an early answer: the rename itself never replaces anything, whatever this said.</summary>
    private static bool? Probe(string path)
    {
        if (GetFileAttributes(@"\\?\" + path) != uint.MaxValue) return true;
        var err = Marshal.GetLastPInvokeError();
        return err is ERROR_FILE_NOT_FOUND or ERROR_PATH_NOT_FOUND ? false : null;
    }

    /// <summary>Opens (creating where missing) every folder from the drive root to <paramref name="folder"/>, each one
    /// relative to its pinned parent, verified, and held open without delete sharing. Null when the chain is in place;
    /// otherwise why not.</summary>
    private static PutBack? PinFolderChain(string folder, List<SafeFileHandle> chain)
    {
        var root = folder[..3]; // "C:\"
        var rootHandle = OpenFolderByPath(root);
        if (rootHandle is null) return PutBack.Fail("Clean My Windows couldn't open the drive the file came from.");
        chain.Add(rootHandle);

        var current = root.TrimEnd('\\');
        foreach (var name in folder.Length > 3 ? folder[3..].Split('\\') : [])
        {
            current += "\\" + name;
            var status = OpenChildFolder(chain[^1], name, FILE_OPEN, out var h);
            if (status == STATUS_OBJECT_NAME_NOT_FOUND)
            {
                // Created inside the pinned parent by name, never through a path. Someone racing a folder or link into
                // the name makes this collide; the folder is then opened (not followed) and checked like any other.
                status = OpenChildFolder(chain[^1], name, FILE_CREATE, out h);
                if (status == STATUS_OBJECT_NAME_COLLISION) status = OpenChildFolder(chain[^1], name, FILE_OPEN, out h);
                if (status < 0) return PutBack.Fail("Clean My Windows couldn't recreate the original folder.");
            }
            else if (status < 0)
            {
                return PutBack.Fail("A folder on the way back is a link, a file or has changed, so Clean My Windows left the file held.");
            }
            if (!IsPlainFolderAt(h!, current))
            {
                h!.Dispose();
                return PutBack.Fail("A folder on the way back is a link or has changed, so Clean My Windows left the file held.");
            }
            chain.Add(h!);
        }
        return null;
    }

    /// <summary>NtCreateFile of one folder name relative to <paramref name="parent"/>: the parent is never looked up by
    /// path again, and a reparse point at the name is opened as itself (FILE_OPEN_REPARSE_POINT). Read access so the
    /// share mode counts; no FILE_SHARE_DELETE, so nobody can rename or delete the folder while it is held.</summary>
    private static unsafe int OpenChildFolder(SafeFileHandle parent, string name, uint disposition, out SafeFileHandle? folder)
    {
        folder = null;
        if (name.Length is 0 or > 255) return STATUS_OBJECT_NAME_INVALID;
        var added = false;
        parent.DangerousAddRef(ref added);
        try
        {
            fixed (char* p = name)
            {
                var objectName = new UNICODE_STRING { Length = (ushort)(name.Length * sizeof(char)), MaximumLength = (ushort)(name.Length * sizeof(char)), Buffer = (nint)p };
                var attributes = new OBJECT_ATTRIBUTES
                {
                    Length = (uint)sizeof(OBJECT_ATTRIBUTES),
                    RootDirectory = parent.DangerousGetHandle(),
                    ObjectName = &objectName,
                    Attributes = OBJ_CASE_INSENSITIVE,
                };
                IO_STATUS_BLOCK io;
                nint handle;
                var status = NtCreateFile(&handle, FILE_LIST_DIRECTORY | FILE_READ_ATTRIBUTES | SYNCHRONIZE, &attributes, &io, null, 0,
                    FILE_SHARE_READ | FILE_SHARE_WRITE, disposition, FILE_DIRECTORY_FILE | FILE_SYNCHRONOUS_IO_NONALERT | FILE_OPEN_REPARSE_POINT,
                    null, 0);
                if (status >= 0) folder = new SafeFileHandle(handle, ownsHandle: true);
                return status;
            }
        }
        finally
        {
            if (added) parent.DangerousRelease();
        }
    }

    /// <summary>A plain directory at exactly <paramref name="path"/>, opened by path: used only for the drive root (which
    /// can't be a link) and the hold folder (SYSTEM/Administrators-only). Same access and sharing as a chain folder.</summary>
    private static SafeFileHandle? OpenFolderByPath(string path)
    {
        var h = CreateFile(@"\\?\" + path, FILE_LIST_DIRECTORY | FILE_READ_ATTRIBUTES | SYNCHRONIZE, FILE_SHARE_READ | FILE_SHARE_WRITE, 0,
            OPEN_EXISTING, FILE_FLAG_BACKUP_SEMANTICS | FILE_FLAG_OPEN_REPARSE_POINT, 0);
        if (h.IsInvalid || !IsPlainFolderAt(h, path)) { h.Dispose(); return null; }
        return h;
    }

    /// <summary>The opened object is a directory, not a reparse point, and its final path is exactly <paramref name="path"/>.</summary>
    private static unsafe bool IsPlainFolderAt(SafeFileHandle h, string path)
    {
        FILE_BASIC_INFO basic;
        FILE_STANDARD_INFO std;
        return SameObjectAs(h, path)
            && GetFileInformationByHandleEx(h, FileBasicInfo, &basic, (uint)sizeof(FILE_BASIC_INFO))
            && GetFileInformationByHandleEx(h, FileStandardInfo, &std, (uint)sizeof(FILE_STANDARD_INFO))
            && std.Directory != 0 && (basic.FileAttributes & FILE_ATTRIBUTE_REPARSE_POINT) == 0;
    }

    /// <summary>The held file, opened for moving: a plain file with one name, at exactly that path.</summary>
    private static unsafe SafeFileHandle? OpenHeldFile(string path)
    {
        var h = CreateFile(@"\\?\" + path, DELETE | SYNCHRONIZE | FILE_READ_ATTRIBUTES,
            FILE_SHARE_READ, 0, OPEN_EXISTING, FILE_FLAG_OPEN_REPARSE_POINT, 0);
        if (h.IsInvalid) { h.Dispose(); return null; }
        FILE_BASIC_INFO basic;
        FILE_STANDARD_INFO std;
        if (!SameObjectAs(h, path)
            || !GetFileInformationByHandleEx(h, FileBasicInfo, &basic, (uint)sizeof(FILE_BASIC_INFO))
            || !GetFileInformationByHandleEx(h, FileStandardInfo, &std, (uint)sizeof(FILE_STANDARD_INFO))
            || std.Directory != 0 || std.NumberOfLinks != 1 || (basic.FileAttributes & FILE_ATTRIBUTE_REPARSE_POINT) != 0)
        {
            h.Dispose();
            return null;
        }
        return h;
    }

    private static unsafe bool SameObjectAs(SafeFileHandle h, string expected)
    {
        var buffer = new char[32768];
        uint n;
        fixed (char* p = buffer) n = GetFinalPathNameByHandle(h, p, (uint)buffer.Length, 0); // normalized, DOS volume name
        if (n == 0 || n >= buffer.Length) return false;
        var final = new string(buffer, 0, (int)n);
        if (final.StartsWith(@"\\?\UNC\", StringComparison.OrdinalIgnoreCase)) return false; // never through a share
        if (final.StartsWith(@"\\?\", StringComparison.Ordinal)) final = final[4..];
        return string.Equals(final.TrimEnd('\\'), expected.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Renames the file behind <paramref name="file"/> to <paramref name="leaf"/> inside the directory behind
    /// <paramref name="folder"/> (FILE_RENAME_INFORMATION.RootDirectory), never replacing anything. Returns the NTSTATUS.</summary>
    private static unsafe int RenameRelative(SafeFileHandle file, SafeFileHandle folder, string leaf)
    {
        if (leaf.Length is 0 or > 255 || leaf.Contains('\\')) return STATUS_OBJECT_NAME_INVALID;
        var nameOffset = (int)Marshal.OffsetOf<FILE_RENAME_INFORMATION>(nameof(FILE_RENAME_INFORMATION.FileNameLength)) + sizeof(uint);
        var nameBytes = leaf.Length * sizeof(char);
        var size = Math.Max(sizeof(FILE_RENAME_INFORMATION), nameOffset + nameBytes + sizeof(char));
        var buffer = (byte*)NativeMemory.AllocZeroed((nuint)size);
        var added = false;
        folder.DangerousAddRef(ref added);
        try
        {
            var info = (FILE_RENAME_INFORMATION*)buffer;
            info->ReplaceIfExists = 0; // never replace anything at the destination
            info->RootDirectory = folder.DangerousGetHandle();
            info->FileNameLength = (uint)nameBytes;
            fixed (char* src = leaf) Buffer.MemoryCopy(src, buffer + nameOffset, nameBytes, nameBytes);
            IO_STATUS_BLOCK io;
            return NtSetInformationFile(file, &io, buffer, (uint)size, FileRenameInformation);
        }
        finally
        {
            if (added) folder.DangerousRelease();
            NativeMemory.Free(buffer);
        }
    }
}
