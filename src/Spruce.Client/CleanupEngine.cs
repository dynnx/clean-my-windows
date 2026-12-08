using Spruce.Client.Helper;
using Spruce.Client.State;
using Spruce.Core.Catalog;
using Spruce.Core.Cleanup;
using Spruce.Ipc;
using Spruce.Presentation.Infrastructure;
using M = Spruce.Presentation.Models;

namespace Spruce.Client;

/// <summary>One junk rule's result, from either side.</summary>
internal sealed record JunkEntry(
    string ItemId,
    JunkRule Rule,
    JunkStatus Status,
    long SizeBytes,
    long FileCount,
    bool DefaultSelected,
    string? Note,
    JunkFinding? Local,
    string? HelperItemId)
{
    public bool Ready => Status == JunkStatus.Ready;
}

/// <summary>ScannedUtc: when the scan finished. Results older than <see cref="CleanupEngine.ScanValidFor"/> are refused for
/// cleaning (the files may have changed; the cleaner also re-checks each file's size and times before it moves it).</summary>
internal sealed record JunkSnapshot(IReadOnlyList<JunkEntry> Entries, string? HelperToken, DateTimeOffset? HelperExpiresUtc, string? HelperError,
    DateTimeOffset? ScannedUtc = null)
{
    public JunkEntry? Find(string itemId) => Entries.FirstOrDefault(e => e.ItemId == itemId);
}

/// <summary>FreedBytes: space freed now (deleted files, handler results). HeldBytes: moved to a 7-day hold (this user's,
/// the helper's or both), still on the disk until <see cref="HeldUntil"/>; never part of FreedBytes. An older helper
/// (no <c>heldBytes</c> capability) counts its held files in its own freed bytes: they land in FreedBytes then.</summary>
internal sealed record CleanOutcome(long FreedBytes, int FilesRemoved, int FilesSkipped, int ItemsCleaned, IReadOnlyList<string> FailedItemIds,
    M.HeldCleanup? Held, string? HistoryId, IReadOnlyList<string> Notes, long HeldBytes = 0, DateTimeOffset? HeldUntil = null)
{
    /// <summary>"1.2 GB freed now, 300 MB frees on Dec 14" (or "1.2 GB freed").</summary>
    public string FreedText => Format.FreedAndHeld(FreedBytes, HeldBytes, HeldUntil);
}

/// <summary>
/// Junk scan and clean (Cleanup and Smart Care). Rules that live in the user's own folders (catalog
/// <c>needsAdmin: false</c>: %TEMP%, browser caches, the Recycle Bin) are scanned and cleaned here, as the signed-in
/// user, with Spruce.Core's JunkScanner / JunkCleaner; the helper runs as SYSTEM and would expand %LOCALAPPDATA% to
/// its own profile. Rules that need admin (Windows temp, update leftovers, the component store, system logs) go to
/// the helper (scanJunk → token → cleanJunk). Files that aren't caches go to the 7-day hold: the client's own
/// (%LocalAppData%\Clean My Windows\Holding) for user junk, the helper's for system junk; the cleanup's history entry and
/// <see cref="M.HeldCleanup"/> name both (<see cref="HeldRef"/>).
/// </summary>
internal sealed class CleanupEngine(ClientRuntime rt)
{
    public const string CardJunk = "junk", CardBrowsers = "browsers", CardRecycle = "recycle";

    private JunkSnapshot? _last;

    public JunkSnapshot? Last => Volatile.Read(ref _last);

    public static string CardFor(JunkRule rule) =>
        rule.Handler == JunkHandler.RecycleBin ? CardRecycle
        : string.Equals(rule.Group, "Browser caches", StringComparison.OrdinalIgnoreCase) ? CardBrowsers
        : CardJunk;

    /// <summary>Hello capability: <c>cleanJunk</c> reports held bytes apart (<c>heldBytes</c>, <c>holdExpiresUtc</c>) and
    /// leaves them out of <c>freedBytes</c>.</summary>
    public const string HeldBytesCapability = "heldBytes";

    /// <summary>Whether a rule's files go to the 7-day hold: the rule's own <c>hold</c> field in the catalog (the
    /// Spotify cache, logs, temp files: yes; browser caches, thumbnails, the Recycle Bin: no).</summary>
    public static bool ShouldHold(JunkRule rule) => JunkHolding.ShouldHold(rule);

    /// <summary>How long scan results may be acted on: the same window the helper gives its scan tokens.</summary>
    public static readonly TimeSpan ScanValidFor = TimeSpan.FromMinutes(30);

    /// <summary>Scans the catalog's junk rules. Expert rules (Prefetch) take part only when <paramref name="includeExpert"/>
    /// is true: Cleanup passes Expert mode, Smart Care never includes them. <paramref name="include"/> (Configure Scan)
    /// leaves out the rules it returns false for: they aren't scanned at all.</summary>
    public async Task<JunkSnapshot> ScanAsync(IProgress<M.ScanProgress>? progress, CancellationToken ct, bool includeExpert = false,
        Func<JunkRule, bool>? include = null)
    {
        var rules = Rules(rt.Catalog.Junk, includeExpert);
        if (include is not null) rules = rules.Where(include).ToList();
        var localRules = rules.Where(r => !r.NeedsAdmin).ToList();
        var adminRules = rules.Where(r => r.NeedsAdmin).ToList();
        var localWeight = localRules.Count == 0 ? 0 : adminRules.Count == 0 ? 1 : 0.6;

        var gate = new Lock();
        double lf = 0, hf = 0, lastReported = 0;
        void Report(string? ticker)
        {
            double v;
            lock (gate)
            {
                v = Math.Max(lastReported, lf * localWeight + hf * (1 - localWeight));
                lastReported = v;
            }
            progress?.Report(new M.ScanProgress(v, ticker is null ? "" : Format.MiddleTrim(ticker)));
        }

        var localTask = Task.Run(async () =>
        {
            if (localRules.Count == 0) return new JunkScanReport([]);
            var sys = rt.System;
            var scanner = new JunkScanner(sys.Core.Files, sys.RunningApps, sys.RecycleBin, rt.Time,
                JunkHandlers.CreateDefault(sys.Core, sys.RecycleBin, rt.ReparseProbe), rt.ReparseProbe, rt.Options.HoldingDirectory);
            return await scanner.ScanAsync(localRules, new SyncProgress<JunkScanProgress>(p =>
            {
                lock (gate) lf = Math.Max(lf, p.Fraction);
                Report(p.CurrentPath ?? p.RuleName);
            }), ct).ConfigureAwait(false);
        }, ct);

        var helperTask = Task.Run(async () =>
        {
            if (adminRules.Count == 0) return ((JunkScanResult?)null, (string?)null);
            try
            {
                var r = await rt.Helper.CallAsync((c, t) => c.ScanJunkAsync(adminRules.Select(x => x.Id).ToList(),
                    Progresses.Fraction((f, d) => { lock (gate) hf = f; Report(d); }), t, includeExpert), ct).ConfigureAwait(false);
                return (r, (string?)null);
            }
            catch (InvalidOperationException e) when (!ct.IsCancellationRequested)
            {
                return ((JunkScanResult?)null, e.Message);
            }
        }, ct);

        var local = await localTask.ConfigureAwait(false);
        var (helper, helperError) = await helperTask.ConfigureAwait(false);
        ct.ThrowIfCancellationRequested();

        var entries = new List<JunkEntry>();
        foreach (var f in local.Findings)
            entries.Add(new JunkEntry("u:" + f.Rule.Id, f.Rule, f.Status, f.SizeBytes, f.ItemCount, f.Selected, f.Note, f, null));

        var byId = rules.ToDictionary(r => r.Id, StringComparer.Ordinal);
        if (helper is not null)
        {
            foreach (var i in helper.Items)
            {
                if (!byId.TryGetValue(i.RuleId, out var rule)) continue;
                var status = MapStatus(i.Status);
                entries.Add(new JunkEntry("h:" + i.ItemId, rule, status, i.SizeBytes, i.FileCount,
                    i.DefaultSelected && status == JunkStatus.Ready, i.Note, null, i.ItemId));
            }
        }
        else
        {
            foreach (var rule in adminRules)
                entries.Add(new JunkEntry("h:" + rule.Id, rule, JunkStatus.Unavailable, 0, 0, false, helperError, null, null));
        }

        // Catalog order, so groups and rows come out the same every time.
        var order = rules.Select((r, i) => (r.Id, i)).ToDictionary(x => x.Id, x => x.i, StringComparer.Ordinal);
        entries.Sort((a, b) => order.GetValueOrDefault(a.Rule.Id).CompareTo(order.GetValueOrDefault(b.Rule.Id)));

        var snap = new JunkSnapshot(entries, helper?.ScanToken, helper?.ExpiresUtc, helperError, rt.Time.GetUtcNow());
        Volatile.Write(ref _last, snap);
        progress?.Report(new M.ScanProgress(1, ""));
        return snap;
    }

    /// <summary>The rules a scan covers: every rule but the Expert ones unless <paramref name="includeExpert"/>.</summary>
    internal static IReadOnlyList<JunkRule> Rules(IReadOnlyList<JunkRule> all, bool includeExpert) =>
        includeExpert ? all : all.Where(r => r.Risk != Risk.Expert).ToList();

    private static JunkStatus MapStatus(JunkItemStatus s) => s switch
    {
        JunkItemStatus.Ready => JunkStatus.Ready,
        JunkItemStatus.Empty => JunkStatus.Empty,
        JunkItemStatus.AppRunning => JunkStatus.AppRunning,
        JunkItemStatus.Refused => JunkStatus.Refused,
        JunkItemStatus.Unavailable => JunkStatus.Unavailable,
        _ => JunkStatus.Failed,
    };

    /// <summary>Review categories: one per catalog group (the Recycle Bin on its own), one row per rule with
    /// something to clean. <paramref name="cardOf"/> picks the result card each row counts towards.</summary>
    public static IReadOnlyList<M.ReviewCategory> Categories(JunkSnapshot snap, Func<JunkEntry, string> cardOf)
    {
        var cats = new List<M.ReviewCategory>();
        foreach (var g in snap.Entries.Where(e => e.Ready).GroupBy(GroupOf))
        {
            var items = g.Select(e => new M.ReviewItem(
                e.ItemId,
                e.Rule.Name,
                Detail(e),
                e.SizeBytes,
                null,
                Mapping.Risk(e.Rule.Risk),
                e.DefaultSelected)).ToList();
            var notes = snap.Entries.Where(e => e.Status == JunkStatus.AppRunning && GroupOf(e) == g.Key && e.Note is not null)
                .Select(e => e.Note!).Distinct().ToList();
            cats.Add(new M.ReviewCategory("junk-" + Mapping.Slug(g.Key), g.Key == RecycleGroup ? L.T("ScanCardRecycleBin") : g.Key, cardOf(g.First()), items,
                notes.Count > 0 ? string.Join(" ", notes) : null, IconKey: CardFor(g.First().Rule)));
        }
        return cats;

        // The Recycle Bin's group is keyed in English (the category id comes from it) and named in the UI language.
        static string GroupOf(JunkEntry e) => e.Rule.Handler == JunkHandler.RecycleBin ? RecycleGroup : e.Rule.Group;
    }

    private const string RecycleGroup = "Recycle Bin";

    private static string Detail(JunkEntry e)
    {
        var desc = e.Rule.Description;
        if (e.Rule.Handler == JunkHandler.RecycleBin)
            return e.FileCount > 0 ? L.Plural("CleanItems", e.FileCount) : desc;
        return e.FileCount > 0 && e.Rule.Handler == JunkHandler.Files ? L.Plural("CleanFilesDetail", e.FileCount, desc) : desc;
    }

    /// <summary>Apps to close before some caches can be cleaned ("Close Chrome to clean this.").</summary>
    public static IReadOnlyList<string> AppNotes(JunkSnapshot snap) =>
        snap.Entries.Where(e => e.Status == JunkStatus.AppRunning && e.Note is not null).Select(e => e.Note!).Distinct().ToList();

    /// <summary>Whether the connected helper reports held bytes apart from freed ones (<see cref="HeldBytesCapability"/>).</summary>
    private async Task<bool> HelperSplitsHeldAsync(CancellationToken ct)
    {
        try { return (await rt.Helper.HelloAsync(ct).ConfigureAwait(false)).Capabilities.Contains(HeldBytesCapability, StringComparer.Ordinal); }
        catch (InvalidOperationException) { return false; }
    }

    /// <summary>Cleans the given rows of <paramref name="snap"/>. Unknown or not-ready ids are ignored.</summary>
    public async Task<CleanOutcome> CleanAsync(JunkSnapshot snap, IReadOnlyCollection<string> itemIds, Func<JunkEntry, string> cardOf,
        IProgress<M.RunProgress>? progress, M.ModuleId module, CancellationToken ct)
    {
        if (snap.ScannedUtc is { } scanned && rt.Time.GetUtcNow() - scanned > ScanValidFor)
            throw new InvalidOperationException(L.T("CleanResultsTooOld"));
        var wanted = itemIds.ToHashSet(StringComparer.Ordinal);
        var picked = snap.Entries.Where(e => e.Ready && wanted.Contains(e.ItemId)).ToList();
        var notes = new List<string>();
        var failed = new List<string>();
        long freed = 0, helperHeld = 0;
        DateTimeOffset? helperHeldUntil = null;
        int removed = 0, skipped = 0;

        var cards = picked.GroupBy(cardOf).ToDictionary(g => g.Key, g => g.ToList(), StringComparer.Ordinal);
        double HelperShare(string card)
        {
            var list = cards[card];
            var total = list.Sum(e => Math.Max(1, e.SizeBytes));
            return list.Where(e => e.HelperItemId is not null).Sum(e => Math.Max(1, e.SizeBytes)) / (double)total;
        }

        HoldingInfo? helperHold = null;

        // 1. Everything the helper scanned, in one call: its scan token works once.
        var helperPicked = picked.Where(e => e.HelperItemId is not null).ToList();
        if (helperPicked.Count > 0)
        {
            if (snap.HelperToken is null || snap.HelperExpiresUtc is { } exp && exp <= rt.Time.GetUtcNow())
                throw new InvalidOperationException(L.T("CleanResultsTooOld"));
            var helperCards = helperPicked.Select(cardOf).Distinct().ToList();
            var shares = helperCards.ToDictionary(c => c, HelperShare);
            var r = await rt.Helper.CallAsync((c, t) => c.CleanJunkAsync(snap.HelperToken, helperPicked.Select(e => e.HelperItemId!).ToList(),
                Progresses.Fraction((f, d) =>
                {
                    foreach (var card in helperCards) progress?.Report(new M.RunProgress(card, f * shares[card], d is null ? null : Format.MiddleTrim(d)));
                }), t), ct).ConfigureAwait(false);
            freed += r.FreedBytes;
            // Held bytes are reported apart only by helpers that say so; an older one counted them in FreedBytes.
            if (await HelperSplitsHeldAsync(ct).ConfigureAwait(false) && r.HeldBytes > 0)
            {
                helperHeld = r.HeldBytes;
                helperHeldUntil = r.HoldExpiresUtc;
            }
            removed += r.FilesRemoved;
            skipped += r.FilesSkipped;
            failed.AddRange(r.FailedItemIds.Select(id => "h:" + id));
            // Files the helper holds (not caches) go to a hold of their own, named in its reply. Only that hold is linked:
            // an administrator lists every account's holds, so "the newest new one" could be someone else's cleanup.
            // Null = nothing held, or the helper can't list holds: no "Undo" link then.
            if (r.HoldRunId is { } holdRunId && helperPicked.Any(e => ShouldHold(e.Rule)))
                helperHold = (await rt.Holds.HelperHoldsAsync(ct).ConfigureAwait(false))?
                    .FirstOrDefault(h => string.Equals(h.RunId, holdRunId, StringComparison.Ordinal) && h.ItemCount > 0);
        }

        // 2. The user's own junk, card by card, here.
        var sys = rt.System;
        var handlers = JunkHandlers.CreateDefault(sys.Core, sys.RecycleBin, rt.ReparseProbe);
        string? holdDir = null;
        long heldBytes = 0;
        var heldFiles = 0;
        var heldItems = new List<HoldingStore.HeldFile>();
        M.HeldCleanup? held = null;
        try
        {
            foreach (var (card, list) in cards)
            {
                var local = list.Where(e => e.Local is not null).ToList();
                var hShare = HelperShare(card);
                if (local.Count == 0) { progress?.Report(new M.RunProgress(card, 1)); continue; }

                var toHold = local.Where(e => ShouldHold(e.Rule)).ToList();
                var direct = local.Where(e => !ShouldHold(e.Rule)).ToList();
                var holdWeight = toHold.Sum(e => Math.Max(1, e.SizeBytes)) / (double)local.Sum(e => Math.Max(1, e.SizeBytes));

                void Report(double g, string? path) =>
                    progress?.Report(new M.RunProgress(card, hShare + (1 - hShare) * Math.Clamp(g, 0, 1), path is null ? null : Format.MiddleTrim(path)));

                if (toHold.Count > 0)
                {
                    holdDir ??= rt.Holding.NewRun(rt.Time.GetUtcNow());
                    var cleaner = new JunkCleaner(sys.Core.Files, rt.ReparseProbe, handlers, sys.RunningApps, new CleanOptions { HoldingRoot = holdDir });
                    var res = await Task.Run(() => cleaner.CleanAsync(toHold.Select(e => e.Local!),
                        new SyncProgress<JunkCleanProgress>(p => Report(p.Fraction * holdWeight, p.CurrentPath ?? p.RuleName)), ct), ct).ConfigureAwait(false);
                    Collect(res, toHold);
                    heldBytes += res.HeldBytes;
                    heldFiles += res.HeldPaths.Count;
                    foreach (var h in res.HeldItems ?? [])
                        heldItems.Add(new HoldingStore.HeldFile(h.OriginalPath, Path.GetRelativePath(holdDir, h.HeldPath)));
                }
                if (direct.Count > 0)
                {
                    var cleaner = new JunkCleaner(sys.Core.Files, rt.ReparseProbe, handlers, sys.RunningApps, new CleanOptions());
                    var res = await Task.Run(() => cleaner.CleanAsync(direct.Select(e => e.Local!),
                        new SyncProgress<JunkCleanProgress>(p => Report(holdWeight + p.Fraction * (1 - holdWeight), p.CurrentPath ?? p.RuleName)), ct), ct).ConfigureAwait(false);
                    Collect(res, direct);
                }
                progress?.Report(new M.RunProgress(card, 1));
            }

            void Collect(JunkCleanResult res, List<JunkEntry> entries)
            {
                // Held files are still on the disk until the hold expires: not freed yet.
                freed += res.DeletedBytes;
                removed += res.RemovedFiles;
                skipped += res.Skipped.Count();
                foreach (var rr in res.Rules.Where(x => x.Error is not null))
                {
                    notes.Add(rr.Error!);
                    if (entries.FirstOrDefault(e => e.Rule.Id == rr.RuleId) is { } e) failed.Add(e.ItemId);
                }
            }
        }
        finally
        {
            // Sealed even when the clean is cancelled or fails part-way, so files already moved stay restorable.
            if (holdDir is not null)
            {
                var now = rt.Time.GetUtcNow();
                var manifest = new HoldingStore.Manifest(now, now.AddDays(rt.Options.HoldDays), heldBytes, heldFiles, heldItems);
                rt.Holding.Seal(holdDir, manifest);
                if (heldFiles > 0) held = new M.HeldCleanup(Path.GetFileName(holdDir), now, heldBytes, heldFiles, manifest.ExpiresAt);
            }
        }

        // One cleanup, one hold id (HeldRef): "Undo cleanup" and the history entry put back both halves.
        if (helperHold is not null)
            held = held is null ? CleanupHolds.FromHelper(helperHold) : CleanupHolds.Join(held, helperHold);

        // What went to the holds: freed on the day the later of the two expires.
        var totalHeld = heldBytes + helperHeld;
        DateTimeOffset? heldUntil = null;
        if (heldBytes > 0 && holdDir is not null) heldUntil = rt.Time.GetUtcNow().AddDays(rt.Options.HoldDays);
        if (helperHeld > 0)
            heldUntil = helperHeldUntil is { } h && (heldUntil is null || h > heldUntil) ? h
                : heldUntil ?? rt.Time.GetUtcNow().AddDays(rt.Options.HoldDays);

        var cleaned = picked.Count(e => !failed.Contains(e.ItemId));
        string? historyId = null;
        var outcome = new CleanOutcome(freed, removed, skipped, cleaned, failed.Distinct().ToList(), held, null, notes,
            totalHeld, totalHeld > 0 ? heldUntil : null);
        if (freed > 0 || totalHeld > 0 || cleaned > 0)
        {
            var names = string.Join(L.T("ListSeparator"), picked.Where(e => !failed.Contains(e.ItemId)).Select(e => e.Rule.Name).Take(6));
            if (cleaned > 6) names += L.T("ListSeparator") + "…";
            historyId = rt.Record(module, L.T("HistoryCleanup", outcome.FreedText), names,
                held is not null ? UndoKind.HeldCleanup : UndoKind.None, held?.Id).Id;
        }
        if (skipped > 0) notes.Add(L.Plural("CleanSkippedInUse", skipped));
        return outcome with { HistoryId = historyId, Notes = notes.Distinct().ToList() };
    }
}
