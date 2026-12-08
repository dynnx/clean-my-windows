namespace Spruce.Core.Abstractions;

// Everything Spruce does to Windows goes through these interfaces.
// Spruce.Windows implements them for real; Spruce.Core.Tests has in-memory fakes,
// so apply → undo can be proven on any machine.

public enum RegHive { HKLM, HKCU, HKCR, HKU }
/// <summary>Other = a type Spruce can't write back exactly (REG_NONE, REG_LINK, REG_RESOURCE_LIST, REG_DWORD_BIG_ENDIAN…),
/// Data = its raw bytes. Such a value is never journaled: a step that would have to record one is refused.</summary>
public enum RegValueKind { DWord, QWord, String, ExpandString, MultiString, Binary, Other }

/// <summary>A registry value. Data is uint/ulong for DWord/QWord, string, string[] or byte[] (Binary and Other).</summary>
public sealed record RegValue(RegValueKind Kind, object Data);

public interface IRegistry
{
    RegValue? GetValue(RegHive hive, string path, string name);
    void SetValue(RegHive hive, string path, string name, RegValue value); // creates the key if missing
    void DeleteValue(RegHive hive, string path, string name);              // no-op if missing
    bool KeyExists(RegHive hive, string path);
    void CreateKey(RegHive hive, string path);
    void DeleteKey(RegHive hive, string path);                              // recursive, no-op if missing
    /// <summary>Deletes the key only while it holds no values and no subkeys; no-op otherwise or if missing. Used when undo
    /// takes away a key Spruce itself created, so it may go below the broad-key floor of <see cref="DeleteKey"/> (an empty
    /// key holds nothing anyone could lose).</summary>
    void DeleteEmptyKey(RegHive hive, string path)
    {
        if (KeyExists(hive, path) && GetValueNames(hive, path).Count == 0 && GetSubKeyNames(hive, path).Count == 0) DeleteKey(hive, path);
    }
    IReadOnlyList<string> GetValueNames(RegHive hive, string path);         // "" = the (Default) value; empty if the key is missing
    IReadOnlyList<string> GetSubKeyNames(RegHive hive, string path);        // direct children only; empty if the key is missing
    /// <summary>The key's owner, group and access list as SDDL (Windows: <c>O:..G:..D:..</c>, no audit list). Null when the
    /// key is missing, its security can't be read, or this registry has none. Captured with a key before Spruce deletes
    /// it, so undo brings back its owner and permissions, not only its values (polish plan 0.10).</summary>
    string? GetKeySecurity(RegHive hive, string path) => null;
    /// <summary>Puts back the owner, group and access list from <see cref="GetKeySecurity"/>. Throws when it can't (the key
    /// is missing, or Windows refuses the owner).</summary>
    void SetKeySecurity(RegHive hive, string path, string sddl) =>
        throw new NotSupportedException("This registry can't restore a key's permissions.");
}

public enum ServiceStartup { Automatic, AutomaticDelayed, Manual, Disabled }

public interface IServiceControl
{
    ServiceStartup? GetStartup(string serviceName);   // null = service not installed
    void SetStartup(string serviceName, ServiceStartup startup);
    bool IsRunning(string serviceName);
    void Stop(string serviceName);
    void Start(string serviceName);
    /// <summary>Whether another service that depends on this one is running. Stopping this one would stop those too,
    /// and the journal records only the named service, so undo couldn't start them again: the stop is skipped.</summary>
    bool HasRunningDependents(string serviceName) => false;
}

public interface IScheduledTasks
{
    bool? IsEnabled(string taskPath);   // null = task not present. taskPath like \Microsoft\Windows\Autochk\Proxy
    void SetEnabled(string taskPath, bool enabled);
}

public sealed record AppxPackage(string Name, string PackageFullName, string? DisplayName, long? SizeBytes, bool IsFramework, bool IsProvisioned);

public interface IAppxPackages
{
    IReadOnlyList<AppxPackage> ListInstalled();
    void Remove(string name, bool alsoDeprovision);   // name = Package Name, e.g. Microsoft.BingNews
    Task<bool> ReinstallAsync(string name, CancellationToken ct); // from the Store (winget msstore source)
}

/// <summary>TimedOut = the program ran past its time limit and was killed: whatever it was doing may be half done.</summary>
public sealed record ProcessResult(int ExitCode, string StdOut, string StdErr, bool TimedOut = false);

public interface IProcessRunner
{
    /// <summary>Runs an executable with arguments (never through a shell string).</summary>
    Task<ProcessResult> RunAsync(string fileName, IReadOnlyList<string> args, TimeSpan timeout, CancellationToken ct);

    /// <summary>Like <see cref="RunAsync"/>, and hands over the program's console output line by line while it runs
    /// (<paramref name="line"/>: text, true for standard error). Lines a program rewrites in place with a carriage return
    /// (SFC's "Verification 45% complete.", DISM's progress bar) are collapsed by <see cref="Tools.ConsoleOutputDecoder"/>.
    /// This default runs the program to the end and then replays its output; Spruce.Windows streams it live.</summary>
    async Task<ProcessResult> RunStreamingAsync(string fileName, IReadOnlyList<string> args, TimeSpan timeout, Action<string, bool> line,
        CancellationToken ct)
    {
        var r = await RunAsync(fileName, args, timeout, ct).ConfigureAwait(false);
        foreach (var (text, isError) in new[] { (r.StdOut, false), (r.StdErr, true) })
        {
            if (string.IsNullOrEmpty(text)) continue;
            var decoder = new Tools.ConsoleOutputDecoder();
            foreach (var l in decoder.Feed(System.Text.Encoding.UTF8.GetBytes(text))) line(l, isError);
            foreach (var l in decoder.Flush()) line(l, isError);
        }
        return r;
    }
}

/// <summary>CreationUtc null = not known (age then falls back to LastWriteUtc alone).</summary>
public sealed record FileEntry(string Path, long SizeBytes, DateTimeOffset LastWriteUtc, DateTimeOffset LastAccessUtc, bool IsDirectory,
    DateTimeOffset? CreationUtc = null)
{
    /// <summary>The newer of creation and last write: a file unpacked from a ZIP keeps an old write time but is new.</summary>
    public DateTimeOffset NewestUtc => CreationUtc is { } c && c > LastWriteUtc ? c : LastWriteUtc;
}

public interface IFileSystem
{
    string ExpandEnvironment(string path);          // %WINDIR% etc.
    bool DirectoryExists(string path);
    bool FileExists(string path);
    /// <summary>Lists files (not directories) under root that match pattern. Skips reparse points. Never throws on access denied: skips.</summary>
    IEnumerable<FileEntry> EnumerateFiles(string root, string pattern, bool recursive);
    /// <summary>Expands wildcards in directory segments, e.g. %LOCALAPPDATA%\Google\Chrome\User Data\*\Cache.</summary>
    IEnumerable<string> ExpandDirectoryGlob(string pathWithWildcards);
    /// <summary>The file's current size and times, read now (null when it is gone or is not a plain file).</summary>
    FileEntry? GetFileEntry(string path);
    /// <summary>False if in use / denied. Implementations must delete the file at this exact path and never follow a
    /// link swapped into the path after the caller's checks (Windows: open by handle, verify the final path, delete
    /// through that handle).</summary>
    bool TryDeleteFile(string path);
    bool TryDeleteEmptyDirectory(string path);
    bool TryMoveToHolding(string path, string holdingRoot, out string? heldPath); // for the 7-day undo hold
    /// <summary>Every account's profile folder on this PC (Windows: ProfileList), wherever it lives (D:\Users\bob). The
    /// cleanup guards protect each one's Documents, keys and mail, not only those under %SystemDrive%\Users.</summary>
    IReadOnlyList<string> ProfileFolders() => [];
}

public interface IRestorePoints
{
    Task<bool> CreateAsync(string description, CancellationToken ct);
    DateTimeOffset? LastCreatedUtc();
}

public sealed record OsInfo(int Build, int Ubr, string Edition, bool IsServer, bool IsLaptop, bool IsArm64);

public interface ISystemInfo
{
    OsInfo Os { get; }
    bool IsElevated { get; }
}

/// <summary>Bundle handed to the engine. Every member up to Info is required. Dns and Power are the My Tools changes
/// the journal can undo (DNS servers, one power setting); null where this platform or build can't do them, and undoing
/// such a step then fails with a plain message instead of pretending.</summary>
public sealed record SystemAccess(
    IRegistry Registry,
    IServiceControl Services,
    IScheduledTasks Tasks,
    IAppxPackages Appx,
    IProcessRunner Processes,
    IFileSystem Files,
    IRestorePoints RestorePoints,
    ISystemInfo Info,
    IDnsSettings? Dns = null,
    IPowerSettings? Power = null);
