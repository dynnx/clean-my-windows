using System.Text.RegularExpressions;
using Spruce.Core.Abstractions;
using Spruce.Core.Catalog;

namespace Spruce.Catalog.Tests;

/// <summary>Catalogue rules added after the 2026-12-07 undo/helper safety reviews.</summary>
public sealed partial class CatalogSafetyTests
{
    private static readonly string Root = Path.Combine(AppContext.BaseDirectory, "catalog");
    private static readonly Lazy<CatalogBundle> Bundle = new(() => CatalogLoader.LoadDirectory(Root));
    private static IReadOnlyList<TweakDefinition> Tweaks => Bundle.Value.Tweaks;

    private static IEnumerable<(TweakDefinition Tweak, CommandStep Step)> Commands() =>
        Tweaks.SelectMany(t => t.Steps.OfType<CommandStep>().Select(s => (t, s)));

    private static bool IsPowerShell(CommandStep s) => s.File.EndsWith("powershell.exe", StringComparison.OrdinalIgnoreCase);

    /// <summary>Without a detect, turning a toggle on can't tell "already done" from "done by Spruce", and turning it
    /// off forces a fixed state (Teredo "default", Reserved Storage on) instead of leaving the user's own.</summary>
    [Fact]
    public void Toggle_commands_have_a_detect()
    {
        Assert.All(Commands().Where(x => x.Tweak.Kind == TweakKind.Toggle),
            x => Assert.True(x.Step.DetectArgs is { Count: > 0 }, $"{x.Tweak.Id}: toggle command needs detectArgs"));
    }

    /// <summary>Detect exit codes are 0 = on, 1 = off, anything else = can't tell. A PowerShell detect must have a way to
    /// say "can't tell" (exit 2) so a busy DISM or a failed read is never taken for "off".</summary>
    [Fact]
    public void PowerShell_detects_can_say_they_cannot_tell()
    {
        Assert.All(Commands().Where(x => x.Step.DetectArgs is not null && IsPowerShell(x.Step)), x =>
        {
            var script = x.Step.DetectArgs![^1];
            Assert.Contains("exit 2", script);
            Assert.DoesNotContain("SilentlyContinue", script, StringComparison.OrdinalIgnoreCase);
        });
    }

    [GeneratedRegex(@"(?<![\\'""\w.$-])(powercfg|icacls|reg|netsh|bcdedit|dism|sc|schtasks|takeown|cmd|wmic|fsutil|chkdsk|ipconfig|sfc|defrag|ie4uinit|cleanmgr|compact|vssadmin|wevtutil|bitsadmin|attrib|whoami|net|net1)(\.exe|\.com|\.bat|\.cmd)?(?=\s|;|$|\))",
        RegexOptions.IgnoreCase)]
    private static partial Regex BareProgram();

    /// <summary>The helper runs these scripts as SYSTEM. A bare program name is found through the machine PATH, so a PATH
    /// folder an ordinary user can write to (C:\Python311) would run their powercfg.exe. Programs are always called by
    /// full path: & (Join-Path $env:SystemRoot 'System32\x.exe').</summary>
    [Fact]
    public void PowerShell_scripts_never_call_programs_by_bare_name()
    {
        Assert.All(Commands().Where(x => IsPowerShell(x.Step)), x =>
        {
            foreach (var args in new[] { x.Step.Args, x.Step.UndoArgs, x.Step.DetectArgs })
            {
                if (args is null) continue;
                var m = BareProgram().Match(args[^1]);
                Assert.False(m.Success, $"{x.Tweak.Id}: calls \"{m.Value}\" by bare name");
            }
        });
    }

    [Fact]
    public void Bare_program_check_catches_the_patterns_it_is_for()
    {
        Assert.Matches(BareProgram(), "$o = powercfg /duplicatescheme x");
        Assert.Matches(BareProgram(), "icacls $p /deny x");
        Assert.Matches(BareProgram(), "reg.exe export x");
        Assert.DoesNotMatch(BareProgram(), "& (Join-Path $env:SystemRoot 'System32\\icacls.exe') $p");
        Assert.DoesNotMatch(BareProgram(), "Set-ReservedStorageState; Get-NetTeredoConfiguration");
    }

    /// <summary>Targets (registry value, key, service, task, Store app) that more than one toggle changes. The engine
    /// handles these (OFF leaves a value another tweak still holds, and never restores over a value it no longer owns),
    /// but each overlap must be a decision: add a new one here only after checking what turning either off does.</summary>
    private static readonly HashSet<string> KnownOverlaps = new(StringComparer.OrdinalIgnoreCase)
    {
        "appx|microsoft.copilot",
        "appx|microsoft.microsoftofficehub",
        @"reg|hkcu|software\microsoft\windows\currentversion\explorer\advanced|launchto",
        @"reg|hkcu|software\microsoft\windows\currentversion\storagesense\parameters\storagepolicy|01",
        @"reg|hkcu|software\microsoft\windows\currentversion\userprofileengagement|scoobesystemsettingenabled",
        @"reg|hklm|software\policies\microsoft\windows\windowsai|allowrecallenablement",
        @"reg|hklm|software\policies\microsoft\windows\windowsai|disableaidataanalysis",
        @"reg|hklm|software\policies\microsoft\windows\windowscopilot|turnoffwindowscopilot",
        @"reg|hklm|system\currentcontrolset\services\tcpip6\parameters|disabledcomponents",
        "svc|diagtrack",
        "svc|mapsbroker",
        "svc|sharedaccess",
    };

    private static string? Target(TweakStep s) => s switch
    {
        RegistryStep r => $"reg|{r.Hive}|{r.Path}|{r.Name}",
        RegistryKeyStep k => $"key|{k.Hive}|{k.Path}",
        ServiceStep v => $"svc|{v.Name}",
        ScheduledTaskStep t => $"task|{t.Path}",
        AppxStep a => $"appx|{a.Package}",
        _ => null,
    };

    [Fact]
    public void Toggles_that_change_the_same_thing_are_known_overlaps()
    {
        var overlaps = Tweaks.Where(t => t.Kind == TweakKind.Toggle)
            .SelectMany(t => t.Steps.Select(Target).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase).Select(k => (Key: k.ToLowerInvariant(), t.Id)))
            .GroupBy(x => x.Key)
            .Where(g => g.Select(x => x.Id).Distinct().Count() > 1)
            .Select(g => g.Key)
            .ToList();
        Assert.All(overlaps, k => Assert.True(KnownOverlaps.Contains(k), $"New overlap between toggles: {k}"));
    }

    /// <summary>Machine-wide location off breaks automatic time zone and Find my device for every account: never in the
    /// one-click gentle preset, and the "rarely used services" set doesn't disable the location service.</summary>
    [Fact]
    public void Gentle_preset_leaves_machine_location_alone()
    {
        foreach (var t in Tweaks.Where(t => t.Presets.Contains("gentle")))
        {
            Assert.DoesNotContain(t.Steps.OfType<ServiceStep>(), s => s.Name.Equals("lfsvc", StringComparison.OrdinalIgnoreCase));
            Assert.DoesNotContain(t.Steps.OfType<RegistryStep>(), r => r.Hive == RegHive.HKLM
                && (r.Path.Contains(@"ConsentStore\location", StringComparison.OrdinalIgnoreCase)
                    || r.Path.Contains(@"Services\lfsvc", StringComparison.OrdinalIgnoreCase)));
        }
        Assert.DoesNotContain(Tweaks.Single(t => t.Id == "services.manual").Steps.OfType<ServiceStep>(),
            s => s.Name.Equals("lfsvc", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Windows features that are on by default are never bundled into a toggle: turning the toggle off would
    /// disable them (WCF/.NET 4 apps break without NetFx4-AdvSrvs).</summary>
    [Theory]
    [InlineData("NetFx4-AdvSrvs")]
    [InlineData("MediaPlayback")]
    [InlineData("WindowsMediaPlayer")]
    [InlineData("Printing-PrintToPDFServices-Features")]
    [InlineData("SearchEngine-Client-Package")]
    public void Default_on_features_are_not_in_toggles(string feature)
    {
        Assert.DoesNotContain(Commands().Where(x => x.Tweak.Kind == TweakKind.Toggle),
            x => x.Step.Args[^1].Contains($"'{feature}'", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Laptop_safety_gates()
    {
        // Hibernate is a laptop's safety net when the battery runs flat in sleep.
        Assert.True(Tweaks.Single(t => t.Id == "power.hibernation-off").Os?.DesktopOnly);
        // Classic S3 sleep can leave a Modern-Standby-only laptop with no sleep at all.
        Assert.Equal(Risk.Expert, Tweaks.Single(t => t.Id == "power.s3-sleep").Risk);
        Assert.All(Tweaks.Where(t => t.Os is not null), t => Assert.False(t.Os!.LaptopOnly == true && t.Os.DesktopOnly == true, t.Id));
    }

    /// <summary>Repair Windows Update renames SoftwareDistribution: refused while an update is staged for a restart, and
    /// its services are started again whatever happens.</summary>
    [Fact]
    public void Windows_update_repair_checks_for_a_pending_restart_and_restarts_services()
    {
        var script = Tweaks.Single(t => t.Id == "maintenance.reset-windows-update").Steps.OfType<CommandStep>().Single().Args[^1];
        Assert.Contains("RebootPending", script);
        Assert.Contains("RebootRequired", script);
        Assert.Contains("finally", script);
        Assert.Contains(".bak-*", script);
    }
}
