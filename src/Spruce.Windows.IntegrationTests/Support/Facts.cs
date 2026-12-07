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

/// <summary>A pipe test whose client must get through the helper pipe's access list: an elevated administrator NOT in a
/// network logon. The access list denies NETWORK outright (docs/HELPER.md §4), and an SSH or WinRM session is a network
/// logon even for an administrator, so there these tests skip; <c>PipeTests.A_network_logon_is_refused_at_the_pipe</c>
/// checks that refusal instead. <paramref name="devBypass"/>: also needs a Debug build (AllowUnsignedClients).</summary>
public sealed class WindowsPipeClientFactAttribute : FactAttribute
{
    public WindowsPipeClientFactAttribute(bool devBypass = false)
    {
        if (!OperatingSystem.IsWindows()) Skip = "Windows only (runs on the windows-latest CI runner).";
        else if (!TestEnv.IsElevatedAdmin) Skip = "Needs an elevated administrator (the CI runner is one).";
        else if (TestEnv.IsNetworkLogon) Skip = "Runs in a network logon (SSH, WinRM), which the helper pipe denies by design. Run from a console, Remote Desktop, or a scheduled task.";
#if !DEBUG
        else if (devBypass) Skip = "Needs a Debug build: the helper's unsigned-client bypass does not exist in Release.";
#endif
    }
}

/// <summary>Runs only in a network logon (an elevated administrator over SSH or WinRM), the one place the pipe's NETWORK
/// deny can be seen from the inside.</summary>
public sealed class WindowsNetworkLogonFactAttribute : FactAttribute
{
    public WindowsNetworkLogonFactAttribute()
    {
        if (!OperatingSystem.IsWindows()) Skip = "Windows only.";
        else if (!TestEnv.IsElevatedAdmin) Skip = "Needs an elevated administrator.";
        else if (!TestEnv.IsNetworkLogon) Skip = "Only meaningful in a network logon (SSH, WinRM); this session is local.";
    }
}

internal static class TestEnv
{
    /// <summary>The token carries NT AUTHORITY\NETWORK (S-1-5-2) as an enabled group, as SSH and WinRM logons do.
    /// Checked with CheckTokenMembership, the same rule the pipe's access check applies.</summary>
    public static bool IsNetworkLogon
    {
        get
        {
            if (!OperatingSystem.IsWindows()) return false;
            using var id = WindowsIdentity.GetCurrent();
            return new WindowsPrincipal(id).IsInRole(new SecurityIdentifier(WellKnownSidType.NetworkSid, null));
        }
    }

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
