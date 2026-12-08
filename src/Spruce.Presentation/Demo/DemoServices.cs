using System.Runtime.CompilerServices;
using Spruce.Presentation.Infrastructure;
using Spruce.Presentation.Models;
using Spruce.Presentation.Services;
using Spruce.Presentation.ViewModels;

namespace Spruce.Presentation.Demo;

/// <summary>Scales every demo delay. 1 = realistic, 0 = instant (tests).</summary>
public sealed class DemoTiming(double scale = 1.0)
{
    public double Scale { get; } = scale;

    public Task Delay(int ms, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (Scale <= 0 || ms <= 0) return Task.CompletedTask;
        return Task.Delay(TimeSpan.FromMilliseconds(ms * Scale), ct);
    }
}

/// <summary>Builds the full demo service set for <c>--demo</c> mode.</summary>
public static class DemoServices
{
    public static SpruceServices Create(DemoTiming? timing = null, IClock? clock = null, ISettingsStore? settings = null, ISoundService? sound = null, int seed = 2026)
    {
        timing ??= new DemoTiming();
        clock ??= new SystemClock();
        var history = new DemoHistoryService(clock);
        var clean = new DemoCleanService(timing, clock, history);
        return new SpruceServices(
            Scan: new DemoScanService(timing, history, seed, clock),
            Tweaks: new DemoTweakService(timing, history),
            Clean: clean,
            Apps: new DemoAppsService(timing, history),
            Clutter: new DemoClutterService(timing, seed),
            SpaceLens: new DemoSpaceLensService(timing, seed),
            Protection: new DemoProtectionService(timing, clock, history, seed),
            Performance: new DemoPerformanceService(timing, history),
            SystemStatus: new DemoSystemStatusService(timing, clock, seed),
            History: history,
            Sound: sound ?? new SilentSoundService(),
            Settings: settings ?? new InMemorySettingsStore(),
            Clock: clock);
    }
}

/// <summary>Sound service that plays nothing (demo on a machine without the audio engine, tests).</summary>
public sealed class SilentSoundService : ISoundService
{
    public bool IsEnabled { get; set; } = true;
    public bool HolidayLayer { get; set; }
    public SoundEvent? Last { get; private set; }
    public void Play(SoundEvent sound) { if (IsEnabled) Last = sound; }
}

internal static class DemoSteps
{
    /// <summary>Reports a scan over <paramref name="ms"/> in ~60 ms ticks with real-looking paths.</summary>
    public static async Task ScanTicker(DemoTiming t, Random r, int ms, IProgress<ScanProgress>? progress, CancellationToken ct, double from = 0, double to = 1)
    {
        int steps = Math.Max(1, ms / 60);
        for (int i = 1; i <= steps; i++)
        {
            await t.Delay(40 + r.Next(40), ct);
            progress?.Report(new ScanProgress(from + (to - from) * i / steps, DemoData.Ticker(r)));
        }
    }

    public static async Task Fill(DemoTiming t, int ms, Action<double> report, CancellationToken ct)
    {
        int steps = Math.Max(1, ms / 80);
        for (int i = 1; i <= steps; i++)
        {
            await t.Delay(80, ct);
            report((double)i / steps);
        }
    }
}

public sealed class DemoScanService(DemoTiming t, IHistoryService history, int seed = 2026, IClock? clock = null) : IScanService
{
    private readonly Random _r = new(seed);
    private readonly Dictionary<ModuleId, ModuleScanResult> _last = [];
    private bool _cleaned;

    private const long MB = 1_000_000;

    public async Task<ModuleScanResult> ScanAsync(ModuleId module, IProgress<ScanProgress> progress, CancellationToken ct)
    {
        int ms = module == ModuleId.Smart ? 5200 : 3200;
        await DemoSteps.ScanTicker(t, _r, ms, progress, ct);
        var result = Build(module);
        _last[module] = result;
        return result;
    }

    private ModuleScanResult Build(ModuleId module)
    {
        switch (module)
        {
            case ModuleId.Cleanup:
            {
                var cats = _cleaned ? Shrink(DemoData.CleanupCategories()) : DemoData.CleanupCategories();
                long Sel(string key) => cats.Where(c => c.CardKey == key).SelectMany(c => c.Items).Where(i => i.Selected).Sum(i => i.SizeBytes ?? 0);
                var total = cats.SelectMany(c => c.Items).Where(i => i.Selected).Sum(i => i.SizeBytes ?? 0);
                return new(module, $"{Format.Bytes(total)} of junk found", "Review what will be cleaned, or clean it now.",
                [
                    new("junk", "System junk", Sel("junk"), "bytes", null, "Temp files, update leftovers, logs and caches"),
                    new("browsers", "Browser caches", Sel("browsers"), "bytes", null, "Edge, Chrome, Firefox. Cookies and passwords stay"),
                    new("recycle", "Recycle Bin", Sel("recycle"), "bytes", null, "226 items on 2 drives"),
                ], cats);
            }
            case ModuleId.Smart:
            {
                var junk = _cleaned ? Shrink(DemoData.CleanupCategories()) : DemoData.CleanupCategories();
                var cats = junk.Select(c => c with { CardKey = "cleanup" }).ToList();
                cats.Add(new ReviewCategory("tasks", "Maintenance tasks", "performance",
                    DemoData.MaintenanceTasks.Where(m => m.Recommended).Select(m => new ReviewItem(m.Id, m.Name, m.Description)).ToList()));
                cats.Add(new ReviewCategory("updates", "App updates", "applications",
                    DemoData.Updates.Select(u => new ReviewItem(u.Id, u.Name, $"{u.FromVersion} → {u.ToVersion}", u.DownloadBytes)).ToList()));
                var junkBytes = cats.Where(c => c.CardKey == "cleanup").SelectMany(c => c.Items).Where(i => i.Selected).Sum(i => i.SizeBytes ?? 0);
                return new(module, "Your scan is complete", "Here's what Clean My Windows found. Press Run to take care of it.",
                [
                    new("cleanup", "Cleanup", junkBytes, "bytes", null, "of junk to clean"),
                    new("protection", "Protection", null, null, "No threats", "Microsoft Defender is on", 1, HasReview: false),
                    new("performance", "Performance", 4, "tasks", null, "maintenance tasks to run"),
                    new("applications", "Applications", DemoData.Updates.Count, "updates", null, "app updates waiting"),
                    new("clutter", "My Clutter", 61_400 * MB, "bytes", null, "of large and duplicate files", 0.38, HasReview: false),
                ], cats);
            }
            case ModuleId.Protection:
            {
                var items = DemoData.PrivacyItems.Where(p => !p.AlreadyProtected && p.Risk != Risk.Expert).ToList();
                var cats = items.GroupBy(p => p.Group).Select(g => new ReviewCategory("pv-" + g.Key, g.Key, "privacy",
                    g.Select(p => new ReviewItem(p.Id, p.Name, p.Description, Risk: p.Risk, Selected: p.SelectedByDefault)).ToList())).ToList();
                return new(module, "Your PC is protected", "No threats found. A few privacy settings can be tightened.",
                [
                    new("threats", "Threats", null, null, "No threats", "Quick scan of 48,212 items", 1, HasReview: false),
                    new("privacy", "Privacy", items.Count(p => p.SelectedByDefault), "settings", null, "settings that share more than they need to"),
                ], cats);
            }
            case ModuleId.Performance:
            {
                var tasks = DemoData.MaintenanceTasks.Where(m => m.Recommended).ToList();
                var heavy = DemoData.StartupItems.Where(s => s.Enabled && s.Impact == StartupImpact.High).ToList();
                return new(module, "A few things can speed up your PC", "Run the tasks below, or review them first.",
                [
                    new("maintenance", "Maintenance", tasks.Count, "tasks", null, "recommended tasks to run"),
                    new("startup", "Startup items", heavy.Count, "items", null, $"of {DemoData.StartupItems.Count(s => s.Enabled)} startup apps slow sign-in most"),
                ],
                [
                    new("maint", "Maintenance tasks", "maintenance", tasks.Select(m => new ReviewItem(m.Id, m.Name, m.Description)).ToList()),
                    new("startup", "High-impact startup items", "startup", heavy.Select(s => new ReviewItem(s.Id, s.Name, $"{s.Publisher} · {s.Location}")).ToList(),
                        Note: "These are turned off at startup only. The apps still work when you open them."),
                ]);
            }
            case ModuleId.Applications:
            {
                var unused = DemoData.InstalledApps.Where(a => a.LastUsed is null || DateTimeOffset.Now - a.LastUsed > TimeSpan.FromDays(90)).ToList();
                var builtin = DemoData.BuiltIn.Where(b => b.Installed && b.Recommended).ToList();
                return new(module, "Your apps at a glance", "Update, remove what you don't use, and tidy built-in extras.",
                [
                    new("updater", "Updates", DemoData.Updates.Count, "updates", null, "apps have a newer version"),
                    new("uninstaller", "Unused apps", unused.Count, "apps", null, $"not opened in 3 months ({Format.Bytes(unused.Sum(a => a.SizeBytes))})"),
                    new("builtin", "Built-in apps", builtin.Count, "apps", null, "extras you can remove, and reinstall later"),
                ],
                [
                    new("updates", "Updates", "updater", DemoData.Updates.Select(u => new ReviewItem(u.Id, u.Name, $"{u.FromVersion} → {u.ToVersion}", u.DownloadBytes)).ToList()),
                    new("unused", "Unused apps", "uninstaller", unused.Select(a => new ReviewItem(a.Id, a.Name, a.Publisher, a.SizeBytes, a.LastUsed, Selected: false)).ToList()),
                    new("builtin", "Built-in apps", "builtin", builtin.Select(b => new ReviewItem(b.Id, b.Name, b.Description)).ToList()),
                ]);
            }
            case ModuleId.Clutter:
            {
                var cats = Enum.GetValues<ClutterTab>().SelectMany(DemoData.ClutterCategories).ToList();
                long Sum(string key) => cats.Where(c => c.CardKey == key).SelectMany(c => c.Items).Sum(i => i.SizeBytes ?? 0);
                return new(module, "Here's your clutter", "Nothing is removed until you choose it. Removed files go to the Recycle Bin.",
                [
                    new("large", "Large & old files", Sum("large"), "bytes", null, "over 100 MB or not opened in a year"),
                    new("duplicates", "Duplicates", Sum("duplicates"), "bytes", null, "identical files in more than one place"),
                    new("photos", "Similar photos", Sum("photos"), "bytes", null, "near-identical shots, best one kept"),
                    new("downloads", "Downloads", Sum("downloads"), "bytes", null, "installers and old files in Downloads"),
                ], cats);
            }
            default:
                return new(module, "Nothing to scan here", "", [], []);
        }
    }

    private static List<ReviewCategory> Shrink(IReadOnlyList<ReviewCategory> cats) =>
        cats.Where(c => c.Id is "usertemp" or "edge" or "chrome" or "winold")
            .Select(c => c with { Items = c.Items.Select(i => i with { SizeBytes = c.Id == "winold" ? i.SizeBytes : (i.SizeBytes ?? 0) / 40 }).ToList() })
            .ToList();

    public async Task<RunSummary> RunAsync(ModuleId module, IReadOnlyCollection<string> selectedItemIds, IProgress<RunProgress> progress, CancellationToken ct)
    {
        var last = _last.GetValueOrDefault(module) ?? Build(module);
        var ids = selectedItemIds.Count > 0
            ? selectedItemIds.ToHashSet()
            : last.Categories.SelectMany(c => c.Items).Where(i => i.Selected && i.Risk == Risk.Safe).Select(i => i.Id).ToHashSet();
        var picked = last.Categories.SelectMany(c => c.Items.Select(i => (c.CardKey, Item: i, Category: c.Id))).Where(x => ids.Contains(x.Item.Id)).ToList();

        foreach (var card in last.Cards)
        {
            var items = picked.Where(p => p.CardKey == card.Key).ToList();
            int ms = items.Count == 0 && card.HasReview ? 0 : 700 + 60 * items.Count;
            int steps = Math.Max(1, ms / 70);
            for (int i = 1; i <= steps; i++)
            {
                await t.Delay(70, ct);
                var tick = items.Count > 0 ? items[Math.Min(items.Count - 1, i * items.Count / steps)].Item.Name : DemoData.Ticker(_r);
                progress.Report(new RunProgress(card.Key, (double)i / steps, tick));
            }
        }

        var freed = picked.Sum(p => p.Item.SizeBytes ?? 0);
        // As in the real app: temp files and logs go to the 7-day hold (still on the disk until it ends), the rest is
        // freed now.
        var junkHeld = picked.Where(p => HeldCategories.Contains(p.Category)).Sum(p => p.Item.SizeBytes ?? 0);
        var junkFreed = picked.Where(p => p.CardKey is "junk" or "browsers" or "recycle" or "cleanup").Sum(p => p.Item.SizeBytes ?? 0) - junkHeld;
        var heldUntil = (clock?.Now ?? DateTimeOffset.Now).AddDays(7);
        string sub;
        List<DoneStat> stats;
        switch (module)
        {
            case ModuleId.Cleanup:
                _cleaned = true;
                sub = $"{Format.FreedAndHeld(freed - junkHeld, junkHeld, heldUntil)}."
                      + (junkHeld > 0 ? $" Until {Format.Day(heldUntil)}, Undo cleanup puts those files back." : "");
                stats = junkHeld > 0
                    ? [new(Format.Bytes(freed - junkHeld), "freed now"), new(Format.Bytes(junkHeld), $"frees on {Format.Day(heldUntil)}"), new(Format.Num(picked.Count), "items")]
                    : [new(Format.Bytes(freed), "freed"), new(Format.Num(picked.Count), "items")];
                freed -= junkHeld;
                break;
            case ModuleId.Smart:
                _cleaned = true;
                sub = junkHeld > 0
                    ? $"Done. Junk: {Format.FreedAndHeld(junkFreed, junkHeld, heldUntil)}."
                    : "Your PC is clean, protected and up to date.";
                stats =
                [
                    new(Format.Bytes(junkFreed), junkHeld > 0 ? "junk freed now" : "junk cleaned"),
                    new(Format.Num(picked.Count(p => p.CardKey == "performance")), "tasks run"),
                    new(Format.Num(picked.Count(p => p.CardKey == "applications")), "apps updated"),
                ];
                break;
            case ModuleId.Protection:
                sub = $"{Format.Plural(picked.Count, "privacy setting")} tightened. Each can be undone in Settings.";
                stats = [new("0", "threats"), new(Format.Num(picked.Count), "settings changed")];
                break;
            case ModuleId.Performance:
                sub = "Maintenance done. Startup items you turned off still open normally.";
                stats = [new(Format.Num(picked.Count(p => p.CardKey == "maintenance")), "tasks run"), new(Format.Num(picked.Count(p => p.CardKey == "startup")), "startup items off")];
                break;
            default:
                sub = $"{Format.Plural(picked.Count, "item")} done.";
                stats = [new(Format.Num(picked.Count), "items"), new(Format.Bytes(freed), "freed")];
                break;
        }
        var title = module == ModuleId.Cleanup
            ? $"Cleanup: {Format.FreedAndHeld(freed, junkHeld, heldUntil)}"
            : $"{ModuleCatalog.Get(module).Name}: {Format.Plural(picked.Count, "item")}";
        var entry = await history.RecordAsync(module, title, sub, canUndo: true, ct);
        if (module == ModuleId.Smart) freed = junkFreed;
        return new RunSummary(sub, stats, freed, entry.Id, junkHeld, junkHeld > 0 ? heldUntil : null);
    }

    /// <summary>Demo cleanup categories whose files the real app holds for 7 days (catalog <c>hold: true</c>).</summary>
    private static readonly HashSet<string> HeldCategories = new(StringComparer.Ordinal) { "usertemp", "wintemp", "logs" };

    public async Task<IReadOnlyList<Recommendation>> GetRecommendationsAsync(CancellationToken ct)
    {
        await t.Delay(150, ct);
        return
        [
            new("downloads", "Your Downloads folder is 19.9 GB", "Old installers and archives you have already used.", ModuleId.Clutter, "downloads"),
            new("startup", "12 apps start with Windows", "Turning off a few makes sign-in faster.", ModuleId.Performance, "optimization"),
            new("updates", $"{DemoData.Updates.Count} app updates are waiting", "Newer versions fix bugs and security holes.", ModuleId.Applications, "updater"),
            new("recycle", "The Recycle Bin holds 4.51 GB", "Empty it to get the space back.", ModuleId.Cleanup),
        ];
    }
}

public sealed class DemoHistoryService : IHistoryService
{
    private readonly IClock _clock;
    private readonly List<HistoryEntry> _entries;
    private int _next = 100;

    public DemoHistoryService(IClock clock)
    {
        _clock = clock;
        var now = clock.Now;
        _entries =
        [
            new("h-3", now.AddDays(-1).AddHours(-2), ModuleId.Tweaks, "Tweaks: 3 changes", "File name extensions on, Widgets off, Open to This PC on", true),
            new("h-4", now.AddHours(-3), ModuleId.Tweaks, "Tweaks: 2 changes", "Hibernation off, Game Mode on", true, Interrupted: true),
            new("h-2", now.AddDays(-4), ModuleId.Cleanup, $"Cleanup: {Format.FreedAndHeld(2_480_000_000, 3_120_000_000, now.AddDays(3))}",
                "System junk and browser caches", true),
            new("h-1", now.AddDays(-12), ModuleId.Protection, "Privacy: 5 settings", "Diagnostic data minimum, activity history off, …", true, Undone: true),
        ];
    }

    public event EventHandler? Changed;

    public Task<IReadOnlyList<HistoryEntry>> GetEntriesAsync(CancellationToken ct)
    {
        lock (_entries) return Task.FromResult<IReadOnlyList<HistoryEntry>>(_entries.ToList());
    }

    public Task<HistoryEntry> RecordAsync(ModuleId module, string title, string detail, bool canUndo, CancellationToken ct)
    {
        HistoryEntry e;
        lock (_entries)
        {
            e = new HistoryEntry($"h-{_next++}", _clock.Now, module, title, detail, canUndo);
            _entries.Insert(0, e);
        }
        Changed?.Invoke(this, EventArgs.Empty);
        return Task.FromResult(e);
    }

    public Task UndoAsync(string entryId, CancellationToken ct)
    {
        lock (_entries)
        {
            var i = _entries.FindIndex(e => e.Id == entryId);
            if (i < 0) throw new InvalidOperationException("That change is no longer in the history.");
            if (!_entries[i].CanUndo || _entries[i].Undone) throw new InvalidOperationException("That change can't be undone.");
            _entries[i] = _entries[i] with { Undone = true };
        }
        Changed?.Invoke(this, EventArgs.Empty);
        return Task.CompletedTask;
    }
}

public sealed class DemoTweakService(DemoTiming t, IHistoryService history) : ITweakService
{
    private readonly Dictionary<string, TweakInfo> _state = DemoData.Tweaks.ToDictionary(x => x.Id);

    public async Task<IReadOnlyList<TweakInfo>> GetTweaksAsync(CancellationToken ct)
    {
        await t.Delay(350, ct);
        return DemoData.Tweaks.Select(x => _state[x.Id]).ToList();
    }

    /// <summary>The scan walks the settings one by one (about two seconds in all), naming each in the ticker.</summary>
    public async Task<IReadOnlyList<TweakInfo>> DetectAsync(IProgress<ScanProgress>? progress, CancellationToken ct)
    {
        var all = DemoData.Tweaks;
        for (int i = 0; i < all.Count; i++)
        {
            await t.Delay(2200 / all.Count, ct);
            progress?.Report(new ScanProgress((i + 1.0) / all.Count, $"{all[i].Group} › {all[i].Name}"));
        }
        return all.Select(x => _state[x.Id]).ToList();
    }

    public async Task<ApplyResult> ApplyAsync(IReadOnlyList<TweakChange> changes, IProgress<double>? progress, CancellationToken ct)
    {
        var failed = new List<string>();
        for (int i = 0; i < changes.Count; i++)
        {
            await t.Delay(260, ct);
            if (_state.TryGetValue(changes[i].Id, out var info)) _state[info.Id] = info with { IsOn = changes[i].TurnOn };
            else failed.Add(changes[i].Id);
            progress?.Report((i + 1.0) / changes.Count);
        }
        var applied = changes.Where(c => !failed.Contains(c.Id)).ToList();
        var restart = applied.Any(c => _state[c.Id].RequiresRestart);
        var entry = await history.RecordAsync(ModuleId.Tweaks, $"Tweaks: {Format.Plural(applied.Count, "change")}",
            string.Join(", ", applied.Select(c => $"{_state[c.Id].Name} {(c.TurnOn ? "on" : "off")}")), true, ct);
        return new ApplyResult(applied.Count, failed.Count, restart, entry.Id, failed);
    }
}

public sealed class DemoCleanService(DemoTiming t, IClock clock, IHistoryService history) : ICleanService
{
    private readonly List<HeldCleanup> _held = [new("held-1", clock.Now.AddDays(-4), 3_120_000_000, 812, clock.Now.AddDays(3))];

    public async Task<CleanResult> CleanAsync(IReadOnlyCollection<string> itemIds, IProgress<RunProgress>? progress, CancellationToken ct)
    {
        var all = DemoData.CleanupCategories().SelectMany(c => c.Items).Where(i => itemIds.Contains(i.Id)).ToList();
        for (int i = 0; i < all.Count; i++)
        {
            await t.Delay(180, ct);
            progress?.Report(new RunProgress("junk", (i + 1.0) / all.Count, all[i].Name));
        }
        var bytes = all.Sum(i => i.SizeBytes ?? 0);
        var until = clock.Now.AddDays(7);
        // Example data: everything goes to the hold, so nothing is freed until it ends.
        var entry = await history.RecordAsync(ModuleId.Cleanup, $"Cleanup: {Format.FreedAndHeld(0, bytes, until)}", Format.Plural(all.Count, "item"), true, ct);
        _held.Insert(0, new HeldCleanup($"held-{entry.Id}", clock.Now, bytes, all.Count, until));
        return new CleanResult(0, all.Count, 7, entry.Id, bytes, until);
    }

    public async Task<IReadOnlyList<HeldCleanup>> GetHeldAsync(CancellationToken ct)
    {
        await t.Delay(80, ct);
        return _held.ToList();
    }

    public async Task RestoreAsync(string heldId, CancellationToken ct)
    {
        await t.Delay(900, ct);
        _held.RemoveAll(h => h.Id == heldId);
    }
}

public sealed class DemoAppsService(DemoTiming t, IHistoryService history) : IAppsService
{
    private readonly List<InstalledApp> _apps = DemoData.InstalledApps.ToList();
    private readonly List<AppUpdate> _updates = DemoData.Updates.ToList();
    private readonly Dictionary<string, BuiltInApp> _builtIn = DemoData.BuiltIn.ToDictionary(b => b.Id);
    private readonly Dictionary<string, CatalogApp> _catalog = DemoData.Catalog.ToDictionary(c => c.Id);
    private readonly Dictionary<string, OptionalFeature> _features = DemoData.Features.ToDictionary(f => f.Id);

    public async Task<IReadOnlyList<InstalledApp>> GetInstalledAsync(CancellationToken ct) { await t.Delay(500, ct); return _apps.ToList(); }

    public async Task<IReadOnlyList<AppLeftover>> GetLeftoversAsync(string appId, CancellationToken ct)
    {
        await t.Delay(250, ct);
        var app = _apps.FirstOrDefault(a => a.Id == appId);
        return app is null ? [] : DemoData.LeftoversFor(app);
    }

    public async Task<OperationResult> UninstallAsync(string appId, IReadOnlyCollection<string> leftoverIds, IProgress<double>? progress, CancellationToken ct)
    {
        var app = _apps.FirstOrDefault(a => a.Id == appId) ?? throw new InvalidOperationException("That app is no longer installed.");
        await DemoSteps.Fill(t, 1800 + 200 * leftoverIds.Count, p => progress?.Report(p), ct);
        _apps.Remove(app);
        var e = await history.RecordAsync(ModuleId.Applications, $"Uninstalled {app.Name}", $"{Format.Plural(leftoverIds.Count, "leftover")} removed", false, ct);
        return new OperationResult(1, 0, false, e.Id);
    }

    public async Task<IReadOnlyList<AppUpdate>> GetUpdatesAsync(CancellationToken ct) { await t.Delay(700, ct); return _updates.ToList(); }

    public async Task<OperationResult> UpdateAsync(IReadOnlyCollection<string> updateIds, IProgress<RunProgress>? progress, CancellationToken ct)
    {
        int n = 0;
        foreach (var id in updateIds)
        {
            await DemoSteps.Fill(t, 1200, p => progress?.Report(new RunProgress(id, p)), ct);
            _updates.RemoveAll(u => u.Id == id);
            n++;
        }
        var e = await history.RecordAsync(ModuleId.Applications, $"Updated {Format.Plural(n, "app")}", string.Join(", ", updateIds), false, ct);
        return new OperationResult(n, 0, false, e.Id);
    }

    public async Task<IReadOnlyList<BuiltInApp>> GetBuiltInAppsAsync(CancellationToken ct) { await t.Delay(400, ct); return _builtIn.Values.ToList(); }

    public async Task<OperationResult> RemoveBuiltInAsync(IReadOnlyCollection<string> ids, IProgress<double>? progress, CancellationToken ct)
    {
        int i = 0;
        foreach (var id in ids)
        {
            await t.Delay(450, ct);
            if (_builtIn.TryGetValue(id, out var b)) _builtIn[id] = b with { Installed = false };
            progress?.Report(++i / (double)ids.Count);
        }
        var e = await history.RecordAsync(ModuleId.Applications, $"Removed {Format.Plural(ids.Count, "built-in app")}", string.Join(", ", ids.Select(x => _builtIn.GetValueOrDefault(x)?.Name ?? x)), true, ct);
        return new OperationResult(ids.Count, 0, false, e.Id);
    }

    public async Task<OperationResult> ReinstallBuiltInAsync(string id, CancellationToken ct)
    {
        await t.Delay(1500, ct);
        if (_builtIn.TryGetValue(id, out var b)) _builtIn[id] = b with { Installed = true };
        return new OperationResult(1, 0);
    }

    public async Task<IReadOnlyList<CatalogApp>> GetCatalogAsync(CancellationToken ct) { await t.Delay(300, ct); return _catalog.Values.ToList(); }

    public Task<IReadOnlyList<CatalogPreset>> GetCatalogPresetsAsync(CancellationToken ct) => Task.FromResult(DemoData.CatalogPresets);

    public async Task<OperationResult> InstallAsync(IReadOnlyCollection<string> catalogIds, IProgress<RunProgress>? progress, CancellationToken ct)
    {
        foreach (var id in catalogIds)
        {
            await DemoSteps.Fill(t, 1600, p => progress?.Report(new RunProgress(id, p)), ct);
            if (_catalog.TryGetValue(id, out var c)) _catalog[id] = c with { Installed = true };
        }
        var e = await history.RecordAsync(ModuleId.Applications, $"Installed {Format.Plural(catalogIds.Count, "app")}", string.Join(", ", catalogIds.Select(x => _catalog.GetValueOrDefault(x)?.Name ?? x)), false, ct);
        return new OperationResult(catalogIds.Count, 0, false, e.Id);
    }

    public async Task<IReadOnlyList<OptionalFeature>> GetOptionalFeaturesAsync(CancellationToken ct) { await t.Delay(600, ct); return _features.Values.ToList(); }

    public async Task<OperationResult> SetFeaturesAsync(IReadOnlyDictionary<string, bool> changes, IProgress<double>? progress, CancellationToken ct)
    {
        int i = 0;
        bool restart = false;
        foreach (var (id, on) in changes)
        {
            await t.Delay(900, ct);
            if (_features.TryGetValue(id, out var f)) { _features[id] = f with { Enabled = on }; restart |= f.RequiresRestart; }
            progress?.Report(++i / (double)changes.Count);
        }
        var e = await history.RecordAsync(ModuleId.Applications, $"Windows features: {Format.Plural(changes.Count, "change")}",
            string.Join(", ", changes.Select(c => $"{_features[c.Key].Name} {(c.Value ? "on" : "off")}")), true, ct);
        return new OperationResult(changes.Count, 0, restart, e.Id);
    }
}

public sealed class DemoClutterService(DemoTiming t, int seed = 2026) : IClutterService
{
    private readonly Random _r = new(seed + 1);
    private readonly HashSet<string> _removed = [];

    public async Task<IReadOnlyList<ReviewCategory>> ScanAsync(ClutterTab tab, IProgress<ScanProgress>? progress, CancellationToken ct)
    {
        await DemoSteps.ScanTicker(t, _r, 1400, progress, ct);
        return DemoData.ClutterCategories(tab)
            .Select(c => c with { Items = c.Items.Where(i => !_removed.Contains(i.Id)).ToList() })
            .Where(c => c.Items.Count > 0).ToList();
    }

    public async Task<long> MoveToRecycleBinAsync(IReadOnlyCollection<string> itemIds, CancellationToken ct)
    {
        await t.Delay(300 + 40 * itemIds.Count, ct);
        var all = Enum.GetValues<ClutterTab>().SelectMany(DemoData.ClutterCategories).SelectMany(c => c.Items);
        long bytes = all.Where(i => itemIds.Contains(i.Id)).Sum(i => i.SizeBytes ?? 0);
        foreach (var id in itemIds) _removed.Add(id);
        return bytes;
    }
}

public sealed class DemoSpaceLensService(DemoTiming t, int seed = 2026) : ISpaceLensService
{
    private readonly Random _r = new(seed + 2);

    public Task<IReadOnlyList<DriveSummary>> GetDrivesAsync(CancellationToken ct) => Task.FromResult<IReadOnlyList<DriveSummary>>(
    [
        new(@"C:\", "Windows (C:)", 1_000_000_000_000, 212_400_000_000),
        new(@"D:\", "Games (D:)", 2_000_000_000_000, 1_140_000_000_000),
    ]);

    public async Task<SpaceNode> ScanAsync(string root, IProgress<ScanProgress>? progress, CancellationToken ct)
    {
        await DemoSteps.ScanTicker(t, _r, 3600, progress, ct);
        return DemoData.SpaceTree(root);
    }

    public async Task<long> RemoveAsync(IReadOnlyCollection<string> paths, CancellationToken ct)
    {
        await t.Delay(600, ct);
        static IEnumerable<SpaceNode> Walk(SpaceNode n) => n.Children.SelectMany(Walk).Prepend(n);
        var set = paths.ToHashSet(StringComparer.OrdinalIgnoreCase);
        return Walk(DemoData.SpaceTree(@"C:\")).Where(n => set.Contains(n.Path)).Sum(n => n.SizeBytes);
    }
}

public sealed class DemoProtectionService(DemoTiming t, IClock clock, IHistoryService history, int seed = 2026) : IProtectionService
{
    private readonly Random _r = new(seed + 3);
    private DefenderStatus _status = new(true, clock.Now.AddHours(-20), "1.421.1187.0", clock.Now.AddDays(-3));
    private readonly HashSet<string> _applied = DemoData.PrivacyItems.Where(p => p.AlreadyProtected).Select(p => p.Id).ToHashSet();

    public async Task<DefenderStatus> GetDefenderStatusAsync(CancellationToken ct) { await t.Delay(200, ct); return _status; }

    public async Task<DefenderScanResult> RunDefenderScanAsync(DefenderScanKind kind, IProgress<ScanProgress>? progress, CancellationToken ct)
    {
        await DemoSteps.ScanTicker(t, _r, kind == DefenderScanKind.Quick ? 4200 : 9000, progress, ct);
        _status = _status with { LastScan = clock.Now };
        return new DefenderScanResult(kind == DefenderScanKind.Quick ? 48_212 : 612_904, []);
    }

    public Task<OperationResult> RemoveThreatsAsync(IReadOnlyCollection<string> threatIds, CancellationToken ct) =>
        Task.FromResult(new OperationResult(threatIds.Count, 0));

    public async Task<DefenderStatus> UpdateDefinitionsAsync(CancellationToken ct)
    {
        await t.Delay(2200, ct);
        _status = _status with { DefinitionsDate = clock.Now, DefinitionsVersion = "1.421.1203.0" };
        return _status;
    }

    public async Task<IReadOnlyList<PrivacyItem>> GetPrivacyItemsAsync(CancellationToken ct)
    {
        await t.Delay(300, ct);
        return DemoData.PrivacyItems.Select(p => p with { AlreadyProtected = _applied.Contains(p.Id) }).ToList();
    }

    public async Task<OperationResult> ApplyPrivacyAsync(IReadOnlyCollection<string> itemIds, IProgress<double>? progress, CancellationToken ct)
    {
        int i = 0;
        foreach (var id in itemIds)
        {
            await t.Delay(280, ct);
            _applied.Add(id);
            progress?.Report(++i / (double)itemIds.Count);
        }
        var names = DemoData.PrivacyItems.Where(p => itemIds.Contains(p.Id)).Select(p => p.Name);
        var e = await history.RecordAsync(ModuleId.Protection, $"Privacy: {Format.Plural(itemIds.Count, "setting")}", string.Join(", ", names), true, ct);
        return new OperationResult(itemIds.Count, 0, itemIds.Any(id => id is "uac-off" or "coreiso-off"), e.Id);
    }
}

public sealed class DemoPerformanceService(DemoTiming t, IHistoryService history) : IPerformanceService
{
    private readonly Dictionary<string, StartupItem> _startup = DemoData.StartupItems.ToDictionary(s => s.Id);
    private readonly List<HeavyConsumer> _heavy = DemoData.HeavyConsumers.ToList();

    public async Task<IReadOnlyList<StartupItem>> GetStartupItemsAsync(CancellationToken ct) { await t.Delay(400, ct); return _startup.Values.ToList(); }

    public async Task SetStartupEnabledAsync(string id, bool enabled, CancellationToken ct)
    {
        await t.Delay(150, ct);
        if (!_startup.TryGetValue(id, out var s)) throw new InvalidOperationException("That startup item is gone.");
        _startup[id] = s with { Enabled = enabled };
        await history.RecordAsync(ModuleId.Performance, $"{s.Name} {(enabled ? "starts" : "no longer starts")} with Windows", s.Location, true, ct);
    }

    public async Task<IReadOnlyList<HeavyConsumer>> GetHeavyConsumersAsync(CancellationToken ct) { await t.Delay(200, ct); return _heavy.ToList(); }

    public async Task QuitProcessAsync(int processId, CancellationToken ct)
    {
        await t.Delay(300, ct);
        _heavy.RemoveAll(h => h.ProcessId == processId);
    }

    public async Task<IReadOnlyList<MaintenanceTask>> GetMaintenanceTasksAsync(CancellationToken ct) { await t.Delay(200, ct); return DemoData.MaintenanceTasks; }

    public async Task<OperationResult> RunMaintenanceAsync(IReadOnlyCollection<string> taskIds, IProgress<RunProgress>? progress, CancellationToken ct)
    {
        var tasks = DemoData.MaintenanceTasks.Where(m => taskIds.Contains(m.Id)).ToList();
        foreach (var m in tasks)
            await DemoSteps.Fill(t, m.Id is "m-sfc" or "m-dism" ? 3000 : 900, p => progress?.Report(new RunProgress(m.Id, p, m.Name)), ct);
        var e = await history.RecordAsync(ModuleId.Performance, $"Maintenance: {Format.Plural(tasks.Count, "task")}", string.Join(", ", tasks.Select(m => m.Name)), false, ct);
        return new OperationResult(tasks.Count, 0, tasks.Any(m => m.RequiresRestart), e.Id);
    }

    public Task<IReadOnlyList<PerformancePreset>> GetPresetsAsync(CancellationToken ct) => Task.FromResult(DemoData.Presets);

    public async Task<OperationResult> ApplyPresetAsync(string presetId, IProgress<double>? progress, CancellationToken ct)
    {
        var preset = DemoData.Presets.FirstOrDefault(p => p.Id == presetId) ?? throw new InvalidOperationException("Unknown preset.");
        await DemoSteps.Fill(t, 300 * preset.TweakIds.Count, p => progress?.Report(p), ct);
        var e = await history.RecordAsync(ModuleId.Performance, $"Preset: {preset.Name}", Format.Plural(preset.TweakIds.Count, "change"), true, ct);
        return new OperationResult(preset.TweakIds.Count, 0, preset.RestartAfter, e.Id);
    }
}

public sealed class DemoSystemStatusService(DemoTiming t, IClock clock, int seed = 2026) : ISystemStatusService
{
    private readonly Random _r = new(seed + 4);
    private long _memUsed = 11_800_000_000;

    public async IAsyncEnumerable<SystemMetrics> WatchAsync(TimeSpan interval, [EnumeratorCancellation] CancellationToken ct)
    {
        const long memTotal = 16_000_000_000, diskTotal = 1_000_000_000_000;
        double phase = 0;
        while (!ct.IsCancellationRequested)
        {
            phase += 0.21;
            var cpu = Math.Clamp(18 + 12 * Math.Sin(phase) + _r.NextDouble() * 10 + (_r.Next(14) == 0 ? 35 : 0), 1, 100);
            _memUsed = Math.Clamp(_memUsed + _r.Next(-60, 70) * 1_000_000L, 6_000_000_000, 15_200_000_000);
            var down = (long)Math.Max(0, 1_400_000 + 1_200_000 * Math.Sin(phase * 1.7) + _r.Next(400_000));
            var up = (long)Math.Max(0, 120_000 + 90_000 * Math.Cos(phase) + _r.Next(60_000));
            yield return new SystemMetrics(clock.Now, Math.Round(cpu, 1), _memUsed, memTotal, 212_400_000_000, diskTotal, up, down, 76, true, true, 4_510_000_000);
            if (t.Scale <= 0) await Task.Yield();
            else await Task.Delay(TimeSpan.FromMilliseconds(interval.TotalMilliseconds * t.Scale), ct);
        }
    }

    public async Task<long> FreeRamAsync(CancellationToken ct)
    {
        await t.Delay(1100, ct);
        var freed = Math.Min(_memUsed - 6_000_000_000, 1_240_000_000);
        _memUsed -= freed;
        return freed;
    }
}
