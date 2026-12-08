using System.Collections.ObjectModel;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Spruce.Presentation.Infrastructure;
using Spruce.Presentation.Models;
using Spruce.Presentation.Services;

namespace Spruce.Presentation.ViewModels;

/// <summary>One sidebar row.</summary>
public sealed partial class ModuleItemViewModel : ObservableObject
{
    public ModuleItemViewModel(ModuleDescriptor descriptor, bool holiday)
    {
        Descriptor = descriptor;
        Palette = descriptor.PaletteFor(holiday);
    }

    public ModuleDescriptor Descriptor { get; }
    public ModuleId Id => Descriptor.Id;
    public string Name => Descriptor.Name;
    /// <summary>The prototype's group ("" for Smart Care, "Care", "Tools"; mockup/core.js). The sidebar draws no group titles.</summary>
    public string Group => Descriptor.Group;
    public string IconKey => Descriptor.IconKey;

    [ObservableProperty] public partial bool IsSelected { get; set; }
    [ObservableProperty] public partial ModulePalette Palette { get; set; }
    /// <summary>Small count shown at the row's right edge (e.g. updates waiting). 0 = hidden.</summary>
    [ObservableProperty] public partial int Badge { get; set; }
}

public sealed partial class ShellViewModel : ObservableObject, INavigation
{
    private readonly SpruceServices _services;
    private readonly Dictionary<ModuleId, ModuleViewModelBase> _moduleVms = [];
    private readonly ModuleContext _context;
    private bool _isHoliday;

    /// <param name="helperNotice">Why the app shows example data (the app builds it from the helper check). Default: none
    /// for real services, <see cref="HelperIssue.DemoRequested"/> when <paramref name="isDemo"/>.</param>
    public ShellViewModel(SpruceServices services, bool isDemo = false, HelperNoticeViewModel? helperNotice = null)
    {
        _services = services;
        IsDemo = isDemo;
        HelperNotice = helperNotice ?? new HelperNoticeViewModel(isDemo ? HelperIssue.DemoRequested : HelperIssue.None, null, services.Sound);
        Preferences = new PreferencesViewModel(services.Settings);
        Preferences.PropertyChanged += OnPreferenceChanged;
        _context = new ModuleContext(services, Preferences, this, () => IsHoliday, HelperNotice);
        _isHoliday = ComputeHoliday();

        Modules = new ObservableCollection<ModuleItemViewModel>(ModuleCatalog.Sidebar.Select(id => new ModuleItemViewModel(ModuleCatalog.Get(id), _isHoliday)));
        Modules[0].IsSelected = true;

        Settings = new SettingsViewModel(this, services.History, services.Clock, services.Sound);
        Onboarding = new OnboardingViewModel(Preferences, services.Sound);
        Tray = new TrayViewModel(services.SystemStatus, this, services.Sound, HelperNotice);
        SyncSound();
    }

    public bool IsDemo { get; }
    /// <summary>The "Showing example data" strip, its repair and the blocked Clean / Run buttons (POLISH_PLAN 0.13).</summary>
    public HelperNoticeViewModel HelperNotice { get; }
    public PreferencesViewModel Preferences { get; }
    public SettingsViewModel Settings { get; }
    public OnboardingViewModel Onboarding { get; }
    public TrayViewModel Tray { get; }
    public ObservableCollection<ModuleItemViewModel> Modules { get; }
    public ObservableCollection<Recommendation> Recommendations { get; } = [];

    // ---------------- selection / navigation ----------------

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CurrentModule), nameof(CurrentPalette), nameof(GradientFrom), nameof(GradientMid), nameof(GradientTo), nameof(Current), nameof(SidebarModuleId), nameof(IsTweaksOpen))]
    public partial ModuleId SelectedModuleId { get; set; }

    public ModuleId Current => SelectedModuleId;

    /// <summary>The sidebar row lit for the page on screen: My Tools while Tweaks (one of its cards) is open.</summary>
    public ModuleId SidebarModuleId => ModuleCatalog.SidebarRowFor(SelectedModuleId);

    /// <summary>Tweaks is open (reached from its card in My Tools): the page shows "‹ My Tools" top left.</summary>
    public bool IsTweaksOpen => SelectedModuleId == ModuleId.Tweaks;

    /// <summary>The module page view-model to show in the content area (created on first visit).</summary>
    public ModuleViewModelBase CurrentModule => GetModule(SelectedModuleId);

    [ObservableProperty] public partial bool IsSettingsOpen { get; set; }

    partial void OnSelectedModuleIdChanged(ModuleId value)
    {
        var row = ModuleCatalog.SidebarRowFor(value);
        foreach (var m in Modules) m.IsSelected = m.Id == row;
        _ = CurrentModule.ActivateAsync();
    }

    [RelayCommand]
    private void SelectModule(ModuleId id)
    {
        // Space Lens has no page of its own: it is My Clutter's "Space Lens" tab.
        if (id == ModuleId.Lens)
        {
            SelectModule(ModuleId.Clutter);
            Clutter.ShowSub(ClutterViewModel.LensTab);
            return;
        }
        if (id == SelectedModuleId) return;
        SelectedModuleId = id;
        _services.Sound.Play(SoundEvent.Tock);
    }

    /// <summary>Opens a module (or a tab of it). Space Lens opens as My Clutter's Space Lens tab (recommendations,
    /// tray tiles and history that point at it keep working); Tweaks opens its page with My Tools lit in the sidebar.</summary>
    public void GoTo(ModuleId module, string? sub = null)
    {
        IsSettingsOpen = false;
        SelectModule(module);
        if (module == ModuleId.Lens)
        {
            Clutter.ShowSub(ClutterViewModel.LensTab);
            Clutter.Lens.ShowSub(sub);
            return;
        }
        GetModule(module).ShowSub(sub);
    }

    /// <summary>The "‹ My Tools" control on the Tweaks page.</summary>
    [RelayCommand]
    private void BackToTools() => GoTo(ModuleId.Tools);

    private ClutterViewModel Clutter => (ClutterViewModel)GetModule(ModuleId.Clutter);

    [RelayCommand]
    public void OpenSettings()
    {
        if (IsSettingsOpen) return;
        IsSettingsOpen = true;
        _services.Sound.Play(SoundEvent.Open);
        _ = Settings.LoadAsync();
    }

    [RelayCommand]
    private void CloseSettings()
    {
        if (!IsSettingsOpen) return;
        IsSettingsOpen = false;
        _services.Sound.Play(SoundEvent.Close);
    }

    public ModuleViewModelBase GetModule(ModuleId id)
    {
        if (_moduleVms.TryGetValue(id, out var vm)) return vm;
        // One Space Lens: the one My Clutter hosts in its tab.
        if (id == ModuleId.Lens) return _moduleVms[id] = Clutter.Lens;
        vm = id switch
        {
            ModuleId.Smart => new SmartCareViewModel(_context),
            ModuleId.Cleanup => new CleanupViewModel(_context),
            ModuleId.Protection => new ProtectionViewModel(_context),
            ModuleId.Performance => new PerformanceViewModel(_context),
            ModuleId.Applications => new ApplicationsViewModel(_context),
            ModuleId.Clutter => new ClutterViewModel(_context),
            ModuleId.Tweaks => new TweaksViewModel(_context),
            ModuleId.Tools => new ToolsViewModel(_context),
            ModuleId.Installer => new InstallerViewModel(_context),
            ModuleId.Activity => new ActivityViewModel(_context),
            _ => throw new ArgumentOutOfRangeException(nameof(id)),
        };
        if (vm.Flow is { } flow) flow.RunCompleted += (_, _) => _ = LoadRecommendationsAsync();
        _moduleVms[id] = vm;
        return vm;
    }

    /// <summary>Tray "Smart Care" button: open Smart Care and start its scan.</summary>
    public async Task StartSmartCareAsync()
    {
        GoTo(ModuleId.Smart);
        if (GetModule(ModuleId.Smart).Flow is { } flow && flow.ScanCommand.CanExecute(null))
            await flow.ScanCommand.ExecuteAsync(null);
    }

    /// <summary>Call once after the window opens: loads recommendations and activates Smart Care.</summary>
    public async Task InitializeAsync()
    {
        await CurrentModule.ActivateAsync();
        await LoadRecommendationsAsync();
    }

    // ---------------- theme ----------------

    public HolidayMode HolidayMode { get => Preferences.HolidayMode; set => Preferences.HolidayMode = value; }
    public bool SnowEnabled { get => Preferences.SnowEnabled; set => Preferences.SnowEnabled = value; }
    public bool SoundEnabled { get => Preferences.SoundEnabled; set => Preferences.SoundEnabled = value; }
    /// <summary>The app's own Reduce motion switch.</summary>
    public bool ReduceMotion { get => Preferences.ReduceMotion; set => Preferences.ReduceMotion = value; }
    public bool ExpertMode { get => Preferences.ExpertMode; set => Preferences.ExpertMode = value; }
    /// <summary>Closing the window keeps the app in the tray (true) or quits it (false).</summary>
    public bool CloseToTray { get => Preferences.CloseToTray; set => Preferences.CloseToTray = value; }

    /// <summary>Windows "Animation effects" off. The WinUI app sets this from UISettings.AnimationsEnabled.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(EffectiveReduceMotion), nameof(ShowSnow), nameof(LightsTwinkle))]
    public partial bool SystemReduceMotion { get; set; }

    /// <summary>Holiday look active right now (mode + today's date).</summary>
    public bool IsHoliday => _isHoliday;
    public bool EffectiveReduceMotion => ReduceMotion || SystemReduceMotion;
    /// <summary>Draw the Win2D snow layer.</summary>
    public bool ShowSnow => IsHoliday && SnowEnabled && !EffectiveReduceMotion;
    /// <summary>String of lights along the window top.</summary>
    /// <summary>The string of bulbs across the top is off: CleanMyMac's Christmas edition puts its fairy lights on the art only.</summary>
    public bool ShowLights => false;
    public bool LightsTwinkle => IsHoliday && !EffectiveReduceMotion;
    /// <summary>Santa hat on the icon, tray icon and Smart Care art.</summary>
    public bool ShowSantaHat => IsHoliday;

    public ModulePalette CurrentPalette => ModuleCatalog.Get(SelectedModuleId).PaletteFor(IsHoliday);
    public string GradientFrom => CurrentPalette.From;
    public string GradientMid => CurrentPalette.Mid;
    public string GradientTo => CurrentPalette.To;

    // ---------------- onboarding, greeting ----------------

    public bool ShowOnboarding => !Preferences.OnboardingSeen;

    /// <summary>"Happy holidays from Clean My Windows": first open of the season, Automatic mode, after onboarding.</summary>
    public bool ShowHolidayGreeting =>
        Preferences.OnboardingSeen
        && HolidayMode == HolidayMode.Auto
        && HolidaySeason.Contains(_services.Clock.Today)
        && Preferences.HolidayGreetingSeenYear != HolidaySeason.SeasonYear(_services.Clock.Today);

    [RelayCommand]
    private void DismissHolidayGreeting()
    {
        Preferences.HolidayGreetingSeenYear = HolidaySeason.SeasonYear(_services.Clock.Today);
        _services.Sound.Play(SoundEvent.Close);
    }

    // ---------------- recommendations ----------------

    public int RecommendationsCount => Recommendations.Count;

    public async Task LoadRecommendationsAsync()
    {
        IReadOnlyList<Recommendation> list;
        try { list = await _services.Scan.GetRecommendationsAsync(CancellationToken.None); }
        catch (Exception) { list = []; }
        Recommendations.Clear();
        foreach (var r in list.Take(5)) Recommendations.Add(r);
        OnPropertyChanged(nameof(RecommendationsCount));
    }

    [RelayCommand]
    private void OpenRecommendation(Recommendation? r)
    {
        if (r is not null) GoTo(r.Target, r.Sub);
    }

    /// <summary>Re-evaluates the date-based holiday state. Call on a daily timer and on resume.</summary>
    [RelayCommand]
    public void RefreshClock() => ApplyHoliday(ComputeHoliday());

    // ---------------- internals ----------------

    private bool ComputeHoliday() => HolidaySeason.IsActive(Preferences.HolidayMode, _services.Clock.Today);

    private void OnPreferenceChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(PreferencesViewModel.HolidayMode):
                OnPropertyChanged(nameof(HolidayMode));
                OnPropertyChanged(nameof(ShowHolidayGreeting));
                ApplyHoliday(ComputeHoliday());
                break;
            case nameof(PreferencesViewModel.SnowEnabled):
                OnPropertyChanged(nameof(SnowEnabled));
                OnPropertyChanged(nameof(ShowSnow));
                break;
            case nameof(PreferencesViewModel.SoundEnabled):
                OnPropertyChanged(nameof(SoundEnabled));
                SyncSound();
                _services.Sound.Play(SoundEvent.Toggle);
                break;
            case nameof(PreferencesViewModel.ReduceMotion):
                OnPropertyChanged(nameof(ReduceMotion));
                OnPropertyChanged(nameof(EffectiveReduceMotion));
                OnPropertyChanged(nameof(ShowSnow));
                OnPropertyChanged(nameof(LightsTwinkle));
                break;
            case nameof(PreferencesViewModel.ExpertMode):
                OnPropertyChanged(nameof(ExpertMode));
                break;
            case nameof(PreferencesViewModel.CloseToTray):
                OnPropertyChanged(nameof(CloseToTray));
                break;
            case nameof(PreferencesViewModel.OnboardingSeen):
                OnPropertyChanged(nameof(ShowOnboarding));
                OnPropertyChanged(nameof(ShowHolidayGreeting));
                break;
            case nameof(PreferencesViewModel.HolidayGreetingSeenYear):
                OnPropertyChanged(nameof(ShowHolidayGreeting));
                break;
        }
    }

    private void ApplyHoliday(bool holiday)
    {
        if (holiday == _isHoliday) return;
        _isHoliday = holiday;
        foreach (var m in Modules) m.Palette = m.Descriptor.PaletteFor(holiday);
        foreach (var vm in _moduleVms.Values) vm.RefreshTheme();
        SyncSound();
        OnPropertyChanged(nameof(IsHoliday));
        OnPropertyChanged(nameof(ShowSnow));
        OnPropertyChanged(nameof(ShowLights));
        OnPropertyChanged(nameof(LightsTwinkle));
        OnPropertyChanged(nameof(ShowSantaHat));
        OnPropertyChanged(nameof(CurrentPalette));
        OnPropertyChanged(nameof(GradientFrom));
        OnPropertyChanged(nameof(GradientMid));
        OnPropertyChanged(nameof(GradientTo));
    }

    private void SyncSound()
    {
        _services.Sound.IsEnabled = Preferences.SoundEnabled;
        _services.Sound.HolidayLayer = _isHoliday;
    }
}
