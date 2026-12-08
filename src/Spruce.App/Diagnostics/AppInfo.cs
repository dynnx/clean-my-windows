using System.Reflection;
using System.Runtime.InteropServices;

namespace Spruce.App.Diagnostics;

/// <summary>Facts about this build for Settings › About, logs, crash reports and diagnostics. Nothing personal.</summary>
public static class AppInfo
{
    /// <summary>The app's version as the build stamped it: release builds get it from the tag (-p:Version, see
    /// tools/release/stage.ps1); local builds show Directory.Build.props' default. The "+commit" suffix is dropped.</summary>
    public static string Version { get; } = ReadVersion();

    /// <summary>"10.0.26100" (the Windows build, from the OS version).</summary>
    public static string WindowsVersion => Environment.OSVersion.Version.ToString(3);

    public static string Architecture => RuntimeInformation.ProcessArchitecture.ToString().ToLowerInvariant();

    private static string ReadVersion()
    {
        var asm = typeof(AppInfo).Assembly;
        var v = asm.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        if (string.IsNullOrWhiteSpace(v)) v = asm.GetCustomAttribute<AssemblyFileVersionAttribute>()?.Version;
        if (string.IsNullOrWhiteSpace(v)) v = asm.GetName().Version?.ToString(3) ?? "unknown";
        var plus = v.IndexOf('+', StringComparison.Ordinal);
        return plus > 0 ? v[..plus] : v;
    }
}
