using Spruce.Core.Abstractions;
using Spruce.Core.Catalog;
using Spruce.Ipc;

namespace Spruce.Helper;

/// <summary>
/// Process runner for everything the helper runs from the catalog or its own tables: only programs that live under
/// %SystemRoot%\System32 (or its WindowsPowerShell folder), named by full path. A bare name ("winget.exe") would be found
/// through the machine PATH, and a PATH folder an ordinary user can write to (C:\tools, C:\Python311) would then run
/// their file as SYSTEM. winget and other per-user tools never run in the helper.
/// </summary>
internal sealed class System32OnlyRunner(IProcessRunner inner, string? system32 = null) : IProcessRunner
{
    private readonly string _system32 = Path.TrimEndingDirectorySeparator(system32 ?? Environment.SystemDirectory) + "\\";

    public Task<ProcessResult> RunAsync(string fileName, IReadOnlyList<string> args, TimeSpan timeout, CancellationToken ct)
    {
        if (!IsAllowed(fileName))
            throw new InvalidOperationException($"The Spruce helper only runs Windows' own programs from System32, not {Path.GetFileName(fileName)}.");
        return inner.RunAsync(fileName, args, timeout, ct);
    }

    internal bool IsAllowed(string fileName)
    {
        if (string.IsNullOrWhiteSpace(fileName) || !Path.IsPathFullyQualified(fileName)) return false;
        if (fileName.StartsWith(@"\\", StringComparison.Ordinal) || fileName.IndexOf(':', 2) >= 0) return false;
        string full;
        try { full = Path.GetFullPath(fileName); }
        catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException) { return false; }
        return full.StartsWith(_system32, StringComparison.OrdinalIgnoreCase) && full.EndsWith(".exe", StringComparison.OrdinalIgnoreCase);
    }
}

/// <summary>
/// Store apps are installed per account. From LocalSystem, PackageManager's "current user" is SYSTEM, so listing finds
/// SYSTEM's packages and a removal would report success having changed nothing. The helper refuses instead, so the
/// step fails loudly ("couldn't read the current state") rather than claiming it applied.
/// </summary>
internal sealed class NotInServiceAppx : IAppxPackages
{
    public const string Reason = "Store apps belong to your account; the Spruce helper (which runs as SYSTEM) can't see or remove them.";
    public IReadOnlyList<AppxPackage> ListInstalled() => throw new InvalidOperationException(Reason);
    public void Remove(string name, bool alsoDeprovision) => throw new InvalidOperationException(Reason);
    public Task<bool> ReinstallAsync(string name, CancellationToken ct) => throw new InvalidOperationException(Reason);
}

/// <summary>Who may change what through the helper. The pipe admits every interactive user, so each request is
/// judged as if a standard user sent it.</summary>
internal static class HelperPolicy
{
    public const string NeedsAdmin = "Only an administrator can change this, because it affects every account on this PC. Sign in with an administrator account and try again.";
    public const string UserContext = "This setting has to run as you, not as the Spruce helper, and isn't available yet.";

    /// <summary>Only HKCU registry steps: lands in the caller's own hive and nobody else's.</summary>
    public static bool IsOwnAccountOnly(TweakDefinition t) =>
        t.Steps.Count > 0 && t.Steps.All(s => s is RegistryStep { Hive: RegHive.HKCU } or RegistryKeyStep { Hive: RegHive.HKCU });

    /// <summary>Why the helper refuses this change for this caller, or null.</summary>
    public static string? Refusal(TweakDefinition t, ClientIdentity caller)
    {
        // Steps that act on "the current user" through a program or the Store would act on SYSTEM here.
        if (!t.NeedsAdmin && t.Steps.Any(s => s is CommandStep or AppxStep)) return UserContext;
        if (caller.IsAdmin) return null;
        return t.Risk != Risk.Safe || !IsOwnAccountOnly(t) ? NeedsAdmin : null;
    }
}
