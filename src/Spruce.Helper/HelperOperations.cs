using Spruce.Core.Abstractions;
using Spruce.Core.Catalog;
using Spruce.Core.Cleanup;
using Spruce.Ipc;

namespace Spruce.Helper;

/// <summary>
/// The helper's request handler for one connection. Everything a client names is looked up in a fixed table here
/// (catalog tweaks, catalog junk rules, maintenance ids, catalog Store apps) before any work starts; an unknown id is
/// NotFound and nothing runs. The session (Spruce.Ipc.HelperSession) has already checked shape, hello, rate and the
/// one-change-at-a-time gate.
/// </summary>
internal sealed class HelperOperations(HelperState state, HelperSystem sys, IHelperEngine engine, HelperHoldings? holdings = null) : IHelperHandler
{
    private readonly HelperHoldings _holdings = holdings ?? new HelperHoldings(HelperPaths.HoldingDir, state.Time,
        mayRestoreTo: path => state.JunkRules.Values.Any(r => r.NeedsAdmin && JunkRoots.Covers(sys.Access.Files, r, path)),
        clock: HelperPaths.PurgeClock);

    public Task<HelperResult> HandleAsync(HelperRequest request, RequestContext ctx) => request switch
    {
        HelloRequest r => Task.FromResult<HelperResult>(Hello(r)),
        DetectTweaksRequest r => Wrap(engine.DetectAsync(ResolveForDetect(r.TweakIds), ctx)),
        ApplyTweaksRequest r => Wrap(engine.ApplyAsync(ResolveForApply(r), r.ExpertMode, r.ContinueWithoutRestorePoint, ctx)),
        UndoRunRequest r => Wrap(engine.UndoAsync(r.RunId, null, ctx)),
        UndoTweakRequest r => Wrap(engine.UndoAsync(r.RunId, r.TweakId, ctx)),
        ListRunsRequest => Wrap(engine.ListRunsAsync(ctx)),
        ScanJunkRequest r => ScanJunkAsync(r, ctx),
        CleanJunkRequest r => CleanJunkAsync(r, ctx),
        RunMaintenanceRequest r => MaintenanceAsync(r, ctx),
        CreateRestorePointRequest => RestorePointAsync(ctx),
        DefenderStatusRequest => DefenderStatusAsync(ctx),
        DefenderScanRequest r => DefenderScanAsync(r, ctx),
        RemoveThreatsRequest => RemoveThreatsAsync(ctx),
        // Store apps are per account; from SYSTEM the helper would see SYSTEM's packages and report a removal that did
        // nothing. The UI removes and reinstalls them itself, as the signed-in user.
        RemoveAppxRequest or ReinstallAppxRequest => throw new HelperException(IpcErrorCode.Unsupported, NotInServiceAppx.Reason),
        TrimStandbyMemoryRequest => Task.FromResult<HelperResult>(TrimStandby()),
        // Held files: the caller's own holds, or every hold for an administrator (OpAccess.OwnOrAdmin, as undo).
        ListHoldingsRequest => Task.Run<HelperResult>(() => _holdings.List(ctx.Client), ctx.CancellationToken),
        RestoreHoldingRequest r => RestoreHoldingAsync(r, ctx),
        ExportDiagnosticsRequest => ExportDiagnosticsAsync(ctx),
        LensVolumeRequest r => LensVolumeAsync(r, ctx),
        SetDnsRequest r => Tools.SetDnsAsync(r, ctx),
        SetCoreParkingRequest r => Tools.SetCoreParkingAsync(r, ctx),
        WriteHostsRequest r => Tools.WriteHostsAsync(r, ctx),
        ScanRegistryRequest => Tools.ScanRegistryAsync(ctx),
        FixRegistryRequest r => Tools.FixRegistryAsync(r, ctx),
        ListShadowCopiesRequest => Tools.ListShadowCopiesAsync(ctx),
        DeleteOldShadowCopiesRequest r => Tools.DeleteOldShadowCopiesAsync(r, ctx),
        OptimizeDriveRequest r => DriveJobAsync(r.Drive, ctx, (d, c) => MaintenanceActions.OptimizeDriveAsync(d, sys.Access, ctx.Progress, c, r.StreamOutput)),
        ScheduleCheckDiskRequest r => DriveJobAsync(r.Drive, ctx, (d, c) => MaintenanceActions.ScheduleCheckDiskAsync(d, sys.Access, ctx.Progress, c)),
        _ => throw new HelperException(IpcErrorCode.Unsupported, "This helper cannot do that."),
    };

    private ToolOperations Tools => _tools ??= new ToolOperations(state, sys);
    private ToolOperations? _tools;

    /// <summary>Under the hold lock, so the daily purge never deletes a hold part-way through its restore.</summary>
    private async Task<HelperResult> RestoreHoldingAsync(RestoreHoldingRequest r, RequestContext ctx)
    {
        await state.HoldGate.WaitAsync(ctx.CancellationToken).ConfigureAwait(false);
        try
        {
            return await Task.Run<HelperResult>(() => _holdings.Restore(r, ctx), ctx.CancellationToken).ConfigureAwait(false);
        }
        finally
        {
            state.HoldGate.Release();
        }
    }

    private static async Task<HelperResult> Wrap<T>(Task<T> task) where T : HelperResult => await task.ConfigureAwait(false);

    private HelloResult Hello(HelloRequest r)
    {
        // The app and the helper each load catalog\; if they loaded different files they would disagree on what an id
        // means. Refused here (and again by the client from the reply), with the one repair sentence.
        if (CatalogHash.Differ(r.CatalogHash, state.CatalogHash))
            throw new HelperException(IpcErrorCode.VersionMismatch, CatalogHandshake.RepairMessage);
        // heldBytes: cleanJunk reports held bytes apart (CleanResult.HeldBytes) and FreedBytes leaves them out.
        // runEnds: listRuns flags interrupted runs. setOutside: tweak outcomes may carry a TweakOutcomeCode.
        var caps = new List<string> { "tweaks", "runs", "junk", "holdings", "maintenance", "restorePoint", "defender", "appx",
            "heldBytes", "runEnds", "setOutside", "diagnostics", "maintenanceOutput", "hosts", "registryCleaner" };
        // My Tools: listed only when this helper has the platform pieces for them.
        if (sys.Access.Dns is not null) caps.Add("dns");
        if (sys.Access.Power is not null) caps.Add("coreParking");
        if (sys.ShadowCopies is not null) caps.Add("shadowCopies");
        if (sys.Machine is not null) caps.Add("trimStandby");
        if (sys.VolumeLens is not null) caps.Add("lensVolume");
        if (sys.Machine is not null) caps.Add("driveTools");
        return new HelloResult(IpcConstants.ProtocolVersion, state.Version, caps, sys.Access.Info.IsElevated, state.CatalogHash);
    }

    // ---- diagnostics ----

    /// <summary>Where exportDiagnostics reads the logs from (Program.cs sets them; tests leave them null).</summary>
    internal static string? HelperLogPath { get; set; }
    internal static string? AuditLogPath { get; set; }

    private Task<HelperResult> ExportDiagnosticsAsync(RequestContext ctx)
    {
        // The audit log names every account's requests and programs: administrators only (OpInfo AdminOnly).
        if (!ctx.Client.IsAdmin) throw new HelperException(IpcErrorCode.NotAllowed, HelperPolicy.NeedsAdmin);
        var audit = AuditLogPath ?? Path.Combine(HelperPaths.AuditDir, "audit.log");
        return Task.Run<HelperResult>(() => new DiagnosticsResult(DiagnosticsExport.Build(state, HelperLogPath, audit, state.Time.GetUtcNow())),
            ctx.CancellationToken);
    }

    // ---- Space Lens ----

    /// <summary>The largest tree sent back (lensVolume); the frame limit is 4 MB and the bytes go as base64.</summary>
    internal const int LensTreeMaxBytes = 2_500_000;

    internal const string NeedsElevationLens =
        "Reading the whole drive at once needs Clean My Windows to run as administrator. Space Lens reads it folder by folder instead.";

    /// <summary>Space Lens for a whole drive from its file table. Elevated administrators only (OpInfo): the tree names
    /// every account's files, read as SYSTEM, which only someone who could read the raw volume themselves may see. Any
    /// failure of the table reader is Unsupported, and the app walks the folders itself, as the user.</summary>
    private async Task<HelperResult> LensVolumeAsync(LensVolumeRequest r, RequestContext ctx)
    {
        if (!ctx.Client.IsAdmin) throw new HelperException(IpcErrorCode.NotAllowed, HelperPolicy.NeedsAdmin);
        if (!ctx.Client.IsElevated) throw new HelperException(IpcErrorCode.NotAllowed, NeedsElevationLens);
        var factory = sys.VolumeLens ?? throw new HelperException(IpcErrorCode.Unsupported, "This helper can't read a drive's file table.");
        if (!state.LensGate.Wait(0)) throw new HelperException(IpcErrorCode.Busy, "Space Lens is already reading a drive. Try again when it finishes.");
        try
        {
            var root = char.ToUpperInvariant(r.Drive[0]) + @":";
            var ct = ctx.CancellationToken;
            return await Task.Run<HelperResult>(() =>
            {
                var watch = System.Diagnostics.Stopwatch.StartNew();
                ctx.Progress.Report(new OperationProgress(0, "reading", "Reading the drive's file table"));
                var source = factory(new SyncProgress<double>(f => ctx.Progress.Report(new OperationProgress(0.85 * f, "reading"))));
                try
                {
                    var tree = new Spruce.Core.SpaceLens.DirectoryTreeBuilder(sys.Access.Files, source)
                        .Build(root, new Spruce.Core.SpaceLens.SpaceLensOptions { TopN = 12, MaxDepth = 8 }, null, ct);
                    ctx.Progress.Report(new OperationProgress(0.95, "packing"));
                    var bytes = Spruce.Core.SpaceLens.LensTreeCodec.Encode(tree, LensTreeMaxBytes);
                    return new LensTreeResult(bytes, tree.FileCount, watch.ElapsedMilliseconds);
                }
                catch (Spruce.Core.SpaceLens.Ntfs.MftException e)
                {
                    throw new HelperException(IpcErrorCode.Unsupported, "The drive's file table can't be read: " + e.Message);
                }
            }, ct).ConfigureAwait(false);
        }
        finally
        {
            state.LensGate.Release();
        }
    }

    // ---- catalog lookups ----

    // Repeated ids are read once: 2,000 copies of one PowerShell-detected tweak would otherwise run PowerShell as
    // SYSTEM 2,000 times while holding the program lock.
    private IReadOnlyList<TweakDefinition> ResolveForDetect(IReadOnlyList<string> ids) =>
        ids.Count == 0
            ? state.Catalog.Tweaks.Where(t => t.Kind == TweakKind.Toggle).ToList()
            : ids.Distinct(StringComparer.Ordinal).Select(Tweak).ToList();

    private List<(TweakDefinition, bool)> ResolveForApply(ApplyTweaksRequest r)
    {
        var list = r.Changes.Select(c => (Tweak(c.Id), c.On)).ToList();
        // Turning an Expert item OFF restores protection and is always allowed; turning one ON needs Expert mode
        // (the UI's red-label confirmation) AND an administrator caller (checked per change by HelperPolicy).
        var expert = list.Where(c => c.Item1.Risk == Risk.Expert && c.On).Select(c => c.Item1.Name).ToList();
        if (expert.Count > 0 && !r.ExpertMode)
            throw new HelperException(IpcErrorCode.NotAllowed, "Expert mode is off. Needed for: " + string.Join(", ", expert));
        return list;
    }

    private TweakDefinition Tweak(string id) =>
        state.Tweaks.TryGetValue(id, out var t) ? t : throw new HelperException(IpcErrorCode.NotFound, $"Unknown tweak \"{id}\".");

    // ---- junk ----

    private async Task<HelperResult> ScanJunkAsync(ScanJunkRequest r, RequestContext ctx)
    {
        var rules = r.RuleIds.Distinct(StringComparer.Ordinal)
            .Select(id => state.JunkRules.TryGetValue(id, out var rule) ? rule : throw new HelperException(IpcErrorCode.NotFound, $"Unknown junk rule \"{id}\"."))
            .ToList();
        if (HelperPolicy.JunkScanRefusal(rules, ctx.Client) is { } why) throw new HelperException(IpcErrorCode.NotAllowed, why);
        if (HelperPolicy.ExpertJunkRefusal(rules, r.ExpertMode) is { } off) throw new HelperException(IpcErrorCode.NotAllowed, off);
        var (items, keep) = await engine.ScanJunkAsync(rules, ctx).ConfigureAwait(false);
        var entry = state.Scans.Add(Owner(ctx), keep);
        return new JunkScanResult(entry.Token, entry.ExpiresUtc, items);
    }

    private async Task<HelperResult> CleanJunkAsync(CleanJunkRequest r, RequestContext ctx)
    {
        var kept = state.Scans.Take(r.ScanToken, Owner(ctx), r.ItemIds);
        return await engine.CleanJunkAsync(kept, ctx).ConfigureAwait(false);
    }

    private static string Owner(RequestContext ctx) =>
        ctx.Client.UserSid ?? throw new HelperException(IpcErrorCode.Unauthorized, "Caller account unknown.");

    // ---- maintenance ----

    private async Task<HelperResult> MaintenanceAsync(RunMaintenanceRequest r, RequestContext ctx)
    {
        if (HelperPolicy.MaintenanceRefusal(MaintenanceActions.NeedsElevation(r.ActionId), ctx.Client) is { } why)
            throw new HelperException(IpcErrorCode.NotAllowed, why);
        var ct = ctx.CancellationToken;
        await state.ProgramGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            return await MaintenanceActions.RunAsync(r.ActionId, sys.Access, ctx.Progress, ct, state.Time, r.StreamOutput).ConfigureAwait(false);
        }
        finally
        {
            state.ProgramGate.Release();
        }
    }

    // ---- drive tools ----

    /// <summary>optimizeDrive and scheduleCheckDisk: elevated administrators only (OpInfo), the letter checked, then the job
    /// under the program lock like every maintenance job.</summary>
    private async Task<HelperResult> DriveJobAsync(string drive, RequestContext ctx, Func<char, CancellationToken, Task<MaintenanceResult>> job)
    {
        if (HelperPolicy.MaintenanceRefusal(jobNeedsElevation: true, ctx.Client) is { } why) throw new HelperException(IpcErrorCode.NotAllowed, why);
        if (sys.Machine is null) throw new HelperException(IpcErrorCode.Unsupported, "This helper can't list drives.");
        var letter = HelperPolicy.CheckDrive(drive, sys.Machine.Drives());
        var ct = ctx.CancellationToken;
        await state.ProgramGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            return await job(letter, ct).ConfigureAwait(false);
        }
        finally
        {
            state.ProgramGate.Release();
        }
    }

    // ---- restore point ----

    private async Task<HelperResult> RestorePointAsync(RequestContext ctx)
    {
        // Open to every caller (the UI makes one before a standard user's own Store-app changes), but at most one new
        // point per 24 hours: a recent one is reused, so nobody can churn the shadow store.
        var rp = sys.Access.RestorePoints;
        var last = rp.LastCreatedUtc();
        if (last is { } when && state.Time.GetUtcNow() - when < TimeSpan.FromHours(24))
            return new RestorePointResult(false, true, when);

        ctx.Progress.Report(new OperationProgress(null, "creating", "Creating a restore point"));
        if (!await rp.CreateAsync("Clean My Windows: before changes", ctx.CancellationToken).ConfigureAwait(false))
            throw new HelperException(IpcErrorCode.RestorePointFailed, "Windows could not create a restore point. System Protection may be off.");
        return new RestorePointResult(true, false, rp.LastCreatedUtc() ?? state.Time.GetUtcNow());
    }

    // ---- Defender ----

    private async Task<HelperResult> DefenderStatusAsync(RequestContext ctx)
    {
        var s = await sys.Defender.GetStatusAsync(ctx.CancellationToken).ConfigureAwait(false);
        return new DefenderStatusResult(s.Available, s.RealTimeOn, s.SignaturesUpdatedUtc, s.EngineVersion, s.LastQuickScanUtc);
    }

    private async Task<HelperResult> DefenderScanAsync(DefenderScanRequest r, RequestContext ctx)
    {
        var kind = r.Kind == DefenderScanType.Full ? DefenderScanKind.Full : DefenderScanKind.Quick;
        if (!state.DefenderGate.Wait(0))
            throw new HelperException(IpcErrorCode.Busy, "A Defender scan is already running. Try again when it finishes.");
        try
        {
            await sys.Defender.ScanAsync(kind, new SyncProgress<double>(f => ctx.Progress.Report(new OperationProgress(f, "scanning"))),
                ctx.CancellationToken).ConfigureAwait(false);
        }
        finally
        {
            state.DefenderGate.Release();
        }
        var threats = await sys.Defender.GetThreatsAsync(ctx.CancellationToken).ConfigureAwait(false);
        // The threat list is machine-wide. Someone who isn't an administrator sees only the paths inside their own
        // profile and hive (polish plan 0.7): other accounts' file names are not theirs to read.
        if (!ctx.Client.IsAdmin)
        {
            var profile = ProfilePath(ctx.Client.UserSid);
            return new DefenderThreatsResult(threats.Select(t => new ThreatInfo(t.ThreatId, t.Name, t.Severity,
                HelperPolicy.VisibleThreatResources(t.Resources, profile, ctx.Client.UserSid), t.Active)).ToList());
        }
        return new DefenderThreatsResult(threats.Select(t => new ThreatInfo(t.ThreatId, t.Name, t.Severity, t.Resources, t.Active)).ToList());
    }

    /// <summary>The account's profile folder from ProfileList (null when it can't be read: then no file path is shown).</summary>
    private string? ProfilePath(string? sid)
    {
        if (sid is null || !System.Text.RegularExpressions.Regex.IsMatch(sid, @"^S-1-[0-9-]+$")) return null;
        try
        {
            var v = sys.Access.Registry.GetValue(RegHive.HKLM, @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\ProfileList\" + sid, "ProfileImagePath");
            return v?.Data is string s && s.Length > 3 ? sys.Access.Files.ExpandEnvironment(s) : null;
        }
        catch (Exception e) when (e is UnauthorizedAccessException or IOException or System.Security.SecurityException or ArgumentException)
        {
            return null;
        }
    }

    private async Task<HelperResult> RemoveThreatsAsync(RequestContext ctx)
    {
        // Defender removes (or quarantines) files in every account's profile as SYSTEM: an elevated administrator only.
        if (!ctx.Client.IsAdmin) throw new HelperException(IpcErrorCode.NotAllowed, HelperPolicy.NeedsAdmin);
        if (!ctx.Client.IsElevated) throw new HelperException(IpcErrorCode.NotAllowed, HelperPolicy.NeedsElevationThreats);
        var ok = await sys.Defender.RemoveThreatsAsync(ctx.CancellationToken).ConfigureAwait(false);
        return new OkResult(ok, ok ? null : "Defender could not remove every threat.");
    }

    // ---- memory ----

    /// <summary>Emptying the standby list is open to every user, so it runs at most once per 30 seconds across the whole
    /// helper (every connection): repeated trims would only keep dropping the file cache for everyone.</summary>
    private static readonly RateGate TrimGate = new(TimeSpan.FromSeconds(30), TimeProvider.System);

    private OkResult TrimStandby()
    {
        var machine = sys.Machine ?? throw new HelperException(IpcErrorCode.Unsupported, "Free up RAM is not available in this build.");
        if (!TrimGate.TryEnter()) return new OkResult(true, "Memory was freed moments ago.");
        var ok = machine.TryTrimStandbyMemory();
        return new OkResult(ok, ok ? null : "Windows refused to empty the standby list.");
    }
}
