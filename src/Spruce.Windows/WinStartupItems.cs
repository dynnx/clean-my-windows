using System.Diagnostics;
using System.Runtime.Versioning;
using Microsoft.Win32;
using Spruce.Core.Abstractions;

namespace Spruce.Windows;

/// <summary>
/// Startup programs from the Run keys and the Startup folders, switched on and off with the same mechanism Task
/// Manager and Settings › Apps › Startup use: a 12-byte REG_BINARY under
/// ...\Explorer\StartupApproved\{Run|Run32|StartupFolder}. Byte 0 even (02/06) = enabled, odd (03/07) = disabled;
/// bytes 4..11 = FILETIME of the change. The Run entry itself is never touched, so the change is fully reversible.
/// </summary>
/// <remarks>
/// Ids: run:hkcu:&lt;value&gt;, run:hklm:&lt;value&gt;, run:hklm32:&lt;value&gt;, folder:user:&lt;file&gt;, folder:all:&lt;file&gt;.
/// HKCU and the user Startup folder are the current account's, so list/switch user items from the signed-in user's
/// process; machine items (HKLM, all-users folder) need admin to switch.
/// Scheduled-task and Store-app startup entries are not listed yet.
/// </remarks>
[SupportedOSPlatform("windows10.0.19041.0")]
public sealed class WinStartupItems : IStartupItems
{
    private const string RunPath = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run";
    private const string Run32Path = @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Run";
    private const string ApprovedPath = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\";

    private sealed record Source(string Prefix, RegistryHive Hive, string ApprovedSub, StartupSource Kind, string? RunKey, Func<string?>? Folder);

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

    public IReadOnlyList<StartupItem> List()
    {
        var items = new List<StartupItem>();
        foreach (var src in Sources)
        {
            if (src.RunKey is not null) ListRunKey(src, items);
            else ListFolder(src, items);
        }
        return items;
    }

    public void SetEnabled(string id, bool enabled)
    {
        var (src, name) = ParseId(id);
        using var root = RegistryKey.OpenBaseKey(src.Hive, RegistryView.Registry64);
        using var key = root.CreateSubKey(ApprovedPath + src.ApprovedSub, writable: true)
            ?? throw new InvalidOperationException("Could not open the StartupApproved key.");
        var data = new byte[12];
        data[0] = enabled ? (byte)0x02 : (byte)0x03;
        if (!enabled) BitConverter.TryWriteBytes(data.AsSpan(4), DateTime.UtcNow.ToFileTimeUtc());
        key.SetValue(name, data, RegistryValueKind.Binary);
    }

    // ---------- helpers ----------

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
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        foreach (var s in Sources)
        {
            if (!id.StartsWith(s.Prefix, StringComparison.Ordinal)) continue;
            var name = id[s.Prefix.Length..];
            if (name.Length == 0 || name.Contains('\\')) break;
            return (s, name);
        }
        throw new ArgumentException($"Unknown startup item id '{id}'.", nameof(id));
    }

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
