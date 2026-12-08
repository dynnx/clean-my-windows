using Spruce.Presentation.Models;

namespace Spruce.Presentation.Services;

// Contracts the view-models need. They say nothing about how the work is done:
// the Windows lane implements them over Spruce.Core + the elevated helper, Demo/ implements them with fake data.
// Threading rule for implementations: report IProgress on any thread; view-models marshal to the UI themselves.

/// <summary>Scan + run for the standard module flow (Smart Care, Cleanup, Protection, Performance, Applications, Clutter).</summary>
public interface IScanService
{
    Task<ModuleScanResult> ScanAsync(ModuleId module, IProgress<ScanProgress> progress, CancellationToken ct);

    /// <summary>Runs the selected review items (all Safe items of the scan when the user never opened Review).</summary>
    Task<RunSummary> RunAsync(ModuleId module, IReadOnlyCollection<string> selectedItemIds, IProgress<RunProgress> progress, CancellationToken ct);

    Task<IReadOnlyList<Recommendation>> GetRecommendationsAsync(CancellationToken ct);
}

public interface ITweakService
{
    Task<IReadOnlyList<TweakInfo>> GetTweaksAsync(CancellationToken ct);

    /// <summary>The Tweaks scan: the same read, reporting which settings it is checking as it goes (when it can).</summary>
    Task<IReadOnlyList<TweakInfo>> DetectAsync(IProgress<ScanProgress>? progress, CancellationToken ct) => GetTweaksAsync(ct);

    Task<ApplyResult> ApplyAsync(IReadOnlyList<TweakChange> changes, IProgress<double>? progress, CancellationToken ct);
}

public interface ICleanService
{
    Task<CleanResult> CleanAsync(IReadOnlyCollection<string> itemIds, IProgress<RunProgress>? progress, CancellationToken ct);
    Task<IReadOnlyList<HeldCleanup>> GetHeldAsync(CancellationToken ct);
    /// <summary>Puts a held cleanup back (the 7-day holding folder).</summary>
    Task RestoreAsync(string heldId, CancellationToken ct);
}

public interface IAppsService
{
    Task<IReadOnlyList<InstalledApp>> GetInstalledAsync(CancellationToken ct);
    Task<IReadOnlyList<AppLeftover>> GetLeftoversAsync(string appId, CancellationToken ct);
    Task<OperationResult> UninstallAsync(string appId, IReadOnlyCollection<string> leftoverIds, IProgress<double>? progress, CancellationToken ct);

    Task<IReadOnlyList<AppUpdate>> GetUpdatesAsync(CancellationToken ct);
    Task<OperationResult> UpdateAsync(IReadOnlyCollection<string> updateIds, IProgress<RunProgress>? progress, CancellationToken ct);

    Task<IReadOnlyList<BuiltInApp>> GetBuiltInAppsAsync(CancellationToken ct);
    Task<OperationResult> RemoveBuiltInAsync(IReadOnlyCollection<string> ids, IProgress<double>? progress, CancellationToken ct);
    Task<OperationResult> ReinstallBuiltInAsync(string id, CancellationToken ct);

    Task<IReadOnlyList<CatalogApp>> GetCatalogAsync(CancellationToken ct);
    Task<IReadOnlyList<CatalogPreset>> GetCatalogPresetsAsync(CancellationToken ct);
    Task<OperationResult> InstallAsync(IReadOnlyCollection<string> catalogIds, IProgress<RunProgress>? progress, CancellationToken ct);

    Task<IReadOnlyList<OptionalFeature>> GetOptionalFeaturesAsync(CancellationToken ct);
    Task<OperationResult> SetFeaturesAsync(IReadOnlyDictionary<string, bool> changes, IProgress<double>? progress, CancellationToken ct);
}

public interface IClutterService
{
    Task<IReadOnlyList<ReviewCategory>> ScanAsync(ClutterTab tab, IProgress<ScanProgress>? progress, CancellationToken ct);
    /// <summary>Moves to the Recycle Bin, never deletes outright. Returns bytes moved.</summary>
    Task<long> MoveToRecycleBinAsync(IReadOnlyCollection<string> itemIds, CancellationToken ct);
}

public interface ISpaceLensService
{
    Task<IReadOnlyList<DriveSummary>> GetDrivesAsync(CancellationToken ct);
    Task<SpaceNode> ScanAsync(string root, IProgress<ScanProgress>? progress, CancellationToken ct);
    /// <summary>Moves the given paths to the Recycle Bin. Returns bytes moved.</summary>
    Task<long> RemoveAsync(IReadOnlyCollection<string> paths, CancellationToken ct);
}

public interface IProtectionService
{
    Task<DefenderStatus> GetDefenderStatusAsync(CancellationToken ct);
    Task<DefenderScanResult> RunDefenderScanAsync(DefenderScanKind kind, IProgress<ScanProgress>? progress, CancellationToken ct);
    Task<OperationResult> RemoveThreatsAsync(IReadOnlyCollection<string> threatIds, CancellationToken ct);
    Task<DefenderStatus> UpdateDefinitionsAsync(CancellationToken ct);

    Task<IReadOnlyList<PrivacyItem>> GetPrivacyItemsAsync(CancellationToken ct);
    Task<OperationResult> ApplyPrivacyAsync(IReadOnlyCollection<string> itemIds, IProgress<double>? progress, CancellationToken ct);
}

public interface IPerformanceService
{
    Task<IReadOnlyList<StartupItem>> GetStartupItemsAsync(CancellationToken ct);
    Task SetStartupEnabledAsync(string id, bool enabled, CancellationToken ct);
    Task<IReadOnlyList<HeavyConsumer>> GetHeavyConsumersAsync(CancellationToken ct);
    Task QuitProcessAsync(int processId, CancellationToken ct);
    Task<IReadOnlyList<MaintenanceTask>> GetMaintenanceTasksAsync(CancellationToken ct);
    Task<OperationResult> RunMaintenanceAsync(IReadOnlyCollection<string> taskIds, IProgress<RunProgress>? progress, CancellationToken ct);
    Task<IReadOnlyList<PerformancePreset>> GetPresetsAsync(CancellationToken ct);
    Task<OperationResult> ApplyPresetAsync(string presetId, IProgress<double>? progress, CancellationToken ct);
}

public interface ISystemStatusService
{
    /// <summary>A live metrics stream, one sample per interval, until cancelled.</summary>
    IAsyncEnumerable<SystemMetrics> WatchAsync(TimeSpan interval, CancellationToken ct);
    /// <summary>One-off "Free up RAM" (empties the standby list). Returns bytes freed.</summary>
    Task<long> FreeRamAsync(CancellationToken ct);
}

public interface IHistoryService
{
    Task<IReadOnlyList<HistoryEntry>> GetEntriesAsync(CancellationToken ct);
    Task<HistoryEntry> RecordAsync(ModuleId module, string title, string detail, bool canUndo, CancellationToken ct);
    Task UndoAsync(string entryId, CancellationToken ct);
    event EventHandler? Changed;
}

public interface ISoundService
{
    /// <summary>When false, Play is a no-op. The shell keeps this in step with the Sound switch.</summary>
    bool IsEnabled { get; set; }
    /// <summary>When true, the holiday layer (sleigh bells, celesta) is added. The shell keeps this in step with the theme.</summary>
    bool HolidayLayer { get; set; }
    void Play(SoundEvent sound);
}

public interface ISettingsStore
{
    AppSettings Load();
    void Save(AppSettings settings);
}

public interface IClock
{
    DateTimeOffset Now { get; }
    /// <summary>The user's local calendar date.</summary>
    DateOnly Today { get; }
}

public interface INavigation
{
    ModuleId Current { get; }
    /// <summary>Goes to a module; <paramref name="sub"/> names an in-module view (tab), e.g. "uninstaller".</summary>
    void GoTo(ModuleId module, string? sub = null);
    void OpenSettings();
}
