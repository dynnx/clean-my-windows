using System.Management;

namespace Spruce.Client.Platform;

/// <summary>Size of the standby list (cached pages Windows keeps around), so "Free up RAM" can say what it freed.
/// Standby pages count as available memory, so "used" memory doesn't change when the list is emptied.</summary>
public interface IStandbyProbe
{
    long? StandbyBytes();
}

/// <summary>Win32_PerfFormattedData_PerfOS_Memory: StandbyCacheCoreBytes + NormalPriority + Reserve.</summary>
public sealed class WmiStandbyProbe : IStandbyProbe
{
    public long? StandbyBytes()
    {
        try
        {
            using var searcher = new ManagementObjectSearcher(@"root\cimv2",
                "SELECT StandbyCacheCoreBytes, StandbyCacheNormalPriorityBytes, StandbyCacheReserveBytes FROM Win32_PerfFormattedData_PerfOS_Memory");
            using var results = searcher.Get();
            foreach (var o in results)
            {
                using (o)
                {
                    static long N(object? v) => v is null ? 0 : Convert.ToInt64(v, System.Globalization.CultureInfo.InvariantCulture);
                    return N(o["StandbyCacheCoreBytes"]) + N(o["StandbyCacheNormalPriorityBytes"]) + N(o["StandbyCacheReserveBytes"]);
                }
            }
        }
        catch (Exception e) when (e is ManagementException or UnauthorizedAccessException or System.Runtime.InteropServices.COMException or PlatformNotSupportedException) { }
        return null;
    }
}
