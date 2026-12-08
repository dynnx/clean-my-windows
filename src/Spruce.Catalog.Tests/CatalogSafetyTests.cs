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
        @"reg|hklm|software\policies\microsoft\windows\windowsai|allowrecallenablement",
        @"reg|hklm|software\policies\microsoft\windows\windowsai|disableaidataanalysis",
        @"reg|hklm|software\policies\microsoft\windows\windowscopilot|turnoffwindowscopilot",
        @"reg|hklm|system\currentcontrolset\services\tcpip6\parameters|disabledcomponents",
        // performance.multimedia-responsiveness writes 10, the Expert performance.system-responsiveness-zero writes 0
        // (owner, brief 2); each warns to turn on only one.
        @"reg|hklm|software\microsoft\windows nt\currentversion\multimedia\systemprofile|systemresponsiveness",
        "svc|diagtrack",
        // services.manual sets Fax to start on demand, services.fax-off disables it (2026-12-08).
        "svc|fax",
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

    /// <summary>Repair Windows Update renames SoftwareDistribution: refused while an update is staged for a restart or
    /// being installed, and its services are started again whatever happens.</summary>
    [Fact]
    public void Windows_update_repair_checks_for_a_pending_restart_and_restarts_services()
    {
        var script = Tweaks.Single(t => t.Id == "maintenance.reset-windows-update").Steps.OfType<CommandStep>().Single().Args[^1];
        Assert.Contains("RebootPending", script);
        Assert.Contains("RebootRequired", script);
        // Not in the middle of an install: no files waiting for a restart, the installer idle, TrustedInstaller stopped.
        Assert.Contains("PendingFileRenameOperations", script);
        Assert.Contains("Microsoft.Update.Installer", script);
        Assert.Contains("IsBusy", script);
        Assert.Contains("TrustedInstaller", script);
        Assert.True(script.IndexOf("TrustedInstaller", StringComparison.Ordinal) < script.IndexOf("Stop-Service", StringComparison.Ordinal));
        Assert.Contains("finally", script);
        Assert.Contains(".bak-*", script);
    }

    /// <summary>A removed Store app comes back through its Store id. Without one, undo can't reinstall it, so the
    /// description has to say so (review 2026-12-07: Xbox Identity Provider promised a reinstall it couldn't do).</summary>
    [Fact]
    public void Every_store_app_has_a_way_back_or_says_it_has_none()
    {
        Assert.All(Tweaks.SelectMany(t => t.Steps.OfType<AppxStep>().Select(a => (t, a))), x =>
            Assert.True(StoreAppIds.Known.ContainsKey(x.a.Package)
                        || x.t.Description.Contains(StoreAppIds.NoWayBack, StringComparison.OrdinalIgnoreCase),
                $"{x.t.Id}: {x.a.Package} has no Store id; add one to StoreAppIds or say it {StoreAppIds.NoWayBack}"));
        // And no description promises the Store for a package that isn't there.
        Assert.All(Tweaks.Where(t => t.Steps.OfType<AppxStep>().Any(a => !StoreAppIds.Known.ContainsKey(a.Package))), t =>
            Assert.DoesNotContain("from the Microsoft Store", t.Description, StringComparison.OrdinalIgnoreCase));
        // Maps was retired and pulled from the Store in July 2025 (review 2026-12-08): no Store id to reinstall from.
        Assert.False(StoreAppIds.Known.ContainsKey("Microsoft.WindowsMaps"));
    }

    /// <summary>Undo review 2026-12-07, catalogue side: risk levels, undo that does what the description says, and checks
    /// before changes that would otherwise lose the user's own setup.</summary>
    [Fact]
    public void Undo_review_catalogue_fixes_hold()
    {
        TweakDefinition T(string id) => Tweaks.Single(t => t.Id == id);
        CommandStep Cmd(string id) => T(id).Steps.OfType<CommandStep>().Single();

        // 8, 13: a UTC hardware clock on a Windows-only PC breaks sign-in; the services reset overrides the user's own setup.
        Assert.Equal(Risk.Expert, T("system.utc-clock").Risk);
        Assert.Equal(Risk.Moderate, T("services.defaults").Risk);

        // 9: the compatibility appraiser (Windows Update's safeguard holds) is its own Moderate switch in no preset.
        Assert.DoesNotContain(Tweaks.Where(t => t.Presets.Count > 0).SelectMany(t => t.Steps.OfType<ScheduledTaskStep>()),
            s => s.Path.Contains("Compatibility Appraiser", StringComparison.OrdinalIgnoreCase));
        var appraiser = T("privacy.compat-appraiser-off");
        Assert.Equal(Risk.Moderate, appraiser.Risk);
        Assert.Empty(appraiser.Presets);
        Assert.Equal(2, appraiser.Steps.OfType<ScheduledTaskStep>().Count());

        // 5: "Undo switches to Balanced" is real, and Ultimate Performance reuses one plan instead of adding one per run.
        const string balanced = "381b4222-f694-41f0-9685-ff5bb260df2e";
        Assert.Contains(balanced, string.Join(' ', Cmd("maintenance.high-performance-plan").UndoArgs!));
        Assert.Contains(balanced, Cmd("power.ultimate-performance").UndoArgs![^1]);
        Assert.Matches(@"\$g = '[0-9a-f-]{36}'.*/query \$g", Cmd("power.ultimate-performance").Args[^1]);
        Assert.Contains("can't be undone", T("power.laptop-hibernate").Description);

        // 11: turning sounds off keeps the user's own sounds, and undo reads them back.
        Assert.Contains(@"Software\Spruce\SavedSounds", Cmd("sound.windows-sounds-off").Args[^1]);
        Assert.Contains(@"Software\Spruce\SavedSounds", Cmd("sound.windows-sounds-off").UndoArgs![^1]);

        // 12: OneDrive is not removed while Known Folder Move keeps Desktop/Documents/Pictures in it.
        var onedrive = Cmd("apps.onedrive-remove").Args[^1];
        Assert.Contains("User Shell Folders", onedrive);
        Assert.Contains("$env:OneDrive", onedrive);
        Assert.True(onedrive.IndexOf("exit 3", StringComparison.Ordinal) < onedrive.IndexOf("uninstall", StringComparison.Ordinal));
        Assert.Contains("online-only", T("apps.onedrive-remove").Description);
    }

    /// <summary>A program exit code of 3 means "checked first, changed nothing" (any other failure is taken as "may have
    /// changed something"). Scripts that refuse before acting use it, and only before their first change.</summary>
    [Fact]
    public void Scripts_refuse_with_exit_3_only_before_they_change_anything()
    {
        Assert.All(Commands().Where(x => IsPowerShell(x.Step) && x.Step.Args[^1].Contains("exit 3", StringComparison.Ordinal)), x =>
        {
            var script = x.Step.Args[^1];
            var lastRefusal = script.LastIndexOf("exit 3", StringComparison.Ordinal);
            foreach (var change in new[] { "Stop-Service", "Rename-Item", "Remove-Item", "uninstall", "/setactive" })
            {
                var at = script.IndexOf(change, StringComparison.Ordinal);
                Assert.True(at < 0 || at > lastRefusal, $"{x.Tweak.Id}: \"{change}\" runs before a refusal (exit 3)");
            }
        });
    }

    /// <summary>Undo review finding 2: the helper drops any tweak that would disable a service Windows needs, switch off
    /// update or Defender tasks, or delete a broad HKLM key. The shipped catalogue must never hit that.</summary>
    [Fact]
    public void No_tweak_touches_a_critical_target()
    {
        Assert.All(Tweaks, t => Assert.Null(CriticalTargets.Refusal(t)));
    }

    [Fact]
    public void Critical_target_check_catches_what_it_is_for()
    {
        TweakDefinition T(params TweakStep[] steps) => Tweaks[0] with { Id = "x", Steps = steps };
        Assert.NotNull(CriticalTargets.Refusal(T(new ServiceStep("RpcSs", ServiceStartup.Disabled))));
        Assert.NotNull(CriticalTargets.Refusal(T(new ServiceStep("wuauserv", ServiceStartup.Manual))));
        Assert.NotNull(CriticalTargets.Refusal(T(new ServiceStep("BFE", ServiceStartup.Automatic, StopNow: true))));
        Assert.Null(CriticalTargets.Refusal(T(new ServiceStep("WinDefend", ServiceStartup.Automatic))));
        Assert.Null(CriticalTargets.Refusal(T(new ServiceStep("DiagTrack", ServiceStartup.Disabled, StopNow: true))));
        Assert.NotNull(CriticalTargets.Refusal(T(new ScheduledTaskStep(@"\Microsoft\Windows\UpdateOrchestrator\Schedule Scan", false))));
        Assert.NotNull(CriticalTargets.Refusal(T(new RegistryKeyStep(RegHive.HKLM, @"SYSTEM\CurrentControlSet\Services", false))));
        Assert.NotNull(CriticalTargets.Refusal(T(new RegistryKeyStep(RegHive.HKLM, @"SYSTEM\CurrentControlSet\Services\Foo", false))));
        Assert.NotNull(CriticalTargets.Refusal(T(new RegistryKeyStep(RegHive.HKLM, @"SOFTWARE\Microsoft\Windows\CurrentVersion", false))));
        Assert.NotNull(CriticalTargets.Refusal(T(new RegistryKeyStep(RegHive.HKLM, @"SYSTEM\ControlSet001\Services\Dhcp\Parameters", false))));
        Assert.Null(CriticalTargets.KeyDeleteRefusal(RegHive.HKLM, @"SYSTEM\CurrentControlSet\Services\Foo\Parameters"));
        Assert.Null(CriticalTargets.KeyDeleteRefusal(RegHive.HKCU, @"Software\Classes\CLSID\{x}"));
        Assert.NotNull(CriticalTargets.ValueRefusal(RegHive.HKLM, @"SYSTEM\CurrentControlSet\Services\RpcSs"));
        Assert.Null(CriticalTargets.ValueRefusal(RegHive.HKLM, @"SYSTEM\CurrentControlSet\Services\Tcpip6\Parameters"));
    }

    // ---- polish plan 0.3 / 0.4 (2026-12-07): the hold is explicit per rule ----

    /// <summary>Whether a rule's files are held for 7 days or deleted at once is written on the rule ("hold"), never
    /// guessed from its id or group. Read from the raw JSON, so a rule that leaves it out fails even though the model
    /// would default it.</summary>
    [Fact]
    public void Every_junk_rule_says_whether_it_is_held()
    {
        foreach (var file in Directory.EnumerateFiles(Path.Combine(Root, "junk"), "*.json"))
        {
            using var doc = System.Text.Json.JsonDocument.Parse(File.ReadAllText(file),
                new System.Text.Json.JsonDocumentOptions { CommentHandling = System.Text.Json.JsonCommentHandling.Skip, AllowTrailingCommas = true });
            foreach (var rule in doc.RootElement.EnumerateArray())
            {
                var id = rule.GetProperty("id").GetString();
                Assert.True(rule.TryGetProperty("hold", out var hold), $"{Path.GetFileName(file)}: {id} has no \"hold\"");
                Assert.True(hold.ValueKind is System.Text.Json.JsonValueKind.True or System.Text.Json.JsonValueKind.False, $"{id}: \"hold\" must be true or false");
            }
        }
        Assert.All(Bundle.Value.Junk, j => Assert.NotNull(j.Hold));
    }

    /// <summary>Only file rules can be held: the other handlers (Recycle Bin, DISM, Delivery Optimization, Disk Cleanup)
    /// hand the job to Windows, so a "hold": true there would promise an undo that doesn't exist.</summary>
    [Fact]
    public void Only_file_rules_are_held()
    {
        Assert.All(Bundle.Value.Junk.Where(j => j.Handler != JunkHandler.Files), j => Assert.False(j.Hold, j.Id));
    }

    [Fact]
    public void Hold_choices_the_plan_names()
    {
        var junk = Bundle.Value.Junk.ToDictionary(j => j.Id);
        // Spotify keeps downloaded songs in its cache on some versions: held, so a cleanup can be taken back.
        Assert.True(Spruce.Core.Cleanup.JunkHolding.ShouldHold(junk["junk.spotify-cache"]));
        // Regenerable bulk is deleted at once instead of filling %ProgramData% for a week (docs/CATALOG.md).
        Assert.False(Spruce.Core.Cleanup.JunkHolding.ShouldHold(junk["junk.memory-dump"]));
        Assert.False(Spruce.Core.Cleanup.JunkHolding.ShouldHold(junk["junk.windows-update-downloads"]));
        // What was held before stays held: logs, crash reports, temp folders.
        foreach (var id in new[] { "junk.windows-temp", "junk.user-temp", "junk.wer-system", "junk.wer-user", "junk.minidumps", "junk.app-crash-dumps", "junk.cbs-logs", "junk.dism-logs" })
            Assert.True(Spruce.Core.Cleanup.JunkHolding.ShouldHold(junk[id]), id);
        // Caches rebuild themselves.
        foreach (var id in new[] { "junk.edge-cache", "junk.chrome-cache", "junk.thumbnail-cache", "junk.npm-cache" })
            Assert.False(Spruce.Core.Cleanup.JunkHolding.ShouldHold(junk[id]), id);
    }

    /// <summary>Gaming/latency suite (2026-12-08): the safer versions the owner chose, and no placebo values.</summary>
    [Fact]
    public void Gaming_suite_keeps_its_safety_decisions()
    {
        TweakDefinition T(string id) => Tweaks.Single(t => t.Id == id);
        CommandStep Cmd(string id) => T(id).Steps.OfType<CommandStep>().Single();

        // Timer: only REMOVES a forced platform clock, Expert, the previous value saved and put back by undo.
        var clock = T("gaming.platform-clock-default");
        Assert.Equal(Risk.Expert, clock.Risk);
        Assert.Equal(RestartNeed.Reboot, clock.Restart);
        Assert.Contains("/deletevalue '{current}' useplatformclock", Cmd(clock.Id).Args[^1]);
        Assert.DoesNotContain("/set ", Cmd(clock.Id).Args[^1]);
        Assert.Contains(@"Spruce\SavedBoot", Cmd(clock.Id).Args[^1]);
        Assert.Contains("/set '{current}' useplatformclock", Cmd(clock.Id).UndoArgs![^1]);

        // Nagle: saves each adapter's own values before writing, undo puts them back.
        Assert.Contains(@"Spruce\SavedNagle", Cmd("gaming.nagle-off").Args[^1]);
        Assert.Contains(@"Spruce\SavedNagle", Cmd("gaming.nagle-off").UndoArgs![^1]);
        Assert.Contains("TCP only", T("gaming.nagle-off").Description);
        // Only TcpAckFrequency (receive-side ACKs) is real; TCPNoDelay isn't honoured, so it isn't written or claimed
        // (review 2026-12-08: the item promised sender-side Nagle changes it couldn't make).
        Assert.DoesNotContain("TCPNoDelay -Value 1", Cmd("gaming.nagle-off").Args[^1]);
        Assert.DoesNotContain("TCPNoDelay", Cmd("gaming.nagle-off").DetectArgs![^1]);
        Assert.DoesNotContain("Turn off Nagle", T("gaming.nagle-off").Name);

        // Bitsum: never installs a plan, refuses (exit 3) when it is absent, undo returns to the saved plan.
        var bitsum = Cmd("power.bitsum-highest-performance");
        Assert.DoesNotContain("duplicatescheme", bitsum.Args[^1]);
        Assert.Contains("exit 3", bitsum.Args[^1]);
        Assert.Contains("BitsumPrevious", bitsum.UndoArgs![^1]);
        // Already on Bitsum: the do step still saves a marker (Bitsum itself), so undo doesn't fall to Balanced; and
        // undo with nothing saved changes nothing (review 2026-12-08).
        Assert.DoesNotContain("$a -and $a -ne $g", bitsum.Args[^1]);
        Assert.Contains("$a -ne $g -or !$s", bitsum.Args[^1]);
        Assert.Contains("if(!$o){exit 0}", bitsum.UndoArgs![^1]);

        // SysMain's prefetched pages are standby cache: turning it off frees no memory for apps (review 2026-12-08).
        Assert.DoesNotContain("frees", T("services.sysmain-off").Description, StringComparison.OrdinalIgnoreCase);

        // MMCSS: Windows clamps SystemResponsiveness below 10 back to 20. The one item that writes less (0, the owner's
        // call, brief 2) is Expert, says the clamp plainly, and the 10 item stays.
        var below10 = Tweaks.Where(t => t.Steps.OfType<RegistryStep>().Any(r => r.Name == "SystemResponsiveness" && r.Value.GetUInt32() < 10)).ToList();
        var zero = Assert.Single(below10);
        Assert.Equal("performance.system-responsiveness-zero", zero.Id);
        Assert.Equal(Risk.Expert, zero.Risk);
        Assert.Empty(zero.Presets);
        Assert.Contains("clamped to 20", zero.Description);
        Assert.Equal(10u, T("performance.multimedia-responsiveness").Steps.OfType<RegistryStep>().Single().Value.GetUInt32());

        // HPET: the forcing item is Expert, sets the value with /set, saves the previous value apart from the default
        // item's, and its detect is the exact opposite of the default item's for "yes" (both off for "no" is impossible:
        // the default item reads "no" as not forced).
        var force = T("gaming.platform-clock-force");
        Assert.Equal(Risk.Expert, force.Risk);
        Assert.Equal(RestartNeed.Reboot, force.Restart);
        Assert.Contains("/set '{current}' useplatformclock true", Cmd(force.Id).Args[^1]);
        Assert.Contains("ForcePlatformClockPrevious", Cmd(force.Id).Args[^1]);
        Assert.Contains("ForcePlatformClockPrevious", Cmd(force.Id).UndoArgs![^1]);
        Assert.Contains("latency", force.Description);
        Assert.Contains("|nem)$'){exit 0};exit 1", Cmd(clock.Id).DetectArgs![^1]);
        Assert.Contains("|nem)$'){exit 1};exit 0", Cmd(force.Id).DetectArgs![^1]);

        // Prefetch: no command clears it; the one junk rule (brief 2) is Expert, unticked, *.pf only, not recursive
        // (Layout.ini and the ReadyBoot folder stay), and Smart Care leaves it out (ClientScanService, SmartCare.cs).
        Assert.All(Commands(), x => Assert.DoesNotContain("prefetch", string.Join(' ', x.Step.Args), StringComparison.OrdinalIgnoreCase));
        var prefetch = Assert.Single(Bundle.Value.Junk, j => j.Paths.Any(p => p.Contains("prefetch", StringComparison.OrdinalIgnoreCase)));
        Assert.Equal("junk.prefetch", prefetch.Id);
        Assert.Equal(Risk.Expert, prefetch.Risk);
        Assert.False(prefetch.DefaultSelected);
        Assert.Equal("*.pf", prefetch.Pattern);
        Assert.False(prefetch.Recursive);
        Assert.Equal(new[] { @"%SystemRoot%\Prefetch" }, prefetch.Paths);
        Assert.Contains("slower", prefetch.Description);
    }
}
