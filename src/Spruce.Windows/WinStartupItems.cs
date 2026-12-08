using System.Diagnostics;
using System.Runtime.Versioning;
using System.Security.Principal;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using Microsoft.Win32;
using Spruce.Core.Abstractions;

namespace Spruce.Windows;

/// <summary>
/// Startup programs from the Run keys, the Startup folders, the RunOnce keys and scheduled tasks that start at sign-in
/// or boot.
/// <list type="bullet">
/// <item>Run keys and Startup folders are switched with the mechanism Task Manager and Settings › Apps › Startup use: a
/// 12-byte REG_BINARY under ...\Explorer\StartupApproved\{Run|Run32|StartupFolder}. Byte 0 even (02/06) = enabled, odd
/// (03/07) = disabled; bytes 4..11 = FILETIME of the change. The Run entry itself is never touched.</item>
/// <item>RunOnce has no "disabled" state in Windows (StartupApproved doesn't cover it), so it can only be removed.
/// Removing moves the value, with its type, to Software\Spruce\SavedRunOnce\&lt;key&gt; in the same hive; putting it back
/// moves it home again. The target is written before the source is deleted, so a failure never loses the entry.</item>
/// <item>Scheduled tasks with a logon or boot trigger that are not Microsoft's (not under \Microsoft\, author not
/// Microsoft) are listed from <c>schtasks /Query /XML</c> (element names aren't localised) as the user, and switched
/// with <c>schtasks /Change /TN path /ENABLE|/DISABLE</c>, the same switch Task Scheduler's Enable/Disable uses.</item>
/// </list>
/// </summary>
/// <remarks>
/// Ids: run:hkcu:&lt;value&gt;, run:hklm:&lt;value&gt;, run:hklm32:&lt;value&gt;, folder:user:&lt;file&gt;, folder:all:&lt;file&gt;,
/// runonce:hkcu:&lt;value&gt;, runonce:hklm:&lt;value&gt;, runonce:hklm32:&lt;value&gt;, task:user:&lt;\path&gt;, task:machine:&lt;\path&gt;.
/// The id scheme is shared with Spruce.Presentation's StartupIds (machine items need admin; runonce items are
/// remove-only). A task is "user" when it runs as the signed-in account without highest privileges (the account that
/// owns it can change it); every other task needs admin. HKCU and the user Startup folder are the current account's,
/// so list/switch user items from the signed-in user's process; machine items need admin to switch.
/// Store-app startup entries are not listed yet.
/// </remarks>
[SupportedOSPlatform("windows10.0.19041.0")]
public sealed partial class WinStartupItems(IProcessRunner? runner = null) : IStartupItems
{
    private const string RunPath = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run";
    private const string Run32Path = @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Run";
    private const string RunOncePath = @"SOFTWARE\Microsoft\Windows\CurrentVersion\RunOnce";
    private const string RunOnce32Path = @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\RunOnce";
    private const string ApprovedPath = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\";
    private const string ParkPath = @"SOFTWARE\Spruce\SavedRunOnce\";

    private const string TaskUserPrefix = "task:user:";
    private const string TaskMachinePrefix = "task:machine:";
    private static readonly TimeSpan SchtasksTimeout = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan TaskCacheLife = TimeSpan.FromSeconds(20);
    private static readonly XNamespace TaskNs = "http://schemas.microsoft.com/windows/2004/02/mit/task";

    private readonly IProcessRunner _runner = runner ?? new WinProcessRunner();
    private readonly Lock _taskLock = new();
    private (DateTime At, List<StartupItem> Items)? _taskCache;

    private sealed record Source(string Prefix, RegistryHive Hive, string ApprovedSub, StartupSource Kind, string? RunKey, Func<string?>? Folder);

    private sealed record OnceSource(string Prefix, RegistryHive Hive, string Key, string ParkSub, StartupSource Kind);

    private static readonly Source[] Sources =
    [
        new("run:hkcu:", RegistryHive.CurrentUser, "Run", StartupSource.RunKeyUser, RunPath, null),
        new("run:hklm:", RegistryHive.LocalMachine, "Run", StartupSource.RunKeyMachine, RunPath, null),
        new("run:hklm32:", RegistryHive.LocalMachine, "Run32", StartupSource.RunKeyMachine, Run32Path, null),
        new("folder:user:", RegistryHive.CurrentUser, "StartupFolder", StartupSource.StartupFolderUser, null,
            () => Environment.GetFolderPath(Environment.SpecialFolder.Startup)),
        new("folder:all:", RegistryHive.LocalMachine, "StartupFolder", StartupSource.StartupFolderAll, null,
            () => Environment.GetFolderPath(Environment.SpecialFolder.CommonStartup)),
    ];

    private static readonly OnceSource[] OnceSources =
    [
        new("runonce:hkcu:", RegistryHive.CurrentUser, RunOncePath, "RunOnce", StartupSource.RunKeyUser),
        new("runonce:hklm:", RegistryHive.LocalMachine, RunOncePath, "RunOnce", StartupSource.RunKeyMachine),
        new("runonce:hklm32:", RegistryHive.LocalMachine, RunOnce32Path, "RunOnce32", StartupSource.RunKeyMachine),
    ];

    public IReadOnlyList<StartupItem> List()
    {
        var items = new List<StartupItem>();
        foreach (var src in Sources)
        {
            if (src.RunKey is not null) ListRunKey(src, items);
            else ListFolder(src, items);
        }
        foreach (var once in OnceSources) ListRunOnce(once, items);
        items.AddRange(Tasks());
        return items;
    }

    public void SetEnabled(string id, bool enabled)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        if (id.StartsWith(TaskUserPrefix, StringComparison.Ordinal) || id.StartsWith(TaskMachinePrefix, StringComparison.Ordinal))
        {
            SetTaskEnabled(id, enabled);
            return;
        }
        foreach (var once in OnceSources)
        {
            if (!id.StartsWith(once.Prefix, StringComparison.Ordinal)) continue;
            var valueName = id[once.Prefix.Length..];
            if (valueName.Length == 0 || valueName.Contains('\\')) break;
            MoveRunOnce(once, valueName, putBack: enabled);
            return;
        }

        var (src, name) = ParseId(id);
        using var root = RegistryKey.OpenBaseKey(src.Hive, RegistryView.Registry64);
        using var key = root.CreateSubKey(ApprovedPath + src.ApprovedSub, writable: true)
            ?? throw new InvalidOperationException("Could not open the StartupApproved key.");
        var data = new byte[12];
        data[0] = enabled ? (byte)0x02 : (byte)0x03;
        if (!enabled) BitConverter.TryWriteBytes(data.AsSpan(4), DateTime.UtcNow.ToFileTimeUtc());
        key.SetValue(name, data, RegistryValueKind.Binary);
    }

    // ---------- Run keys and Startup folders ----------

    private static void ListRunKey(Source src, List<StartupItem> items)
    {
        using var root = RegistryKey.OpenBaseKey(src.Hive, RegistryView.Registry64);
        using var run = root.OpenSubKey(src.RunKey!, writable: false);
        if (run is null) return;
        foreach (var valueName in run.GetValueNames())
        {
            if (string.IsNullOrEmpty(valueName)) continue; // the (Default) value is not a startup entry
            if (run.GetValue(valueName, null, RegistryValueOptions.DoNotExpandEnvironmentNames) is not string cmd || string.IsNullOrWhiteSpace(cmd)) continue;
            items.Add(new StartupItem(src.Prefix + valueName, valueName, Publisher(ExePath(cmd)), cmd, src.Kind,
                IsApproved(root, src.ApprovedSub, valueName), null));
        }
    }

    private static void ListFolder(Source src, List<StartupItem> items)
    {
        var folder = src.Folder!();
        if (string.IsNullOrEmpty(folder) || !Directory.Exists(folder)) return;
        using var root = RegistryKey.OpenBaseKey(src.Hive, RegistryView.Registry64);
        IEnumerable<string> files;
        try { files = Directory.EnumerateFiles(folder).ToList(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return; }
        foreach (var file in files)
        {
            var fileName = Path.GetFileName(file);
            if (fileName.Equals("desktop.ini", StringComparison.OrdinalIgnoreCase)) continue;
            var publisher = Path.GetExtension(file).Equals(".exe", StringComparison.OrdinalIgnoreCase) ? Publisher(file) : null;
            items.Add(new StartupItem(src.Prefix + fileName, Path.GetFileNameWithoutExtension(fileName), publisher, file, src.Kind,
                IsApproved(root, src.ApprovedSub, fileName), null));
        }
    }

    /// <summary>Missing value = enabled (Windows writes one only after the first change).</summary>
    private static bool IsApproved(RegistryKey root, string approvedSub, string name)
    {
        using var key = root.OpenSubKey(ApprovedPath + approvedSub, writable: false);
        return key?.GetValue(name) is not byte[] { Length: > 0 } data || (data[0] & 1) == 0;
    }

    private static (Source Src, string Name) ParseId(string id)
    {
        foreach (var s in Sources)
        {
            if (!id.StartsWith(s.Prefix, StringComparison.Ordinal)) continue;
            var name = id[s.Prefix.Length..];
            if (name.Length == 0 || name.Contains('\\')) break;
            return (s, name);
        }
        throw new ArgumentException($"Unknown startup item id '{id}'.", nameof(id));
    }

    // ---------- RunOnce ----------

    /// <summary>Live RunOnce values are listed as enabled; values Spruce removed (parked) as disabled, so they can be
    /// put back. A name that is in both places is listed once, live.</summary>
    private static void ListRunOnce(OnceSource src, List<StartupItem> items)
    {
        try
        {
            using var root = RegistryKey.OpenBaseKey(src.Hive, RegistryView.Registry64);
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var (path, enabled) in new[] { (src.Key, true), (ParkPath + src.ParkSub, false) })
            {
                using var key = root.OpenSubKey(path, writable: false);
                if (key is null) continue;
                foreach (var valueName in key.GetValueNames())
                {
                    if (string.IsNullOrEmpty(valueName) || !seen.Add(valueName)) continue;
                    if (key.GetValue(valueName, null, RegistryValueOptions.DoNotExpandEnvironmentNames) is not string cmd || string.IsNullOrWhiteSpace(cmd)) continue;
                    // "!" (run again if it fails) and "*" (also in Safe Mode) are flags, not part of the name.
                    items.Add(new StartupItem(src.Prefix + valueName, valueName.TrimStart('!', '*'), Publisher(ExePath(cmd)), cmd, src.Kind, enabled, null));
                }
            }
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException) { }
    }

    /// <summary>Removes (parks) or puts back one RunOnce value. Already where it should be: nothing to do.</summary>
    private static void MoveRunOnce(OnceSource src, string valueName, bool putBack)
    {
        var (fromPath, toPath) = putBack ? (ParkPath + src.ParkSub, src.Key) : (src.Key, ParkPath + src.ParkSub);
        using var root = RegistryKey.OpenBaseKey(src.Hive, RegistryView.Registry64);
        using var from = root.OpenSubKey(fromPath, writable: true);
        var value = from?.GetValue(valueName, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
        if (from is null || value is null)
        {
            using var there = root.OpenSubKey(toPath, writable: false);
            if (there?.GetValue(valueName) is not null) return;
            throw new InvalidOperationException($"The run-once entry '{valueName}' is no longer there.");
        }
        var kind = from.GetValueKind(valueName);
        using (var to = root.CreateSubKey(toPath, writable: true)
                        ?? throw new InvalidOperationException("Could not open the run-once key."))
        {
            to.SetValue(valueName, value, kind);
        }
        from.DeleteValue(valueName, throwOnMissingValue: false);
    }

    // ---------- scheduled tasks ----------

    private List<StartupItem> Tasks()
    {
        lock (_taskLock)
        {
            if (_taskCache is { } c && DateTime.UtcNow - c.At < TaskCacheLife) return c.Items;
        }
        List<StartupItem> items;
        try
        {
            // schtasks writes the console's code page (or UTF-16), not UTF-8: the real runner decodes it as such, so task
            // paths and user names with non-ASCII characters stay intact (a garbled path can't be changed later).
            var r = Schtasks(["/Query", "/XML"]);
            // Folders this account can't read make schtasks report an error but still print the rest.
            items = ParseTasks(r.StdOut, CurrentUser());
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or System.ComponentModel.Win32Exception or TimeoutException)
        {
            items = [];
        }
        lock (_taskLock) _taskCache = (DateTime.UtcNow, items);
        return items;
    }

    private void SetTaskEnabled(string id, bool enabled)
    {
        var machine = id.StartsWith(TaskMachinePrefix, StringComparison.Ordinal);
        var path = id[(machine ? TaskMachinePrefix : TaskUserPrefix).Length..];
        if (!IsShownTaskPath(path))
            throw new ArgumentException($"Unknown startup item id '{id}'.", nameof(id));
        lock (_taskLock) _taskCache = null;
        if (Spruce.Core.Catalog.CriticalTargets.TaskRefusal(path, enabled) is { } refused)
            throw new InvalidOperationException($"{path}: {refused}");
        var r = Schtasks(["/Change", "/TN", path, enabled ? "/ENABLE" : "/DISABLE"]);
        if (r.ExitCode == 0) return;
        // A task of another account or of the system: schtasks says "Access is denied" (in the UI language).
        if (machine) throw new UnauthorizedAccessException($"schtasks /Change {path} failed ({r.ExitCode}): {r.StdErr.Trim()}");
        throw new InvalidOperationException($"schtasks /Change {path} failed ({r.ExitCode}): {r.StdErr.Trim()}");
    }

    /// <summary>schtasks with its output decoded in the console's encoding (the real runner), not as UTF-8.</summary>
    private ProcessResult Schtasks(string[] args) => Sync.Run(() => _runner is WinProcessRunner win
        ? win.RunConsoleAsync(WinPaths.Schtasks, args, SchtasksTimeout, CancellationToken.None)
        : _runner.RunAsync(WinPaths.Schtasks, args, SchtasksTimeout, CancellationToken.None));

    /// <summary>The signed-in account as schtasks may write it in a task's UserId: its SID, DOMAIN\name or name.</summary>
    internal sealed record Account(string? Sid, string? QualifiedName)
    {
        public bool Matches(string? userId)
        {
            if (string.IsNullOrWhiteSpace(userId)) return false;
            userId = userId.Trim();
            if (Sid is not null && userId.Equals(Sid, StringComparison.OrdinalIgnoreCase)) return true;
            if (QualifiedName is null) return false;
            if (userId.Equals(QualifiedName, StringComparison.OrdinalIgnoreCase)) return true;
            var slash = QualifiedName.IndexOf('\\');
            return slash >= 0 && !userId.Contains('\\') && userId.Equals(QualifiedName[(slash + 1)..], StringComparison.OrdinalIgnoreCase);
        }
    }

    private static Account CurrentUser()
    {
        try
        {
            using var me = WindowsIdentity.GetCurrent();
            return new Account(me.User?.Value, me.Name);
        }
        catch (System.Security.SecurityException) { return new Account(null, null); }
    }

    [GeneratedRegex(@"<!--\s*(\\[^\r\n]*?)\s*-->\s*(<Task\b.*?</Task>)", RegexOptions.Singleline)]
    private static partial Regex TaskBlock();

    /// <summary>Startup tasks from <c>schtasks /Query /XML</c> output: each task's XML follows a comment with its path.
    /// Kept: a logon or boot trigger, not under \Microsoft\, not authored by Microsoft, with a program to start.</summary>
    internal static List<StartupItem> ParseTasks(string output, Account me)
    {
        var items = new List<StartupItem>();
        // Stray NULs (UTF-16 output read by a runner that decoded it as UTF-8) are dropped; the markup is ASCII.
        output = output.Replace("\0", "", StringComparison.Ordinal);
        var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null };
        foreach (Match m in TaskBlock().Matches(output))
        {
            var path = m.Groups[1].Value.Trim();
            if (!IsShownTaskPath(path)) continue;
            XElement task;
            try
            {
                using var reader = XmlReader.Create(new StringReader(m.Groups[2].Value), settings);
                task = XElement.Load(reader);
            }
            catch (XmlException) { continue; }

            var author = task.Element(TaskNs + "RegistrationInfo")?.Element(TaskNs + "Author")?.Value;
            if (author is not null && author.Contains("Microsoft", StringComparison.OrdinalIgnoreCase)) continue;
            var triggers = task.Element(TaskNs + "Triggers");
            if (triggers is null || !triggers.Elements().Any(t => t.Name == TaskNs + "LogonTrigger" || t.Name == TaskNs + "BootTrigger")) continue;
            var exec = task.Element(TaskNs + "Actions")?.Elements(TaskNs + "Exec").FirstOrDefault();
            var command = exec?.Element(TaskNs + "Command")?.Value.Trim();
            if (string.IsNullOrEmpty(command)) continue;
            var args = exec!.Element(TaskNs + "Arguments")?.Value.Trim();

            var enabledText = task.Element(TaskNs + "Settings")?.Element(TaskNs + "Enabled")?.Value;
            var enabled = enabledText is null || !enabledText.Trim().Equals("false", StringComparison.OrdinalIgnoreCase);
            var principal = task.Element(TaskNs + "Principals")?.Elements(TaskNs + "Principal").FirstOrDefault();
            var highest = string.Equals(principal?.Element(TaskNs + "RunLevel")?.Value.Trim(), "HighestAvailable", StringComparison.OrdinalIgnoreCase);
            var mine = principal?.Element(TaskNs + "GroupId") is null && me.Matches(principal?.Element(TaskNs + "UserId")?.Value) && !highest;

            var name = path[(path.LastIndexOf('\\') + 1)..];
            var line = string.IsNullOrEmpty(args) ? Quote(command) : Quote(command) + " " + args;
            var publisher = Publisher(ExePath(command)) ?? (string.IsNullOrWhiteSpace(author) ? null : author.Trim());
            items.Add(new StartupItem((mine ? TaskUserPrefix : TaskMachinePrefix) + path, name, publisher, line,
                StartupSource.ScheduledTaskLogon, enabled, null));
        }
        return items;
    }

    /// <summary>A full task path outside \Microsoft\ that schtasks can take as one argument.</summary>
    internal static bool IsShownTaskPath(string path) =>
        path.Length is > 1 and <= 512 && path[0] == '\\' && !path.Contains('"') && !path.EndsWith('\\')
        && !path.StartsWith(@"\Microsoft\", StringComparison.OrdinalIgnoreCase);

    private static string Quote(string exe) => exe.Contains(' ') && !exe.StartsWith('"') ? $"\"{exe}\"" : exe;

    // ---------- shared ----------

    /// <summary>Executable part of a command line: the quoted first token, or everything up to the first ".exe".</summary>
    internal static string? ExePath(string command)
    {
        var cmd = Environment.ExpandEnvironmentVariables(command.Trim());
        if (cmd.StartsWith('"'))
        {
            var end = cmd.IndexOf('"', 1);
            return end > 1 ? cmd[1..end] : null;
        }
        var exe = cmd.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
        if (exe > 0) return cmd[..(exe + 4)];
        var space = cmd.IndexOf(' ');
        return space > 0 ? cmd[..space] : cmd;
    }

    internal static string? Publisher(string? exe)
    {
        if (string.IsNullOrWhiteSpace(exe)) return null;
        try
        {
            if (!Path.IsPathFullyQualified(exe) || !File.Exists(exe)) return null;
            var company = FileVersionInfo.GetVersionInfo(exe).CompanyName;
            return string.IsNullOrWhiteSpace(company) ? null : company.Trim();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException) { return null; }
    }
}
