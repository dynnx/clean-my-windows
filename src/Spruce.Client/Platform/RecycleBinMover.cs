using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace Spruce.Client.Platform;

/// <summary>Moves files and folders to the Recycle Bin (never deletes outright). My Clutter, Space Lens and app
/// leftovers use it, so every removal there can be put back from the Recycle Bin.</summary>
public interface IRecycleMover
{
    /// <summary>True when the item is now in the Recycle Bin (or was already gone).</summary>
    bool TryRecycle(string path);
}

/// <summary>SHFileOperationW with FOF_ALLOWUNDO. FOF_WANTNUKEWARNING makes Windows ask before it would delete
/// permanently (an item too big for the bin, a drive without one), but with no window to ask in that warning can't be
/// relied on. So the item is checked first (<see cref="Refusal"/>): only a local fixed drive, a Recycle Bin that keeps
/// what is deleted (no "don't move files to the Recycle Bin" setting or policy), and an item that fits within the bin's
/// size limit for that drive. Anything else is reported as not recycled and left where it is.</summary>
public sealed partial class ShellRecycleMover : IRecycleMover
{
    /// <summary>What decides whether Windows would really keep an item in the Recycle Bin.</summary>
    public sealed record BinFacts(bool LocalFixedDrive, bool RecyclingOff, long? MaxBinBytes, long DriveBytes, long ItemBytes);

    /// <summary>Why the item would not land in the Recycle Bin (it would be deleted permanently), or null.</summary>
    public static string? Refusal(BinFacts f)
    {
        if (!f.LocalFixedDrive) return "It is not on a local drive with a Recycle Bin.";
        if (f.RecyclingOff) return "The Recycle Bin is set to delete files from this drive straight away.";
        // Windows' default limit when none is set is about 5% of the drive.
        var max = f.MaxBinBytes ?? f.DriveBytes / 20;
        return f.ItemBytes > max ? "It is larger than the Recycle Bin can hold for this drive." : null;
    }

    [LibraryImport("kernel32.dll", EntryPoint = "GetVolumeNameForVolumeMountPointW", StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetVolumeNameForVolumeMountPoint(string mountPoint, [Out] char[] volumeName, uint size);

    /// <summary>Reads the facts for <paramref name="path"/> from the drive and the Recycle Bin settings. Unknowns count
    /// against recycling (a drive that can't be read is not "fixed").</summary>
    public static BinFacts Facts(string path)
    {
        var root = Path.GetPathRoot(path);
        if (string.IsNullOrEmpty(root) || root.StartsWith(@"\\", StringComparison.Ordinal)) return new BinFacts(false, false, null, 0, 0);
        DriveInfo drive;
        try
        {
            drive = new DriveInfo(root);
            if (drive.DriveType != DriveType.Fixed || !drive.IsReady) return new BinFacts(false, false, null, 0, 0);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { return new BinFacts(false, false, null, 0, 0); }

        var off = PolicyOn(@"Software\Microsoft\Windows\CurrentVersion\Policies\Explorer", "NoRecycleFiles");
        long? maxBytes = null;
        var volume = new char[64];
        if (GetVolumeNameForVolumeMountPoint(root, volume, (uint)volume.Length)
            && new string(volume).TrimEnd('\0') is var v && v.IndexOf('{') is var a and >= 0 && v.IndexOf('}') is var b && b > a)
        {
            using var key = Registry.CurrentUser.OpenSubKey($@"Software\Microsoft\Windows\CurrentVersion\Explorer\BitBucket\Volume\{v[a..(b + 1)]}");
            if (key?.GetValue("NukeOnDelete") is int nuke && nuke != 0) off = true;
            if (key?.GetValue("MaxCapacity") is int mb && mb > 0) maxBytes = mb * 1024L * 1024L;
        }
        return new BinFacts(true, off, maxBytes, drive.TotalSize, ItemBytes(path));
    }

    private static bool PolicyOn(string key, string name)
    {
        foreach (var hive in new[] { Registry.LocalMachine, Registry.CurrentUser })
        {
            using var k = hive.OpenSubKey(key);
            if (k?.GetValue(name) is int x && x != 0) return true;
        }
        return false;
    }

    private static long ItemBytes(string path)
    {
        try
        {
            if (File.Exists(path)) return new FileInfo(path).Length;
            var options = new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint, IgnoreInaccessible = true };
            return new DirectoryInfo(path).EnumerateFiles("*", options).Sum(f => f.Length);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return long.MaxValue; } // can't size it: don't risk it
    }

    private const uint FO_DELETE = 3;
    private const ushort FOF_SILENT = 0x0004;
    private const ushort FOF_NOCONFIRMATION = 0x0010;
    private const ushort FOF_ALLOWUNDO = 0x0040;
    private const ushort FOF_NOERRORUI = 0x0400;
    private const ushort FOF_WANTNUKEWARNING = 0x4000;

    [StructLayout(LayoutKind.Sequential)]
    private struct SHFILEOPSTRUCTW
    {
        public IntPtr hwnd;
        public uint wFunc;
        public IntPtr pFrom;
        public IntPtr pTo;
        public ushort fFlags;
        public int fAnyOperationsAborted;
        public IntPtr hNameMappings;
        public IntPtr lpszProgressTitle;
    }

    [LibraryImport("shell32.dll", EntryPoint = "SHFileOperationW")]
    private static partial int SHFileOperation(ref SHFILEOPSTRUCTW op);

    public bool TryRecycle(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || !Path.IsPathFullyQualified(path)) return false;
        if (!File.Exists(path) && !Directory.Exists(path)) return true;
        if (Refusal(Facts(path)) is not null) return false; // it would be deleted for good, not recycled
        // pFrom is a list of paths ending in an extra NUL.
        var from = Marshal.StringToHGlobalUni(path + "\0\0");
        try
        {
            var op = new SHFILEOPSTRUCTW
            {
                wFunc = FO_DELETE,
                pFrom = from,
                fFlags = FOF_ALLOWUNDO | FOF_NOCONFIRMATION | FOF_SILENT | FOF_NOERRORUI | FOF_WANTNUKEWARNING,
            };
            var rc = SHFileOperation(ref op);
            return rc == 0 && op.fAnyOperationsAborted == 0 && !File.Exists(path) && !Directory.Exists(path);
        }
        finally
        {
            Marshal.FreeHGlobal(from);
        }
    }
}
