using System.Runtime.Versioning;
using System.Text.RegularExpressions;
using Spruce.Core.Abstractions;
using Windows.ApplicationModel;
using Windows.Management.Deployment;

namespace Spruce.Windows;

/// <summary>
/// Store (Appx/MSIX) packages of the account this process runs as (PackageManager.FindPackagesForUser("")).
/// Removal is per user (RemovePackageAsync); "alsoDeprovision" also removes the provisioned copy so new accounts do
/// not get it (Remove-AppxProvisionedPackage -Online, admin). Reinstall goes through winget's msstore source with
/// a known Store product id.
/// </summary>
/// <remarks>Must run as the signed-in user for listing/removal/reinstall: from LocalSystem, "current user" is SYSTEM.
/// Deprovisioning needs admin.</remarks>
[SupportedOSPlatform("windows10.0.19041.0")]
public sealed partial class WinAppxPackages : IAppxPackages
{
    /// <summary>Never removed, whatever the catalog says (PLAN.md safety rule 4).</summary>
    internal static readonly HashSet<string> NeverRemove = new(StringComparer.OrdinalIgnoreCase)
    {
        "Microsoft.WindowsStore",
        "Microsoft.DesktopAppInstaller",
        "Microsoft.StorePurchaseApp",
        "Microsoft.SecHealthUI",
        "Microsoft.Windows.ShellExperienceHost",
        "Microsoft.Windows.StartMenuExperienceHost",
        "MicrosoftWindows.Client.CBS",
        "Microsoft.UI.Xaml.2.8",
        "Microsoft.VCLibs.140.00",
    };

    /// <summary>Package name → Microsoft Store product id, for reinstall through "winget install -s msstore".</summary>
    internal static readonly Dictionary<string, string> DefaultStoreIds = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Microsoft.BingNews"] = "9WZDNCRFHVFW",
        ["Microsoft.BingWeather"] = "9WZDNCRFJ3Q2",
        ["Microsoft.WindowsCalculator"] = "9WZDNCRFHVN5",
        ["Microsoft.MicrosoftSolitaireCollection"] = "9WZDNCRFHWD2",
        ["Microsoft.ZuneMusic"] = "9WZDNCRFJ3PT",
        ["Microsoft.ZuneVideo"] = "9WZDNCRFJ3P2",
        ["Microsoft.WindowsAlarms"] = "9WZDNCRFJ3PR",
        ["Microsoft.WindowsCamera"] = "9WZDNCRFJBBG",
        ["microsoft.windowscommunicationsapps"] = "9WZDNCRFHVQM",
        ["Microsoft.GetHelp"] = "9PKDZBMV1H3T",
        ["Microsoft.Paint"] = "9PCFS5B6T72H",
        ["Microsoft.ScreenSketch"] = "9MZ95KL8MR0L",
        ["Microsoft.WindowsNotepad"] = "9MSMLRH6LZF3",
        ["Microsoft.WindowsSoundRecorder"] = "9WZDNCRFHWKN",
        ["Microsoft.Windows.Photos"] = "9WZDNCRFJBH4",
        ["Microsoft.Todos"] = "9NBLGGH5R558",
        ["Microsoft.PowerAutomateDesktop"] = "9NFTCH6J7FHV",
        ["Microsoft.MicrosoftStickyNotes"] = "9NBLGGH4QGHW",
        ["Microsoft.GamingApp"] = "9MV0B5HZVK9Z",
        ["Microsoft.YourPhone"] = "9NMPJ99VJBWV",
        ["Clipchamp.Clipchamp"] = "9P1J8S7CCWWT",
        ["Microsoft.MicrosoftOfficeHub"] = "9WZDNCRD29V9",
        ["Microsoft.WindowsFeedbackHub"] = "9NBLGGH4R32N",
        ["Microsoft.WindowsMaps"] = "9WZDNCRDTBVB",
        ["MicrosoftCorporationII.QuickAssist"] = "9P7BP5VNWKX5",
    };

    private readonly IProcessRunner _runner;
    private readonly Dictionary<string, string> _storeIds;

    public WinAppxPackages(IProcessRunner runner, IReadOnlyDictionary<string, string>? extraStoreIds = null)
    {
        _runner = runner;
        _storeIds = new Dictionary<string, string>(DefaultStoreIds, StringComparer.OrdinalIgnoreCase);
        if (extraStoreIds is not null)
            foreach (var (k, v) in extraStoreIds) _storeIds[k] = v;
    }

    public IReadOnlyList<AppxPackage> ListInstalled()
    {
        var provisioned = ProvisionedNames();
        var list = new List<AppxPackage>();
        foreach (var p in FindForUser())
        {
            try
            {
                if (p.IsResourcePackage) continue;
                var name = p.Id.Name;
                list.Add(new AppxPackage(name, p.Id.FullName, SafeDisplayName(p), null, p.IsFramework, provisioned.Contains(name)));
            }
            catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or UnauthorizedAccessException or FileNotFoundException)
            {
                // A broken registration: skip it rather than fail the whole list.
            }
        }
        return list;
    }

    public void Remove(string name, bool alsoDeprovision)
    {
        ValidateName(name);
        if (NeverRemove.Contains(name)) throw new InvalidOperationException($"{name} is on the never-remove list.");

        var errors = new List<string>();
        foreach (var p in FindForUser().Where(p => string.Equals(p.Id.Name, name, StringComparison.OrdinalIgnoreCase)))
        {
            if (p.SignatureKind == PackageSignatureKind.System) { errors.Add($"{p.Id.FullName} is a system package"); continue; }
            var fullName = p.Id.FullName;
            try
            {
                var result = Sync.Run(() => new PackageManager().RemovePackageAsync(fullName).AsTask());
                if (result.ExtendedErrorCode is { } err) errors.Add($"{fullName}: {result.ErrorText} (0x{err.HResult:X8})");
            }
            catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or UnauthorizedAccessException)
            {
                errors.Add($"{fullName}: {ex.Message}");
            }
        }

        if (alsoDeprovision)
        {
            // name is validated to [A-Za-z0-9.-] above, so it cannot break out of the single-quoted string.
            var script = "$ErrorActionPreference='Stop'; $n='" + name + "'; " +
                         "Get-AppxProvisionedPackage -Online | Where-Object { $_.DisplayName -eq $n } | " +
                         "ForEach-Object { Remove-AppxProvisionedPackage -Online -PackageName $_.PackageName | Out-Null }";
            var r = Sync.Run(() => _runner.RunAsync(WinPaths.PowerShell,
                ["-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-Command", script],
                TimeSpan.FromMinutes(5), CancellationToken.None));
            if (r.ExitCode != 0) errors.Add($"deprovision: {r.StdErr.Trim()}");
        }

        if (errors.Count > 0) throw new InvalidOperationException($"Removing {name} failed: " + string.Join("; ", errors));
    }

    public async Task<bool> ReinstallAsync(string name, CancellationToken ct)
    {
        ValidateName(name);
        if (!_storeIds.TryGetValue(name, out var storeId) || !StoreIdRegex().IsMatch(storeId)) return false;
        var winget = WinWinget.Locate();
        if (winget is null) return false;
        var r = await _runner.RunAsync(winget,
            ["install", "--id", storeId, "--exact", "--source", "msstore", "--silent",
             "--accept-source-agreements", "--accept-package-agreements", "--disable-interactivity"],
            TimeSpan.FromMinutes(20), ct).ConfigureAwait(false);
        if (r.ExitCode == 0) return true;
        // winget reports "already installed" with a non-zero code; check the real state.
        return FindForUser().Any(p => string.Equals(p.Id.Name, name, StringComparison.OrdinalIgnoreCase));
    }

    // ---------- helpers shared with WinInstalledApps ----------

    internal static List<Package> FindForUser()
    {
        try { return new PackageManager().FindPackagesForUser(string.Empty).ToList(); }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or UnauthorizedAccessException) { return []; }
    }

    internal static string? SafeDisplayName(Package p)
    {
        try { var d = p.DisplayName; return string.IsNullOrWhiteSpace(d) ? null : d; }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or FileNotFoundException) { return null; }
    }

    private static HashSet<string> ProvisionedNames()
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            foreach (var p in new PackageManager().FindProvisionedPackages()) set.Add(p.Id.Name);
        }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or UnauthorizedAccessException)
        {
            // Needs admin; without it every package reports IsProvisioned = false.
        }
        return set;
    }

    internal static void ValidateName(string name)
    {
        if (string.IsNullOrWhiteSpace(name) || !PackageNameRegex().IsMatch(name))
            throw new ArgumentException($"Invalid package name '{name}'.", nameof(name));
    }

    [GeneratedRegex(@"^[A-Za-z0-9][A-Za-z0-9.\-]{1,127}$")]
    private static partial Regex PackageNameRegex();

    [GeneratedRegex(@"^[0-9A-Z]{12}$")]
    private static partial Regex StoreIdRegex();
}
