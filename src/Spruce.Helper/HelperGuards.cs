using Spruce.Core.Abstractions;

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
            throw new InvalidOperationException($"The Clean My Windows helper only runs Windows' own programs from System32, not {Path.GetFileName(fileName)}.");
        return inner.RunAsync(fileName, args, timeout, ct);
    }

    public Task<ProcessResult> RunStreamingAsync(string fileName, IReadOnlyList<string> args, TimeSpan timeout, Action<string, bool> line, CancellationToken ct)
    {
        if (!IsAllowed(fileName))
            throw new InvalidOperationException($"The Clean My Windows helper only runs Windows' own programs from System32, not {Path.GetFileName(fileName)}.");
        return inner.RunStreamingAsync(fileName, args, timeout, line, ct);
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
    public const string Reason = "Store apps belong to your account; the Clean My Windows helper (which runs as SYSTEM) can't see or remove them.";
    public IReadOnlyList<AppxPackage> ListInstalled() => throw new InvalidOperationException(Reason);
    public void Remove(string name, bool alsoDeprovision) => throw new InvalidOperationException(Reason);
    public Task<bool> ReinstallAsync(string name, CancellationToken ct) => throw new InvalidOperationException(Reason);
}
