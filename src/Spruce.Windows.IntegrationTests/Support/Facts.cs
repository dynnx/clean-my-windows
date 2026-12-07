using System.Security.Principal;

// Every test here touches the real machine (files, registry, named pipe, one global test seam), so they run one at a time.
[assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace Spruce.Windows.IntegrationTests;

/// <summary>A fact that only runs on Windows. Everywhere else (the Mac dev machine) it reports as skipped, so the
/// project still builds and "passes" there.</summary>
public sealed class WindowsFactAttribute : FactAttribute
{
    public WindowsFactAttribute()
    {
        if (!OperatingSystem.IsWindows()) Skip = "Windows only (runs on the windows-latest CI runner).";
    }
}

/// <summary>A theory that only runs on Windows; skipped elsewhere.</summary>
public sealed class WindowsTheoryAttribute : TheoryAttribute
{
    public WindowsTheoryAttribute()
    {
        if (!OperatingSystem.IsWindows()) Skip = "Windows only (runs on the windows-latest CI runner).";
    }
}

/// <summary>A fact that needs an elevated administrator on Windows (the GitHub windows-latest runner is one): file
/// symbolic links, HKLM policy writes, SeRestorePrivilege. Skipped elsewhere and for a standard user.</summary>
public sealed class WindowsAdminFactAttribute : FactAttribute
{
    public WindowsAdminFactAttribute()
    {
        if (!OperatingSystem.IsWindows()) Skip = "Windows only (runs on the windows-latest CI runner).";
        else if (!TestEnv.IsElevatedAdmin) Skip = "Needs an elevated administrator (the CI runner is one).";
    }
}

/// <summary>Like <see cref="WindowsAdminFactAttribute"/>, and also needs a Debug build: the helper's dev bypass
/// (AllowUnsignedClients) only exists in Debug builds of Spruce.Helper.</summary>
public sealed class WindowsAdminDebugFactAttribute : FactAttribute
{
    public WindowsAdminDebugFactAttribute()
    {
        if (!OperatingSystem.IsWindows()) Skip = "Windows only (runs on the windows-latest CI runner).";
        else if (!TestEnv.IsElevatedAdmin) Skip = "Needs an elevated administrator (the CI runner is one).";
#if !DEBUG
        else Skip = "Needs a Debug build: the helper's unsigned-client bypass does not exist in Release.";
#endif
    }
}

internal static class TestEnv
{
    public static bool IsElevatedAdmin
    {
        get
        {
            if (!OperatingSystem.IsWindows()) return false;
            using var id = WindowsIdentity.GetCurrent();
            return new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator);
        }
    }

    public static string CurrentUserSid
    {
        get
        {
            using var id = WindowsIdentity.GetCurrent();
            return id.User?.Value ?? throw new InvalidOperationException("No user SID for this process.");
        }
    }

    /// <summary>A writable folder on a different drive letter from the temp folder, or null. On the GitHub runner the
    /// temp folder is on C: and RUNNER_TEMP / the workspace are on D:.</summary>
    public static string? OtherDriveFolder()
    {
        var tempDrive = Path.GetPathRoot(Path.GetTempPath());
        foreach (var candidate in new[] { Environment.GetEnvironmentVariable("RUNNER_TEMP"), Environment.GetEnvironmentVariable("GITHUB_WORKSPACE") })
        {
            if (string.IsNullOrEmpty(candidate) || !Directory.Exists(candidate)) continue;
            if (!string.Equals(Path.GetPathRoot(candidate), tempDrive, StringComparison.OrdinalIgnoreCase)) return candidate;
        }
        return null;
    }
}
