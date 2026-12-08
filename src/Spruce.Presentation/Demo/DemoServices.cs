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
        var tools = new DemoToolsService(timing, history);
        return new SpruceServices(
            Scan: new DemoScanService(timing, history, seed, clock),
            Tweaks: new DemoTweakService(timing, history),
            Clean: clean,
            Apps: new DemoAppsService(timing, history, tools.MarkInstalled),
            Clutter: new DemoClutterService(timing, seed),
            SpaceLens: new DemoSpaceLensService(timing, seed),
            Protection: new DemoProtectionService(timing, clock, history, seed),
            Performance: new DemoPerformanceService(timing, history),
            SystemStatus: new DemoSystemStatusService(timing, clock, seed),
            History: history,
            Sound: sound ?? new SilentSoundService(),
            Settings: settings ?? new InMemorySettingsStore(),
            Clock: clock,
            Tools: tools);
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
                return new(module, L.T("ScanCleanupTitleFound", Format.Bytes(total)), L.T("ScanCleanupSubReview"),
                [
                    new("junk", L.T("ScanCardSystemJunk"), Sel("junk"), "bytes", null, L.T("ScanCardSystemJunkSub")),
                    new("browsers", L.T("ScanCardBrowserCaches"), Sel("browsers"), "bytes", null, L.T("DemoBrowsersSub")),
                    new("recycle", L.T("ScanCardRecycleBin"), Sel("recycle"), "bytes", null, "226 items on 2 drives"),
                ], cats);
            }
            case ModuleId.Smart:
            {
                var junk = _cleaned ? Shrink(DemoData.CleanupCategories()) : DemoData.CleanupCategories();
                var cats = junk.Select(c => c with { CardKey = "cleanup" }).ToList();
                cats.Add(new ReviewCategory("tasks", L.T("ScanCatMaintenanceTasks"), "performance",
                    DemoData.MaintenanceTasks.Where(m => m.Recommended).Select(m => new ReviewItem(m.Id, m.Name, m.Description)).ToList()));
                cats.Add(new ReviewCategory("updates", L.T("ScanCatAppUpdates"), "applications",
                    DemoData.Updates.Select(u => new ReviewItem(u.Id, u.Name, L.T("ScanVersionChange", u.FromVersion, u.ToVersion), u.DownloadBytes)).ToList()));
                var junkBytes = cats.Where(c => c.CardKey == "cleanup").SelectMany(c => c.Items).Where(i => i.Selected).Sum(i => i.SizeBytes ?? 0);
                return new(module, L.T("ScanSmartTitle"), L.T("ScanSmartSub"),
                [
                    new("cleanup", L.T("ScanCardCleanup"), junkBytes, "bytes", null, L.T("ScanCardCleanupSub")),
                    new("protection", L.T("ScanCardProtection"), null, null, L.T("DemoNoThreats"), L.T("ScanDefenderOn"), 1, HasReview: false),
                    new("performance", L.T("ScanCardPerformance"), 4, L.T("ScanUnitTasks"), null, L.T("ScanCardPerformanceSub")),
                    new("applications", L.T("ScanCardApplications"), DemoData.Updates.Count, L.T("ScanUnitUpdates"), null, L.T("ScanCardApplicationsSub")),
                    new("clutter", L.T("ScanCardClutter"), 61_400 * MB, "bytes", null, L.T("DemoClutterSub"), 0.38, HasReview: false),
                ], cats);
            }
            case ModuleId.Protection:
            {
                var items = DemoData.PrivacyItems.Where(p => !p.AlreadyProtected && p.Risk != Risk.Expert).ToList();
                var cats = items.GroupBy(p => p.Group).Select(g => new ReviewCategory("pv-" + g.Key, g.Key, "privacy",
                    g.Select(p => new ReviewItem(p.Id, p.Name, p.Description, Risk: p.Risk, Selected: p.SelectedByDefault)).ToList())).ToList();
                return new(module, L.T("ScanProtTitleProtected"), L.T("DemoProtSub"),
                [
                    new("threats", L.T("ScanCardThreats"), null, null, L.T("DemoNoThreats"), "Quick scan of 48,212 items", 1, HasReview: false),
                    new("privacy", L.T("ScanCardPrivacy"), items.Count(p => p.SelectedByDefault), L.T("ScanUnitSettings"), null, L.T("ScanCardPrivacySub")),
                ], cats);
            }
            case ModuleId.Performance:
            {
                var tasks = DemoData.MaintenanceTasks.Where(m => m.Recommended).ToList();
                var heavy = DemoData.StartupItems.Where(s => s.Enabled && s.Impact == StartupImpact.High).ToList();
                return new(module, L.T("ScanPerfTitle"), L.T("ScanPerfSub"),
                [
                    new("maintenance", L.T("ScanCardMaintenance"), tasks.Count, L.T("ScanUnitTasks"), null, L.T("ScanCardMaintenanceSub")),
                    new("startup", L.T("ScanCardStartup"), heavy.Count, L.T("ScanUnitItems"), null, L.T("DemoStartupSub", DemoData.StartupItems.Count(s => s.Enabled))),
                ],
                [
                    new("maint", L.T("ScanCatMaintenanceTasks"), "maintenance", tasks.Select(m => new ReviewItem(m.Id, m.Name, m.Description)).ToList()),
                    new("startup", L.T("DemoCatStartup"), "startup", heavy.Select(s => new ReviewItem(s.Id, s.Name, $"{s.Publisher} · {s.Location}")).ToList(),
                        Note: L.T("DemoCatStartupNote")),
                ]);
            }
            case ModuleId.Applications:
            {
                var unused = DemoData.InstalledApps.Where(a => a.LastUsed is null || DateTimeOffset.Now - a.LastUsed > TimeSpan.FromDays(90)).ToList();
                var builtin = DemoData.BuiltIn.Where(b => b.Installed && b.Recommended).ToList();
                return new(module, L.T("ScanAppsTitle"), L.T("ScanAppsSub"),
                [
                    new("updater", L.T("ScanCatUpdates"), DemoData.Updates.Count, L.T("ScanUnitUpdates"), null, L.T("ScanCardUpdaterSub")),
                    new("uninstaller", L.T("ScanCatUnused"), unused.Count, L.T("ScanUnitApps"), null, L.T("ScanCardUnusedSub", Format.Bytes(unused.Sum(a => a.SizeBytes)))),
                    new("builtin", L.T("ScanCatBuiltIn"), builtin.Count, L.T("ScanUnitApps"), null, L.T("ScanCardBuiltInSub")),
                ],
                [
                    new("updates", L.T("ScanCatUpdates"), "updater", DemoData.Updates.Select(u => new ReviewItem(u.Id, u.Name, L.T("ScanVersionChange", u.FromVersion, u.ToVersion), u.DownloadBytes)).ToList()),
                    new("unused", L.T("ScanCatUnused"), "uninstaller", unused.Select(a => new ReviewItem(a.Id, a.Name, a.Publisher, a.SizeBytes, a.LastUsed, Selected: false)).ToList()),
                    new("builtin", L.T("ScanCatBuiltIn"), "builtin", builtin.Select(b => new ReviewItem(b.Id, b.Name, b.Description)).ToList()),
                ]);
            }
            case ModuleId.Clutter:
            {
                var cats = Enum.GetValues<ClutterTab>().SelectMany(DemoData.ClutterCategories).ToList();
                long Sum(string key) => cats.Where(c => c.CardKey == key).SelectMany(c => c.Items).Sum(i => i.SizeBytes ?? 0);
                return new(module, L.T("ScanClutterTitle"), L.T("ScanClutterSub"),
                [
                    new("large", L.T("ScanCardLarge"), Sum("large"), "bytes", null, L.T("ScanCardLargeSub")),
                    new("duplicates", L.T("ScanCardDuplicates"), Sum("duplicates"), "bytes", null, L.T("ScanCardDuplicatesSub")),
                    new("photos", L.T("ScanCardPhotos"), Sum("photos"), "bytes", null, L.T("ScanCardPhotosSub")),
                    new("downloads", L.T("ScanCardDownloads"), Sum("downloads"), "bytes", null, L.T("ScanCardDownloadsSub")),
                ], cats);
            }
            default:
                return new(module, L.T("ScanNothingTitle"), "", [], []);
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
                      + (junkHeld > 0 ? " " + L.T("RunHeldUntil", Format.Day(heldUntil)) : "");
                stats = junkHeld > 0
                    ? [new(Format.Bytes(freed - junkHeld), L.T("RunStatFreedNow")), new(Format.Bytes(junkHeld), L.T("RunStatFreesOn", Format.Day(heldUntil))), new(Format.Num(picked.Count), L.T("ScanUnitItems"))]
                    : [new(Format.Bytes(freed), L.T("RunStatFreed")), new(Format.Num(picked.Count), L.T("ScanUnitItems"))];
                freed -= junkHeld;
                break;
            case ModuleId.Smart:
                _cleaned = true;
                sub = junkHeld > 0
                    ? L.T("RunSmartDoneNotes", L.T("RunSmartJunkNote", Format.FreedAndHeld(junkFreed, junkHeld, heldUntil)))
                    : L.T("RunSmartAllDone");
                stats =
                [
                    new(Format.Bytes(junkFreed), junkHeld > 0 ? L.T("RunStatJunkFreedNow") : L.T("RunStatJunkCleaned")),
                    new(Format.Num(picked.Count(p => p.CardKey == "performance")), L.T("RunStatTasksRun")),
                    new(Format.Num(picked.Count(p => p.CardKey == "applications")), L.T("RunStatAppsUpdated")),
                ];
                break;
            case ModuleId.Protection:
                sub = L.Plural("RunProtTightened", picked.Count);
                stats = [new(Format.Num(0), L.T("DemoStatThreats")), new(Format.Num(picked.Count), L.T("RunStatSettingsChanged"))];
                break;
            case ModuleId.Performance:
                sub = L.T("RunPerfDone") + " " + L.T("RunPerfStartupOff");
                stats = [new(Format.Num(picked.Count(p => p.CardKey == "maintenance")), L.T("RunStatTasksRun")), new(Format.Num(picked.Count(p => p.CardKey == "startup")), L.T("RunStatStartupOff"))];
                break;
            default:
                sub = L.Plural("DemoItemsDone", picked.Count);
                stats = [new(Format.Num(picked.Count), L.T("ScanUnitItems")), new(Format.Bytes(freed), L.T("RunStatFreed"))];
                break;
        }
        var title = module == ModuleId.Cleanup
            ? L.T("HistoryCleanup", Format.FreedAndHeld(freed, junkHeld, heldUntil))
            : L.Plural("DemoHistoryItems", picked.Count, ModuleCatalog.Get(module).Name);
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
            if (i < 0) throw new InvalidOperationException(L.T("HistoryGone"));
            if (!_entries[i].CanUndo || _entries[i].Undone) throw new InvalidOperationException(L.T("HistoryCantUndo"));
            _entries[i] = _entries[i] with { Undone = true };
        }
        Changed?.Invoke(this, EventArgs.Empty);
        return Task.CompletedTask;
    }
}

public sealed class DemoTweakService(DemoTiming t, IHistoryService history) : ITweakService
{
    /// <summary>"Hibernation on" / "Hibernation off": one change in a history entry's detail line.</summary>
    internal static string OnOff(string name, bool on) => on ? L.T("HistoryChangeOn", name) : L.T("HistoryChangeOff", name);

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
        var entry = await history.RecordAsync(ModuleId.Tweaks, L.Plural("HistoryTweaks", applied.Count),
            string.Join(L.T("ListSeparator"), applied.Select(c => OnOff(_state[c.Id].Name, c.TurnOn))), true, ct);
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
        var entry = await history.RecordAsync(ModuleId.Cleanup, L.T("HistoryCleanup", Format.FreedAndHeld(0, bytes, until)), L.Plural("CleanItems", all.Count), true, ct);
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

/// <param name="onInstalled">Told each catalog id the demo installs (My Tools turns its card to Launch).</param>
public sealed class DemoAppsService(DemoTiming t, IHistoryService history, Action<string>? onInstalled = null) : IAppsService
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
        var app = _apps.FirstOrDefault(a => a.Id == appId) ?? throw new InvalidOperationException(L.T("AppsGone"));
        await DemoSteps.Fill(t, 1800 + 200 * leftoverIds.Count, p => progress?.Report(p), ct);
        _apps.Remove(app);
        var e = await history.RecordAsync(ModuleId.Applications, L.T("HistoryUninstalled", app.Name), L.Plural("DemoLeftoversRemoved", leftoverIds.Count), false, ct);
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
        var e = await history.RecordAsync(ModuleId.Applications, L.Plural("HistoryUpdatedApps", n), string.Join(L.T("ListSeparator"), updateIds), false, ct);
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
        var e = await history.RecordAsync(ModuleId.Applications, L.Plural("HistoryRemovedBuiltIn", ids.Count), string.Join(L.T("ListSeparator"), ids.Select(x => _builtIn.GetValueOrDefault(x)?.Name ?? x)), true, ct);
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

    /// <summary>Demo installs: each app is queued, "downloads" with a rising percentage, installs, and is marked
    /// installed; an app that is already installed is skipped. Cancel stops a download at once and the queue after an
    /// app that is installing, like the real service.</summary>
    public async Task<OperationResult> InstallAsync(IReadOnlyCollection<string> catalogIds, IProgress<RunProgress>? progress, CancellationToken ct)
    {
        foreach (var id in catalogIds) progress?.Report(InstallProgress.Report(id, InstallPhase.Queued));
        int ok = 0, present = 0, failed = 0;
        var names = new List<string>();
        foreach (var id in catalogIds)
        {
            if (ct.IsCancellationRequested) { progress?.Report(InstallProgress.Report(id, InstallPhase.Cancelled)); continue; }
            if (!_catalog.TryGetValue(id, out var c))
            {
                failed++;
                progress?.Report(InstallProgress.Report(id, InstallPhase.Failed, reason: L.T("InstallFailNotFound")));
                continue;
            }
            if (c.Installed) { present++; progress?.Report(InstallProgress.Report(id, InstallPhase.AlreadyInstalled)); continue; }
            try
            {
                for (int pct = 0; pct <= 100; pct += 10)
                {
                    await t.Delay(110, ct);
                    progress?.Report(InstallProgress.Report(id, InstallPhase.Downloading, pct));
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                progress?.Report(InstallProgress.Report(id, InstallPhase.Cancelled));
                continue;
            }
            progress?.Report(InstallProgress.Report(id, InstallPhase.Installing));
            await t.Delay(500, CancellationToken.None); // an install that started finishes
            _catalog[id] = c with { Installed = true };
            onInstalled?.Invoke(id);
            progress?.Report(InstallProgress.Report(id, InstallPhase.Installed));
            ok++;
            names.Add(c.Name);
        }
        string? hid = null;
        if (ok > 0)
            hid = (await history.RecordAsync(ModuleId.Applications, L.Plural("HistoryInstalledApps", ok), string.Join(L.T("ListSeparator"), names), false, CancellationToken.None)).Id;
        return new OperationResult(ok + present, failed, false, hid, failed > 0 ? L.Plural("AppsNotInstalled", failed) : null);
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
        var e = await history.RecordAsync(ModuleId.Applications, L.Plural("HistoryFeatures", changes.Count),
            string.Join(L.T("ListSeparator"), changes.Select(c => DemoTweakService.OnOff(_features[c.Key].Name, c.Value))), true, ct);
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
        var e = await history.RecordAsync(ModuleId.Protection, L.Plural("HistoryPrivacy", itemIds.Count), string.Join(L.T("ListSeparator"), names), true, ct);
        return new OperationResult(itemIds.Count, 0, itemIds.Any(id => id is "uac-off" or "coreiso-off"), e.Id);
    }
}

public sealed class DemoPerformanceService(DemoTiming t, IHistoryService history) : IPerformanceService
{
    private readonly Dictionary<string, StartupItem> _startup = DemoData.StartupItems.Concat(MoreStartup()).ToDictionary(s => s.Id);
    private readonly List<HeavyConsumer> _heavy = DemoData.HeavyConsumers.ToList();

    /// <summary>The other kinds the real startup list shows: a run-once entry (remove only), a task of this account and
    /// a system task (needs administrator rights). Ids follow Spruce.Windows' scheme (StartupIds).</summary>
    private static IEnumerable<StartupItem> MoreStartup() =>
    [
        new(@"runonce:hkcu:NvidiaSetupCleanup", "NvidiaSetupCleanup", "NVIDIA Corporation", L.T("StartupSourceRunOnceUser"), StartupImpact.None, true),
        new(@"task:user:\Contoso Notes Updater", "Contoso Notes Updater", "Contoso", L.T("StartupSourceTaskUser"), StartupImpact.Low, true),
        new(@"task:machine:\Fabrikam\Fabrikam Peripheral Service", "Fabrikam Peripheral Service", "Fabrikam", L.T("StartupSourceTaskMachine"), StartupImpact.Low, true),
    ];

    public async Task<IReadOnlyList<StartupItem>> GetStartupItemsAsync(CancellationToken ct) { await t.Delay(400, ct); return _startup.Values.ToList(); }

    public async Task SetStartupEnabledAsync(string id, bool enabled, CancellationToken ct)
    {
        await t.Delay(150, ct);
        if (!_startup.TryGetValue(id, out var s)) throw new InvalidOperationException(L.T("StartupGone"));
        _startup[id] = s with { Enabled = enabled };
        var title = Spruce.Presentation.ViewModels.StartupIds.IsRunOnce(id)
            ? (enabled ? L.T("HistoryRunOncePutBack", s.Name) : L.T("HistoryRunOnceRemoved", s.Name))
            : enabled ? L.T("HistoryStartupOn", s.Name) : L.T("HistoryStartupOff", s.Name);
        await history.RecordAsync(ModuleId.Performance, title, s.Location, true, ct);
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
        var e = await history.RecordAsync(ModuleId.Performance, L.Plural("HistoryMaintenance", tasks.Count), string.Join(L.T("ListSeparator"), tasks.Select(m => m.Name)), false, ct);
        return new OperationResult(tasks.Count, 0, tasks.Any(m => m.RequiresRestart), e.Id);
    }

    public Task<IReadOnlyList<PerformancePreset>> GetPresetsAsync(CancellationToken ct) => Task.FromResult(DemoData.Presets);

    public async Task<OperationResult> ApplyPresetAsync(string presetId, IProgress<double>? progress, CancellationToken ct)
    {
        var preset = DemoData.Presets.FirstOrDefault(p => p.Id == presetId) ?? throw new InvalidOperationException(L.T("PresetUnknown"));
        await DemoSteps.Fill(t, 300 * preset.TweakIds.Count, p => progress?.Report(p), ct);
        var e = await history.RecordAsync(ModuleId.Performance, L.T("HistoryPreset", preset.Name), L.Plural("HistoryChanges", preset.TweakIds.Count), true, ct);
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
