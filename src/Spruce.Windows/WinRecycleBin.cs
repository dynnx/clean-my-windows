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

    public bool Empty()
    {
        var hr = Native.SHEmptyRecycleBin(IntPtr.Zero, null,
            Native.SHERB_NOCONFIRMATION | Native.SHERB_NOPROGRESSUI | Native.SHERB_NOSOUND);
        if (hr == S_OK) return true;
        // An already empty bin returns an error HRESULT (E_UNEXPECTED); that still counts as done.
        return Query().ItemCount == 0;
    }
}
