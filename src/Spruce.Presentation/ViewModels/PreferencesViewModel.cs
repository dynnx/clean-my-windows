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
    IClock Clock);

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

    private void Set(AppSettings next, bool changed, [System.Runtime.CompilerServices.CallerMemberName] string? name = null)
    {
        if (!changed) return;
        _s = next;
        _store.Save(_s);
        OnPropertyChanged(name);
    }
}
