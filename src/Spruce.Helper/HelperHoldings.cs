using Spruce.Core.Cleanup;
using Spruce.Ipc;

namespace Spruce.Helper;

/// <summary>
/// The helper's 7-day hold (PLAN.md §5 rule 2): files cleanJunk moved to %ProgramData%\Clean My Windows\holding\&lt;run&gt;\
/// instead of deleting. Each run folder carries spruce-hold.json (HoldingRules) naming the account that cleaned and
/// every held file's original path. listHoldings and restoreHolding read it; the owner rule is the undo rule (own
/// holds, or every hold for an administrator). The holding tree is SYSTEM/Administrators-only, so nothing in it was
/// written by an ordinary user; paths are still re-checked before anything moves, and the move itself goes through
/// <see cref="HeldFileMover"/> (by handle, never over anything, never through a link).
/// A hold made before manifests existed (or one whose cleanup was cut short) is read from the files on disk; its owner
/// is unknown unless the unsealed manifest names it, so it is administrators only.
/// Not trusted on the folder's say-so alone (an installer could have made %ProgramData%\Clean My Windows\holding with
/// ProgramData's user-writable permissions before the service first ran): a run folder or manifest that anyone but
/// SYSTEM, Administrators or TrustedInstaller owns or can write is ignored (<paramref name="isTrusted"/>), and a file only
/// goes back to a place a helper cleanup rule cleans, worked out again from the catalog (<paramref name="mayRestoreTo"/>).
/// Expiry follows the wall clock, except while <paramref name="clock"/> holds it back after a jump forward: then a hold
/// past its 7 days is still listed and restorable (the purge keeps it too).
/// </summary>
internal sealed class HelperHoldings(string holdingRoot, TimeProvider time, Func<string, string, PutBack>? mover = null,
    Func<string, bool>? mayRestoreTo = null, Func<string, bool>? isTrusted = null, PurgeClock? clock = null)
{
    private readonly Func<string, string, PutBack> _move = mover ?? HeldFileMover.Restore;
    private readonly Func<string, bool> _mayRestoreTo = mayRestoreTo ?? (_ => false);
    private readonly Func<string, bool> _isTrusted = isTrusted ?? SecureDirectory.IsTrusted;

    private sealed record Run(string RunId, string Dir, string? OwnerSid, DateTimeOffset HeldUtc, DateTimeOffset CreatedUtc,
        IReadOnlyList<HoldManifestItem> Items, bool FromManifest);

    // ---- written by cleanJunk ----

    /// <summary>Before files move: an unsealed manifest naming the owner, so a cleanup cut short is still the owner's.</summary>
    public static void Begin(string runDir, string? ownerSid, DateTimeOffset now)
    {
        Directory.CreateDirectory(runDir); // inherits the holding root's SYSTEM/Administrators-only access list
        WriteManifest(runDir, new HoldManifest(HoldingRules.CurrentVersion, ownerSid, now, Items: null));
    }

    /// <summary>After files moved: the full list. A run that ended up holding nothing is removed.</summary>
    public static void Seal(string runDir, string? ownerSid, DateTimeOffset heldUtc, IReadOnlyList<HeldItem> held)
    {
        var items = new List<HoldManifestItem>(held.Count);
        foreach (var h in held)
        {
            string rel;
            try { rel = Path.GetRelativePath(runDir, h.HeldPath); }
            catch (ArgumentException) { continue; }
            if (!HoldingRules.IsPlainLocalPath(h.OriginalPath) || !HoldingRules.IsSafeRelative(rel) || !HoldingRules.HeldMatchesOriginal(rel, h.OriginalPath))
                continue; // not a file the helper could put back (a UNC source): it stays listed by the disk walk for administrators
            items.Add(new HoldManifestItem("h" + items.Count, h.OriginalPath, rel, SizeOf(h.HeldPath)));
        }
        if (items.Count == 0 && !HeldFiles(runDir).Any()) { TryDeleteTree(runDir); return; }
        try
        {
            WriteManifest(runDir, new HoldManifest(HoldingRules.CurrentVersion, ownerSid, heldUtc,
                items.Count == held.Count ? items : null)); // something didn't map: let the disk walk list everything
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // The files are held either way; the unsealed manifest from Begin keeps the owner and the disk walk lists them.
        }
    }

    private bool Expired(DateTimeOffset createdUtc, DateTimeOffset now) =>
        HoldingRules.IsExpired(createdUtc, now) && clock?.HoldsBack(now) != true;

    // ---- listHoldings ----

    public HoldingListResult List(ClientIdentity caller)
    {
        var now = time.GetUtcNow();
        var list = new List<HoldingInfo>();
        foreach (var run in Runs())
        {
            if (!HoldingRules.MaySee(run.OwnerSid, caller) || Expired(run.CreatedUtc, now)) continue;
            var present = run.Items.Where(i => File.Exists(Path.Join(run.Dir, i.Held))).ToList();
            if (present.Count == 0) continue;
            list.Add(HoldingRules.ToInfo(run.RunId, run.HeldUtc, run.CreatedUtc, present, caller));
        }
        return new HoldingListResult(list.OrderByDescending(h => h.HeldUtc).ToList());
    }

    // ---- restoreHolding ----

    public HoldingRestoreResult Restore(RestoreHoldingRequest request, RequestContext ctx)
    {
        var run = LoadRun(request.RunId);
        // Someone else's hold answers exactly like a missing one.
        if (run is null || !HoldingRules.MaySee(run.OwnerSid, ctx.Client)) throw new HelperException(IpcErrorCode.NotFound, "No such hold.");
        if (Expired(run.CreatedUtc, time.GetUtcNow()))
            throw new HelperException(IpcErrorCode.Expired, "This hold is past its 7 days and is being cleared.");

        var picked = HoldingRules.Select(run.Items, request.ItemIds);
        var restored = new HashSet<string>(StringComparer.Ordinal);
        var problems = new List<HeldItemOutcome>();
        int occupied = 0, failed = 0;
        try
        {
            for (var i = 0; i < picked.Count; i++)
            {
                ctx.CancellationToken.ThrowIfCancellationRequested();
                var item = picked[i];
                ctx.Progress.Report(new OperationProgress(i / (double)picked.Count, "restoring", ctx.Client.IsAdmin ? item.Original : null));
                var outcome = PutBackOne(run.Dir, item);
                switch (outcome.Status)
                {
                    case PutBackStatus.Restored: restored.Add(item.Id); break;
                    case PutBackStatus.Occupied: occupied++; break;
                    default: failed++; break;
                }
                if (outcome.Status != PutBackStatus.Restored && problems.Count < HoldingRules.MaxProblemsListed)
                    problems.Add(new HeldItemOutcome(item.Id, outcome.Reason ?? "Not restored."));
            }
            ctx.Progress.Report(new OperationProgress(1, "restoring"));
        }
        finally
        {
            // Cancelled or not, the hold must describe what is still in it.
            Shrink(run, restored);
        }
        var remaining = run.Items.Count(i => !restored.Contains(i.Id));
        return new HoldingRestoreResult(run.RunId, restored.Count, occupied, failed, remaining, problems);
    }

    private PutBack PutBackOne(string runDir, HoldManifestItem item)
    {
        // Re-checked here although the manifest is helper-written: a file only ever goes back to the folder its place in
        // the hold mirrors, never into Spruce's own data or install folders.
        if (!HoldingRules.IsPlainLocalPath(item.Original) || !HoldingRules.IsSafeRelative(item.Held)
            || !HoldingRules.HeldMatchesOriginal(item.Held, item.Original))
            return PutBack.Fail("Clean My Windows can't tell where this file came from.");
        if (HoldingRules.IsSameOrUnder(item.Original, HelperPaths.DataRoot) || HoldingRules.IsSameOrUnder(item.Original, HelperPaths.InstallRoot))
            return PutBack.Fail("Clean My Windows doesn't put files into its own folders.");
        if (!_mayRestoreTo(item.Original))
            return PutBack.Fail("Clean My Windows only puts files back into the folders its cleanup rules clean.");
        var held = Path.Join(runDir, item.Held);
        if (!HoldingRules.IsSameOrUnder(held, runDir)) return PutBack.Fail("Clean My Windows can't tell where this file came from.");
        try
        {
            return _move(held, item.Original);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return PutBack.Fail("Windows refused to move the file back.");
        }
    }

    /// <summary>Drops restored items from the manifest; removes the run folder once nothing is held in it.</summary>
    private static void Shrink(Run run, HashSet<string> restored)
    {
        if (restored.Count == 0) return;
        if (!HeldFiles(run.Dir).Any()) { TryDeleteTree(run.Dir); return; }
        if (!run.FromManifest) return; // listed from disk: what is left on disk is the list
        var left = run.Items.Where(i => !restored.Contains(i.Id)).ToList();
        WriteManifest(run.Dir, new HoldManifest(HoldingRules.CurrentVersion, run.OwnerSid, run.HeldUtc, left));
    }

    // ---- reading run folders ----

    private IEnumerable<Run> Runs()
    {
        DirectoryInfo root;
        try
        {
            root = new DirectoryInfo(holdingRoot);
            if (!root.Exists) yield break;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { yield break; }

        List<string> names;
        try { names = root.EnumerateDirectories().Select(d => d.Name).Where(HoldingRules.IsRunId).ToList(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { yield break; }
        foreach (var name in names)
            if (LoadRun(name) is { } run) yield return run;
    }

    private Run? LoadRun(string runId)
    {
        if (!HoldingRules.IsRunId(runId)) return null;
        var dir = Path.Join(holdingRoot, runId);
        try
        {
            var info = new DirectoryInfo(dir);
            if (!info.Exists || info.Attributes.HasFlag(FileAttributes.ReparsePoint) || !_isTrusted(dir)) return null;
            var created = new DateTimeOffset(info.CreationTimeUtc, TimeSpan.Zero);
            var manifestPath = Path.Join(dir, HoldingRules.ManifestName);
            if (File.Exists(manifestPath) && !_isTrusted(manifestPath)) return null; // not written by the helper
            var manifest = File.Exists(manifestPath) ? HoldingRules.Parse(File.ReadAllText(manifestPath)) : null;
            if (manifest?.Items is { } items)
                return new Run(runId, dir, manifest.OwnerSid, manifest.HeldUtc, created, items, FromManifest: true);

            // No sealed list: read the files. Each id comes from the file's own place in the run folder, so it stays the
            // same however many of the others have been restored since (Shrink doesn't rewrite a list for these).
            var fromDisk = HeldFiles(dir)
                .Select(f => (File: f, Rel: Path.GetRelativePath(dir, f.FullName)))
                .OrderBy(x => x.Rel, StringComparer.OrdinalIgnoreCase)
                .Select(x => HoldingRules.OriginalFromHeld(x.Rel) is { } original
                    ? new HoldManifestItem(HoldingRules.DiskItemId(x.Rel), original, x.Rel, x.File.Length)
                    : null)
                .OfType<HoldManifestItem>()
                .ToList();
            return new Run(runId, dir, manifest?.OwnerSid, manifest?.HeldUtc ?? created, created, fromDisk, FromManifest: false);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>Every held file in a run folder: links are neither listed nor entered, and the manifest is left out.</summary>
    private static IEnumerable<FileInfo> HeldFiles(string runDir)
    {
        try
        {
            var dir = new DirectoryInfo(runDir);
            if (!dir.Exists) return [];
            var options = new EnumerationOptions
            {
                RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint, IgnoreInaccessible = true,
                ReturnSpecialDirectories = false,
            };
            return dir.EnumerateFiles("*", options)
                .Where(f => !(f.Name.StartsWith(HoldingRules.ManifestName, StringComparison.OrdinalIgnoreCase)
                              && string.Equals(f.DirectoryName, dir.FullName, StringComparison.OrdinalIgnoreCase)))
                .ToList();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return []; }
    }

    private static void WriteManifest(string runDir, HoldManifest manifest)
    {
        var path = Path.Join(runDir, HoldingRules.ManifestName);
        var temp = path + ".tmp";
        File.WriteAllText(temp, HoldingRules.Serialize(manifest));
        File.Move(temp, path, overwrite: true); // readers never see half a file
    }

    private static long SizeOf(string path)
    {
        try { return new FileInfo(path).Length; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return 0; }
    }

    private static void TryDeleteTree(string dir)
    {
        try { Directory.Delete(dir, recursive: true); } // .NET removes links inside, never their targets
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}
