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
public sealed class ClientScanService(ClientRuntime rt) : IScanService
{
    private readonly ConcurrentDictionary<M.ModuleId, M.ModuleScanResult> _last = new();
    private readonly ClientAppsService _apps = new(rt);
    private readonly ClientClutterService _clutter = new(rt);

    public const string CardCleanup = "cleanup", CardProtection = "protection", CardPerformance = "performance",
        CardApplications = "applications", CardClutter = "clutter";

    // ================= scan =================

    public async Task<M.ModuleScanResult> ScanAsync(M.ModuleId module, IProgress<M.ScanProgress> progress, CancellationToken ct)
    {
        var result = module switch
        {
            M.ModuleId.Cleanup => await ScanCleanupAsync(progress, ct).ConfigureAwait(false),
            M.ModuleId.Smart => await ScanSmartAsync(progress, ct).ConfigureAwait(false),
            M.ModuleId.Protection => await ScanProtectionAsync(progress, ct).ConfigureAwait(false),
            M.ModuleId.Performance => await ScanPerformanceAsync(progress, ct).ConfigureAwait(false),
            M.ModuleId.Applications => await ScanApplicationsAsync(progress, ct).ConfigureAwait(false),
            M.ModuleId.Clutter => await ScanClutterAsync(progress, ct).ConfigureAwait(false),
            _ => new M.ModuleScanResult(module, "Nothing to scan here", "", [], []),
        };
        _last[module] = result;
        return result;
    }

    private async Task<M.ModuleScanResult> ScanCleanupAsync(IProgress<M.ScanProgress>? progress, CancellationToken ct)
    {
        var snap = await rt.Cleanup.ScanAsync(progress, ct).ConfigureAwait(false);
        return BuildCleanup(snap);
    }

    internal static M.ModuleScanResult BuildCleanup(JunkSnapshot snap)
    {
        var cats = CleanupEngine.Categories(snap, e => CleanupEngine.CardFor(e.Rule));
        long Sel(string card) => cats.Where(c => c.CardKey == card).SelectMany(c => c.Items).Where(i => i.Selected).Sum(i => i.SizeBytes ?? 0);
        var total = cats.SelectMany(c => c.Items).Where(i => i.Selected).Sum(i => i.SizeBytes ?? 0);
        var appNotes = CleanupEngine.AppNotes(snap);
        var browserSub = "Edge, Chrome, Firefox and others. Cookies and passwords stay";
        var closeBrowsers = snap.Entries.Where(e => e.Status == Core.Cleanup.JunkStatus.AppRunning && CleanupEngine.CardFor(e.Rule) == CleanupEngine.CardBrowsers)
            .Select(e => e.Note).OfType<string>().ToList();
        if (closeBrowsers.Count > 0) browserSub = closeBrowsers[0].TrimEnd('.') + " too";
        var bin = snap.Entries.FirstOrDefault(e => e.Rule.Handler == JunkHandler.RecycleBin);
        var binSub = bin is { Ready: true } ? $"{Format.Plural(bin.FileCount, "item")} you deleted" : "Already empty";
        var sub = total > 0 ? "Review what will be cleaned, or clean it now." : "Nothing worth cleaning right now.";
        if (snap.HelperError is not null) sub += " System files weren't checked: the Clean My Windows helper isn't running.";
        else if (appNotes.Count > 0 && total > 0) sub += " Close open apps to clean their caches too.";
        return new M.ModuleScanResult(M.ModuleId.Cleanup,
            total > 0 ? $"{Format.Bytes(total)} of junk found" : "Your PC is already clean",
            sub,
            [
                new(CleanupEngine.CardJunk, "System junk", Sel(CleanupEngine.CardJunk), "bytes", null, "Temp files, update leftovers, logs and caches"),
                new(CleanupEngine.CardBrowsers, "Browser caches", Sel(CleanupEngine.CardBrowsers), "bytes", null, browserSub),
                new(CleanupEngine.CardRecycle, "Recycle Bin", Sel(CleanupEngine.CardRecycle), "bytes", null, binSub),
            ],
            cats);
    }

    private async Task<M.ModuleScanResult> ScanSmartAsync(IProgress<M.ScanProgress> progress, CancellationToken ct)
    {
        var mix = new ProgressMixer(progress, 3, 1, 1, 2, 2);
        var cleanupTask = rt.Cleanup.ScanAsync(mix.Part(0), ct);
        var defenderTask = DefenderAsync(mix.Part(1), ct);
        var updatesTask = UpdatesAsync(mix.Part(3), ct);
        var largeTask = Task.Run(() =>
        {
            var p = ClientClutterService.Estimator(mix.Part(4));
            var roots = rt.Options.ClutterRoots.Select(rt.System.Core.Files.ExpandEnvironment).Where(rt.System.Core.Files.DirectoryExists);
            return new LargeOldFinder(rt.System.Core.Files, rt.Time).Find(roots, null, p, ct);
        }, ct);
        mix.Part(2).Report(new M.ScanProgress(0.5, "Maintenance tasks"));
        var tasks = ClientPerformanceService.Tasks(rt).Where(t => t.Recommended).ToList();
        mix.Part(2).Report(new M.ScanProgress(1, ""));

        // One part failing (helper down, winget missing) must not sink the whole scan.
        var snap = await cleanupTask.ConfigureAwait(false);
        var defender = await Safe(defenderTask).ConfigureAwait(false);
        var updates = await Safe(updatesTask).ConfigureAwait(false) ?? [];
        var large = await Safe(largeTask).ConfigureAwait(false);
        ct.ThrowIfCancellationRequested();

        var cats = CleanupEngine.Categories(snap, _ => CardCleanup).ToList();
        if (tasks.Count > 0)
            cats.Add(new M.ReviewCategory("tasks", "Maintenance tasks", CardPerformance,
                tasks.Select(m => new M.ReviewItem("mt:" + m.Id, m.Name, m.Description, Date: m.LastRun)).ToList()));
        if (updates.Count > 0)
            cats.Add(new M.ReviewCategory("updates", "App updates", CardApplications,
                updates.Select(u => new M.ReviewItem("up:" + u.Id, u.Name, $"{u.FromVersion} → {u.ToVersion}")).ToList()));
        var junk = cats.Where(c => c.CardKey == CardCleanup).SelectMany(c => c.Items).Where(i => i.Selected).Sum(i => i.SizeBytes ?? 0);
        var largeBytes = large?.TotalBytes ?? 0;

        return new M.ModuleScanResult(M.ModuleId.Smart, "Your scan is complete", "Here's what Clean My Windows found. Press Run to take care of it.",
        [
            new(CardCleanup, "Cleanup", junk, "bytes", null, "of junk to clean"),
            DefenderCard(CardProtection, "Protection", defender),
            new(CardPerformance, "Performance", tasks.Count, tasks.Count == 1 ? "task" : "tasks", null, "maintenance tasks to run"),
            new(CardApplications, "Applications", updates.Count, updates.Count == 1 ? "update" : "updates", null,
                rt.System.Winget.IsAvailable ? "app updates waiting" : "App Installer (winget) isn't available"),
            new(CardClutter, "My Clutter", largeBytes, "bytes", null,
                large is null ? "Couldn't look through your folders" : $"in {Format.Plural(large.Items.Count, "large or old file")} to review", HasReview: false),
        ], cats);
    }

    private static async Task<T?> Safe<T>(Task<T> task) where T : class
    {
        try { return await task.ConfigureAwait(false); }
        catch (OperationCanceledException) { throw; }
        catch (Exception) { return null; }
    }

    private async Task<Ipc.DefenderStatusResult> DefenderAsync(IProgress<M.ScanProgress> p, CancellationToken ct)
    {
        p.Report(new M.ScanProgress(0.2, "Microsoft Defender"));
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
        if (s is null) return new(key, label, null, null, "Unknown", "Couldn't read Microsoft Defender's state", null, HasReview: false);
        if (!s.Available) return new(key, label, null, null, "Unavailable", "Microsoft Defender isn't running", 0, HasReview: false);
        if (!s.RealTimeOn) return new(key, label, null, null, "Off", "Real-time protection is off", 0, HasReview: false);
        var last = s.LastQuickScanUtc is { } l ? $" · last scan {Format.Ago(l, rt.Time.GetUtcNow())}" : "";
        return new(key, label, null, null, "Protected", "Microsoft Defender is on" + last, 1, HasReview: false);
    }

    private async Task<IReadOnlyList<M.AppUpdate>> UpdatesAsync(IProgress<M.ScanProgress> p, CancellationToken ct)
    {
        p.Report(new M.ScanProgress(0.1, "Checking for app updates"));
        var list = await _apps.GetUpdatesAsync(ct).ConfigureAwait(false);
        p.Report(new M.ScanProgress(1, ""));
        return list;
    }

    private async Task<M.ModuleScanResult> ScanProtectionAsync(IProgress<M.ScanProgress> progress, CancellationToken ct)
    {
        var mix = new ProgressMixer(progress, 1, 2);
        var defender = await Safe(DefenderAsync(mix.Part(0), ct)).ConfigureAwait(false);
        mix.Part(1).Report(new M.ScanProgress(0.2, "Privacy settings"));
        var defs = rt.Catalog.Toggles(Module.Protection);
        var states = await rt.Tweaks.DetectAsync(defs.Select(d => d.Id).ToList(), ct).ConfigureAwait(false);
        mix.Part(1).Report(new M.ScanProgress(1, ""));
        var items = ClientProtectionService.ToPrivacyItems(defs, states).Where(p => !p.AlreadyProtected && p.Risk != M.Risk.Expert).ToList();
        var cats = items.GroupBy(p => p.Group).Select(g => new M.ReviewCategory("pv-" + Mapping.Slug(g.Key), g.Key, "privacy",
            g.Select(p => new M.ReviewItem("pv:" + p.Id, p.Name, p.Description, Risk: p.Risk, Selected: p.SelectedByDefault)).ToList())).ToList();
        var protectedNow = defender is { Available: true, RealTimeOn: true };
        return new M.ModuleScanResult(M.ModuleId.Protection,
            protectedNow ? "Your PC is protected" : "Protection needs a look",
            items.Count > 0 ? "A few privacy settings can be tightened." : "Your privacy settings are already tight.",
            [
                DefenderCard("threats", "Threats", defender),
                new("privacy", "Privacy", items.Count(p => p.SelectedByDefault), "settings", null, "settings that share more than they need to"),
            ], cats);
    }

    private async Task<M.ModuleScanResult> ScanPerformanceAsync(IProgress<M.ScanProgress> progress, CancellationToken ct)
    {
        progress.Report(new M.ScanProgress(0.2, "Maintenance tasks"));
        var tasks = ClientPerformanceService.Tasks(rt).Where(t => t.Recommended).ToList();
        progress.Report(new M.ScanProgress(0.5, "Startup items"));
        var startup = await Task.Run(() => rt.System.Startup.List(), ct).ConfigureAwait(false);
        progress.Report(new M.ScanProgress(1, ""));
        var enabled = startup.Where(s => s.Enabled).ToList();
        var switchable = enabled.Where(s => ClientPerformanceService.IsPerUser(s.Source)).ToList();
        var heavy = switchable.Where(s => ClientPerformanceService.Impact(s.Impact) == M.StartupImpact.High).Select(s => s.Id).ToHashSet();
        var cats = new List<M.ReviewCategory>
        {
            new("maint", "Maintenance tasks", "maintenance", tasks.Select(m => new M.ReviewItem("mt:" + m.Id, m.Name, m.Description, Date: m.LastRun)).ToList()),
        };
        if (switchable.Count > 0)
            cats.Add(new M.ReviewCategory("startup", "Apps that start with Windows", "startup",
                switchable.Select(s => new M.ReviewItem("st:" + s.Id, s.Name,
                    $"{(string.IsNullOrEmpty(s.Publisher) ? "" : s.Publisher + " · ")}{ClientPerformanceService.Location(s.Source)}", Selected: heavy.Contains(s.Id))).ToList(),
                Note: "Ticked items are turned off at startup only. The apps still work when you open them."));
        return new M.ModuleScanResult(M.ModuleId.Performance, "A few things can speed up your PC", "Run the tasks below, or review them first.",
        [
            new("maintenance", "Maintenance", tasks.Count, tasks.Count == 1 ? "task" : "tasks", null, "recommended tasks to run"),
            new("startup", "Startup items", heavy.Count, "items", null,
                $"{Format.Plural(enabled.Count, "app")} start with Windows" + (enabled.Count > Core.SmartCare.PerformanceScanner.StartupThreshold ? ". Turning some off speeds up sign-in" : "")),
        ], cats);
    }

    private async Task<M.ModuleScanResult> ScanApplicationsAsync(IProgress<M.ScanProgress> progress, CancellationToken ct)
    {
        var mix = new ProgressMixer(progress, 2, 1, 1);
        var updatesTask = Safe(UpdatesAsync(mix.Part(0), ct));
        mix.Part(1).Report(new M.ScanProgress(0.3, "Installed apps"));
        var installed = await _apps.GetInstalledAsync(ct).ConfigureAwait(false);
        mix.Part(1).Report(new M.ScanProgress(1, ""));
        mix.Part(2).Report(new M.ScanProgress(0.3, "Built-in apps"));
        var builtin = (await _apps.GetBuiltInAppsAsync(ct).ConfigureAwait(false)).Where(b => b.Installed).ToList();
        mix.Part(2).Report(new M.ScanProgress(1, ""));
        var updates = await updatesTask.ConfigureAwait(false) ?? [];
        var now = rt.Time.GetUtcNow();
        // Only apps Windows can date: an unknown "last used" is not treated as unused.
        var unused = installed.Where(a => a.LastUsed is { } d && now - d > TimeSpan.FromDays(90)).ToList();

        var cats = new List<M.ReviewCategory>();
        if (updates.Count > 0)
            cats.Add(new("updates", "Updates", "updater", updates.Select(u => new M.ReviewItem("up:" + u.Id, u.Name, $"{u.FromVersion} → {u.ToVersion}")).ToList()));
        if (unused.Count > 0)
            cats.Add(new("unused", "Unused apps", "uninstaller", unused.Select(a => new M.ReviewItem("app:" + a.Id, a.Name, a.Publisher, a.SizeBytes, a.LastUsed, Selected: false)).ToList(),
                Note: "Each app's own uninstaller runs; some ask for permission."));
        var suggested = builtin.Where(b => b.Recommended).ToList();
        if (builtin.Count > 0)
            cats.Add(new("builtin", "Built-in apps", "builtin", builtin.Select(b => new M.ReviewItem("bi:" + b.Id, b.Name, b.Description, Selected: b.Recommended)).ToList(),
                Note: "Removed apps can be reinstalled from the Microsoft Store, or with Undo."));

        return new M.ModuleScanResult(M.ModuleId.Applications, "Your apps at a glance", "Update, remove what you don't use, and tidy built-in extras.",
        [
            new("updater", "Updates", updates.Count, "updates", null, rt.System.Winget.IsAvailable ? "apps have a newer version" : "App Installer (winget) isn't available"),
            unused.Count > 0
                ? new("uninstaller", "Unused apps", unused.Count, "apps", null, $"not opened in 3 months ({Format.Bytes(unused.Sum(a => a.SizeBytes))})")
                : new("uninstaller", "Installed apps", installed.Count, "apps", null, $"{Format.Bytes(installed.Sum(a => a.SizeBytes))} in total", HasReview: false),
            new("builtin", "Built-in apps", suggested.Count, "apps", null, "extras you can remove, and reinstall later"),
        ], cats);
    }

    private async Task<M.ModuleScanResult> ScanClutterAsync(IProgress<M.ScanProgress> progress, CancellationToken ct)
    {
        var mix = new ProgressMixer(progress, 3, 3, 2, 1);
        var tabs = new[] { M.ClutterTab.LargeOld, M.ClutterTab.Duplicates, M.ClutterTab.SimilarPhotos, M.ClutterTab.Downloads };
        var parts = await Task.WhenAll(tabs.Select((t, i) => Task.Run(() => _clutter.Scan(t, mix.Part(i), ct), ct))).ConfigureAwait(false);
        var cats = parts.SelectMany(p => p).ToList();
        long Sum(string key) => cats.Where(c => c.CardKey == key).SelectMany(c => c.Items).Sum(i => i.SizeBytes ?? 0);
        long Sel(string key) => cats.Where(c => c.CardKey == key).SelectMany(c => c.Items).Where(i => i.Selected).Sum(i => i.SizeBytes ?? 0);
        return new M.ModuleScanResult(M.ModuleId.Clutter, "Here's your clutter", "Nothing is removed until you choose it. Removed files go to the Recycle Bin.",
        [
            new(ClientClutterService.CardLarge, "Large & old files", Sum(ClientClutterService.CardLarge), "bytes", null, "over 100 MB or not opened in a year"),
            new(ClientClutterService.CardDuplicates, "Duplicates", Sel(ClientClutterService.CardDuplicates), "bytes", null, "identical files in more than one place"),
            new(ClientClutterService.CardPhotos, "Similar photos", Sel(ClientClutterService.CardPhotos), "bytes", null, "near-identical shots, best one kept"),
            new(ClientClutterService.CardDownloads, "Downloads", Sum(ClientClutterService.CardDownloads), "bytes", null, "installers and old files in Downloads"),
        ], cats);
    }

    // ================= run =================

    public async Task<M.RunSummary> RunAsync(M.ModuleId module, IReadOnlyCollection<string> selectedItemIds, IProgress<M.RunProgress> progress, CancellationToken ct)
    {
        var last = _last.GetValueOrDefault(module) ?? throw new InvalidOperationException("Scan first, then run.");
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
            _ => new M.RunSummary("Nothing to do here.", []),
        };
        foreach (var card in last.Cards) progress.Report(new M.RunProgress(card.Key, 1));
        _last.TryRemove(module, out _);   // results are stale now; the next Run needs a new scan
        return summary;
    }

    private static List<string> Strip(IEnumerable<string> ids, string prefix) =>
        ids.Where(i => i.StartsWith(prefix, StringComparison.Ordinal)).Select(i => i[prefix.Length..]).ToList();

    private async Task<M.RunSummary> RunCleanupAsync(IReadOnlyList<string> ids, IProgress<M.RunProgress> progress, CancellationToken ct)
    {
        var snap = rt.Cleanup.Last ?? throw new InvalidOperationException("Scan first, then clean.");
        var r = await rt.Cleanup.CleanAsync(snap, ids, e => CleanupEngine.CardFor(e.Rule), progress, M.ModuleId.Cleanup, ct).ConfigureAwait(false);
        if (r.ItemsCleaned == 0 && r.FailedItemIds.Count > 0)
            throw new InvalidOperationException(r.Notes.FirstOrDefault() ?? "Nothing could be cleaned.");
        var sub = $"{r.FreedText}." + HeldSentence(r, rt.Options.HoldDays)
            + (r.Notes.Count > 0 ? " " + string.Join(" ", r.Notes) : "");
        return new M.RunSummary(sub, CleanupStats(r, rt.Options.HoldDays), r.FreedBytes, r.HistoryId, r.HeldBytes, r.HeldUntil);
    }

    /// <summary>What a cleanup's done screen says about its hold: until when the held files can be put back.</summary>
    internal static string HeldSentence(CleanOutcome r, int holdDays) =>
        r.HeldBytes > 0 && r.HeldUntil is { } until ? $" Until {Format.Day(until)}, Undo cleanup puts those files back."
        : r.Held is not null ? $" Files you might want back stay in the holding folder for {holdDays} days."
        : "";

    /// <summary>The done screen's numbers: freed now, what frees on the hold's last day, files.</summary>
    internal static List<M.DoneStat> CleanupStats(CleanOutcome r, int holdDays)
    {
        List<M.DoneStat> stats = [new(Format.Bytes(r.FreedBytes), r.HeldBytes > 0 ? "freed now" : "freed")];
        if (r.HeldBytes > 0 && r.HeldUntil is { } until) stats.Add(new(Format.Bytes(r.HeldBytes), $"frees on {Format.Day(until)}"));
        stats.Add(new(Format.Num(r.FilesRemoved), "files"));
        if (r.Held is not null && r.HeldBytes == 0) stats.Add(new($"{holdDays} days", "to undo"));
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
                if (held > 0) notes.Add($"Junk: {r.FreedText}.");
                notes.AddRange(r.Notes);
            }
            // Needs administrator rights: nothing else has run yet, so the run stops here and the UI offers to restart
            // as administrator (the other parts would only half-finish Smart Care).
            catch (InvalidOperationException e) when (e is not ElevationRequiredException) { notes.Add("Cleanup: " + e.Message); }
        }
        progress.Report(new M.RunProgress(CardCleanup, 1));

        var tasks = Strip(ids, "mt:");
        var taskResult = tasks.Count == 0 ? null
            : await ClientPerformanceService.RunTasksAsync(rt, tasks, _ => CardPerformance, progress, record: true, ct).ConfigureAwait(false);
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

        var sub = notes.Count == 0 ? "Your PC is clean, protected and up to date." : "Done. " + string.Join(" ", notes.Distinct());
        return new M.RunSummary(sub,
        [
            new(Format.Bytes(freed), held > 0 ? "junk freed now" : "junk cleaned"),
            new(Format.Num(taskResult?.Succeeded ?? 0), "tasks run"),
            new(Format.Num(upResult?.Succeeded ?? 0), "apps updated"),
        ], freed, historyId, held, heldUntil);
    }

    private async Task<M.RunSummary> RunProtectionAsync(IReadOnlyList<string> ids, IProgress<M.RunProgress> progress, CancellationToken ct)
    {
        var pv = Strip(ids, "pv:");
        var names = pv.Select(id => rt.Catalog.Tweak(id)?.Name ?? id).ToList();
        var r = await rt.Tweaks.ApplyAsync(pv.Select(id => (id, true)).ToList(), M.ModuleId.Protection,
            $"Privacy: {Format.Plural(pv.Count, "setting")}", string.Join(", ", names),
            new SyncProgress<double>(f => progress.Report(new M.RunProgress("privacy", f))), ct).ConfigureAwait(false);
        if (r.Ok == 0 && r.Failed > 0) throw new InvalidOperationException("None of those settings could be changed.");
        var sub = $"{Format.Plural(r.Ok, "privacy setting")} tightened. Each can be undone in Settings."
            + (r.Failed > 0 ? $" {Format.Plural(r.Failed, "setting")} couldn't be changed." : "")
            + (r.Restart ? " Restart to finish." : "");
        return new M.RunSummary(sub, [new(Format.Num(r.Ok), "settings changed")], 0, r.HistoryId);
    }

    private async Task<M.RunSummary> RunPerformanceAsync(IReadOnlyList<string> ids, IProgress<M.RunProgress> progress, CancellationToken ct)
    {
        var tasks = Strip(ids, "mt:");
        var tr = tasks.Count == 0 ? new M.OperationResult(0, 0)
            : await ClientPerformanceService.RunTasksAsync(rt, tasks, _ => "maintenance", progress, record: true, ct).ConfigureAwait(false);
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
            throw new InvalidOperationException(tr.Message ?? notes.FirstOrDefault() ?? "Nothing could be run.");
        var sub = "Maintenance done." + (off > 0 ? " Startup items you turned off still open normally." : "")
            + (tr.RestartNeeded ? " Restart to finish." : "")
            + (tr.Message is { } m ? " " + m : "") + (notes.Count > 0 ? " " + notes[0] : "");
        return new M.RunSummary(sub, [new(Format.Num(tr.Succeeded), "tasks run"), new(Format.Num(off), "startup items off")], 0, tr.HistoryEntryId);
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
        var sub = $"{Format.Plural(upOk, "app")} updated, {Format.Plural(removed, "app")} uninstalled, {Format.Plural(biOk, "built-in app")} removed."
            + (notes.Count > 0 ? " " + string.Join(" ", notes.Distinct()) : "");
        return new M.RunSummary(sub, [new(Format.Num(upOk), "updated"), new(Format.Num(removed + biOk), "removed")], 0, historyId);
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
                throw new InvalidOperationException(firstError ?? "Those files couldn't be moved to the Recycle Bin. They may be open in another app.");
            return new M.RunSummary($"{Format.Plural(moved, "file")} ({Format.Bytes(bytes)}) moved to the Recycle Bin. Restore them from there if you change your mind.",
                [new(Format.Bytes(bytes), "moved"), new(Format.Num(moved), "files")], bytes);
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
