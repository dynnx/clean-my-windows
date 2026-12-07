using System.Management;
using System.Runtime.Versioning;

namespace Spruce.Windows;

/// <summary>Small helpers shared by the Windows implementations.</summary>
[SupportedOSPlatform("windows10.0.19041.0")]
internal static class WinPaths
{
    /// <summary>Full path to a tool in System32. Never resolve system tools through PATH from an elevated process.</summary>
    public static string System32(string exe) => Path.Combine(Environment.SystemDirectory, exe);

    public static string PowerShell => Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe");

    public static string Schtasks => System32("schtasks.exe");
    public static string Msiexec => System32("msiexec.exe");
}

[SupportedOSPlatform("windows10.0.19041.0")]
internal static class Sync
{
    /// <summary>Runs async work to completion from a synchronous interface member. Task.Run keeps a UI
    /// SynchronizationContext out of the continuation chain, so this cannot deadlock on a UI thread.</summary>
    public static T Run<T>(Func<Task<T>> work) => Task.Run(work).GetAwaiter().GetResult();
}

[SupportedOSPlatform("windows10.0.19041.0")]
internal static class Wmi
{
    /// <summary>Runs a WQL query and returns the objects. Returns an empty list when the namespace or class is missing
    /// (for example Defender's namespace when a third-party antivirus replaced it).</summary>
    public static List<ManagementObject> Query(string scope, string wql)
    {
        var list = new List<ManagementObject>();
        try
        {
            using var searcher = new ManagementObjectSearcher(scope, wql);
            using var results = searcher.Get();
            foreach (var o in results)
            {
                if (o is ManagementObject mo) list.Add(mo);
                else o.Dispose();
            }
        }
        catch (ManagementException) { }
        catch (System.Runtime.InteropServices.COMException) { }
        catch (UnauthorizedAccessException) { }
        return list;
    }

    public static void DisposeAll(IEnumerable<ManagementObject> objects)
    {
        foreach (var o in objects) o.Dispose();
    }

    public static object? Prop(ManagementBaseObject o, string name)
    {
        try { return o[name]; }
        catch (ManagementException) { return null; }
    }

    /// <summary>CIM DATETIME ("yyyymmddHHMMSS.mmmmmmsUUU") to UTC. Null if absent, zero or unparsable.</summary>
    public static DateTimeOffset? CimDate(object? value)
    {
        if (value is not string s || s.Length < 14 || s.StartsWith("00000000", StringComparison.Ordinal) || s.StartsWith("16010101", StringComparison.Ordinal))
            return null;
        try
        {
            var local = ManagementDateTimeConverter.ToDateTime(s); // returns local time
            return new DateTimeOffset(local).ToUniversalTime();
        }
        catch (ArgumentOutOfRangeException) { return null; }
        catch (FormatException) { return null; }
    }

    public static bool Bool(object? v) => v is bool b && b;
}
