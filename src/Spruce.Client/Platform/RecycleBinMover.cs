using System.Runtime.InteropServices;

namespace Spruce.Client.Platform;

/// <summary>Moves files and folders to the Recycle Bin (never deletes outright). My Clutter, Space Lens and app
/// leftovers use it, so every removal there can be put back from the Recycle Bin.</summary>
public interface IRecycleMover
{
    /// <summary>True when the item is now in the Recycle Bin (or was already gone).</summary>
    bool TryRecycle(string path);
}

/// <summary>SHFileOperationW with FOF_ALLOWUNDO. FOF_WANTNUKEWARNING makes Windows ask before it would delete
/// permanently (an item too big for the bin, a drive without one), so nothing is destroyed silently.</summary>
public sealed partial class ShellRecycleMover : IRecycleMover
{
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
