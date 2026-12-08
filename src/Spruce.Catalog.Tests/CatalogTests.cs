using System.Text.Json;
using System.Text.RegularExpressions;
using Spruce.Core.Abstractions;
using Spruce.Core.Catalog;

namespace Spruce.Catalog.Tests;

/// <summary>Loads the real catalogue (catalog/**/*.json, copied next to the test assembly) and checks the rules in docs/CATALOG.md.</summary>
public sealed partial class CatalogTests
{
    private static readonly string Root = Path.Combine(AppContext.BaseDirectory, "catalog");
    private static readonly Lazy<CatalogBundle> Bundle = new(() => CatalogLoader.LoadDirectory(Root));
    private static IReadOnlyList<TweakDefinition> Tweaks => Bundle.Value.Tweaks;
    private static IReadOnlyList<JunkRule> Junk => Bundle.Value.Junk;

    private static readonly HashSet<string> AllowedExecutables = new(StringComparer.OrdinalIgnoreCase)
    {
        "powercfg.exe", "sc.exe", "schtasks.exe", "dism.exe", "sfc.exe", "ipconfig.exe", "netsh.exe", "bcdedit.exe",
        "fsutil.exe", "winget.exe", "defrag.exe", "chkdsk.exe", "powershell.exe",
    };

    private static readonly string[] PowerShellHead = ["-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-Command"];
    private static readonly string[] Presets = ["gentle", "balanced", "thorough"];

    [GeneratedRegex(@"^[a-z0-9]+(\.[a-z0-9]+(-[a-z0-9]+)*)+$")]
    private static partial Regex IdPattern();

    private static IEnumerable<(TweakDefinition Tweak, T Step)> Steps<T>() where T : TweakStep =>
        Tweaks.SelectMany(t => t.Steps.OfType<T>().Select(s => (t, s)));

    [Fact]
    public void Catalog_loads_with_tweaks_and_junk_rules()
    {
        Assert.True(Directory.Exists(Path.Combine(Root, "tweaks")), $"missing {Root}");
        Assert.True(Tweaks.Count >= 120, $"only {Tweaks.Count} tweaks");
        Assert.True(Junk.Count >= 20, $"only {Junk.Count} junk rules");
        Assert.All(Tweaks, t => Assert.NotEmpty(t.Steps));
    }

    [Fact]
    public void Every_file_parses_on_its_own()
    {
        foreach (var f in Directory.EnumerateFiles(Path.Combine(Root, "tweaks"), "*.json"))
            Assert.NotEmpty(JsonSerializer.Deserialize<List<TweakDefinition>>(File.ReadAllText(f), CatalogLoader.Json)!);
        foreach (var f in Directory.EnumerateFiles(Path.Combine(Root, "junk"), "*.json"))
            Assert.NotEmpty(JsonSerializer.Deserialize<List<JunkRule>>(File.ReadAllText(f), CatalogLoader.Json)!);
    }

    [Fact]
    public void Ids_are_unique_across_tweaks_and_junk()
    {
        var dupes = Tweaks.Select(t => t.Id).Concat(Junk.Select(j => j.Id))
            .GroupBy(i => i).Where(g => g.Count() > 1).Select(g => g.Key).ToList();
        Assert.Empty(dupes);
    }

    [Fact]
    public void Ids_are_dotted_lowercase()
    {
        Assert.All(Tweaks.Select(t => t.Id).Concat(Junk.Select(j => j.Id)), id => Assert.Matches(IdPattern(), id));
        Assert.All(Junk, j => Assert.StartsWith("junk.", j.Id));
    }

    [Fact]
    public void Text_fields_are_filled_in()
    {
        Assert.All(Tweaks, t =>
        {
            Assert.False(string.IsNullOrWhiteSpace(t.Name), t.Id);
            Assert.False(string.IsNullOrWhiteSpace(t.Description), t.Id);
            Assert.False(string.IsNullOrWhiteSpace(t.Group), t.Id);
            Assert.True(char.IsUpper(t.Name[0]), $"{t.Id}: name should start with a capital (sentence case)");
            Assert.EndsWith(".", t.Description.TrimEnd());
        });
    }

    [Fact]
    public void Expert_items_carry_a_warning()
    {
        Assert.All(Tweaks.Where(t => t.Risk == Risk.Expert), t => Assert.False(string.IsNullOrWhiteSpace(t.Warning), t.Id));
    }

    [Theory]
    [InlineData("DblDisableUAC")]
    [InlineData("DblCoreIsolation")]
    [InlineData("DblDisableBitLocker")]
    [InlineData("DblWindowsAI")]
    [InlineData("DblReservedStorage")]
    [InlineData("DblIPv6")]
    public void Security_sensitive_items_are_expert(string vukilisId)
    {
        var t = Assert.Single(Tweaks, t => t.Source is { Repo: "vukilis" } s && s.Id == vukilisId);
        Assert.Equal(Risk.Expert, t.Risk);
    }

    [Fact]
    public void Sources_are_vukilis_or_spruce_never_winhance()
    {
        Assert.All(Tweaks, t =>
        {
            Assert.NotNull(t.Source);
            Assert.Contains(t.Source!.Repo, new[] { "vukilis", "spruce" });
            if (t.Source.Repo == "vukilis") Assert.False(string.IsNullOrWhiteSpace(t.Source.Id), t.Id);
        });
        Assert.All(Junk.Where(j => j.Source is not null), j => Assert.NotEqual("winhance", j.Source!.Repo, StringComparer.OrdinalIgnoreCase));
    }

    [Theory]
    [InlineData("ActivateWindows")]
    [InlineData("DblModernCursorDark")]
    [InlineData("DblModernCursorLight")]
    [InlineData("ShortcutApp")]
    public void Excluded_vukilis_items_are_absent(string vukilisId)
    {
        Assert.DoesNotContain(Tweaks, t => t.Source?.Id == vukilisId);
        var shortcuts = File.ReadAllText(Path.Combine(Root, "shortcuts.json"));
        Assert.DoesNotContain(vukilisId, shortcuts);
    }

    [Fact]
    public void Commands_use_only_allowlisted_programs()
    {
        Assert.All(Steps<CommandStep>(), x =>
        {
            var file = x.Step.File;
            var name = file.Split('\\').Last();
            Assert.True(AllowedExecutables.Contains(name), $"{x.Tweak.Id}: {file} is not allowlisted");
            if (file.Contains('\\'))
                Assert.True(file.StartsWith(@"%SystemRoot%\System32\", StringComparison.OrdinalIgnoreCase), $"{x.Tweak.Id}: {file}");
            Assert.NotEmpty(x.Step.Args);
            Assert.InRange(x.Step.TimeoutSeconds, 1, 7200);
        });
    }

    [Fact]
    public void PowerShell_commands_have_the_fixed_argument_shape()
    {
        static void Check(string id, IReadOnlyList<string>? args)
        {
            if (args is null) return;
            Assert.Equal(PowerShellHead.Length + 1, args.Count);
            Assert.Equal(PowerShellHead, args.Take(PowerShellHead.Length));
            var script = args[^1];
            Assert.False(string.IsNullOrWhiteSpace(script), id);
            // Repair Windows Update carries five "not now" checks (restart pending, files to replace, installer busy,
            // TrustedInstaller running) before it stops anything: the one longer script, on purpose.
            var limit = id == "maintenance.reset-windows-update" ? 950 : 700;
            Assert.True(script.Length <= limit, $"{id}: script is {script.Length} chars; keep scripts short");
            Assert.DoesNotContain("Invoke-WebRequest", script, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("Invoke-Expression", script, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("iex ", script, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("http", script, StringComparison.OrdinalIgnoreCase);
        }
        Assert.All(Steps<CommandStep>().Where(x => x.Step.File.EndsWith("powershell.exe", StringComparison.OrdinalIgnoreCase)), x =>
        {
            Check(x.Tweak.Id, x.Step.Args);
            Check(x.Tweak.Id, x.Step.UndoArgs);
            Check(x.Tweak.Id, x.Step.DetectArgs);
        });
    }

    [Fact]
    public void Toggles_with_commands_can_be_undone()
    {
        Assert.All(Steps<CommandStep>().Where(x => x.Tweak.Kind == TweakKind.Toggle),
            x => Assert.True(x.Step.UndoArgs is { Count: > 0 }, $"{x.Tweak.Id}: toggle command needs undoArgs"));
    }

    [Fact]
    public void Registry_paths_have_no_hive_prefix_and_no_forward_slashes()
    {
        var paths = Steps<RegistryStep>().Select(x => (x.Tweak.Id, x.Step.Path))
            .Concat(Steps<RegistryKeyStep>().Select(x => (x.Tweak.Id, x.Step.Path)));
        Assert.All(paths, p =>
        {
            Assert.False(Regex.IsMatch(p.Path, @"^(HKEY_|HK(LM|CU|CR|U)\b|HKLM:|HKCU:)", RegexOptions.IgnoreCase), $"{p.Id}: {p.Path}");
            Assert.DoesNotContain('/', p.Path);
            Assert.False(p.Path.StartsWith('\\') || p.Path.EndsWith('\\'), $"{p.Id}: {p.Path}");
            Assert.DoesNotContain(@"\\", p.Path);
        });
    }

    [Fact]
    public void Registry_values_match_their_kind()
    {
        static void Check(string id, RegValueKind kind, JsonElement v)
        {
            switch (kind)
            {
                case RegValueKind.DWord:
                    Assert.True(v.ValueKind == JsonValueKind.Number && v.TryGetUInt32(out _), $"{id}: DWord {v.GetRawText()} does not fit uint");
                    break;
                case RegValueKind.QWord:
                    Assert.True(v.ValueKind == JsonValueKind.Number && v.TryGetUInt64(out _), $"{id}: QWord {v.GetRawText()}");
                    break;
                case RegValueKind.String or RegValueKind.ExpandString:
                    Assert.Equal(JsonValueKind.String, v.ValueKind);
                    break;
                case RegValueKind.MultiString:
                    Assert.Equal(JsonValueKind.Array, v.ValueKind);
                    Assert.All(v.EnumerateArray(), e => Assert.Equal(JsonValueKind.String, e.ValueKind));
                    break;
                case RegValueKind.Binary:
                    Assert.Equal(JsonValueKind.Array, v.ValueKind);
                    Assert.All(v.EnumerateArray(), e => Assert.True(e.TryGetByte(out _), $"{id}: binary byte {e.GetRawText()}"));
                    break;
            }
        }
        Assert.All(Steps<RegistryStep>(), x =>
        {
            Check(x.Tweak.Id, x.Step.ValueKind, x.Step.Value);
            if (x.Step.OffValue is { } off) Check(x.Tweak.Id, x.Step.ValueKind, off);
            Assert.False(x.Step.OffValue is not null && x.Step.OffDelete, $"{x.Tweak.Id}: offValue and offDelete together");
        });
    }

    [Fact]
    public void Registry_values_parse_with_the_engine()
    {
        Assert.All(Steps<RegistryStep>(), x =>
        {
            Assert.NotNull(Spruce.Core.Engine.RegValues.FromJson(x.Step.ValueKind, x.Step.Value));
            if (x.Step.OffValue is { } off) Assert.NotNull(Spruce.Core.Engine.RegValues.FromJson(x.Step.ValueKind, off));
        });
    }

    [Fact]
    public void Registry_hive_matches_needsAdmin()
    {
        Assert.All(Tweaks.Where(t => !t.NeedsAdmin), t =>
        {
            Assert.All(t.Steps.OfType<RegistryStep>(), s => Assert.Equal(RegHive.HKCU, s.Hive));
            Assert.All(t.Steps.OfType<RegistryKeyStep>(), s => Assert.Equal(RegHive.HKCU, s.Hive));
            Assert.Empty(t.Steps.OfType<ServiceStep>());
            Assert.Empty(t.Steps.OfType<ScheduledTaskStep>());
        });
    }

    [Fact]
    public void Scheduled_task_paths_are_absolute()
    {
        Assert.All(Steps<ScheduledTaskStep>(), x => Assert.StartsWith(@"\Microsoft\Windows\", x.Step.Path));
    }

    [Fact]
    public void Store_and_app_installer_are_never_removed()
    {
        var protectedApps = new[] { "Microsoft.WindowsStore", "Microsoft.DesktopAppInstaller", "Microsoft.StorePurchaseApp", "Microsoft.SecHealthUI" };
        Assert.All(Steps<AppxStep>(), x => Assert.DoesNotContain(x.Step.Package, protectedApps, StringComparer.OrdinalIgnoreCase));
    }

    [Fact]
    public void Built_in_apps_list_has_the_32_vukilis_packages()
    {
        var builtIn = Tweaks.Where(t => t.Group == "Built-in apps").ToList();
        // vukilis's 32 (msAppxDebloat.json) plus our own (Maps, Movies & TV, Teams personal: 2026-12-08).
        Assert.Equal(32, builtIn.Count(t => t.Source?.Repo == "vukilis"));
        Assert.All(builtIn, t =>
        {
            Assert.Equal(Module.Applications, t.Module);
            Assert.IsType<AppxStep>(Assert.Single(t.Steps));
        });
    }

    [Fact]
    public void Presets_use_known_names_and_skip_expert_items()
    {
        Assert.All(Tweaks, t =>
        {
            Assert.All(t.Presets, p => Assert.Contains(p, Presets));
            Assert.Equal(t.Presets.Count, t.Presets.Distinct().Count());
            if (t.Risk == Risk.Expert) Assert.Empty(t.Presets);
        });
    }

    [Fact]
    public void Presets_nest_gentle_in_balanced_in_thorough()
    {
        var gentle = Tweaks.Where(t => t.Presets.Contains("gentle")).Select(t => t.Id).ToHashSet();
        var balanced = Tweaks.Where(t => t.Presets.Contains("balanced")).Select(t => t.Id).ToHashSet();
        var thorough = Tweaks.Where(t => t.Presets.Contains("thorough")).Select(t => t.Id).ToHashSet();
        Assert.NotEmpty(gentle);
        Assert.Subset(balanced, gentle);
        Assert.Subset(thorough, balanced);
        Assert.True(gentle.Count < balanced.Count && balanced.Count < thorough.Count);
    }

    [Fact]
    public void Os_ranges_are_sane()
    {
        Assert.All(Tweaks.Where(t => t.Os is not null), t =>
        {
            if (t.Os!.MinBuild is { } min) Assert.InRange(min, 10240, 30000);
            if (t.Os.MaxBuild is { } max) Assert.InRange(max, 10240, 30000);
            if (t.Os.MinBuild is { } a && t.Os.MaxBuild is { } b) Assert.True(a <= b, t.Id);
        });
    }

    // ── junk ──

    private static readonly string[] ForbiddenJunkWords =
    [
        "cookie", "history", "login data", "web data", "logins.json", "key4.db", "places.sqlite", "formhistory",
        "local storage", "indexeddb", "session storage", "sessions", "bookmarks", "preferences", "favicons",
        "documents", "desktop", "pictures", "onedrive", "prefetch",
    ];

    /// <summary>The one exception to "no rule touches Prefetch" (owner, brief 2): junk.prefetch, Expert, *.pf only.
    /// CatalogSafetyTests.Gaming_suite_keeps_its_safety_decisions pins its shape.</summary>
    private const string PrefetchRule = "junk.prefetch";

    private static readonly string[] AllowedRoots =
    [
        "%SystemRoot%", "%SystemDrive%", "%ProgramData%", "%LOCALAPPDATA%", "%APPDATA%", "%TEMP%", "%USERPROFILE%",
    ];

    [Fact]
    public void Junk_rules_never_target_cookies_history_or_logins()
    {
        Assert.All(Junk, j =>
        {
            foreach (var text in j.Paths.Append(j.Pattern))
                foreach (var word in ForbiddenJunkWords.Where(w => w != "prefetch" || j.Id != PrefetchRule))
                    Assert.False(text.Contains(word, StringComparison.OrdinalIgnoreCase), $"{j.Id}: '{text}' contains '{word}'");
        });
    }

    [Fact]
    public void Junk_paths_start_with_a_known_root()
    {
        Assert.All(Junk, j =>
        {
            if (j.Handler is JunkHandler.Files) Assert.NotEmpty(j.Paths);
            Assert.All(j.Paths, p =>
            {
                Assert.True(AllowedRoots.Any(r => p.Equals(r, StringComparison.OrdinalIgnoreCase) || p.StartsWith(r + "\\", StringComparison.OrdinalIgnoreCase)),
                    $"{j.Id}: {p}");
                Assert.DoesNotContain('/', p);
                Assert.DoesNotContain("..", p);
            });
        });
    }

    [Fact]
    public void Junk_rooted_at_a_bare_folder_use_a_narrow_pattern()
    {
        // A rule whose path is a whole system root (e.g. %SystemRoot%) must name a file pattern and not recurse.
        // %TEMP% is the one root that is itself a junk folder.
        Assert.All(Junk.Where(j => j.Paths.Any(p => AllowedRoots.Contains(p, StringComparer.OrdinalIgnoreCase)
                                                 && !p.Equals("%TEMP%", StringComparison.OrdinalIgnoreCase))), j =>
        {
            Assert.NotEqual("*", j.Pattern);
            Assert.False(j.Recursive, j.Id);
        });
    }

    [Fact]
    public void Temp_folders_keep_files_from_the_last_day()
    {
        var temp = Junk.Where(j => j.Paths.Any(p => p.StartsWith("%TEMP%", StringComparison.OrdinalIgnoreCase)
                                                 || p.EndsWith(@"\Temp", StringComparison.OrdinalIgnoreCase))).ToList();
        Assert.NotEmpty(temp);
        Assert.All(temp, j => Assert.True(j.MinAgeHours >= 24, $"{j.Id}: minAgeHours {j.MinAgeHours}"));
    }

    [Fact]
    public void Browser_caches_close_the_browser_first()
    {
        Assert.All(Junk.Where(j => j.Group == "Browser caches"), j =>
        {
            Assert.True(j.ClosesApp, j.Id);
            Assert.False(string.IsNullOrWhiteSpace(j.AppProcess), j.Id);
            Assert.All(j.Paths, p => Assert.Matches(@"\\(Cache|Code Cache|GPUCache|cache2)$", p));
        });
    }

    [Fact]
    public void Moderate_junk_is_not_ticked_by_default_and_system_paths_need_admin()
    {
        Assert.All(Junk.Where(j => j.Risk != Risk.Safe), j => Assert.False(j.DefaultSelected, j.Id));
        Assert.All(Junk.Where(j => j.Paths.Any(p => p.StartsWith("%SystemRoot%", StringComparison.OrdinalIgnoreCase)
                                                 || p.StartsWith("%ProgramData%", StringComparison.OrdinalIgnoreCase))),
            j => Assert.True(j.NeedsAdmin, j.Id));
    }

    // ── shortcuts ──

    private sealed record Shortcut(string Id, string Name, string Description, string Command, string[] Args);

    [Fact]
    public void Shortcuts_file_is_a_plain_list()
    {
        var list = JsonSerializer.Deserialize<List<Shortcut>>(File.ReadAllText(Path.Combine(Root, "shortcuts.json")), CatalogLoader.Json)!;
        Assert.True(list.Count >= 20);
        Assert.Equal(list.Count, list.Select(s => s.Id).Distinct().Count());
        Assert.All(list, s =>
        {
            Assert.StartsWith("shortcut.", s.Id);
            Assert.Matches(@"^[A-Za-z0-9]+\.exe$", s.Command);
        });
        Assert.False(File.Exists(Path.Combine(Root, "tweaks", "shortcuts.json")), "shortcuts must not be loaded as tweaks");
    }
}
