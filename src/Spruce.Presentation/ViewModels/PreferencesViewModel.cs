using CommunityToolkit.Mvvm.ComponentModel;
using Spruce.Presentation.Models;
using Spruce.Presentation.Services;

namespace Spruce.Presentation.ViewModels;

/// <summary>Every service the view-models use, in one bundle (the app builds it once: real or demo).</summary>
public sealed record SpruceServices(
    IScanService Scan,
    ITweakService Tweaks,
    ICleanService Clean,
    IAppsService Apps,
    IClutterService Clutter,
    ISpaceLensService SpaceLens,
    IProtectionService Protection,
    IPerformanceService Performance,
    ISystemStatusService SystemStatus,
    IHistoryService History,
    ISoundService Sound,
    ISettingsStore Settings,
    IClock Clock,
    ISystemToolsService Tools);

/// <summary>The persisted user preferences. Every change is saved straight away.</summary>
public sealed class PreferencesViewModel : ObservableObject
{
    private readonly ISettingsStore _store;
    private AppSettings _s;

    public PreferencesViewModel(ISettingsStore store)
    {
        _store = store;
        _s = store.Load();
    }

    public AppSettings Snapshot => _s;

    public HolidayMode HolidayMode { get => _s.HolidayMode; set => Set(_s with { HolidayMode = value }, _s.HolidayMode != value); }
    public bool SnowEnabled { get => _s.SnowEnabled; set => Set(_s with { SnowEnabled = value }, _s.SnowEnabled != value); }
    public bool SoundEnabled { get => _s.SoundEnabled; set => Set(_s with { SoundEnabled = value }, _s.SoundEnabled != value); }
    public bool ReduceMotion { get => _s.ReduceMotion; set => Set(_s with { ReduceMotion = value }, _s.ReduceMotion != value); }
    public bool ExpertMode { get => _s.ExpertMode; set => Set(_s with { ExpertMode = value }, _s.ExpertMode != value); }
    public bool OnboardingSeen { get => _s.OnboardingSeen; set => Set(_s with { OnboardingSeen = value }, _s.OnboardingSeen != value); }
    public int HolidayGreetingSeenYear { get => _s.HolidayGreetingSeenYear; set => Set(_s with { HolidayGreetingSeenYear = value }, _s.HolidayGreetingSeenYear != value); }

    // Scheduled care (ScheduleSettingsViewModel). Kept here so every write goes through the one snapshot: a second
    // copy of AppSettings saved elsewhere would overwrite the other preferences.
    public ScheduleFrequency ScheduleFrequency { get => _s.ScheduleFrequency; set => Set(_s with { ScheduleFrequency = value }, _s.ScheduleFrequency != value); }
    public DayOfWeek ScheduleDay { get => _s.ScheduleDay; set => Set(_s with { ScheduleDay = value }, _s.ScheduleDay != value); }
    public int ScheduleHour { get => _s.ScheduleHour; set => Set(_s with { ScheduleHour = value }, _s.ScheduleHour != value); }
    public bool ScheduleNotifyOnly { get => _s.ScheduleNotifyOnly; set => Set(_s with { ScheduleNotifyOnly = value }, _s.ScheduleNotifyOnly != value); }
    public bool ScheduleOnBattery { get => _s.ScheduleOnBattery; set => Set(_s with { ScheduleOnBattery = value }, _s.ScheduleOnBattery != value); }
    public DateTimeOffset? ScheduleLastChecked { get => _s.ScheduleLastChecked; set => Set(_s with { ScheduleLastChecked = value }, _s.ScheduleLastChecked != value); }

    /// <summary>Closing the window keeps Clean My Windows in the tray (true, the default) or quits it.</summary>
    public bool CloseToTray { get => _s.CloseToTray; set => Set(_s with { CloseToTray = value }, _s.CloseToTray != value); }
    /// <summary>The one-time "still running in the tray" notification was shown.</summary>
    public bool TrayNoticeSeen { get => _s.TrayNoticeSeen; set => Set(_s with { TrayNoticeSeen = value }, _s.TrayNoticeSeen != value); }
    /// <summary>The main window's size, position and maximised state (saved when it hides or closes).</summary>
    public WindowPlacement? Window { get => _s.Window; set => Set(_s with { Window = value }, _s.Window != value); }

    /// <summary>"Start Clean My Windows when I sign in (in the tray)". Null until onboarding first finishes; then
    /// <see cref="AdoptStartWithWindowsDefault"/> turns it on (the default) and from there on it is the user's choice.
    /// The app keeps the Windows sign-in entry in step with it.</summary>
    public bool? StartWithWindows { get => _s.StartWithWindows; set => Set(_s with { StartWithWindows = value }, _s.StartWithWindows != value); }
    /// <summary>Whether Clean My Windows starts at sign-in.</summary>
    public bool StartsWithWindows => _s.StartWithWindows == true;

    /// <summary>Once onboarding has finished and nobody chose yet, start with Windows is switched on (the default).
    /// Returns true when it did.</summary>
    public bool AdoptStartWithWindowsDefault()
    {
        if (_s.StartWithWindows is not null || !_s.OnboardingSeen) return false;
        StartWithWindows = true;
        return true;
    }

    /// <summary>When the quiet daily update check last reached the feed.</summary>
    public DateTimeOffset? UpdateLastChecked { get => _s.UpdateLastChecked; set => Set(_s with { UpdateLastChecked = value }, _s.UpdateLastChecked != value); }
    /// <summary>The newest version the daily check already told the user about (each version is announced once).</summary>
    public string? UpdateNotifiedVersion { get => _s.UpdateNotifiedVersion; set => Set(_s with { UpdateNotifiedVersion = value }, _s.UpdateNotifiedVersion != value); }

    /// <summary>Settings › General › Language: a language tag ("en-US"), or null to follow Windows. Applied as the
    /// app's PrimaryLanguageOverride at the next start.</summary>
    public string? Language { get => _s.Language; set => Set(_s with { Language = value }, _s.Language != value); }

    /// <summary>Configure Scan: each module's scan parts left out (key = the ModuleId name). Use <see cref="ScanScopeFor"/>
    /// and <see cref="SetScanScope"/>.</summary>
    public Dictionary<string, string[]>? ScanExclusions => _s.ScanExclusions;

    /// <summary>What <paramref name="module"/>'s scan covers (everything until Configure Scan leaves a part out).</summary>
    public ScanScope ScanScopeFor(ModuleId module) =>
        _s.ScanExclusions is { } d && d.TryGetValue(module.ToString(), out var parts) ? new ScanScope(module, parts) : ScanScope.Everything(module);

    /// <summary>Saves what <paramref name="scope"/>'s module scans (an empty exclusion set removes the entry).</summary>
    public void SetScanScope(ScanScope scope)
    {
        if (ScanScopeFor(scope.Module) == scope) return;
        var d = _s.ScanExclusions is { } old ? new Dictionary<string, string[]>(old) : [];
        if (scope.IsEverything) d.Remove(scope.Module.ToString());
        else d[scope.Module.ToString()] = [.. scope.Excluded.Order(StringComparer.Ordinal)];
        Set(_s with { ScanExclusions = d.Count == 0 ? null : d }, true, nameof(ScanExclusions));
    }

    private void Set(AppSettings next, bool changed, [System.Runtime.CompilerServices.CallerMemberName] string? name = null)
    {
        if (!changed) return;
        _s = next;
        _store.Save(_s);
        OnPropertyChanged(name);
        if (name is nameof(StartWithWindows)) OnPropertyChanged(nameof(StartsWithWindows));
    }
}
