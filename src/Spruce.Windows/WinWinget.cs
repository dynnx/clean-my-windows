using System.Runtime.Versioning;
using System.Text.RegularExpressions;
using Spruce.Core.Abstractions;

namespace Spruce.Windows;

/// <summary>
/// winget through its command line. Upgrades are read from "winget upgrade --include-unknown". That table is meant
/// for people (localised headers, truncated names, padded by display width), so rows are parsed from the right:
/// the source column is a fixed, unlocalised word (winget / msstore), and Id, Version and Available never contain
/// spaces (except a "&lt; " prefix on unknown-range versions), so everything left of the Id is the name.
/// </summary>
/// <remarks>winget is per user (an App Execution Alias in %LOCALAPPDATA%\Microsoft\WindowsApps); it is not available
/// to LocalSystem, so run this in the signed-in user's process.</remarks>
[SupportedOSPlatform("windows10.0.19041.0")]
public sealed partial class WinWinget(IProcessRunner runner) : IWinget
{
    private static readonly string[] CommonArgs = ["--accept-source-agreements", "--disable-interactivity"];
    private static readonly HashSet<string> KnownSources = new(StringComparer.Ordinal) { "winget", "msstore" };

    private readonly Lazy<bool> _available = new(() => Detect(runner));

    public bool IsAvailable => _available.Value;

    public async Task<IReadOnlyList<WingetPackage>> ListUpgradesAsync(CancellationToken ct)
    {
        var exe = Locate();
        if (exe is null) return [];
        var r = await runner.RunAsync(exe, ["upgrade", "--include-unknown", .. CommonArgs], TimeSpan.FromMinutes(3), ct).ConfigureAwait(false);
        // Exit code is non-zero when there is nothing to upgrade on some versions; parse whatever came back.
        return ParseTable(r.StdOut);
    }

    public Task<bool> UpgradeAsync(string id, IProgress<double>? progress, CancellationToken ct) => RunPackageCommand("upgrade", id, progress, ct);

    public Task<bool> InstallAsync(string id, IProgress<double>? progress, CancellationToken ct) => RunPackageCommand("install", id, progress, ct);

    private async Task<bool> RunPackageCommand(string verb, string id, IProgress<double>? progress, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(id) || !PackageIdRegex().IsMatch(id)) throw new ArgumentException($"Invalid winget id '{id}'.", nameof(id));
        var exe = Locate();
        if (exe is null) return false;
        progress?.Report(0);
        var r = await runner.RunAsync(exe,
            [verb, "--id", id, "--exact", "--silent", "--accept-package-agreements", .. CommonArgs],
            TimeSpan.FromMinutes(30), ct).ConfigureAwait(false);
        progress?.Report(1);
        return r.ExitCode == 0;
    }

    // ---------- parsing ----------

    /// <summary>Parses every table in winget's output (the main list and the "require explicit targeting" list).</summary>
    internal static List<WingetPackage> ParseTable(string output)
    {
        var result = new List<WingetPackage>();
        var lines = CleanLines(output);
        var inTable = false;
        foreach (var line in lines)
        {
            if (IsSeparator(line)) { inTable = true; continue; }
            // Headers, footers ("3 upgrades available.") and notes never end in a source name, so they fall out here.
            if (inTable && TryParseRow(line) is { } pkg) result.Add(pkg);
        }
        return result.DistinctBy(p => p.Id, StringComparer.OrdinalIgnoreCase).ToList();
    }

    internal static WingetPackage? TryParseRow(string line)
    {
        var t = line.Split(' ', StringSplitOptions.RemoveEmptyEntries).ToList();
        if (t.Count < 5) return null;
        var source = t[^1];
        if (!KnownSources.Contains(source)) return null;
        var available = t[^2];
        var idx = t.Count - 3;
        var version = t[idx];
        if (idx - 1 >= 0 && t[idx - 1] is "<" or ">") { version = t[idx - 1] + " " + version; idx--; }
        var idIndex = idx - 1;
        if (idIndex < 1) return null; // need at least one name token
        var id = t[idIndex];
        if (!PackageIdRegex().IsMatch(id)) return null;
        var name = string.Join(' ', t.Take(idIndex)).TrimEnd('…').Trim();
        return new WingetPackage(id, name, version, available, source);
    }

    private static List<string> CleanLines(string output)
    {
        var list = new List<string>();
        foreach (var raw in output.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n'))
        {
            var line = raw;
            var cr = line.LastIndexOf('\r');
            if (cr >= 0) line = line[(cr + 1)..];          // progress spinners redraw with \r
            line = AnsiRegex().Replace(line, "");
            list.Add(line.TrimEnd());
        }
        return list;
    }

    private static bool IsSeparator(string line)
    {
        var s = line.Trim();
        return s.Length >= 10 && s.All(c => c == '-' || c == '─');
    }

    // ---------- locating winget ----------

    internal static string? Locate()
    {
        var alias = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Microsoft", "WindowsApps", "winget.exe");
        if (File.Exists(alias)) return alias;
        foreach (var dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            try
            {
                if (!Path.IsPathFullyQualified(dir)) continue; // never pick up winget.exe from a relative PATH entry
                var candidate = Path.Combine(dir, "winget.exe");
                if (File.Exists(candidate)) return candidate;
            }
            catch (ArgumentException) { }
        }
        return null;
    }

    private static bool Detect(IProcessRunner runner)
    {
        var exe = Locate();
        if (exe is null) return false;
        try
        {
            var r = Sync.Run(() => runner.RunAsync(exe, ["--version"], TimeSpan.FromSeconds(20), CancellationToken.None));
            return r.ExitCode == 0 && r.StdOut.TrimStart().StartsWith('v');
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException) { return false; }
    }

    // winget ids: Publisher.Package(.Sub), or a 12-char Store product id. No spaces, no quotes.
    [GeneratedRegex(@"^[A-Za-z0-9][A-Za-z0-9.\-_+]{0,127}$")]
    internal static partial Regex PackageIdRegex();

    [GeneratedRegex(@"\x1B\[[0-9;?]*[A-Za-z]")]
    private static partial Regex AnsiRegex();
}
