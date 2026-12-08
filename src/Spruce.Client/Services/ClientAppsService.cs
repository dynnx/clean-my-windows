using Spruce.Client.Catalog;
using Spruce.Client.Helper;
using Spruce.Client.Platform;
using Spruce.Core.Abstractions;
using Spruce.Core.Cleanup;
using Spruce.Core.IO;
using Spruce.Ipc;
using Spruce.Presentation.Infrastructure;
using M = Spruce.Presentation.Models;
using Spruce.Presentation.Services;
using Spruce.Presentation.ViewModels;
using Spruce.Windows;

namespace Spruce.Client.Services;

/// <summary>
/// Applications. In-process, as the user: the installed-apps list, leftovers, each app's own uninstaller (it asks
/// for admin rights itself when it needs them), winget updates and installs (winget asks per package), and built-in
/// Store apps (removal is a catalog run in the user's own journal, so it can be undone; reinstall from the Store).
/// Through the helper: Windows features.
/// </summary>
public sealed class ClientAppsService(ClientRuntime rt) : IAppsService
{
    // ---- installed + uninstaller ----

    public async Task<IReadOnlyList<M.InstalledApp>> GetInstalledAsync(CancellationToken ct)
    {
        var apps = await Task.Run(() => rt.System.InstalledApps.List(), ct).ConfigureAwait(false);
        rt.Apps.Remember(apps);
        return apps.Select(Map).ToList();
    }

    public static M.InstalledApp Map(InstalledApp a) => new(
        a.Id, a.Name, a.Publisher ?? "", a.Version ?? "", a.SizeBytes ?? 0, a.LastUsed,
        a.Kind == InstalledAppKind.Store ? M.AppSource.Store : a.WingetId is not null ? M.AppSource.Winget : M.AppSource.Win32);

    /// <summary>Leftovers are only looked for once the app is gone (or its entry is an orphan): while it is installed,
    /// its folders are not leftovers yet, so this is usually empty before an uninstall.</summary>
    public async Task<IReadOnlyList<M.AppLeftover>> GetLeftoversAsync(string appId, CancellationToken ct)
    {
        var app = rt.Apps.Find(appId);
        if (app is null) return [];
        var found = await Task.Run(() => rt.System.InstalledApps.FindLeftovers(app), ct).ConfigureAwait(false);
        var map = new Dictionary<string, Leftover>(StringComparer.Ordinal);
        var list = new List<M.AppLeftover>();
        var guard = rt.DeleteGuard();
        for (var i = 0; i < found.Count; i++)
        {
            var id = $"lo:{i}";
            map[id] = found[i];
            var refused = OnDisk(found[i]) ? LeftoverRefusal(found[i].Path, guard) : null;
            // Folders are offered unticked: a guess about a folder that may hold someone's data should be a choice.
            list.Add(new M.AppLeftover(id, Kind(found[i].Kind), found[i].Path, found[i].SizeBytes,
                refused is null && CanRemoveAsUser(found[i]) && found[i].Kind != LeftoverKind.Folder, refused));
        }
        rt.Apps.RememberLeftovers(appId, map);
        return list;
    }

    private static string Kind(LeftoverKind k) => k switch
    {
        LeftoverKind.Folder => L.T("LeftoverFolder"),
        LeftoverKind.File => L.T("LeftoverFile"),
        LeftoverKind.RegistryKey => L.T("LeftoverRegistryKey"),
        LeftoverKind.Shortcut => L.T("LeftoverShortcut"),
        LeftoverKind.Service => L.T("LeftoverService"),
        _ => L.T("LeftoverScheduledTask"),
    };

    /// <summary>Leftovers in this account's own folders and registry; the rest need admin rights the client doesn't have.</summary>
    public static bool CanRemoveAsUser(Leftover l)
    {
        if (l.Kind == LeftoverKind.RegistryKey) return l.Path.StartsWith(@"HKCU\", StringComparison.OrdinalIgnoreCase);
        if (l.Kind is LeftoverKind.Service or LeftoverKind.ScheduledTask) return false;
        var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile, Environment.SpecialFolderOption.DoNotVerify);
        return !string.IsNullOrEmpty(profile) && l.Path.StartsWith(profile.TrimEnd('\\') + @"\", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Last check before a leftover goes to the Recycle Bin: never anything the user delete guard refuses (drives,
    /// Windows, Program Files, profiles, AppData and Known Folder roots and what holds them), nor a protected folder, a
    /// profile or AppData root, or anything else PathGuard refuses, whatever the inventory reported.</summary>
    private string? LeftoverRefusal(string path, UserDeleteGuard userGuard)
    {
        if (!WinPath.TryNormalize(path, out var n)) return L.T("RefusalNotPlainPath");
        if (userGuard.Refusal(n) is { } refused) return refused;
        var guard = new PathGuard(rt.System.Core.Files);
        if (guard.ProtectedReason(n) is { } why) return why;
        if (!guard.CanRemoveDirectory(n)) return L.T("RefusalTooBroad");
        return null;
    }

    public async Task<M.OperationResult> UninstallAsync(string appId, IReadOnlyCollection<string> leftoverIds, IProgress<double>? progress, CancellationToken ct)
    {
        var app = rt.Apps.Find(appId) ?? throw new InvalidOperationException(L.T("AppsGone"));
        progress?.Report(0.05);
        if (!await rt.System.InstalledApps.UninstallAsync(app, ct).ConfigureAwait(false))
            throw new InvalidOperationException(L.T("AppsUninstallerUnfinished", app.Name));
        rt.WingetInventory.Invalidate(); // the app is gone: the next install or catalogue read must not see it as installed
        progress?.Report(0.7);

        // Leftovers the user ticked before (orphaned entries), then whatever turned up now the app is gone.
        var known = rt.Apps.Leftovers(appId);
        var picked = leftoverIds.Select(id => known.GetValueOrDefault(id)).OfType<Leftover>().ToList();
        var (removed, failed, note) = RemoveLeftovers(picked);
        var after = await Task.Run(() => rt.System.InstalledApps.FindLeftovers(app), ct).ConfigureAwait(false);
        progress?.Report(1);

        var message = note; // the leftovers wouldn't fit in the Recycle Bin, so they stayed
        var remaining = after.Where(a => !picked.Any(p => string.Equals(p.Path, a.Path, StringComparison.OrdinalIgnoreCase))).ToList();
        if (remaining.Count > 0)
            message = (message is null ? "" : message + " ") +
                L.Plural("AppsLeftBehind", remaining.Count, app.Name, Format.Bytes(remaining.Sum(r => r.SizeBytes)));
        var e = rt.Record(M.ModuleId.Applications, L.T("HistoryUninstalled", app.Name),
            removed > 0 ? L.Plural("HistoryLeftoversRecycled", removed) : app.Publisher ?? "");
        return new M.OperationResult(1, failed, false, e.Id, message);
    }

    /// <summary>Leftovers that go to the Recycle Bin (and so through the delete guard).</summary>
    private static bool OnDisk(Leftover l) => l.Kind is LeftoverKind.Folder or LeftoverKind.File or LeftoverKind.Shortcut;

    private (int Removed, int Failed, string? Note) RemoveLeftovers(IReadOnlyList<Leftover> list)
    {
        int ok = 0, bad = 0;
        var userGuard = rt.DeleteGuard();
        // Would the files and folders overflow the Recycle Bin (pushing older items out for good)? Then none of them go.
        var files = list.Where(l => OnDisk(l) && CanRemoveAsUser(l) && LeftoverRefusal(l.Path, userGuard) is null);
        var full = RecycleBatch.Refusal(rt.Recycle, files.Select(l => (l.Path, l.SizeBytes)));
        foreach (var l in list)
        {
            if (!CanRemoveAsUser(l)) { bad++; continue; }
            if (OnDisk(l) && (full is not null || LeftoverRefusal(l.Path, userGuard) is not null)) { bad++; continue; }
            try
            {
                if (l.Kind == LeftoverKind.RegistryKey)
                {
                    rt.System.Core.Registry.DeleteKey(RegHive.HKCU, l.Path[@"HKCU\".Length..]);
                    ok++;
                }
                else if (rt.Recycle.TryRecycle(l.Path)) ok++;
                else bad++;
            }
            catch (Exception e) when (e is UnauthorizedAccessException or IOException or System.Security.SecurityException) { bad++; }
        }
        return (ok, bad, full);
    }

    // ---- updates (winget) ----

    public async Task<IReadOnlyList<M.AppUpdate>> GetUpdatesAsync(CancellationToken ct)
    {
        if (!rt.System.Winget.IsAvailable) return [];
        var ups = await rt.System.Winget.ListUpgradesAsync(ct).ConfigureAwait(false);
        var installed = await Task.Run(() => rt.System.InstalledApps.List(), ct).ConfigureAwait(false);
        return MapUpdates(ups, installed);
    }

    public static IReadOnlyList<M.AppUpdate> MapUpdates(IReadOnlyList<WingetPackage> ups, IReadOnlyList<InstalledApp> installed) =>
        ups.Select(u =>
        {
            var match = installed.FirstOrDefault(a => string.Equals(a.WingetId, u.Id, StringComparison.OrdinalIgnoreCase))
                ?? installed.FirstOrDefault(a => string.Equals(a.Name, u.Name, StringComparison.OrdinalIgnoreCase));
            // winget doesn't say how big a download is before it starts.
            return new M.AppUpdate(u.Id, u.Name, u.InstalledVersion ?? "", u.AvailableVersion ?? "", 0, match?.Publisher ?? "");
        }).ToList();

    public async Task<M.OperationResult> UpdateAsync(IReadOnlyCollection<string> updateIds, IProgress<M.RunProgress>? progress, CancellationToken ct)
    {
        return await UpdateManyAsync(updateIds, id => id, progress, ct).ConfigureAwait(false);
    }

    internal async Task<M.OperationResult> UpdateManyAsync(IReadOnlyCollection<string> ids, Func<string, string> cardOf, IProgress<M.RunProgress>? progress,
        CancellationToken ct, bool record = true)
    {
        int ok = 0, bad = 0;
        var done = new List<string>();
        var list = ids.ToList();
        for (var i = 0; i < list.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            var id = list[i];
            var key = cardOf(id);
            var (from, to) = key == id ? (0.0, 1.0) : (i / (double)list.Count, (i + 1) / (double)list.Count);
            var good = await rt.System.Winget.UpgradeAsync(id, new SyncProgress<double>(f => progress?.Report(new M.RunProgress(key, from + (to - from) * f, id))), ct)
                .ConfigureAwait(false);
            if (good) { ok++; done.Add(id); } else bad++;
            progress?.Report(new M.RunProgress(key, to, id));
        }
        rt.WingetInventory.Invalidate();
        string? hid = null;
        if (record && ok > 0) hid = rt.Record(M.ModuleId.Applications, L.Plural("HistoryUpdatedApps", ok), string.Join(L.T("ListSeparator"), done)).Id;
        if (record && ok == 0 && bad > 0) throw new InvalidOperationException(L.T("AppsUpdateFailed"));
        return new M.OperationResult(ok, bad, false, hid, bad > 0 ? L.Plural("AppsNotUpdated", bad) : null);
    }

    // ---- built-in Store apps ----

    public async Task<IReadOnlyList<M.BuiltInApp>> GetBuiltInAppsAsync(CancellationToken ct)
    {
        var installed = await Task.Run(() => rt.System.Core.Appx.ListInstalled(), ct).ConfigureAwait(false);
        return MapBuiltIn(rt.Catalog.BuiltInApps(), installed);
    }

    /// <summary>Removal suggested by default: ad-supported or promotional extras, not tools people rely on.</summary>
    private static readonly HashSet<string> Recommended = new(StringComparer.OrdinalIgnoreCase)
    {
        "Microsoft.BingNews", "Microsoft.BingSearch", "Microsoft.GetHelp", "Microsoft.Getstarted", "Microsoft.MicrosoftOfficeHub",
        "Microsoft.MicrosoftSolitaireCollection", "Microsoft.WindowsFeedbackHub", "Clipchamp.Clipchamp", "Microsoft.PowerAutomateDesktop",
    };

    public static IReadOnlyList<M.BuiltInApp> MapBuiltIn(IReadOnlyList<(Core.Catalog.TweakDefinition Tweak, string Package)> catalog, IReadOnlyList<AppxPackage> installed)
    {
        var names = installed.Select(p => p.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return catalog.Select(c => new M.BuiltInApp(c.Tweak.Id, Mapping.StripVerb(c.Tweak.Name), c.Package, names.Contains(c.Package),
            Recommended.Contains(c.Package), c.Tweak.Description)).ToList();
    }

    /// <summary>Removes built-in Store apps for this account, as this user (Store apps are per account; the SYSTEM helper
    /// can't see them). Each removal is a catalog tweak journaled in the user's own journal, so the history's Undo
    /// reinstalls it from the Store. Never deprovisioned (docs/ENGINE.md): other accounts and new accounts keep the app,
    /// and undo can put back exactly what was removed. The result says so.</summary>
    public async Task<M.OperationResult> RemoveBuiltInAsync(IReadOnlyCollection<string> ids, IProgress<double>? progress, CancellationToken ct)
    {
        var names = ids.Select(id => Mapping.StripVerb(rt.Catalog.Tweak(id)?.Name ?? id)).ToList();
        var r = await rt.Tweaks.ApplyAsync(ids.Select(id => (id, true)).ToList(), M.ModuleId.Applications,
            L.Plural("HistoryRemovedBuiltIn", ids.Count), string.Join(L.T("ListSeparator"), names), progress, ct).ConfigureAwait(false);
        rt.WingetInventory.Invalidate(); // winget export lists Store apps too
        var notes = new List<string>();
        if (r.Failed > 0) notes.Add(L.Plural("AppsNotRemoved", r.Failed));
        if (r.Ok > 0) notes.Add(BuiltInScopeNote(rt.System.Core.Info.IsElevated));
        return new M.OperationResult(r.Ok, r.Failed, r.Restart, r.HistoryId, notes.Count > 0 ? string.Join(" ", notes) : null);
    }

    /// <summary>Store apps are removed for the signed-in account only. Removing one for every account (deprovisioning)
    /// needs administrator rights, and even then Spruce doesn't, so that the undo can bring back exactly what it took.</summary>
    public static string BuiltInScopeNote(bool elevated) => elevated
        ? L.T("AppsBuiltInScopeElevated")
        : L.T("AppsBuiltInScopeUser");

    /// <summary>Reinstalls from the Microsoft Store (winget, msstore source), as this user.</summary>
    public async Task<M.OperationResult> ReinstallBuiltInAsync(string id, CancellationToken ct)
    {
        var entry = rt.Catalog.BuiltInApps().FirstOrDefault(b => b.Tweak.Id == id);
        if (entry.Tweak is null) throw new InvalidOperationException(L.T("AppsUnknown"));
        if (!await rt.System.Core.Appx.ReinstallAsync(entry.Package, ct).ConfigureAwait(false))
            throw new InvalidOperationException(L.T("AppsReinstallFailed"));
        rt.WingetInventory.Invalidate();
        return new M.OperationResult(1, 0);
    }

    // ---- install catalogue ----

    public async Task<IReadOnlyList<M.CatalogApp>> GetCatalogAsync(CancellationToken ct)
    {
        var ids = await rt.WingetInventory.InstalledIdsAsync(ct).ConfigureAwait(false);
        IReadOnlyList<InstalledApp> apps = ids.Count > 0 ? [] : await Task.Run(() => rt.System.InstalledApps.List(), ct).ConfigureAwait(false);
        return InstallCatalog.Apps.Select(a => new M.CatalogApp(a.Id, a.Name, a.Category, a.Description,
            ids.Contains(a.WingetId) || apps.Any(x => string.Equals(x.WingetId, a.WingetId, StringComparison.OrdinalIgnoreCase)
                || x.Name.Equals(a.Name, StringComparison.OrdinalIgnoreCase) || x.Name.StartsWith(a.Name + " ", StringComparison.OrdinalIgnoreCase)), a.WingetId)).ToList();
    }

    public Task<IReadOnlyList<M.CatalogPreset>> GetCatalogPresetsAsync(CancellationToken ct) => Task.FromResult(InstallCatalog.Presets);

    /// <summary>
    /// Installs catalog apps one after another with winget, as the signed-in user. Each app's status goes to
    /// <paramref name="progress"/> in the <see cref="InstallProgress"/> format (CardKey = catalog id): queued,
    /// downloading with winget's own percentage, installing, then installed / already installed / failed with the
    /// reason / cancelled. An app winget already lists as installed (read fresh for every run) is skipped without running anything. The result's
    /// Succeeded counts the apps that are on the PC afterwards (installed now or already there). Cancel stops a
    /// download at once and the queue after an app that is installing. Only catalog ids are accepted; the winget id
    /// comes from the catalog. Recorded in the history (not undoable: the Uninstaller removes apps).
    /// </summary>
    public async Task<M.OperationResult> InstallAsync(IReadOnlyCollection<string> catalogIds, IProgress<M.RunProgress>? progress, CancellationToken ct)
    {
        if (!rt.System.Winget.IsAvailable) throw new InvalidOperationException(L.T("AppsWingetMissing"));
        var ids = catalogIds.Distinct(StringComparer.Ordinal).ToList();
        foreach (var id in ids) progress?.Report(InstallProgress.Report(id, InstallPhase.Queued));
        // Read fresh, never from the cache: an app removed a minute ago (Uninstaller, Settings, its own uninstaller)
        // must install, not be skipped as "already installed" by a stale list.
        rt.WingetInventory.Invalidate();
        IReadOnlySet<string> installed;
        try { installed = await rt.WingetInventory.InstalledIdsAsync(ct).ConfigureAwait(false); }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { installed = new HashSet<string>(); }

        int ok = 0, present = 0, bad = 0;
        bool restart = false;
        var names = new List<string>();
        foreach (var id in ids)
        {
            if (ct.IsCancellationRequested) { progress?.Report(InstallProgress.Report(id, InstallPhase.Cancelled)); continue; }
            var entry = InstallCatalog.Find(id);
            if (entry is null)
            {
                bad++;
                progress?.Report(InstallProgress.Report(id, InstallPhase.Failed, reason: L.T("InstallFailNotFound")));
                continue;
            }
            if (installed.Contains(entry.WingetId)) { present++; progress?.Report(InstallProgress.Report(id, InstallPhase.AlreadyInstalled)); continue; }

            var phase = await InstallOneAsync(id, entry.WingetId, progress, ct).ConfigureAwait(false);
            if (InstallProgress.Succeeded(phase)) { ok++; names.Add(entry.Name); restart |= phase == InstallPhase.InstalledRestart; }
            else if (phase == InstallPhase.AlreadyInstalled) present++;
            else if (phase == InstallPhase.Failed) bad++;
        }
        rt.WingetInventory.Invalidate();
        string? hid = ok > 0 ? rt.Record(M.ModuleId.Applications, L.Plural("HistoryInstalledApps", ok), string.Join(L.T("ListSeparator"), names)).Id : null;
        // Succeeded = on the PC afterwards (installed now or already there); the history names only what was installed.
        return new M.OperationResult(ok + present, bad, restart, hid, bad > 0 ? L.Plural("AppsNotInstalled", bad) : null);
    }

    /// <summary>One package: with live status when the winget implementation offers it, else the plain call.</summary>
    private async Task<InstallPhase> InstallOneAsync(string catalogId, string wingetId, IProgress<M.RunProgress>? progress, CancellationToken ct)
    {
        InstallPhase final;
        string? reason = null;
        if (rt.System.Winget is IWingetInstaller live)
        {
            var result = await live.InstallPackageAsync(wingetId, new SyncProgress<WingetInstallUpdate>(u => progress?.Report(
                InstallProgress.Report(catalogId, u.Stage == WingetInstallStage.Downloading ? InstallPhase.Downloading : InstallPhase.Installing, u.DownloadPercent))), ct)
                .ConfigureAwait(false);
            final = PhaseOf(result);
            if (final == InstallPhase.Failed) reason = FailureReason(result);
        }
        else
        {
            progress?.Report(InstallProgress.Report(catalogId, InstallPhase.Installing));
            try
            {
                final = await rt.System.Winget.InstallAsync(wingetId, null, ct).ConfigureAwait(false) ? InstallPhase.Installed : InstallPhase.Failed;
                if (final == InstallPhase.Failed) reason = L.T("InstallerReasonUnknown");
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { final = InstallPhase.Cancelled; }
        }
        progress?.Report(InstallProgress.Report(catalogId, final, reason: reason));
        return final;
    }

    public static InstallPhase PhaseOf(WingetInstallResult r) => r.Kind switch
    {
        WingetInstallResultKind.Installed => r.RestartNeeded ? InstallPhase.InstalledRestart : InstallPhase.Installed,
        WingetInstallResultKind.AlreadyInstalled => InstallPhase.AlreadyInstalled,
        WingetInstallResultKind.Cancelled => InstallPhase.Cancelled,
        _ => InstallPhase.Failed,
    };

    /// <summary>Why an install failed, in a few words, from winget's result code.</summary>
    public static string FailureReason(WingetInstallResult r)
    {
        if (r.TimedOut) return L.T("InstallFailTimeout");
        return r.ExitCode switch
        {
            WingetCodes.DownloadFailed => L.T("InstallFailDownload"),
            WingetCodes.InstallerHashMismatch => L.T("InstallFailHash"),
            WingetCodes.NoApplicableInstaller => L.T("InstallFailNoInstaller"),
            WingetCodes.NoApplicationsFound => L.T("InstallFailNotFound"),
            WingetCodes.UacDeclined or WingetCodes.UacDeclinedWin32 or WingetCodes.InstallCancelledByUser => L.T("InstallFailDeclined"),
            WingetCodes.InstallPackageInUse or WingetCodes.InstallFileInUse or WingetCodes.InstallPackageInUseByApplication => L.T("InstallFailInUse"),
            WingetCodes.InstallInProgress => L.T("InstallFailBusy"),
            WingetCodes.InstallDiskFull => L.T("InstallFailDiskFull"),
            WingetCodes.InstallNoNetwork => L.T("InstallFailNoNetwork"),
            WingetCodes.BlockedByPolicy or WingetCodes.InstallBlockedByPolicy => L.T("InstallFailPolicy"),
            WingetCodes.InstallSystemNotSupported => L.T("InstallFailUnsupported"),
            WingetCodes.SourcesInvalid or WingetCodes.NoSourcesDefined or WingetCodes.SourceOpenFailed => L.T("InstallFailSources"),
            WingetCodes.InstallRebootRequiredForInstall => L.T("InstallFailRestart"),
            WingetInstallResult.NotStarted => L.T("AppsWingetMissing"),
            _ => L.T("InstallFailCode", "0x" + r.ExitCode.ToString("X8", System.Globalization.CultureInfo.InvariantCulture)),
        };
    }

    // ---- Windows features ----

    /// <summary>"Hibernation on" / "Hibernation off": one change in a history entry's detail line.</summary>
    internal static string OnOff(string name, bool on) => on ? L.T("HistoryChangeOn", name) : L.T("HistoryChangeOff", name);

    public async Task<IReadOnlyList<M.OptionalFeature>> GetOptionalFeaturesAsync(CancellationToken ct)
    {
        var defs = rt.Catalog.Features();
        var states = await rt.Tweaks.DetectAsync(defs.Select(d => d.Id).ToList(), ct).ConfigureAwait(false);
        return ToFeatures(defs, states);
    }

    /// <summary>Catalog features → rows. Not applicable on this PC = left out. A feature whose state couldn't be read
    /// (Unknown or unanswered: without the helper, Get-WindowsOptionalFeature needs administrator rights) is Known
    /// false, so it isn't shown as off.</summary>
    public static IReadOnlyList<M.OptionalFeature> ToFeatures(IReadOnlyList<Core.Catalog.TweakDefinition> defs, IReadOnlyDictionary<string, TweakStatus> states) =>
        defs.Where(d => !states.TryGetValue(d.Id, out var s) || s != TweakStatus.NotApplicable)
            .Select(d => new M.OptionalFeature(d.Id, Mapping.StripVerb(d.Name), d.Description,
                states.TryGetValue(d.Id, out var s) && TweakGateway.IsOn(s), d.Restart != Core.Catalog.RestartNeed.None,
                TweakGateway.IsKnown(states, d.Id)))
            .ToList();

    public async Task<M.OperationResult> SetFeaturesAsync(IReadOnlyDictionary<string, bool> changes, IProgress<double>? progress, CancellationToken ct)
    {
        var detail = string.Join(L.T("ListSeparator"), changes.Select(c => OnOff(Mapping.StripVerb(rt.Catalog.Tweak(c.Key)?.Name ?? c.Key), c.Value)));
        var r = await rt.Tweaks.ApplyAsync(changes.Select(c => (c.Key, c.Value)).ToList(), M.ModuleId.Applications,
            L.Plural("HistoryFeatures", changes.Count), detail, progress, ct).ConfigureAwait(false);
        var failedNote = r.Failed - r.SetOutside.Count > 0 ? L.Plural("AppsFeaturesNotChanged", r.Failed - r.SetOutside.Count) : null;
        var message = string.Join(" ", new[] { failedNote, r.SetOutsideMessage }.OfType<string>());
        return new M.OperationResult(r.Ok, r.Failed, r.Restart, r.HistoryId, message.Length > 0 ? message : null);
    }
}
