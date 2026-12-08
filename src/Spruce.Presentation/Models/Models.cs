namespace Spruce.Presentation.Models;

/// <summary>Every module. Tweaks is not a sidebar entry (it opens from a My Tools card) but keeps its id: history entries
/// and settings refer to it. Activity = My Activity (undo history + recommendations). Append only (ModuleCatalog.All is indexed by it).</summary>
public enum ModuleId { Smart, Cleanup, Protection, Performance, Applications, Clutter, Lens, Tweaks, Tools, Installer, Activity }

/// <summary>Every sound the UI asks for. Holiday layers are added by the sound service itself.</summary>
public enum SoundEvent { Tock, Scan, Tick, Found, Sweep, Done, Error, Poof, Toggle, Open, Close, Select }

public enum Risk { Safe, Moderate, Expert }

public enum HolidayMode { Auto, On, Off }

// ---------- Scan / run (standard module flow) ----------

/// <summary>Progress of a scan: 0..1 plus the text shown in the path ticker.</summary>
public sealed record ScanProgress(double Fraction, string Ticker);

/// <summary>
/// One result card. <paramref name="Value"/> is a number (bytes when <paramref name="Unit"/> is "bytes");
/// <paramref name="Text"/> replaces the number when set ("No threats").
/// </summary>
public sealed record ResultCard(
    string Key,
    string Label,
    long? Value,
    string? Unit,
    string? Text,
    string Sub,
    double? Ring = null,
    bool HasReview = true);

public sealed record ReviewItem(
    string Id,
    string Name,
    string? Detail = null,
    long? SizeBytes = null,
    DateTimeOffset? Date = null,
    Risk Risk = Risk.Safe,
    bool Selected = true,
    string? IconKey = null,
    string? NotRemovableReason = null);

/// <summary>A review category. <paramref name="CardKey"/> ties it to the result card it belongs to.</summary>
public sealed record ReviewCategory(
    string Id,
    string Name,
    string CardKey,
    IReadOnlyList<ReviewItem> Items,
    string? Note = null,
    string? IconKey = null);

public sealed record ModuleScanResult(
    ModuleId Module,
    string Title,
    string Sub,
    IReadOnlyList<ResultCard> Cards,
    IReadOnlyList<ReviewCategory> Categories);

/// <summary>Run progress for one card (0..1). The card counts down as this rises.</summary>
public sealed record RunProgress(string CardKey, double Fraction, string? Ticker = null);

public sealed record DoneStat(string Value, string Label);

/// <summary>FreedBytes: space freed now. HeldBytes: what went to the 7-day hold, still on the disk until HeldUntil
/// ("frees on &lt;date&gt;"); never part of FreedBytes.</summary>
public sealed record RunSummary(string Sub, IReadOnlyList<DoneStat> Stats, long FreedBytes = 0, string? HistoryEntryId = null,
    long HeldBytes = 0, DateTimeOffset? HeldUntil = null);

public sealed record Recommendation(string Id, string Title, string Detail, ModuleId Target, string? Sub = null);

// ---------- Configure Scan ----------

/// <summary>One part of a module's scan that Configure Scan can leave out. <paramref name="Key"/> is the key of the
/// result card the part produces (and of its review categories' CardKey).</summary>
public sealed record ScanPart(string Key, string Label);

/// <summary>What a module's scan covers (Configure Scan, brief 2): the part keys the user left out. Empty = everything.
/// Saved in <see cref="AppSettings.ScanExclusions"/> and honoured by the scan: parts left out are not shown, counted or
/// run (ModuleFlowViewModel), and a scan service that implements IScopedScanService does not scan them at all.</summary>
public sealed record ScanScope(ModuleId Module, IReadOnlyCollection<string> Excluded)
{
    public static ScanScope Everything(ModuleId module) => new(module, []);

    public bool IsEverything => Excluded.Count == 0;

    public bool Includes(string partKey) => !Excluded.Contains(partKey);

    public bool Equals(ScanScope? other) =>
        other is not null && Module == other.Module && Excluded.Count == other.Excluded.Count && Excluded.All(other.Excluded.Contains);

    public override int GetHashCode() => HashCode.Combine(Module, Excluded.Count);
}

// ---------- Cleanup ----------

/// <summary>FreedBytes: space freed now. HeldBytes: moved to the 7-day hold and freed on HeldUntil.</summary>
public sealed record CleanResult(long FreedBytes, int ItemCount, int HeldForDays, string? HistoryEntryId,
    long HeldBytes = 0, DateTimeOffset? HeldUntil = null);

public sealed record HeldCleanup(string Id, DateTimeOffset CleanedAt, long Bytes, int ItemCount, DateTimeOffset ExpiresAt);

// ---------- Tweaks ----------

/// <summary>One Tweaks switch. <paramref name="IsOn"/> is the state Windows is in now; <paramref name="Recommended"/> is the
/// state we suggest (null = no suggestion), which a Tweaks scan stages as a pending change when they differ.
/// <paramref name="Known"/> false: its state couldn't be read on this PC (for example a machine-wide setting without the
/// helper), so IsOn means nothing. It is shown with a note, can't be switched, and is never suggested or saved.</summary>
public sealed record TweakInfo(
    string Id,
    string Name,
    string Description,
    string Group,
    Risk Risk,
    bool IsOn,
    bool RequiresRestart = false,
    string? Warning = null,
    string? Source = null,
    bool? Recommended = null,
    bool Known = true);

public sealed record TweakChange(string Id, bool TurnOn);

/// <summary>SetOutside: names of the settings among the failures that were set outside Clean My Windows, so it didn't
/// run the command that turns them off (UserMessages.SetOutside).</summary>
public sealed record ApplyResult(int Applied, int Failed, bool RestartNeeded, string? HistoryEntryId, IReadOnlyList<string> FailedIds,
    IReadOnlyList<string>? SetOutside = null);

// ---------- Applications ----------

public enum AppSource { Win32, Store, Winget }

public sealed record InstalledApp(
    string Id,
    string Name,
    string Publisher,
    string Version,
    long SizeBytes,
    DateTimeOffset? LastUsed,
    AppSource Source,
    string? IconKey = null);

/// <summary><paramref name="NotRemovableReason"/>: set when the delete guard refuses the path (shown greyed with the reason).</summary>
public sealed record AppLeftover(string Id, string Kind, string Path, long SizeBytes, bool Selected = true, string? NotRemovableReason = null);

public sealed record AppUpdate(string Id, string Name, string FromVersion, string ToVersion, long DownloadBytes, string Publisher);

public sealed record BuiltInApp(string Id, string Name, string PackageName, bool Installed, bool Recommended, string Description);

public sealed record CatalogApp(string Id, string Name, string Category, string Description, bool Installed, string WingetId);

public sealed record CatalogPreset(string Id, string Name, string Description, IReadOnlyList<string> AppIds);

/// <summary><paramref name="Known"/> false: whether it is on couldn't be read on this PC, so Enabled means nothing; the
/// switch is shown with a note and can't be changed.</summary>
public sealed record OptionalFeature(string Id, string Name, string Description, bool Enabled, bool RequiresRestart, bool Known = true);

public sealed record OperationResult(int Succeeded, int Failed, bool RestartNeeded = false, string? HistoryEntryId = null, string? Message = null);

// ---------- Clutter ----------

public enum ClutterTab { LargeOld, Duplicates, SimilarPhotos, Downloads }

// ---------- Space Lens ----------

public sealed record DriveSummary(string Root, string Label, long TotalBytes, long FreeBytes);

/// <summary><paramref name="NotRemovableReason"/>: set when the delete guard refuses the path (it can't be sent to the
/// Recycle Bin; the UI shows it greyed with the reason).</summary>
public sealed record SpaceNode(string Name, string Path, long SizeBytes, bool IsFolder, IReadOnlyList<SpaceNode> Children, string? NotRemovableReason = null)
{
    public static SpaceNode File(string name, string path, long size, string? notRemovableReason = null) => new(name, path, size, false, [], notRemovableReason);
}

// ---------- Protection ----------

public sealed record DefenderStatus(bool RealTimeOn, DateTimeOffset DefinitionsDate, string DefinitionsVersion, DateTimeOffset? LastScan, bool Available = true);

public enum DefenderScanKind { Quick, Full }

/// <summary>LocationHidden: the helper left out where the threat is, because it is outside the caller's own account and
/// only an administrator may see other accounts' paths (Path is then empty).</summary>
public sealed record Threat(string Id, string Name, string Path, string Severity, DateTimeOffset Detected, bool LocationHidden = false);

public sealed record DefenderScanResult(int ItemsScanned, IReadOnlyList<Threat> Threats);

/// <summary><paramref name="Known"/> false: its state couldn't be read on this PC, so AlreadyProtected means nothing; it
/// is shown with a note, never ticked and can't be picked.</summary>
public sealed record PrivacyItem(string Id, string Name, string Description, Risk Risk, bool AlreadyProtected, bool SelectedByDefault, string Group,
    bool Known = true);

// ---------- Performance ----------

public enum StartupImpact { None, Low, Medium, High }

public sealed record StartupItem(string Id, string Name, string Publisher, string Location, StartupImpact Impact, bool Enabled);

public sealed record HeavyConsumer(int ProcessId, string Name, double CpuPercent, long MemoryBytes);

public sealed record MaintenanceTask(string Id, string Name, string Description, DateTimeOffset? LastRun, bool RequiresRestart = false, bool Recommended = false);

public sealed record PerformancePreset(string Id, string Name, string Description, IReadOnlyList<string> TweakIds, bool RestartAfter);

// ---------- System status (tray) ----------

public sealed record SystemMetrics(
    DateTimeOffset Timestamp,
    double CpuPercent,
    long MemoryUsedBytes,
    long MemoryTotalBytes,
    long DiskFreeBytes,
    long DiskTotalBytes,
    long NetUpBytesPerSec,
    long NetDownBytesPerSec,
    int? BatteryPercent,
    bool Charging,
    bool DefenderOk,
    long RecycleBinBytes);

// ---------- History (undo journal) ----------

/// <summary>Interrupted: the run never finished (the PC or Clean My Windows stopped while it ran). What it changed can
/// still be undone; Settings › Undo history marks it with a chip.</summary>

public sealed record HistoryEntry(
    string Id,
    DateTimeOffset Timestamp,
    ModuleId Module,
    string Title,
    string Detail,
    bool CanUndo,
    bool Undone = false,
    bool Interrupted = false);

// ---------- Settings ----------

/// <summary><paramref name="ScanExclusions"/>: Configure Scan, per module (key = the ModuleId name): the scan parts left
/// out (<see cref="ScanScope"/>). Missing = the whole scan.</summary>
public sealed record AppSettings(
    HolidayMode HolidayMode = HolidayMode.Auto,
    bool SnowEnabled = true,
    bool SoundEnabled = true,
    bool ReduceMotion = false,
    bool ExpertMode = false,
    bool OnboardingSeen = false,
    int HolidayGreetingSeenYear = 0,
    ScheduleFrequency ScheduleFrequency = ScheduleFrequency.Weekly,
    DayOfWeek ScheduleDay = DayOfWeek.Sunday,
    int ScheduleHour = 19,
    bool ScheduleNotifyOnly = true,
    bool ScheduleOnBattery = false,
    DateTimeOffset? ScheduleLastChecked = null,
    bool CloseToTray = true,
    bool TrayNoticeSeen = false,
    WindowPlacement? Window = null,
    bool? StartWithWindows = null,
    DateTimeOffset? UpdateLastChecked = null,
    string? UpdateNotifiedVersion = null,
    string? Language = null,
    Dictionary<string, string[]>? ScanExclusions = null);

/// <summary>The main window's last restored rectangle in physical pixels (virtual-screen coordinates) and whether it
/// was maximised. The app clamps it to the current work area when it opens.</summary>
public sealed record WindowPlacement(int X, int Y, int Width, int Height, bool Maximized);

/// <summary>Settings › Scheduled care: how often Smart Care runs in the background.</summary>
public enum ScheduleFrequency
{
    Off,
    /// <summary>Every week on <see cref="AppSettings.ScheduleDay"/>.</summary>
    Weekly,
    /// <summary>The first <see cref="AppSettings.ScheduleDay"/> of every month.</summary>
    Monthly,
}
