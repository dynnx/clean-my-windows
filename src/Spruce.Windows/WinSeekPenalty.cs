using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Microsoft.Win32.SafeHandles;

namespace Spruce.Windows;

/// <summary>
/// Whether a volume's disk has a seek penalty (IOCTL_STORAGE_QUERY_PROPERTY, StorageDeviceSeekPenaltyProperty): no
/// penalty = solid state. The fallback when Storage WMI (MSFT_PhysicalDisk.MediaType) reports "unspecified", as it does
/// for some RAID and storage-space drivers. The volume is opened with no read or write access (\\.\X:), which Windows
/// allows a standard user for this query. Null whenever Windows doesn't answer.
/// </summary>
[SupportedOSPlatform("windows10.0.19041.0")]
internal static unsafe partial class WinSeekPenalty
{
    private const uint IOCTL_STORAGE_QUERY_PROPERTY = 0x002D1400;
    private const int StorageDeviceSeekPenaltyProperty = 7;
    private const int PropertyStandardQuery = 0;
    private const uint FILE_SHARE_READ = 1, FILE_SHARE_WRITE = 2, OPEN_EXISTING = 3;

    [StructLayout(LayoutKind.Sequential)]
    private struct STORAGE_PROPERTY_QUERY
    {
        public int PropertyId;
        public int QueryType;
        public byte AdditionalParameters;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DEVICE_SEEK_PENALTY_DESCRIPTOR
    {
        public uint Version;
        public uint Size;
        public byte IncursSeekPenalty;
    }

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool DeviceIoControl(SafeFileHandle device, uint code, void* inBuffer, uint inSize, void* outBuffer, uint outSize,
        out uint returned, nint overlapped);

    /// <summary>True: solid state (no seek penalty). False: a spinning disk. Null: unknown.</summary>
    public static bool? IsSolidState(char letter)
    {
        if (!char.IsAsciiLetter(letter)) return null;
        using var h = NativeFileHandles.CreateFile($@"\\.\{char.ToUpperInvariant(letter)}:", 0, FILE_SHARE_READ | FILE_SHARE_WRITE, 0, OPEN_EXISTING, 0, 0);
        if (h.IsInvalid) return null;
        var query = new STORAGE_PROPERTY_QUERY { PropertyId = StorageDeviceSeekPenaltyProperty, QueryType = PropertyStandardQuery };
        var result = default(DEVICE_SEEK_PENALTY_DESCRIPTOR);
        if (!DeviceIoControl(h, IOCTL_STORAGE_QUERY_PROPERTY, &query, (uint)sizeof(STORAGE_PROPERTY_QUERY), &result,
                (uint)sizeof(DEVICE_SEEK_PENALTY_DESCRIPTOR), out var returned, 0))
            return null;
        if (returned < (uint)sizeof(DEVICE_SEEK_PENALTY_DESCRIPTOR)) return null;
        return result.IncursSeekPenalty == 0;
    }
}
