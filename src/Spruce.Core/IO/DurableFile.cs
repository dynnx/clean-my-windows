using System.ComponentModel;
using System.Runtime.InteropServices;

namespace Spruce.Core.IO;

/// <summary>
/// Puts a fully written temp file in place of another. On Windows the rename itself is written through to disk
/// (MoveFileEx with MOVEFILE_WRITE_THROUGH) before this returns: the journal records a step's prior state and only then
/// is the step applied, so a power cut right after a registry change must not lose the rename that recorded it.
/// File.Move(overwrite) returns once the rename is in the cache. Elsewhere (tests on macOS/Linux) it is File.Move.
/// </summary>
public static class DurableFile
{
    private const uint MOVEFILE_REPLACE_EXISTING = 0x1;
    private const uint MOVEFILE_WRITE_THROUGH = 0x8;

    public static void Replace(string tempFile, string path)
    {
        if (!OperatingSystem.IsWindows())
        {
            File.Move(tempFile, path, overwrite: true);
            return;
        }
        if (!MoveFileExW(tempFile, path, MOVEFILE_REPLACE_EXISTING | MOVEFILE_WRITE_THROUGH))
        {
            var error = Marshal.GetLastPInvokeError();
            throw new IOException($"Couldn't replace {path}: {new Win32Exception(error).Message}", error);
        }
    }

    [DllImport("kernel32.dll", EntryPoint = "MoveFileExW", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool MoveFileExW(string existingFileName, string newFileName, uint flags);
}
