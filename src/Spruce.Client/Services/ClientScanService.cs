using System.Collections.Concurrent;
using Spruce.Client.Helper;
using Spruce.Client.Platform;
using Spruce.Core.Abstractions;
using Spruce.Core.Catalog;
using Spruce.Core.Clutter;
using Spruce.Core.Recommendations;
using Spruce.Presentation.Infrastructure;
using M = Spruce.Presentation.Models;
using Spruce.Presentation.Services;

namespace Spruce.Client.Services;

/// <summary>
/// The standard module flow (scan → cards → review → run) for Smart Care, Cleanup, Protection, Performance,
/// Applications and My Clutter. Each scan keeps what it found so Run acts on exactly those rows.
/// Review item ids carry their kind: "u:"/"h:" junk (client/helper), "mt:" maintenance task, "st:" startup item,
/// "up:" winget update, "app:" installed app, "bi:" built-in app, "pv:" privacy setting, "f:" a My Clutter file.
/// </summary>
public sealed class ClientScanService(ClientRuntime rt) : IScanService, Spruce.Presentation.ViewModels.IScopedScanService
{
    private readonly ConcurrentDictionary<M.ModuleId, M.ModuleScanResult> _last = new();
    private readonly ClientAppsService _apps = new(rt);
    private readonly ClientClutterService _clutter = new(rt);

    public const string CardCleanup = "cleanup", CardProtection = "protection", CardPerformance = "performance",
        CardApplications = "applications", CardClutter = "clutter";

    // ================= scan =================

    public Task<M.ModuleScanResult> ScanAsync(M.ModuleId module, IProgress<M.ScanProgress> progress, CancellationToken ct) =>
        ScanAsync(module, M.ScanScope.Everything(module), progress, ct);

    /// <summary>Configure Scan: the parts the scope leaves out (result card keys) are not scanned at all. Their cards may
    /// still come back empty; the flow drops them and their review rows anyway.</summary>
    public async Task<M.ModuleScanResult> ScanAsync(M.ModuleId module, M.ScanScope scope, IProgress<M.ScanProgress> progress, CancellationToken ct)
    {
        var result = module switch
        {
            M.ModuleId.Cleanup => await ScanCleanupAsync(scope, progress, ct).ConfigureAwait(false),
            M.ModuleId.Smart => await ScanSmartAsync(scope, progress, ct).ConfigureAwait(false),
            M.ModuleId.Protection => await ScanProtectionAsync(scope, progress, ct).ConfigureAwait(false),
            M.ModuleId.Performance => await ScanPerformanceAsync(scope, progress, ct).ConfigureAwait(false),
            M.ModuleId.Applications => await ScanApplicationsAsync(scope, progress, ct).ConfigureAwait(false),
            M.ModuleId.Clutter => await ScanClutterAsync(scope, progress, ct).ConfigureAwait(false),
            _ => new M.ModuleScanResult(module, L.T("ScanNothingTitle"), "", [], []),
        };
        _last[module] = result;
        return result;
    }

    private async Task<M.ModuleScanResult> ScanCleanupAsync(M.ScanScope scope, IProgress<M.ScanProgress>? progress, CancellationToken ct)
    {
        var snap = await rt.Cleanup.ScanAsync(progress, ct, includeExpert: rt.ExpertMode,
            include: scope.IsEverything ? null : r => scope.Includes(CleanupEngine.CardFor(r))).ConfigureAwait(false);
        return BuildCleanup(snap);
    }

    internal static M.ModuleScanResult BuildCleanup(JunkSnapshot snap)
    {
        var cats = CleanupEngine.Categories(snap, e => CleanupEngine.CardFor(e.Rule));
        long Sel(string card) => cats.Where(c => c.CardKey == card).SelectMany(c => c.Items).Where(i => i.Selected).Sum(i => i.SizeBytes ?? 0);
        var total = cats.SelectMany(c => c.Items).Where(i => i.Selected).Sum(i => i.SizeBytes ?? 0);
        var appNotes = CleanupEngine.AppNotes(snap);
        var browserSub = L.T("ScanCleanupBrowsersSub");
        var closeBrowsers = snap.Entries.Where(e => e.Status == Core.Cleanup.JunkStatus.AppRunning && CleanupEngine.CardFor(e.Rule) == CleanupEngine.CardBrowsers)
            .Select(e => e.Note).OfType<string>().ToList();
        if (closeBrowsers.Count > 0) browserSub = L.T("ScanCleanupBrowsersCloseToo", closeBrowsers[0].TrimEnd('.'));
        var bin = snap.Entries.FirstOrDefault(e => e.Rule.Handler == JunkHandler.RecycleBin);
        var binSub = bin is { Ready: true } ? L.Plural("ScanCleanupBinSub", bin.FileCount) : L.T("ScanCleanupBinEmpty");
        var sub = total > 0 ? L.T("ScanCleanupSubReview") : L.T("ScanCleanupSubNothing");
        if (snap.HelperError is not null) sub += " " + L.T("ScanCleanupSubNoHelper");
        else if (appNotes.Count > 0 && total > 0) sub += " " + L.T("ScanCleanupSubCloseApps");
        return new M.ModuleScanResult(M.ModuleId.Cleanup,
            total > 0 ? L.T("ScanCleanupTitleFound", Format.Bytes(total)) : L.T("ScanCleanupTitleClean"),
            sub,
            [
                new(CleanupEngine.CardJunk, L.T("ScanCardSystemJunk"), Sel(CleanupEngine.CardJunk), "bytes", null, L.T("ScanCardSystemJunkSub")),
                new(CleanupEngine.CardBrowsers, L.T("ScanCardBrowserCaches"), Sel(CleanupEngine.CardBrowsers), "bytes", null, browserSub),
                new(CleanupEngine.CardRecycle, L.T("ScanCardRecycleBin"), Sel(CleanupEngine.CardRecycle), "bytes", null, binSub),
            ],
            cats);
    }

    private async Task<M.ModuleScanResult> ScanSmartAsync(M.ScanScope scope, IProgress<M.ScanProgress> progress, CancellationToken ct)
    {
        var mix = new ProgressMixer(progress, 3, 1, 1, 2, 2);
        // Configure Scan: a part left out is not scanned (its progress share is reported done at once).
        Task<T> Part<T>(string key, int part, Func<Task<T>> scan, T skipped)
        {
            if (scope.Includes(key)) return scan();
            mix.Part(part).Report(new M.ScanProgress(1, ""));
            return Task.FromResult(skipped);
        }
        var cleanupTask = Part(CardCleanup, 0, () => rt.Cleanup.ScanAsync(mix.Part(0), ct, includeExpert: false), // Smart Care: never Expert rules (Prefetch)
            new JunkSnapshot([], null, null, null, rt.Time.GetUtcNow()));
        // Skipped parts give null (Safe() below reads null as "not known"); skipped updates give an empty list.
        var defenderTask = Part(CardProtection, 1, () => DefenderAsync(mix.Part(1), ct), null!);
        var updatesTask = Part(CardApplications, 3, () => UpdatesAsync(mix.Part(3), ct), []);
        var largeTask = Part(CardClutter, 4, () => Task.Run(() =>
        {
            var p = ClientClutterService.Estimator(mix.Part(4));
            var roots = rt.Options.ClutterRoots.Select(rt.System.Core.Files.ExpandEnvironment).Where(rt.System.Core.Files.DirectoryExists);
            return new LargeOldFinder(rt.System.Core.Files, rt.Time).Find(roots, null, p, ct);
        }, ct), null!);
        (List<M.ReviewItem> Items, int Selected, string? Note) tasks = ([], 0, null);
        if (scope.Includes(CardPerformance))
        {
            mix.Part(2).Report(new M.ScanProgress(0.5, L.T("ScanTickerMaintenance")));
            tasks = await RecommendedTasksAsync(ct).ConfigureAwait(false);
        }
        mix.Part(2).Report(new M.ScanProgress(1, ""));

        // One part failing (helper down, winget missing) must not sink the whole scan.
        var snap = await cleanupTask.ConfigureAwait(false);
        var defender = await Safe(defenderTask).ConfigureAwait(false);
        var updates = await Safe(updatesTask).ConfigureAwait(false) ?? [];
        var large = await Safe(largeTask).ConfigureAwait(false);
        ct.ThrowIfCancellationRequested();

        var cats = CleanupEngine.Categories(snap, _ => CardCleanup).ToList();
        if (tasks.Items.Count > 0)
            cats.Add(new M.ReviewCategory("tasks", L.T("ScanCatMaintenanceTasks"), CardPerformance, tasks.Items, Note: tasks.Note));
        if (updates.Count > 0)
            cats.Add(new M.ReviewCategory("updates", L.T("ScanCatAppUpdates"), CardApplications,
                updates.Select(u => new M.ReviewItem("up:" + u.Id, u.Name, L.T("ScanVersionChange", u.FromVersion, u.ToVersion))).ToList()));
        var junk = cats.Where(c => c.CardKey == CardCleanup).SelectMany(c => c.Items).Where(i => i.Selected).Sum(i => i.SizeBytes ?? 0);
        var largeBytes = large?.TotalBytes ?? 0;

        return new M.ModuleScanResult(M.ModuleId.Smart, L.T("ScanSmartTitle"), L.T("ScanSmartSub"),
        [
            new(CardCleanup, L.T("ScanCardCleanup"), junk, "bytes", null, L.T("ScanCardCleanupSub")),
            DefenderCard(CardProtection, L.T("ScanCardProtection"), defender),
            new(CardPerformance, L.T("ScanCardPerformance"), tasks.Selected, L.Plural("ScanUnitTask", tasks.Selected), null,
                tasks.Note is null ? L.T("ScanCardPerformanceSub") : L.T("ScanCardTasksNeedHelper")),
            new(CardApplications, L.T("ScanCardApplications"), updates.Count, L.Plural("ScanUnitUpdate", updates.Count), null,
                rt.System.Winget.IsAvailable ? L.T("ScanCardApplicationsSub") : L.T("ScanWingetMissing")),
            new(CardClutter, L.T("ScanCardClutter"), largeBytes, "bytes", null,
                large is null ? L.T("ScanCardClutterFailed") : L.Plural("ScanCardClutterSub", large.Items.Count), HasReview: false),
        ], cats);
    }

    /// <summary>The recommended maintenance tasks as review rows. While the helper can't be reached, the tasks that
    /// need it are listed unticked with a note, so a run without the helper doesn't pick them.</summary>
    private async Task<(List<M.ReviewItem> Items, int Selected, string? Note)> RecommendedTasksAsync(CancellationToken ct)
    {
        var tasks = ClientPerformanceService.Tasks(rt).Where(t => t.Recommended).ToList();
        var helper = !tasks.Any(t => ClientPerformanceService.NeedsHelper(t.Id)) || await rt.HelperReachableAsync(ct).ConfigureAwait(false);
        var items = tasks.Select(m => new M.ReviewItem("mt:" + m.Id, m.Name, m.Description, Date: m.LastRun,
            Selected: helper || !ClientPerformanceService.NeedsHelper(m.Id))).ToList();
        return (items, items.Count(i => i.Selected), helper ? null : L.T("ScanTasksNeedHelperNote"));
    }

    private static async Task<T?> Safe<T>(Task<T> task) where T : class
    {
        try { return await task.ConfigureAwait(false); }
        catch (OperationCanceledException) { throw; }
        catch (Exception) { return null; }
    }

    private async Task<Ipc.DefenderStatusResult> DefenderAsync(IProgress<M.ScanProgress> p, CancellationToken ct)
    {
        p.Report(new M.ScanProgress(0.2, L.T("ScanTickerDefender")));
        Ipc.DefenderStatusResult s;
        try { s = await rt.Helper.CallAsync((c, t) => c.DefenderStatusAsync(t), ct).ConfigureAwait(false); }
        catch (HelperUnavailableException)
        {
            var d = await rt.System.Defender.GetStatusAsync(ct).ConfigureAwait(false);
            s = new Ipc.DefenderStatusResult(d.Available, d.RealTimeOn, d.SignaturesUpdatedUtc, d.EngineVersion, d.LastQuickScanUtc);
        }
        p.Report(new M.ScanProgress(1, ""));
        return s;
    }

    internal M.ResultCard DefenderCard(string key, string label, Ipc.DefenderStatusResult? s)
    {
        if (s is null) return new(key, label, null, null, L.T("ScanDefenderUnknown"), L.T("ScanDefenderUnknownSub"), null, HasReview: false);
        if (!s.Available) return new(key, label, null, null, L.T("ScanDefenderUnavailable"), L.T("ScanDefenderUnavailableSub"), 0, HasReview: false);
        if (!s.RealTimeOn) return new(key, label, null, null, L.T("ScanDefenderOff"), L.T("ScanDefenderOffSub"), 0, HasReview: false);
        var on = s.LastQuickScanUtc is { } l ? L.T("ScanDefenderOnLastScan", Format.Ago(l, rt.Time.GetUtcNow())) : L.T("ScanDefenderOn");
        return new(key, label, null, null, L.T("ScanDefenderProtected"), on, 1, HasReview: false);
    }

    private async Task<IReadOnlyList<M.AppUpdate>> UpdatesAsync(IProgress<M.ScanProgress> p, CancellationToken ct)
    {
        p.Report(new M.ScanProgress(0.1, L.T("ScanTickerUpdates")));
        var list = await _apps.GetUpdatesAsync(ct).ConfigureAwait(false);
        p.Report(new M.ScanProgress(1, ""));
        return list;
    }

    private async Task<M.ModuleScanResult> ScanProtectionAsync(M.ScanScope scope, IProgress<M.ScanProgress> progress, CancellationToken ct)
    {
        var mix = new ProgressMixer(progress, 1, 2);
        var defender = scope.Includes("threats") ? await Safe(DefenderAsync(mix.Part(0), ct)).ConfigureAwait(false) : null;
        mix.Part(0).Report(new M.ScanProgress(1, ""));
        var items = new List<M.PrivacyItem>();
        if (scope.Includes("privacy"))
        {
            mix.Part(1).Report(new M.ScanProgress(0.2, L.T("ScanTickerPrivacy")));
            var defs = rt.Catalog.Toggles(Module.Protection);
            var states = await rt.Tweaks.DetectAsync(defs.Select(d => d.Id).ToList(), ct).ConfigureAwait(false);
            items = ClientProtectionService.ToPrivacyItems(defs, states).Where(p => p.Known && !p.AlreadyProtected && p.Risk != M.Risk.Expert).ToList();
        }
        mix.Part(1).Report(new M.ScanProgress(1, ""));
        var cats = items.GroupBy(p => p.Group).Select(g => new M.ReviewCategory("pv-" + Mapping.Slug(g.Key), g.Key, "privacy",
            g.Select(p => new M.ReviewItem("pv:" + p.Id, p.Name, p.Description, Risk: p.Risk, Selected: p.SelectedByDefault)).ToList())).ToList();
        var protectedNow = defender is { Available: true, RealTimeOn: true };
        return new M.ModuleScanResult(M.ModuleId.Protection,
            protectedNow ? L.T("ScanProtTitleProtected") : L.T("ScanProtTitleLook"),
            items.Count > 0 ? L.T("ScanProtSubTighten") : L.T("ScanProtSubTight"),
            [
                DefenderCard("threats", L.T("ScanCardThreats"), defender),
                new("privacy", L.T("ScanCardPrivacy"), items.Count(p => p.SelectedByDefault), L.T("ScanUnitSettings"), null, L.T("ScanCardPrivacySub")),
            ], cats);
    }

    private async Task<M.ModuleScanResult> ScanPerformanceAsync(M.ScanScope scope, IProgress<M.ScanProgress> progress, CancellationToken ct)
    {
        (List<M.ReviewItem> Items, int Selected, string? Note) tasks = ([], 0, null);
        if (scope.Includes("maintenance"))
        {
            progress.Report(new M.ScanProgress(0.2, L.T("ScanTickerMaintenance")));
            tasks = await RecommendedTasksAsync(ct).ConfigureAwait(false);
        }
        IReadOnlyList<StartupItem> startup = [];
        if (scope.Includes("startup"))
        {
            progress.Report(new M.ScanProgress(0.5, L.T("ScanTickerStartup")));
            startup = await Task.Run(() => rt.System.Startup.List(), ct).ConfigureAwait(false);
        }
        progress.Report(new M.ScanProgress(1, ""));
        var enabled = startup.Where(s => s.Enabled).ToList();
        var switchable = enabled.Where(s => ClientPerformanceService.IsPerUser(s) && !Spruce.Presentation.ViewModels.StartupIds.IsRunOnce(s.Id)).ToList();
        var heavy = switchable.Where(s => ClientPerformanceService.Impact(s.Impact) == M.StartupImpact.High).Select(s => s.Id).ToHashSet();
        var cats = new List<M.ReviewCategory>
        {
            new("maint", L.T("ScanCatMaintenanceTasks"), "maintenance", tasks.Items, Note: tasks.Note),
        };
        if (switchable.Count > 0)
            cats.Add(new M.ReviewCategory("startup", L.T("ScanCatStartup"), "startup",
                switchable.Select(s => new M.ReviewItem("st:" + s.Id, s.Name,
                    $"{(string.IsNullOrEmpty(s.Publisher) ? "" : s.Publisher + " · ")}{ClientPerformanceService.Location(s)}", Selected: heavy.Contains(s.Id))).ToList(),
                Note: L.T("ScanCatStartupNote")));
        return new M.ModuleScanResult(M.ModuleId.Performance, L.T("ScanPerfTitle"), L.T("ScanPerfSub"),
        [
            new("maintenance", L.T("ScanCardMaintenance"), tasks.Selected, L.Plural("ScanUnitTask", tasks.Selected), null,
                tasks.Note is null ? L.T("ScanCardMaintenanceSub") : L.T("ScanCardTasksNeedHelper")),
            new("startup", L.T("ScanCardStartup"), heavy.Count, L.T("ScanUnitItems"), null,
                enabled.Count > Core.SmartCare.PerformanceScanner.StartupThreshold
                    ? L.Plural("ScanCardStartupSubMany", enabled.Count) : L.Plural("ScanCardStartupSub", enabled.Count)),
        ], cats);
    }

    private async Task<M.ModuleScanResult> ScanApplicationsAsync(M.ScanScope scope, IProgress<M.ScanProgress> progress, CancellationToken ct)
    {
        var mix = new ProgressMixer(progress, 2, 1, 1);
        var updatesTask = scope.Includes("updater") ? Safe(UpdatesAsync(mix.Part(0), ct)) : Task.FromResult<IReadOnlyList<M.AppUpdate>?>([]);
        IReadOnlyList<M.InstalledApp> installed = [];
        if (scope.Includes("uninstaller"))
        {
            mix.Part(1).Report(new M.ScanProgress(0.3, L.T("ScanTickerInstalled")));
            installed = await _apps.GetInstalledAsync(ct).ConfigureAwait(false);
        }
        mix.Part(1).Report(new M.ScanProgress(1, ""));
        List<M.BuiltInApp> builtin = [];
        if (scope.Includes("builtin"))
        {
            mix.Part(2).Report(new M.ScanProgress(0.3, L.T("ScanTickerBuiltIn")));
            builtin = (await _apps.GetBuiltInAppsAsync(ct).ConfigureAwait(false)).Where(b => b.Installed).ToList();
        }
        mix.Part(2).Report(new M.ScanProgress(1, ""));
        var updates = await updatesTask.ConfigureAwait(false) ?? [];
        var now = rt.Time.GetUtcNow();
        // Only apps Windows can date: an unknown "last used" is not treated as unused.
        var unused = installed.Where(a => a.LastUsed is { } d && now - d > TimeSpan.FromDays(90)).ToList();

        var cats = new List<M.ReviewCategory>();
        if (updates.Count > 0)
            cats.Add(new("updates", L.T("ScanCatUpdates"), "updater", updates.Select(u => new M.ReviewItem("up:" + u.Id, u.Name, L.T("ScanVersionChange", u.FromVersion, u.ToVersion))).ToList()));
        if (unused.Count > 0)
            cats.Add(new("unused", L.T("ScanCatUnused"), "uninstaller", unused.Select(a => new M.ReviewItem("app:" + a.Id, a.Name, a.Publisher, a.SizeBytes, a.LastUsed, Selected: false)).ToList(),
                Note: L.T("ScanCatUnusedNote")));
        var suggested = builtin.Where(b => b.Recommended).ToList();
        if (builtin.Count > 0)
            cats.Add(new("builtin", L.T("ScanCatBuiltIn"), "builtin", builtin.Select(b => new M.ReviewItem("bi:" + b.Id, b.Name, b.Description, Selected: b.Recommended)).ToList(),
                Note: L.T("ScanCatBuiltInNote")));

        return new M.ModuleScanResult(M.ModuleId.Applications, L.T("ScanAppsTitle"), L.T("ScanAppsSub"),
        [
            new("updater", L.T("ScanCatUpdates"), updates.Count, L.T("ScanUnitUpdates"), null, rt.System.Winget.IsAvailable ? L.T("ScanCardUpdaterSub") : L.T("ScanWingetMissing")),
            unused.Count > 0
                ? new("uninstaller", L.T("ScanCatUnused"), unused.Count, L.T("ScanUnitApps"), null, L.T("ScanCardUnusedSub", Format.Bytes(unused.Sum(a => a.SizeBytes))))
                : new("uninstaller", L.T("ScanTickerInstalled"), installed.Count, L.T("ScanUnitApps"), null, L.T("ScanCardInstalledSub", Format.Bytes(installed.Sum(a => a.SizeBytes))), HasReview: false),
            new("builtin", L.T("ScanCatBuiltIn"), suggested.Count, L.T("ScanUnitApps"), null, L.T("ScanCardBuiltInSub")),
        ], cats);
    }

    private async Task<M.ModuleScanResult> ScanClutterAsync(M.ScanScope scope, IProgress<M.ScanProgress> progress, CancellationToken ct)
    {
        var mix = new ProgressMixer(progress, 3, 3, 2, 1);
        var tabs = new[] { M.ClutterTab.LargeOld, M.ClutterTab.Duplicates, M.ClutterTab.SimilarPhotos, M.ClutterTab.Downloads };
        string[] keys = [ClientClutterService.CardLarge, ClientClutterService.CardDuplicates, ClientClutterService.CardPhotos, ClientClutterService.CardDownloads];
        var parts = await Task.WhenAll(tabs.Select((t, i) =>
        {
            if (scope.Includes(keys[i])) return Task.Run(() => _clutter.Scan(t, mix.Part(i), ct), ct);
            mix.Part(i).Report(new M.ScanProgress(1, ""));
            return Task.FromResult<IReadOnlyList<M.ReviewCategory>>([]);
        })).ConfigureAwait(false);
        var cats = parts.SelectMany(p => p).ToList();
        long Sum(string key) => cats.Where(c => c.CardKey == key).SelectMany(c => c.Items).Sum(i => i.SizeBytes ?? 0);
        long Sel(string key) => cats.Where(c => c.CardKey == key).SelectMany(c => c.Items).Where(i => i.Selected).Sum(i => i.SizeBytes ?? 0);
        return new M.ModuleScanResult(M.ModuleId.Clutter, L.T("ScanClutterTitle"), L.T("ScanClutterSub"),
        [
            new(ClientClutterService.CardLarge, L.T("ScanCardLarge"), Sum(ClientClutterService.CardLarge), "bytes", null, L.T("ScanCardLargeSub")),
            new(ClientClutterService.CardDuplicates, L.T("ScanCardDuplicates"), Sel(ClientClutterService.CardDuplicates), "bytes", null, L.T("ScanCardDuplicatesSub")),
            new(ClientClutterService.CardPhotos, L.T("ScanCardPhotos"), Sel(ClientClutterService.CardPhotos), "bytes", null, L.T("ScanCardPhotosSub")),
            new(ClientClutterService.CardDownloads, L.T("ScanCardDownloads"), Sum(ClientClutterService.CardDownloads), "bytes", null, L.T("ScanCardDownloadsSub")),
        ], cats);
    }

    // ================= run =================

    public async Task<M.RunSummary> RunAsync(M.ModuleId module, IReadOnlyCollection<string> selectedItemIds, IProgress<M.RunProgress> progress, CancellationToken ct)
    {
        var last = _last.GetValueOrDefault(module) ?? throw new InvalidOperationException(L.T("ScanFirstRun"));
        var ids = selectedItemIds.Count > 0
            ? selectedItemIds.ToList()
            : last.Categories.SelectMany(c => c.Items).Where(i => i.Selected && i.Risk == M.Risk.Safe).Select(i => i.Id).ToList();
        var cardOfItem = last.Categories.SelectMany(c => c.Items.Select(i => (i.Id, c.CardKey)))
            .GroupBy(x => x.Id).ToDictionary(g => g.Key, g => g.First().CardKey, StringComparer.Ordinal);
        var summary = module switch
        {
            M.ModuleId.Cleanup => await RunCleanupAsync(ids, progress, ct).ConfigureAwait(false),
            M.ModuleId.Smart => await RunSmartAsync(ids, progress, ct).ConfigureAwait(false),
            M.ModuleId.Protection => await RunProtectionAsync(ids, progress, ct).ConfigureAwait(false),
            M.ModuleId.Performance => await RunPerformanceAsync(ids, progress, ct).ConfigureAwait(false),
            M.ModuleId.Applications => await RunApplicationsAsync(ids, progress, ct).ConfigureAwait(false),
            M.ModuleId.Clutter => await RunClutterAsync(ids, cardOfItem, progress, ct).ConfigureAwait(false),
            _ => new M.RunSummary(L.T("RunNothingToDo"), []),
        };
        foreach (var card in last.Cards) progress.Report(new M.RunProgress(card.Key, 1));
        _last.TryRemove(module, out _);   // results are stale now; the next Run needs a new scan
        return summary;
    }

    private static List<string> Strip(IEnumerable<string> ids, string prefix) =>
        ids.Where(i => i.StartsWith(prefix, StringComparison.Ordinal)).Select(i => i[prefix.Length..]).ToList();

    private async Task<M.RunSummary> RunCleanupAsync(IReadOnlyList<string> ids, IProgress<M.RunProgress> progress, CancellationToken ct)
    {
        var snap = rt.Cleanup.Last ?? throw new InvalidOperationException(L.T("ScanFirstClean"));
        var r = await rt.Cleanup.CleanAsync(snap, ids, e => CleanupEngine.CardFor(e.Rule), progress, M.ModuleId.Cleanup, ct).ConfigureAwait(false);
        if (r.ItemsCleaned == 0 && r.FailedItemIds.Count > 0)
            throw new InvalidOperationException(r.Notes.FirstOrDefault() ?? L.T("RunNothingCleaned"));
        var sub = $"{r.FreedText}." + HeldSentence(r, rt.Options.HoldDays)
            + (r.Notes.Count > 0 ? " " + string.Join(" ", r.Notes) : "");
        return new M.RunSummary(sub, CleanupStats(r, rt.Options.HoldDays), r.FreedBytes, r.HistoryId, r.HeldBytes, r.HeldUntil);
    }

    /// <summary>What a cleanup's done screen says about its hold: until when the held files can be put back.</summary>
    internal static string HeldSentence(CleanOutcome r, int holdDays) =>
        r.HeldBytes > 0 && r.HeldUntil is { } until ? " " + L.T("RunHeldUntil", Format.Day(until))
        : r.Held is not null ? " " + L.Plural("RunHeldDays", holdDays)
        : "";

    /// <summary>The done screen's numbers: freed now, what frees on the hold's last day, files.</summary>
    internal static List<M.DoneStat> CleanupStats(CleanOutcome r, int holdDays)
    {
        List<M.DoneStat> stats = [new(Format.Bytes(r.FreedBytes), r.HeldBytes > 0 ? L.T("RunStatFreedNow") : L.T("RunStatFreed"))];
        if (r.HeldBytes > 0 && r.HeldUntil is { } until) stats.Add(new(Format.Bytes(r.HeldBytes), L.T("RunStatFreesOn", Format.Day(until))));
        stats.Add(new(Format.Num(r.FilesRemoved), L.T("RunStatFiles")));
        if (r.Held is not null && r.HeldBytes == 0) stats.Add(new(L.Plural("RunStatDays", holdDays), L.T("RunStatToUndo")));
        return stats;
    }

    private async Task<M.RunSummary> RunSmartAsync(IReadOnlyList<string> ids, IProgress<M.RunProgress> progress, CancellationToken ct)
    {
        long freed = 0, held = 0;
        DateTimeOffset? heldUntil = null;
        string? historyId = null;
        var notes = new List<string>();
        var junkIds = ids.Where(i => i.StartsWith("u:", StringComparison.Ordinal) || i.StartsWith("h:", StringComparison.Ordinal)).ToList();
        if (junkIds.Count > 0 && rt.Cleanup.Last is { } snap)
        {
            try
            {
                var r = await rt.Cleanup.CleanAsync(snap, junkIds, _ => CardCleanup, progress, M.ModuleId.Cleanup, ct).ConfigureAwait(false);
                freed = r.FreedBytes;
                held = r.HeldBytes;
                heldUntil = r.HeldUntil;
                historyId = r.HistoryId;
                if (held > 0) notes.Add(L.T("RunSmartJunkNote", r.FreedText));
                notes.AddRange(r.Notes);
            }
            // Needs administrator rights: nothing else has run yet, so the run stops here and the UI offers to restart
            // as administrator (the other parts would only half-finish Smart Care).
            catch (InvalidOperationException e) when (e is not ElevationRequiredException) { notes.Add(L.T("RunSmartCleanupNote", e.Message)); }
        }
        progress.Report(new M.RunProgress(CardCleanup, 1));

        // Tasks the helper must run are skipped with a note when it can't be reached; the run still finishes.
        var tasks = Strip(ids, "mt:");
        var taskResult = tasks.Count == 0 ? null
            : (await ClientPerformanceService.RunTasksAsync(rt, tasks, _ => CardPerformance, progress, record: true, ct).ConfigureAwait(false)).Result;
        if (taskResult?.Message is { } tm) notes.Add(tm);
        progress.Report(new M.RunProgress(CardPerformance, 1));

        var ups = Strip(ids, "up:");
        M.OperationResult? upResult = null;
        if (ups.Count > 0)
        {
            try { upResult = await _apps.UpdateManyAsync(ups, _ => CardApplications, progress, ct, record: true).ConfigureAwait(false); }
            catch (InvalidOperationException e) { notes.Add(e.Message); }
        }
        if (upResult?.Message is { } um) notes.Add(um);

        var sub = notes.Count == 0 ? L.T("RunSmartAllDone") : L.T("RunSmartDoneNotes", string.Join(" ", notes.Distinct()));
        return new M.RunSummary(sub,
        [
            new(Format.Bytes(freed), held > 0 ? L.T("RunStatJunkFreedNow") : L.T("RunStatJunkCleaned")),
            new(Format.Num(taskResult?.Succeeded ?? 0), L.T("RunStatTasksRun")),
            new(Format.Num(upResult?.Succeeded ?? 0), L.T("RunStatAppsUpdated")),
        ], freed, historyId, held, heldUntil);
    }

    private async Task<M.RunSummary> RunProtectionAsync(IReadOnlyList<string> ids, IProgress<M.RunProgress> progress, CancellationToken ct)
    {
        var pv = Strip(ids, "pv:");
        var names = pv.Select(id => rt.Catalog.Tweak(id)?.Name ?? id).ToList();
        var r = await rt.Tweaks.ApplyAsync(pv.Select(id => (id, true)).ToList(), M.ModuleId.Protection,
            L.Plural("HistoryPrivacy", pv.Count), string.Join(L.T("ListSeparator"), names),
            new SyncProgress<double>(f => progress.Report(new M.RunProgress("privacy", f))), ct).ConfigureAwait(false);
        if (r.Ok == 0 && r.Failed > 0) throw new InvalidOperationException(L.T("RunProtNoneChanged"));
        var sub = L.Plural("RunProtTightened", r.Ok)
            + (r.Failed > 0 ? " " + L.Plural("RunSettingsNotChanged", r.Failed) : "")
            + (r.Restart ? " " + L.T("RunRestartToFinish") : "");
        return new M.RunSummary(sub, [new(Format.Num(r.Ok), L.T("RunStatSettingsChanged"))], 0, r.HistoryId);
    }

    private async Task<M.RunSummary> RunPerformanceAsync(IReadOnlyList<string> ids, IProgress<M.RunProgress> progress, CancellationToken ct)
    {
        // Tasks the helper must run are skipped with a note when it can't be reached; startup items still switch off.
        var tasks = Strip(ids, "mt:");
        var run = tasks.Count == 0 ? new ClientPerformanceService.TaskRun(new M.OperationResult(0, 0), null)
            : await ClientPerformanceService.RunTasksAsync(rt, tasks, _ => "maintenance", progress, record: true, ct).ConfigureAwait(false);
        var tr = run.Result;
        progress.Report(new M.RunProgress("maintenance", 1));

        var startup = Strip(ids, "st:");
        int off = 0, failed = 0;
        var notes = new List<string>();
        for (var i = 0; i < startup.Count; i++)
        {
            try { await ClientPerformanceService.SetStartupAsync(rt, startup[i], false, record: true, ct).ConfigureAwait(false); off++; }
            catch (InvalidOperationException e) { failed++; notes.Add(e.Message); }
            progress.Report(new M.RunProgress("startup", (i + 1) / (double)startup.Count));
        }
        if (tr.Succeeded + off == 0 && tr.Failed + failed > 0)
        {
            // Nothing ran and the helper was missing: the helper sheet says how to get it.
            if (run.HelperMissing is { } missing) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(missing);
            throw new InvalidOperationException(tr.Message ?? notes.FirstOrDefault() ?? L.T("RunNothingRun"));
        }
        var sub = L.T("RunPerfDone") + (off > 0 ? " " + L.T("RunPerfStartupOff") : "")
            + (tr.RestartNeeded ? " " + L.T("RunRestartToFinish") : "")
            + (tr.Message is { } m ? " " + m : "") + (notes.Count > 0 ? " " + notes[0] : "");
        return new M.RunSummary(sub, [new(Format.Num(tr.Succeeded), L.T("RunStatTasksRun")), new(Format.Num(off), L.T("RunStatStartupOff"))], 0, tr.HistoryEntryId);
    }

    private async Task<M.RunSummary> RunApplicationsAsync(IReadOnlyList<string> ids, IProgress<M.RunProgress> progress, CancellationToken ct)
    {
        var notes = new List<string>();
        var ups = Strip(ids, "up:");
        var upOk = 0;
        if (ups.Count > 0)
        {
            try { upOk = (await _apps.UpdateManyAsync(ups, _ => "updater", progress, ct).ConfigureAwait(false)).Succeeded; }
            catch (InvalidOperationException e) { notes.Add(e.Message); }
        }

        var apps = Strip(ids, "app:");
        var removed = 0;
        for (var i = 0; i < apps.Count; i++)
        {
            try
            {
                await _apps.UninstallAsync(apps[i], [], new SyncProgress<double>(f => progress.Report(new M.RunProgress("uninstaller", (i + f) / apps.Count))), ct)
                    .ConfigureAwait(false);
                removed++;
            }
            catch (InvalidOperationException e) { notes.Add(e.Message); }
        }

        var builtin = Strip(ids, "bi:");
        var biOk = 0;
        string? historyId = null;
        if (builtin.Count > 0)
        {
            try
            {
                var r = await _apps.RemoveBuiltInAsync(builtin, new SyncProgress<double>(f => progress.Report(new M.RunProgress("builtin", f))), ct).ConfigureAwait(false);
                biOk = r.Succeeded;
                historyId = r.HistoryEntryId;
                if (r.Message is not null) notes.Add(r.Message);
            }
            catch (InvalidOperationException e) { notes.Add(e.Message); }
        }
        if (upOk + removed + biOk == 0 && notes.Count > 0) throw new InvalidOperationException(notes[0]);
        var sub = L.T("RunAppsSummary", L.Plural("RunAppsUpdated", upOk), L.Plural("RunAppsUninstalled", removed), L.Plural("RunAppsBuiltInRemoved", biOk))
            + (notes.Count > 0 ? " " + string.Join(" ", notes.Distinct()) : "");
        return new M.RunSummary(sub, [new(Format.Num(upOk), L.T("RunStatUpdated")), new(Format.Num(removed + biOk), L.T("RunStatRemoved"))], 0, historyId);
    }

    private Task<M.RunSummary> RunClutterAsync(IReadOnlyList<string> ids, IReadOnlyDictionary<string, string> cardOfItem, IProgress<M.RunProgress> progress, CancellationToken ct) =>
        Task.Run(() =>
        {
            var files = ids.Where(i => i.StartsWith(ListedPaths.Prefix, StringComparison.Ordinal)).ToList();
            // The whole run has to fit in the Recycle Bin, not each card alone: check it all before anything moves.
            if (RecycleBatch.Refusal(rt.Recycle, ClientClutterService.Sized(rt.ClutterListed, files)) is { } full)
                throw new InvalidOperationException(full);
            long bytes = 0;
            var moved = 0;
            string? firstError = null;
            foreach (var g in files.GroupBy(i => cardOfItem.GetValueOrDefault(i, ClientClutterService.CardLarge)))
            {
                try
                {
                    var r = ClientClutterService.Recycle(rt, rt.ClutterListed, g.ToList(), ct);
                    bytes += r.Bytes;
                    moved += r.Moved; // only what really reached the Recycle Bin
                }
                catch (InvalidOperationException e) { firstError ??= e.Message; }
                progress.Report(new M.RunProgress(g.Key, 1));
            }
            if (moved == 0 && ids.Count > 0)
                throw new InvalidOperationException(firstError ?? L.T("ClutterNotMoved"));
            return new M.RunSummary(L.Plural("RunClutterMoved", moved, Format.Bytes(bytes)),
                [new(Format.Bytes(bytes), L.T("RunStatMoved")), new(Format.Num(moved), L.T("RunStatFiles"))], bytes);
        }, ct);

    // ================= recommendations =================

    public async Task<IReadOnlyList<M.Recommendation>> GetRecommendationsAsync(CancellationToken ct)
    {
        var snapshot = await Task.Run(() => RecommendationEngine.CollectAsync(rt.System, rt.Time, ct), ct).ConfigureAwait(false);
        return new RecommendationEngine().Evaluate(snapshot).Select(Mapping.Recommendation).ToList();
    }
}

/// <summary>Folds several weighted parts' progress into one 0..1 value that never goes backwards, keeping the latest
/// non-empty ticker line.</summary>
internal sealed class ProgressMixer(IProgress<M.ScanProgress>? target, params double[] weights)
{
    private readonly double[] _fractions = new double[weights.Length];
    private readonly double _total = weights.Sum(w => Math.Max(0.0001, w));
    private readonly Lock _gate = new();
    private double _last;
    private string _ticker = "";

    public IProgress<M.ScanProgress> Part(int index) => new SyncProgress<M.ScanProgress>(p =>
    {
        lock (_gate)
        {
            _fractions[index] = Math.Max(_fractions[index], Math.Clamp(p.Fraction, 0, 1));
            var v = 0.0;
            for (var i = 0; i < weights.Length; i++) v += _fractions[i] * Math.Max(0.0001, weights[i]);
            _last = Math.Max(_last, v / _total);
            if (!string.IsNullOrEmpty(p.Ticker)) _ticker = p.Ticker;
            target?.Report(new M.ScanProgress(_last, _ticker));
        }
    });
}
