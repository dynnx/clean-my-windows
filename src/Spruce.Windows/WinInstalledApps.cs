using System.Diagnostics;
using System.Globalization;
using System.Runtime.Versioning;
using System.Text.RegularExpressions;
using Microsoft.Win32;
using Spruce.Core.Abstractions;
using Windows.Management.Deployment;

namespace Spruce.Windows;

/// <summary>
/// Installed programs: the Uninstall keys (HKLM 64-bit, HKLM WOW6432Node, HKCU) plus the current account's Store apps.
/// System components, updates and hotfixes are skipped. Uninstall runs the app's own uninstaller (quiet string first);
/// MSI products always go through msiexec /x {GUID} /qb /norestart.
/// Leftovers are only looked for once the app is really gone, and only as folders named exactly like the app, or like
/// the publisher when no other installed app shares that publisher, under the five standard roots.
/// </summary>
/// <remarks>Ids: win32:&lt;HKLM|HKLM32|HKCU&gt;:&lt;subkey&gt;, store:&lt;PackageFullName&gt;.
/// Interactive uninstallers show their own windows, so call UninstallAsync from the signed-in user's session
/// (never from the LocalSystem helper, where the window would be invisible in session 0).</remarks>
[SupportedOSPlatform("windows10.0.19041.0")]
public sealed partial class WinInstalledApps(IFileSystem files) : IInstalledApps
{
    private const string UninstallPath = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall";
    private static readonly TimeSpan UninstallTimeout = TimeSpan.FromMinutes(30);
    private static readonly TimeSpan KeyGoneWait = TimeSpan.FromMinutes(2);
    private static readonly HashSet<string> UpdateReleaseTypes = new(StringComparer.OrdinalIgnoreCase)
        { "Security Update", "Update Rollup", "Hotfix", "Update", "ServicePack" };

    /// <summary>Folder names never offered as leftovers, even if an app or publisher has that exact name.</summary>
    private static readonly HashSet<string> SharedFolderNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "Microsoft", "Microsoft Corporation", "Windows", "Windows NT", "Common Files", "Packages", "Programs", "Temp",
        "Microsoft.NET", "dotnet", "Intel", "Intel Corporation", "NVIDIA", "NVIDIA Corporation", "AMD",
        "Advanced Micro Devices, Inc.", "Realtek", "Google", "Mozilla", "Apple", "Apple Inc.", "Adobe", "Package Cache",
        "Installer", "WindowsApps", "Windows Defender", "Windows Mail", "Windows Media Player", "Windows Photo Viewer",
        "Windows Security", "Internet Explorer", "Start Menu", "Desktop", "Documents", "Downloads", "Steam", "Epic Games",
        "Spruce", "Clean My Windows", "Oracle", "Java", "Python", "Git", "NuGet", "npm", "Comms", "ConnectedDevicesPlatform", "CrashDumps",
        "D3DSCache", "PeerDistRepub", "SoftwareDistribution", "ssh", "regid.1991-06.com.microsoft", "USOShared", "USOPrivate",
    };

    private sealed record UninstallKey(string Tag, RegistryHive Hive, RegistryView View);

    private static readonly UninstallKey[] Keys =
    [
        new("HKLM", RegistryHive.LocalMachine, RegistryView.Registry64),
        new("HKLM32", RegistryHive.LocalMachine, RegistryView.Registry32),
        new("HKCU", RegistryHive.CurrentUser, RegistryView.Registry64),
    ];

    public IReadOnlyList<InstalledApp> List()
    {
        var apps = new List<InstalledApp>();
        foreach (var k in Keys) ReadUninstallKey(k, apps);
        apps.AddRange(StoreApps());
        return apps;
    }

    public async Task<bool> UninstallAsync(InstalledApp app, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(app);
        if (app.Kind == InstalledAppKind.Store) return await UninstallStoreAsync(app, ct).ConfigureAwait(false);

        var (keyInfo, subKey) = ParseWin32Id(app.Id);
        var command = PickCommand(app, subKey) ?? throw new InvalidOperationException($"{app.Name} has no uninstall command.");
        var (exe, arguments) = command;
        var psi = new ProcessStartInfo
        {
            FileName = exe,
            Arguments = arguments, // the app's own registered argument string, passed verbatim, never through a shell
            UseShellExecute = false,
            WorkingDirectory = Path.GetDirectoryName(exe) is { Length: > 0 } d && Directory.Exists(d) ? d : Environment.SystemDirectory,
        };
        using var p = Process.Start(psi) ?? throw new InvalidOperationException($"Could not start {exe}.");
        using (var cts = CancellationTokenSource.CreateLinkedTokenSource(ct))
        {
            cts.CancelAfter(UninstallTimeout);
            try { await p.WaitForExitAsync(cts.Token).ConfigureAwait(false); }
            catch (OperationCanceledException)
            {
                // Never kill an uninstaller halfway (that is how PCs end up with half-removed apps); just stop waiting.
                ct.ThrowIfCancellationRequested();
                return false;
            }
        }

        // Many uninstallers (NSIS, Inno) hand off to a temp copy and exit at once, so the exit code alone means little.
        // The honest test is whether the app's Uninstall key is gone. 3010/1641 = MSI success, reboot needed.
        var deadline = DateTime.UtcNow + KeyGoneWait;
        while (UninstallKeyExists(keyInfo, subKey))
        {
            if (p.ExitCode is not (0 or 3010 or 1641) || DateTime.UtcNow > deadline) return false;
            await Task.Delay(2000, ct).ConfigureAwait(false);
        }
        return true;
    }

    public IReadOnlyList<Leftover> FindLeftovers(InstalledApp app)
    {
        ArgumentNullException.ThrowIfNull(app);
        var result = new List<Leftover>();
        var installed = List();

        if (app.Kind == InstalledAppKind.Store)
        {
            if (installed.Any(a => a.Id == app.Id)) return [];
            var family = FamilyNameFromFullName(app.Id["store:".Length..]);
            if (family is not null)
            {
                var data = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Packages", family);
                if (Directory.Exists(data) && !IsReparse(data)) result.Add(new Leftover(data, LeftoverKind.Folder, FolderSize(data)));
            }
            return result;
        }

        var (keyInfo, subKey) = ParseWin32Id(app.Id);
        var keyStillThere = UninstallKeyExists(keyInfo, subKey);
        if (keyStillThere)
        {
            // Still installed, unless the key is an orphan: its uninstaller and install folder are both gone.
            var exe = app.UninstallCommand is { } c && SplitCommand(c) is { } sc ? sc.Exe : null;
            // An app installed on a drive that is unplugged right now looks exactly like an orphan: treat it as installed.
            var location = string.IsNullOrWhiteSpace(app.InstallLocation) ? null : Environment.ExpandEnvironmentVariables(app.InstallLocation);
            var orphan = exe is not null && DriveIsPresent(exe) && !File.Exists(exe) &&
                         (location is null || (DriveIsPresent(location) && !Directory.Exists(location)));
            if (!orphan) return [];
            result.Add(new Leftover($@"{(keyInfo.Hive == RegistryHive.CurrentUser ? "HKCU" : "HKLM")}\{KeyPathFor(keyInfo)}\{subKey}", LeftoverKind.RegistryKey, 0));
        }

        var others = installed.Where(a => a.Id != app.Id).ToList();
        var otherLocations = others.Select(a => a.InstallLocation).Where(l => !string.IsNullOrWhiteSpace(l))
            .Select(l => Environment.ExpandEnvironmentVariables(l!).TrimEnd('\\') + "\\").ToList();
        var publisherShared = !string.IsNullOrWhiteSpace(app.Publisher) &&
                              others.Any(a => string.Equals(a.Publisher?.Trim(), app.Publisher.Trim(), StringComparison.OrdinalIgnoreCase));

        var candidates = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var root in LeftoverRoots())
        {
            if (!Directory.Exists(root)) continue;
            if (Usable(app.Name)) candidates.Add(Path.Combine(root, app.Name.Trim()));
            if (Usable(app.Publisher))
            {
                var pub = Path.Combine(root, app.Publisher!.Trim());
                if (Usable(app.Name)) candidates.Add(Path.Combine(pub, app.Name.Trim()));
                // The whole publisher folder only when it holds nothing but this app's own folder: portable or
                // unregistered apps from the same publisher (save games, profiles) live there too.
                if (!publisherShared && Usable(app.Name) && HoldsOnly(pub, app.Name.Trim())) candidates.Add(pub);
            }
        }
        if (!string.IsNullOrWhiteSpace(app.InstallLocation))
        {
            // Only root\Name or root\Publisher\Name (LeftoverGuard below): an orphaned entry pointing deep into AppData
            // (Microsoft\Protect, Google\Chrome\User Data) must never become a leftover.
            var loc = Environment.ExpandEnvironmentVariables(app.InstallLocation).Trim().TrimEnd('\\');
            if (LeftoverRoots().Any(r => IsStrictlyUnder(loc, r)) && Usable(Path.GetFileName(loc))) candidates.Add(loc);
        }

        var guard = new Spruce.Core.Cleanup.PathGuard(files);
        var roots = LeftoverRoots().Where(r => !string.IsNullOrEmpty(r)).ToList();
        foreach (var dir in candidates)
        {
            if (Spruce.Core.Cleanup.LeftoverGuard.Refusal(dir, roots, guard, SharedFolderNames.Contains) is not null) continue;
            if (!Directory.Exists(dir) || IsReparse(dir)) continue;
            var withSlash = dir.TrimEnd('\\') + "\\";
            // Shared check: never a folder that holds (or is inside) another installed app's folder.
            if (otherLocations.Any(o => o.StartsWith(withSlash, StringComparison.OrdinalIgnoreCase) || withSlash.StartsWith(o, StringComparison.OrdinalIgnoreCase)))
                continue;
            // A publisher folder already holding the app folder: offer only the outer one once.
            if (result.Any(r => r.Kind == LeftoverKind.Folder && withSlash.StartsWith(r.Path.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase)))
                continue;
            result.RemoveAll(r => r.Kind == LeftoverKind.Folder && (r.Path.TrimEnd('\\') + "\\").StartsWith(withSlash, StringComparison.OrdinalIgnoreCase));
            result.Add(new Leftover(dir, LeftoverKind.Folder, FolderSize(dir)));
        }
        return result;
    }

    /// <summary>True when the path's drive exists and is ready (a missing USB or network drive is not).</summary>
    private static bool DriveIsPresent(string path)
    {
        try
        {
            var root = Path.GetPathRoot(Path.GetFullPath(path));
            if (string.IsNullOrEmpty(root) || root.StartsWith(@"\\", StringComparison.Ordinal)) return false;
            return new DriveInfo(root).IsReady;
        }
        catch (Exception e) when (e is ArgumentException or IOException or UnauthorizedAccessException or NotSupportedException)
        {
            return false;
        }
    }

    /// <summary>True when <paramref name="dir"/> contains no files and no folder other than <paramref name="onlyChild"/>.</summary>
    private static bool HoldsOnly(string dir, string onlyChild)
    {
        try
        {
            if (!Directory.Exists(dir)) return false;
            return Directory.EnumerateFileSystemEntries(dir).All(e =>
                Directory.Exists(e) && string.Equals(Path.GetFileName(e), onlyChild, StringComparison.OrdinalIgnoreCase));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    // ---------- listing ----------

    private static void ReadUninstallKey(UninstallKey k, List<InstalledApp> apps)
    {
        using var root = RegistryKey.OpenBaseKey(k.Hive, k.View);
        using var uninstall = root.OpenSubKey(UninstallPath, writable: false);
        if (uninstall is null) return;
        foreach (var sub in uninstall.GetSubKeyNames())
        {
            try
            {
                using var key = uninstall.OpenSubKey(sub, writable: false);
                if (key is null) continue;
                if (key.GetValue("DisplayName") is not string name || string.IsNullOrWhiteSpace(name)) continue;
                if (key.GetValue("SystemComponent") is int sc && sc == 1) continue;
                if (key.GetValue("ParentKeyName") is string { Length: > 0 }) continue;
                if (key.GetValue("ReleaseType") is string rt && UpdateReleaseTypes.Contains(rt)) continue;
                if (KbRegex().IsMatch(sub)) continue;
                var uninstallCmd = key.GetValue("UninstallString") as string;
                var quiet = key.GetValue("QuietUninstallString") as string;
                if (string.IsNullOrWhiteSpace(uninstallCmd) && string.IsNullOrWhiteSpace(quiet)) continue; // nothing we could do
                long? size = key.GetValue("EstimatedSize") is int kb && kb > 0 ? kb * 1024L : null;
                apps.Add(new InstalledApp(
                    Id: $"win32:{k.Tag}:{sub}",
                    Name: name.Trim(),
                    Publisher: (key.GetValue("Publisher") as string)?.Trim() is { Length: > 0 } pub ? pub : null,
                    Version: key.GetValue("DisplayVersion") as string,
                    SizeBytes: size,
                    InstallDate: ParseInstallDate(key.GetValue("InstallDate") as string),
                    LastUsed: null,
                    Kind: InstalledAppKind.Win32,
                    UninstallCommand: uninstallCmd,
                    QuietUninstallCommand: quiet,
                    InstallLocation: key.GetValue("InstallLocation") as string is { Length: > 0 } il ? il.Trim().Trim('"') : null,
                    WingetId: null));
            }
            catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException) { }
        }
    }

    private static IEnumerable<InstalledApp> StoreApps()
    {
        foreach (var p in WinAppxPackages.FindForUser())
        {
            InstalledApp? app = null;
            try
            {
                if (p.IsFramework || p.IsResourcePackage || p.IsBundle) continue;
                if (p.SignatureKind == global::Windows.ApplicationModel.PackageSignatureKind.System) continue;
                var v = p.Id.Version;
                string? location = null;
                try { location = p.InstalledPath; } catch (FileNotFoundException) { }
                app = new InstalledApp(
                    Id: "store:" + p.Id.FullName,
                    Name: WinAppxPackages.SafeDisplayName(p) ?? p.Id.Name,
                    Publisher: SafePublisher(p),
                    Version: $"{v.Major}.{v.Minor}.{v.Build}.{v.Revision}",
                    SizeBytes: null,
                    InstallDate: p.InstalledDate == default ? null : p.InstalledDate.ToUniversalTime(),
                    LastUsed: null,
                    Kind: InstalledAppKind.Store,
                    UninstallCommand: null,
                    QuietUninstallCommand: null,
                    InstallLocation: location,
                    WingetId: null);
            }
            catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or UnauthorizedAccessException or FileNotFoundException) { }
            if (app is not null) yield return app;
        }
    }

    private static string? SafePublisher(global::Windows.ApplicationModel.Package p)
    {
        try { return string.IsNullOrWhiteSpace(p.PublisherDisplayName) ? null : p.PublisherDisplayName; }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or FileNotFoundException) { return null; }
    }

    // ---------- uninstall ----------

    private static async Task<bool> UninstallStoreAsync(InstalledApp app, CancellationToken ct)
    {
        var fullName = app.Id["store:".Length..];
        var name = fullName.Split('_')[0];
        if (WinAppxPackages.NeverRemove.Contains(name)) return false;
        var result = await new PackageManager().RemovePackageAsync(fullName).AsTask(ct).ConfigureAwait(false);
        return result.ExtendedErrorCode is null;
    }

    /// <summary>Quiet string first, else the normal one. Any msiexec /I or /X {GUID} becomes msiexec /x {GUID} /qb /norestart.</summary>
    private static (string Exe, string Args)? PickCommand(InstalledApp app, string subKey)
    {
        foreach (var cmd in new[] { app.QuietUninstallCommand, app.UninstallCommand })
        {
            if (string.IsNullOrWhiteSpace(cmd)) continue;
            if (cmd.Contains("msiexec", StringComparison.OrdinalIgnoreCase))
            {
                var guid = GuidRegex().Match(cmd);
                if (!guid.Success) guid = GuidRegex().Match(subKey);
                if (guid.Success) return (WinPaths.Msiexec, $"/x {guid.Value} /qb /norestart");
                continue;
            }
            if (SplitCommand(cmd) is { } split && File.Exists(split.Exe)) return split;
        }
        return null;
    }

    /// <summary>Splits a registered command line into a fully-qualified exe and its raw arguments.</summary>
    internal static (string Exe, string Args)? SplitCommand(string command)
    {
        var cmd = Environment.ExpandEnvironmentVariables(command.Trim());
        string exe, args;
        if (cmd.StartsWith('"'))
        {
            var end = cmd.IndexOf('"', 1);
            if (end <= 1) return null;
            exe = cmd[1..end];
            args = cmd[(end + 1)..].Trim();
        }
        else
        {
            var i = cmd.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
            if (i <= 0) return null;
            exe = cmd[..(i + 4)];
            args = cmd[(i + 4)..].Trim();
        }
        if (!Path.IsPathFullyQualified(exe)) exe = WinProcessRunner.Resolve(Path.GetFileName(exe)) is { } r && Path.IsPathFullyQualified(r) ? r : exe;
        return Path.IsPathFullyQualified(exe) ? (exe, args) : null;
    }

    // ---------- helpers ----------

    private static (UninstallKey Key, string Sub) ParseWin32Id(string id)
    {
        var parts = id.Split(':', 3);
        if (parts.Length != 3 || parts[0] != "win32") throw new ArgumentException($"Not a Win32 app id: {id}", nameof(id));
        var k = Keys.FirstOrDefault(x => x.Tag == parts[1]) ?? throw new ArgumentException($"Unknown hive tag in {id}", nameof(id));
        if (parts[2].Length == 0 || parts[2].Contains('\\')) throw new ArgumentException($"Bad key name in {id}", nameof(id));
        return (k, parts[2]);
    }

    private static bool UninstallKeyExists(UninstallKey k, string sub)
    {
        using var root = RegistryKey.OpenBaseKey(k.Hive, k.View);
        using var key = root.OpenSubKey(UninstallPath + "\\" + sub, writable: false);
        return key is not null;
    }

    private static string KeyPathFor(UninstallKey k) =>
        k.View == RegistryView.Registry32 ? @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall" : UninstallPath;

    private static IEnumerable<string> LeftoverRoots()
    {
        yield return Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        yield return Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
        yield return Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
        yield return Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        yield return Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
    }

    private static bool Usable(string? folderName)
    {
        if (string.IsNullOrWhiteSpace(folderName)) return false;
        var n = folderName.Trim();
        // Only dots and spaces ("...", ". . .") would collapse to the parent folder under Win32 path rules.
        if (n.Trim('.', ' ').Length == 0 || n.EndsWith('.')) return false;
        return n.Length >= 3 && n.IndexOfAny(Path.GetInvalidFileNameChars()) < 0 && !SharedFolderNames.Contains(n);
    }

    private static bool IsStrictlyUnder(string path, string root)
    {
        if (string.IsNullOrEmpty(root)) return false;
        var p = path.TrimEnd('\\') + "\\";
        var r = root.TrimEnd('\\') + "\\";
        return p.Length > r.Length && p.StartsWith(r, StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsReparse(string dir)
    {
        try { return (File.GetAttributes(dir) & FileAttributes.ReparsePoint) != 0; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return true; }
    }

    private long FolderSize(string dir)
    {
        long total = 0;
        foreach (var f in files.EnumerateFiles(dir, "*", recursive: true)) total += f.SizeBytes;
        return total;
    }

    private static DateTimeOffset? ParseInstallDate(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return null;
        return DateTime.TryParseExact(s.Trim(), "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out var d)
            ? new DateTimeOffset(d).ToUniversalTime()
            : null;
    }

    /// <summary>Name_Version_Arch_Resource_PublisherId → Name_PublisherId.</summary>
    internal static string? FamilyNameFromFullName(string fullName)
    {
        var parts = fullName.Split('_');
        return parts.Length == 5 && parts[0].Length > 0 && parts[4].Length > 0 ? parts[0] + "_" + parts[4] : null;
    }

    [GeneratedRegex(@"\{[0-9A-Fa-f]{8}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{12}\}")]
    private static partial Regex GuidRegex();

    [GeneratedRegex(@"^KB\d{6,8}", RegexOptions.IgnoreCase)]
    private static partial Regex KbRegex();
}
