using System.Text.Json.Serialization;

namespace Spruce.Ipc;

// Protocol v1 messages. Every frame body is one HelperMessage, discriminated by "op".
// Requests flow UI -> helper; result / error / progress flow helper -> UI.
// Requests carry only catalog ids, run ids, scan tokens and fixed choices: never a path,
// a command line or a script. See docs/HELPER.md.

[JsonPolymorphic(TypeDiscriminatorPropertyName = "op")]
[JsonDerivedType(typeof(HelloRequest), "hello")]
[JsonDerivedType(typeof(DetectTweaksRequest), "detectTweaks")]
[JsonDerivedType(typeof(ApplyTweaksRequest), "applyTweaks")]
[JsonDerivedType(typeof(UndoRunRequest), "undoRun")]
[JsonDerivedType(typeof(UndoTweakRequest), "undoTweak")]
[JsonDerivedType(typeof(ListRunsRequest), "listRuns")]
[JsonDerivedType(typeof(ScanJunkRequest), "scanJunk")]
[JsonDerivedType(typeof(CleanJunkRequest), "cleanJunk")]
[JsonDerivedType(typeof(RunMaintenanceRequest), "runMaintenance")]
[JsonDerivedType(typeof(CreateRestorePointRequest), "createRestorePoint")]
[JsonDerivedType(typeof(DefenderStatusRequest), "defenderStatus")]
[JsonDerivedType(typeof(DefenderScanRequest), "defenderScan")]
[JsonDerivedType(typeof(RemoveThreatsRequest), "removeThreats")]
[JsonDerivedType(typeof(RemoveAppxRequest), "removeAppx")]
[JsonDerivedType(typeof(ReinstallAppxRequest), "reinstallAppx")]
[JsonDerivedType(typeof(TrimStandbyMemoryRequest), "trimStandbyMemory")]
[JsonDerivedType(typeof(ListHoldingsRequest), "listHoldings")]
[JsonDerivedType(typeof(RestoreHoldingRequest), "restoreHolding")]
[JsonDerivedType(typeof(ExportDiagnosticsRequest), "exportDiagnostics")]
[JsonDerivedType(typeof(LensVolumeRequest), "lensVolume")]
[JsonDerivedType(typeof(SetDnsRequest), "setDns")]
[JsonDerivedType(typeof(SetCoreParkingRequest), "setCoreParking")]
[JsonDerivedType(typeof(WriteHostsRequest), "writeHosts")]
[JsonDerivedType(typeof(ScanRegistryRequest), "scanRegistry")]
[JsonDerivedType(typeof(FixRegistryRequest), "fixRegistry")]
[JsonDerivedType(typeof(ListShadowCopiesRequest), "listShadowCopies")]
[JsonDerivedType(typeof(DeleteOldShadowCopiesRequest), "deleteOldShadowCopies")]
[JsonDerivedType(typeof(OptimizeDriveRequest), "optimizeDrive")]
[JsonDerivedType(typeof(ScheduleCheckDiskRequest), "scheduleCheckDisk")]
[JsonDerivedType(typeof(CancelRequest), "cancel")]
[JsonDerivedType(typeof(ResultMessage), "result")]
[JsonDerivedType(typeof(ErrorMessage), "error")]
[JsonDerivedType(typeof(ProgressMessage), "progress")]
public abstract record HelperMessage
{
    /// <summary>Request id, chosen by the client (positive, unique per connection while in flight).
    /// Replies and progress events carry the id of the request they belong to. 0 = connection-level error.</summary>
    public long Id { get; init; }
}

public abstract record HelperRequest : HelperMessage
{
    /// <summary>Optional trace id (1-64 letters, digits and hyphens) chosen by the client. The helper writes it beside the
    /// request in its audit log and its own log, so one failure can be followed from the app's log into the helper's.
    /// Left out of the JSON when null; helpers before it simply ignore the field.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? TraceId { get; init; }
}

// ---- Requests ---------------------------------------------------------------------------

/// <summary>Must be the first request on a connection. <paramref name="CatalogHash"/> is the client's
/// <see cref="Spruce.Ipc.CatalogHash"/> of the catalog it loaded (null = not checked): when the helper loaded a different
/// catalog it refuses with VersionMismatch, because the two would disagree on catalog ids.</summary>
public sealed record HelloRequest(int ProtocolVersion, string ClientVersion, string? CatalogHash = null) : HelperRequest;

/// <summary>Reads the current state of catalog toggles. Empty list = every toggle in the catalog.</summary>
public sealed record DetectTweaksRequest(IReadOnlyList<string> TweakIds) : HelperRequest;

public sealed record TweakChange(string Id, bool On);

/// <summary>Turns catalog toggles on or off (or runs catalog actions with On = true) as one journaled run.
/// Expert-risk items are refused unless <paramref name="ExpertMode"/> is true. When a restore point is needed and Windows
/// cannot make one, the run stops with error "restorePointFailed" unless <paramref name="ContinueWithoutRestorePoint"/>
/// is set (the UI asks the user first, then retries with it set).</summary>
public sealed record ApplyTweaksRequest(IReadOnlyList<TweakChange> Changes, bool ExpertMode, bool ContinueWithoutRestorePoint = false) : HelperRequest;

public sealed record UndoRunRequest(string RunId) : HelperRequest;
public sealed record UndoTweakRequest(string RunId, string TweakId) : HelperRequest;
public sealed record ListRunsRequest : HelperRequest;

/// <summary>Scans the given junk rules. The helper keeps the file list; the reply carries a scan token and item ids.
/// Expert-risk rules (Prefetch) are refused unless <paramref name="ExpertMode"/> is true.</summary>
public sealed record ScanJunkRequest(IReadOnlyList<string> RuleIds, bool ExpertMode = false) : HelperRequest;

/// <summary>Cleans items picked from an earlier scan. Only ids from that scan are accepted; the token is single-use.</summary>
public sealed record CleanJunkRequest(string ScanToken, IReadOnlyList<string> ItemIds) : HelperRequest;

/// <summary>Runs one fixed maintenance job by id (e.g. "maint.flush-dns"). See docs/HELPER.md for the list.
/// <paramref name="StreamOutput"/>: also send the job's console output as progress events with stage
/// <see cref="ProgressStages.Output"/> (helpers whose hello lists "maintenanceOutput"; older ones ignore the field).</summary>
public sealed record RunMaintenanceRequest(string ActionId, bool StreamOutput = false) : HelperRequest;

/// <summary>Creates a System Restore point with a fixed description. Reuses one made in the last 24 hours.</summary>
public sealed record CreateRestorePointRequest : HelperRequest;

public sealed record DefenderStatusRequest : HelperRequest;

public enum DefenderScanType { Quick, Full }
public sealed record DefenderScanRequest(DefenderScanType Kind) : HelperRequest;

/// <summary>Asks Defender to act on the threats it currently lists.</summary>
public sealed record RemoveThreatsRequest : HelperRequest;

/// <summary>Removes Store apps by package Name (e.g. "Microsoft.BingNews"). Only names the catalog lists are accepted.</summary>
public sealed record RemoveAppxRequest(IReadOnlyList<string> Names) : HelperRequest;
public sealed record ReinstallAppxRequest(IReadOnlyList<string> Names) : HelperRequest;

/// <summary>"Free up RAM": empties the standby list.</summary>
public sealed record TrimStandbyMemoryRequest : HelperRequest;

/// <summary>Lists the 7-day holds of files the helper cleaned (%ProgramData%\Clean My Windows\holding): the caller's own, or every
/// hold for an administrator.</summary>
public sealed record ListHoldingsRequest : HelperRequest;

/// <summary>Puts held files back where they were cleaned from. <paramref name="ItemIds"/> null or empty = every item of
/// the hold. A file goes back only when nothing is at its original path now; it is never written over anything, and
/// never through a link. Same owner rule as undo: the caller's own holds, or any hold for an administrator.</summary>
public sealed record RestoreHoldingRequest(string RunId, IReadOnlyList<string>? ItemIds = null) : HelperRequest;

/// <summary>Administrators only: a zip of the helper's own log, the audit log, its version and its catalog hash
/// (<see cref="DiagnosticsResult"/>). The client saves it where the user can find it; the helper never writes into a
/// user's folders.</summary>
public sealed record ExportDiagnosticsRequest : HelperRequest;

/// <summary>Elevated administrators only: Space Lens for a whole drive, read from the drive's NTFS file table ($MFT)
/// instead of folder by folder. <paramref name="Drive"/> is one letter ("C"), never a path. The helper answers
/// <see cref="LensTreeResult"/>, or Unsupported when the drive isn't a local NTFS disk or its table can't be read (the
/// app then walks the folders itself). Every file name on the drive is in the reply, which is why a standard user or an
/// unelevated administrator can't ask for it: they couldn't list other accounts' folders themselves.</summary>
public sealed record LensVolumeRequest(string Drive) : HelperRequest;

// ---- My Tools ----

/// <summary>A public DNS service. The helper holds the addresses; the client only names the choice.</summary>
public enum DnsChoice { Automatic, Cloudflare, Google, Quad9 }

/// <summary>Sets every active physical adapter's DNS (IPv4 and IPv6) to <paramref name="Provider"/>'s fixed servers, or
/// back to DHCP. Journaled: undoRun puts each adapter's previous servers back.</summary>
public sealed record SetDnsRequest(DnsChoice Provider) : HelperRequest;

/// <summary>Sets CPMINCORES (plugged in) on the active power plan: the share of cores kept unparked, 0..100. Journaled.</summary>
public sealed record SetCoreParkingRequest(int MinCoresPercent) : HelperRequest;

/// <summary>One hosts file entry: an IP literal, an RFC 1123 host name, enabled or commented out, an optional one-line note.</summary>
public sealed record HostsEntryData(string Address, string Host, bool Enabled, string? Comment = null);

/// <summary>Rewrites the hosts file with these entries (at most 2,000). The file's own comment lines are kept; the old
/// file is backed up and journaled, so undoRun puts it back.</summary>
public sealed record WriteHostsRequest(IReadOnlyList<HostsEntryData> Entries) : HelperRequest;

/// <summary>Elevated administrators only: finds orphaned uninstall entries and broken App Paths. Reply carries a scan token
/// and item ids, like scanJunk.</summary>
public sealed record ScanRegistryRequest : HelperRequest;

/// <summary>Removes picked findings of a registry scan. Each key is exported to a .reg file first and journaled (undoRun
/// puts it back). <paramref name="ExpertMode"/> must be true.</summary>
public sealed record FixRegistryRequest(string ScanToken, IReadOnlyList<string> ItemIds, bool ExpertMode) : HelperRequest;

/// <summary>Administrators only: the Volume Shadow Copies on this PC.</summary>
public sealed record ListShadowCopiesRequest : HelperRequest;

/// <summary>Elevated administrators only, Expert mode: deletes every shadow copy except the newest on each volume. Not
/// undoable.</summary>
public sealed record DeleteOldShadowCopiesRequest(bool ExpertMode) : HelperRequest;

/// <summary>Elevated administrators only: optimises one drive with Windows' own tool (defrag.exe X: /O /U /V: TRIM on an
/// SSD, defragment on a hard disk), like runMaintenance's "maint.optimize-drives" for every drive. <paramref name="Drive"/>
/// is one letter ("D"), never a path; the helper accepts only a local fixed NTFS or ReFS volume. <paramref name="StreamOutput"/>:
/// the console output arrives as progress with stage <see cref="ProgressStages.Output"/>. Answered with a
/// <see cref="MaintenanceResult"/> (actionId "optimizeDrive"). Not undoable (nothing to undo: data stays where it is).</summary>
public sealed record OptimizeDriveRequest(string Drive, bool StreamOutput = false) : HelperRequest;

/// <summary>Elevated administrators only: marks one drive so Windows checks it (chkdsk) at the next restart
/// (fsutil dirty set X:). Same drive rule as <see cref="OptimizeDriveRequest"/>. Answered with a <see cref="MaintenanceResult"/>
/// (actionId "scheduleCheckDisk", restart reboot). Not undoable: Windows clears the mark itself after the check.</summary>
public sealed record ScheduleCheckDiskRequest(string Drive) : HelperRequest;

/// <summary>Cancels an in-flight request on the same connection. Always answered with an OkResult;
/// the target then ends with error "cancelled" (or its normal result if it finished first).</summary>
public sealed record CancelRequest(long TargetId) : HelperRequest;

// ---- Helper -> client -------------------------------------------------------------------

/// <summary>Final success reply for request <see cref="HelperMessage.Id"/>.</summary>
public sealed record ResultMessage(HelperResult Result) : HelperMessage;

/// <summary>Final failure reply for request <see cref="HelperMessage.Id"/> (or 0 for the connection).</summary>
public sealed record ErrorMessage(IpcErrorCode Code, string Message) : HelperMessage;

/// <summary>Pushed while request <see cref="HelperMessage.Id"/> runs. Fraction is 0..1 or null when unknown.
/// Stage is a short fixed label ("scanning", "cleaning"); Detail is display text such as the current item.</summary>
public sealed record ProgressMessage(double? Fraction, string? Stage, string? Detail) : HelperMessage;

// ---- Results ----------------------------------------------------------------------------

[JsonPolymorphic(TypeDiscriminatorPropertyName = "kind")]
[JsonDerivedType(typeof(HelloResult), "hello")]
[JsonDerivedType(typeof(TweakStatesResult), "tweakStates")]
[JsonDerivedType(typeof(RunResult), "run")]
[JsonDerivedType(typeof(UndoResult), "undo")]
[JsonDerivedType(typeof(RunListResult), "runList")]
[JsonDerivedType(typeof(JunkScanResult), "junkScan")]
[JsonDerivedType(typeof(CleanResult), "clean")]
[JsonDerivedType(typeof(MaintenanceResult), "maintenance")]
[JsonDerivedType(typeof(RestorePointResult), "restorePoint")]
[JsonDerivedType(typeof(DefenderStatusResult), "defenderStatus")]
[JsonDerivedType(typeof(DefenderThreatsResult), "defenderThreats")]
[JsonDerivedType(typeof(AppxResult), "appx")]
[JsonDerivedType(typeof(HoldingListResult), "holdingList")]
[JsonDerivedType(typeof(HoldingRestoreResult), "holdingRestore")]
[JsonDerivedType(typeof(DiagnosticsResult), "diagnostics")]
[JsonDerivedType(typeof(LensTreeResult), "lensTree")]
[JsonDerivedType(typeof(ToolRunResult), "toolRun")]
[JsonDerivedType(typeof(RegistryScanResult), "registryScan")]
[JsonDerivedType(typeof(RegistryFixResultData), "registryFix")]
[JsonDerivedType(typeof(ShadowCopyListResult), "shadowCopies")]
[JsonDerivedType(typeof(ShadowCopyDeleteResult), "shadowCopyDelete")]
[JsonDerivedType(typeof(OkResult), "ok")]
public abstract record HelperResult;

public enum RestartKind { None, Explorer, SignOut, Reboot }

/// <summary>Capabilities are short names such as "tweaks", "junk", "defender", "appx", "maintenance", "restorePoint", "trimStandby".
/// The UI hides what the helper does not list.
/// CatalogHash: the helper's <see cref="Spruce.Ipc.CatalogHash"/> (null from helpers before it, or when its catalog folder
/// is missing). The client refuses a helper whose hash differs from its own.</summary>
public sealed record HelloResult(int ProtocolVersion, string HelperVersion, IReadOnlyList<string> Capabilities, bool Elevated,
    string? CatalogHash = null) : HelperResult;

public enum TweakStatus { On, Off, Partial, NotApplicable, Unknown }
public sealed record TweakState(string Id, TweakStatus Status, string? Note);
public sealed record TweakStatesResult(IReadOnlyList<TweakState> States) : HelperResult;

/// <summary>Why a tweak outcome is what it is, when a plain Ok/Error isn't enough for the UI to act on. Null on older
/// helpers and for ordinary successes and failures.</summary>
public enum TweakOutcomeCode
{
    /// <summary>Turning a command toggle off was refused because the journal shows no successful run of it by Clean My
    /// Windows: Windows, the user or another program set it, so its undo script was not run. The UI says "set outside
    /// Clean My Windows" and asks before anything else is done.</summary>
    SetOutside,
    /// <summary>Undo left a step alone: it never recorded a result (cut off by a crash or power loss), and the setting no
    /// longer holds the value that step was writing, so putting the old value back could overwrite someone else's change.</summary>
    NotRestoredUnfinished,
}

public sealed record TweakOutcome(string Id, bool Ok, string? Error, TweakOutcomeCode? Code = null);
/// <summary>RunId is empty when nothing was changed (every item already in the asked state or not applicable).
/// Cancelled is true when the run stopped early; what did change is journaled and can be undone by RunId.</summary>
public sealed record RunResult(string RunId, IReadOnlyList<TweakOutcome> Outcomes, RestartKind Restart, bool RestorePointCreated, bool Cancelled = false) : HelperResult;

/// <summary>Result of undoing a run or one tweak of a run. Failures lists what could not be put back.</summary>
public sealed record UndoResult(string RunId, int Restored, int Skipped, IReadOnlyList<TweakOutcome> Failures) : HelperResult;

/// <summary>Interrupted: the run never recorded its end (the helper or the PC stopped part-way: crash, power loss). What
/// it changed is journaled and can be undone like any run; the UI should offer Undo for it.</summary>
public sealed record RunSummary(string RunId, DateTimeOffset StartedUtc, string Kind, int ItemCount, bool Undone, bool Interrupted = false);
public sealed record RunListResult(IReadOnlyList<RunSummary> Runs) : HelperResult;

public enum JunkItemStatus { Ready, Empty, AppRunning, Refused, Unavailable, Failed }

/// <summary>One rule's findings from a scan. Only Ready items can be cleaned. SamplePaths are for display only
/// (a few examples); the client never sends paths back. Note is a plain sentence ("Close Chrome to clean this").</summary>
public sealed record JunkItem(string ItemId, string RuleId, string Name, string Group, JunkItemStatus Status, long SizeBytes, long FileCount,
    bool DefaultSelected, IReadOnlyList<string> SamplePaths, string? Note);
public sealed record JunkScanResult(string ScanToken, DateTimeOffset ExpiresUtc, IReadOnlyList<JunkItem> Items) : HelperResult;

/// <summary>HoldRunId: the run id of the hold this clean moved files into (listHoldings / restoreHolding), or null when
/// it held nothing. The client links its history entry to exactly this hold, never to one it guesses from the list.
/// FreedBytes: space freed now (deleted files and what the handlers report). HeldBytes: bytes moved to that hold, still
/// on the disk until HoldExpiresUtc ("frees on &lt;date&gt;"); 0 and null from helpers before 2026-12-07, whose
/// FreedBytes counted held files too.</summary>
public sealed record CleanResult(long FreedBytes, int FilesRemoved, int FilesSkipped, IReadOnlyList<string> FailedItemIds,
    string? HoldRunId = null, long HeldBytes = 0, DateTimeOffset? HoldExpiresUtc = null) : HelperResult;

public sealed record MaintenanceResult(string ActionId, bool Ok, int? ExitCode, string? Summary, RestartKind Restart) : HelperResult;

public sealed record RestorePointResult(bool Created, bool ReusedRecent, DateTimeOffset? LastCreatedUtc) : HelperResult;

public sealed record DefenderStatusResult(bool Available, bool RealTimeOn, DateTimeOffset? SignaturesUpdatedUtc, string? EngineVersion,
    DateTimeOffset? LastQuickScanUtc) : HelperResult;

public sealed record ThreatInfo(long ThreatId, string Name, string Severity, IReadOnlyList<string> Resources, bool Active);
public sealed record DefenderThreatsResult(IReadOnlyList<ThreatInfo> Threats) : HelperResult;

public sealed record AppxOutcome(string Name, bool Ok, string? Error);
public sealed record AppxResult(IReadOnlyList<AppxOutcome> Outcomes) : HelperResult;

/// <summary>One held file. OriginalPath is where it goes back to; it is null for callers who are not administrators
/// (file names in Windows\Temp and the WER queues are not theirs to list: the same rule as scanJunk's samplePaths).</summary>
public sealed record HeldItemInfo(string ItemId, string? OriginalPath, long SizeBytes);

/// <summary>One cleanup's hold. ItemCount and TotalBytes cover every item; Items lists at most the first 200
/// (ItemsTruncated says more exist; restoring with no item ids still restores all of them).</summary>
public sealed record HoldingInfo(string RunId, DateTimeOffset HeldUtc, DateTimeOffset ExpiresUtc, int ItemCount, long TotalBytes,
    IReadOnlyList<HeldItemInfo> Items, bool ItemsTruncated);

public sealed record HoldingListResult(IReadOnlyList<HoldingInfo> Holdings) : HelperResult;

/// <summary>Why one item was not put back (a plain sentence, never a path).</summary>
public sealed record HeldItemOutcome(string ItemId, string Error);

/// <summary>Restored: files put back. Occupied: left held because something is at the original path again. Failed:
/// left held for another reason (in use, a link on the way, gone). Remaining: items still held in this run afterwards
/// (0 = the hold is gone). Problems lists at most 200 of the items not put back.</summary>
public sealed record HoldingRestoreResult(string RunId, int Restored, int Occupied, int Failed, int Remaining,
    IReadOnlyList<HeldItemOutcome> Problems) : HelperResult;

/// <summary>exportDiagnostics: a zip (at most about 2.5 MB, so it fits one frame) whose entries are the helper's log
/// files (the newest part of each), its audit log and a manifest with versions and the catalog hash.</summary>
public sealed record DiagnosticsResult(byte[] Zip) : HelperResult;

/// <summary>lensVolume: the drive's Space Lens tree (Spruce.Core.SpaceLens.LensTreeCodec bytes, Brotli, at most about
/// 2.5 MB: the deepest levels are left out when a full tree would not fit one frame). Files: files counted;
/// ElapsedMs: how long reading the table and building the tree took.</summary>
public sealed record LensTreeResult(byte[] Tree, long Files, long ElapsedMs) : HelperResult;

/// <summary>setDns, setCoreParking, writeHosts. RunId: the journal run (undoRun takes it back), empty when nothing was
/// changed. Changed / Failed: adapters (DNS) or 1 / 0. Detail: a plain sentence about what failed, or null.</summary>
public sealed record ToolRunResult(string RunId, int Changed, int Failed, string? Detail = null) : HelperResult;

public enum RegistryIssueType { OrphanedUninstallEntry, BrokenAppPath }

/// <summary>One registry finding. Title: the program's name; Detail: the path that no longer exists (display only).</summary>
public sealed record RegistryIssueData(string ItemId, RegistryIssueType Kind, string Title, string Detail);

public sealed record RegistryScanResult(string ScanToken, DateTimeOffset ExpiresUtc, IReadOnlyList<RegistryIssueData> Issues) : HelperResult;

/// <summary>BackupFolder: where the helper wrote the .reg exports (in its own data folder). RunId: the journal run.</summary>
public sealed record RegistryFixResultData(string RunId, int Fixed, int Failed, string? BackupFolder) : HelperResult;

/// <summary>Volume: the drive letter ("C:") or, without one, the volume's device name.</summary>
public sealed record ShadowCopyData(string Id, string Volume, DateTimeOffset CreatedUtc, bool IsNewest);
public sealed record ShadowCopyListResult(IReadOnlyList<ShadowCopyData> Copies) : HelperResult;

/// <summary>Kept: copies left because each is the newest on its volume.</summary>
public sealed record ShadowCopyDeleteResult(int Deleted, int Failed, int Kept) : HelperResult;

/// <summary>Fixed progress stages with a meaning of their own.</summary>
public static class ProgressStages
{
    /// <summary>Detail carries one or more console lines (\n-separated) of a maintenance job's standard output. Never
    /// throttled or merged by the session (only the reply queue bounds them); at most <see cref="MaxOutputDetail"/> characters.</summary>
    public const string Output = "output";
    /// <summary>As <see cref="Output"/>, for standard error.</summary>
    public const string OutputError = "outputError";
    public const int MaxOutputDetail = 4096;

    public static bool IsOutput(string? stage) => stage is Output or OutputError;
}

public sealed record OkResult(bool Ok, string? Detail) : HelperResult;
