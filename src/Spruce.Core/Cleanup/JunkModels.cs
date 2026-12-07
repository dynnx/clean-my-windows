using Spruce.Core.Abstractions;
using Spruce.Core.Catalog;
using Spruce.Core.IO;

namespace Spruce.Core.Cleanup;

public enum JunkStatus
{
    Ready,        // something to clean
    Empty,        // nothing found
    AppRunning,   // rule.AppProcess is running: "Close Chrome to clean this"
    Refused,      // a root failed the denylist; nothing from it is listed
    Unavailable,  // handler can't run here (needs the elevated helper, tool missing)
    Failed,
}

public sealed record JunkFinding
{
    public required JunkRule Rule { get; init; }
    public required JunkStatus Status { get; init; }
    /// <summary>Files found (Files handler only). To clean a subset, use <see cref="WithOnly"/>.</summary>
    public IReadOnlyList<FileEntry> Files { get; init; } = [];
    public long SizeBytes { get; init; }
    public long ItemCount { get; init; }
    /// <summary>Normalized roots the rule expanded to.</summary>
    public IReadOnlyList<string> Roots { get; init; } = [];
    /// <summary>Plain sentence for the UI: "Close Chrome to clean this", a refusal reason, a handler note.</summary>
    public string? Note { get; init; }
    public bool Selected => Status == JunkStatus.Ready && Rule.DefaultSelected;

    /// <summary>Every path the scanner itself returned for this rule. The cleaner deletes nothing outside it, so a
    /// finding built or edited outside the scanner can't widen what gets deleted. Copied by with-expressions.</summary>
    internal IReadOnlySet<string> ScannedPaths { get; init; } = new HashSet<string>();

    /// <summary>The same finding narrowed to the given paths (the user unticked some files in Review).</summary>
    public JunkFinding WithOnly(IEnumerable<string> paths)
    {
        var keep = new HashSet<string>(paths.Select(p => WinPath.Normalize(p) ?? p), WinPath.Comparer);
        var files = Files.Where(f => keep.Contains(WinPath.Normalize(f.Path) ?? f.Path)).ToList();
        return this with { Files = files, SizeBytes = files.Sum(f => f.SizeBytes), ItemCount = files.Count };
    }
}

public sealed record JunkGroup(string Name, IReadOnlyList<JunkFinding> Findings)
{
    public long SizeBytes => Findings.Where(f => f.Status == JunkStatus.Ready).Sum(f => f.SizeBytes);
}

public sealed record JunkScanReport(IReadOnlyList<JunkFinding> Findings)
{
    /// <summary>Groups in first-seen order ("System junk", "Browser caches", ...).</summary>
    public IReadOnlyList<JunkGroup> Groups =>
        Findings.GroupBy(f => f.Rule.Group).Select(g => new JunkGroup(g.Key, g.ToList())).ToList();

    public long TotalBytes => Findings.Where(f => f.Status == JunkStatus.Ready).Sum(f => f.SizeBytes);
    public long SelectedBytes => Findings.Where(f => f.Selected).Sum(f => f.SizeBytes);
    public IEnumerable<JunkFinding> AppsToClose => Findings.Where(f => f.Status == JunkStatus.AppRunning);
}

public sealed record JunkScanProgress(int RuleIndex, int RuleCount, string RuleName, string? CurrentPath, long BytesFound)
{
    public double Fraction => RuleCount == 0 ? 1 : RuleIndex / (double)RuleCount;
}

public sealed record CleanOptions
{
    /// <summary>When set, files move here (the 7-day "Undo cleanup" hold) instead of being deleted.</summary>
    public string? HoldingRoot { get; init; }
    /// <summary>Why Windows is waiting for a restart, or null. Rules marked WaitsForRestart are skipped while it says so.</summary>
    public Func<string?>? PendingRestart { get; init; }
}

public sealed record SkippedFile(string Path, string Reason);

public sealed record RuleCleanResult(string RuleId, long FreedBytes, int RemovedFiles, int RemovedDirectories, IReadOnlyList<SkippedFile> Skipped, string? Error);

/// <summary>Where a held file came from and where it is now. Restore uses this pair, so a file renamed on its way into
/// the hold ("x (2).tmp") goes back under its own name.</summary>
public sealed record HeldItem(string OriginalPath, string HeldPath);

public sealed record JunkCleanResult(IReadOnlyList<RuleCleanResult> Rules, IReadOnlyList<string> HeldPaths, IReadOnlyList<HeldItem>? HeldItems = null)
{
    public long FreedBytes => Rules.Sum(r => r.FreedBytes);
    public int RemovedFiles => Rules.Sum(r => r.RemovedFiles);
    public int RemovedDirectories => Rules.Sum(r => r.RemovedDirectories);
    public IEnumerable<SkippedFile> Skipped => Rules.SelectMany(r => r.Skipped);
}

public sealed record JunkCleanProgress(string RuleName, string? CurrentPath, long FreedSoFar, double Fraction);

/// <summary>PLAN.md §5 rule 2: which cleaned files go to the 7-day hold. Caches rebuild themselves, so they are deleted
/// straight away; everything else (logs, crash dumps, temp files, update downloads) is held. Used by the UI and the helper.</summary>
public static class JunkHolding
{
    public static bool ShouldHold(JunkRule rule) =>
        rule.Handler == JunkHandler.Files
        && !rule.Group.Contains("cache", StringComparison.OrdinalIgnoreCase)
        && !rule.Id.Contains("cache", StringComparison.OrdinalIgnoreCase);
}
