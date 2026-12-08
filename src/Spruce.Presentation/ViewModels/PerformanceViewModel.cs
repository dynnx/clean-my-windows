using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Spruce.Presentation.Infrastructure;
using Spruce.Presentation.Models;
using Spruce.Presentation.Services;

namespace Spruce.Presentation.ViewModels;

public sealed partial class PerformanceViewModel : ModuleViewModelBase
{
    public PerformanceViewModel(ModuleContext context) : base(ModuleId.Performance, context)
    {
        Optimization = new OptimizationViewModel(context.Services.Performance, context.Sound);
        Maintenance = new MaintenanceViewModel(context.Services.Performance, context.Sound, context.Clock, context.Helper);
        Presets = new PresetsViewModel(context.Services.Performance, context.Sound, context.Helper);
    }

    public override IReadOnlyList<TabItem> Tabs { get; } =
        [new("", L.T("TabOverview")), new("optimization", L.T("PerfTabOptimization")), new("maintenance", L.T("PerfTabMaintenance")), new("presets", L.T("PerfTabPresets"))];

    public OptimizationViewModel Optimization { get; }
    public MaintenanceViewModel Maintenance { get; }
    public PresetsViewModel Presets { get; }

    protected override Task OnTabSelectedAsync(string tab) => tab switch
    {
        "optimization" => Optimization.LoadAsync(),
        "maintenance" => Maintenance.LoadAsync(),
        "presets" => Presets.LoadAsync(),
        _ => Task.CompletedTask,
    };
}

/// <summary>
/// The startup item id scheme Spruce.Windows' WinStartupItems writes (run:, folder:, runonce:, task:), read here so a
/// row knows what it can offer: RunOnce entries have no "disabled" state in Windows, so they are removed (and can be
/// put back) instead of switched; items of every account or of the system need administrator rights.
/// Ids without a known prefix (demo data, future sources) are ordinary per-user switches.
/// </summary>
public static class StartupIds
{
    public static bool IsRunOnce(string id) => id.StartsWith("runonce:", StringComparison.Ordinal);

    public static bool IsTask(string id) => id.StartsWith("task:", StringComparison.Ordinal);

    /// <summary>Starts for every account or runs as the system: switching it needs administrator rights.</summary>
    public static bool IsMachine(string id) =>
        id.StartsWith("run:hklm", StringComparison.Ordinal) || id.StartsWith("runonce:hklm", StringComparison.Ordinal)
        || id.StartsWith("folder:all:", StringComparison.Ordinal) || id.StartsWith("task:machine:", StringComparison.Ordinal);
}

public sealed partial class StartupItemViewModel : ObservableObject
{
    private readonly OptimizationViewModel _owner;
    private bool _suppress;

    internal StartupItemViewModel(StartupItem model, OptimizationViewModel owner)
    {
        Model = model;
        _owner = owner;
        _suppress = true;
        IsEnabled = model.Enabled;
        _suppress = false;
    }

    public StartupItem Model { get; }
    public string Name => Model.Name;
    public string Publisher => Model.Publisher;
    public string Location => Model.Location;
    public StartupImpact Impact => Model.Impact;
    public string ImpactText => Model.Impact switch { StartupImpact.High => L.T("PerfImpactHigh"), StartupImpact.Medium => L.T("PerfImpactMedium"), StartupImpact.Low => L.T("PerfImpactLow"), _ => L.T("PerfImpactNone") };

    /// <summary>A RunOnce entry: a Remove / Put back button instead of a switch.</summary>
    public bool IsRemoveOnly => StartupIds.IsRunOnce(Model.Id);

    /// <summary>A machine item while the app runs without administrator rights: no control, a note instead.</summary>
    public bool NeedsAdmin => StartupIds.IsMachine(Model.Id) && !_owner.IsElevated;

    public bool ShowsSwitch => !NeedsAdmin && !IsRemoveOnly;
    public bool ShowsRemove => !NeedsAdmin && IsRemoveOnly;
    public string RemoveText => IsEnabled ? L.T("StartupRemove") : L.T("StartupPutBack");
    public string NoteText => NeedsAdmin ? L.T("StartupAdminNote") : "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(RemoveText))]
    public partial bool IsEnabled { get; set; }

    [ObservableProperty] public partial bool IsBusy { get; set; }

    /// <summary>Remove a RunOnce entry, or put a removed one back (undoable from History either way).</summary>
    [RelayCommand]
    private void ToggleRemoved()
    {
        if (!IsBusy) IsEnabled = !IsEnabled;
    }

    partial void OnIsEnabledChanged(bool value)
    {
        if (!_suppress) _ = _owner.SetEnabledAsync(this, value);
    }

    internal void Revert(bool value)
    {
        _suppress = true;
        IsEnabled = value;
        _suppress = false;
    }
}

public sealed partial class OptimizationViewModel(IPerformanceService service, ISoundService sound) : ObservableObject
{
    /// <summary>The app runs with administrator rights, so machine-wide startup items can be switched here.</summary>
    public bool IsElevated { get; init; } = Environment.IsPrivilegedProcess;

    public ObservableCollection<StartupItemViewModel> StartupItems { get; } = [];
    public ObservableCollection<HeavyConsumer> HeavyConsumers { get; } = [];

    [ObservableProperty] public partial bool IsLoading { get; set; }
    [ObservableProperty] public partial string? Message { get; set; }

    public int EnabledStartupCount => StartupItems.Count(s => s.IsEnabled);
    public string StartupSummary => L.Plural("PerfStartupSummary", EnabledStartupCount);

    public async Task LoadAsync()
    {
        IsLoading = true;
        try
        {
            var items = await service.GetStartupItemsAsync(CancellationToken.None);
            StartupItems.Clear();
            foreach (var i in items.OrderByDescending(i => i.Impact)) StartupItems.Add(new StartupItemViewModel(i, this));
            await RefreshConsumersAsync();
        }
        catch (Exception e) { Message = UserMessages.Error(e); }
        finally
        {
            IsLoading = false;
            OnPropertyChanged(nameof(EnabledStartupCount));
            OnPropertyChanged(nameof(StartupSummary));
        }
    }

    [RelayCommand]
    public async Task RefreshConsumersAsync()
    {
        var list = await service.GetHeavyConsumersAsync(CancellationToken.None);
        HeavyConsumers.Clear();
        foreach (var c in list.OrderByDescending(c => c.CpuPercent)) HeavyConsumers.Add(c);
    }

    internal async Task SetEnabledAsync(StartupItemViewModel item, bool enabled)
    {
        item.IsBusy = true;
        sound.Play(SoundEvent.Toggle);
        try { await service.SetStartupEnabledAsync(item.Model.Id, enabled, CancellationToken.None); }
        catch (Exception e)
        {
            item.Revert(!enabled);
            Message = UserMessages.Error(e);
            sound.Play(SoundEvent.Error);
        }
        finally
        {
            item.IsBusy = false;
            OnPropertyChanged(nameof(EnabledStartupCount));
            OnPropertyChanged(nameof(StartupSummary));
        }
    }

    [RelayCommand]
    private async Task QuitAsync(HeavyConsumer? c)
    {
        if (c is null) return;
        try
        {
            await service.QuitProcessAsync(c.ProcessId, CancellationToken.None);
            HeavyConsumers.Remove(c);
            Message = UserMessages.Success(L.T("PerfQuit", c.Name));
        }
        catch (Exception e) { Message = UserMessages.Error(e); sound.Play(SoundEvent.Error); }
    }
}

/// <summary><paramref name="helper"/>: where a "needs administrator" refusal offers to restart as administrator.</summary>
public sealed partial class MaintenanceViewModel(IPerformanceService service, ISoundService sound, IClock clock, HelperNoticeViewModel? helper = null) : ObservableObject
{
    public ObservableCollection<Selectable<MaintenanceTask>> Tasks { get; } = [];

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RunCommand))]
    public partial bool IsRunning { get; set; }

    [ObservableProperty] public partial double Progress { get; set; }
    [ObservableProperty] public partial string? Message { get; set; }
    [ObservableProperty] public partial bool RestartNeeded { get; set; }

    public static string LastRunText(MaintenanceTask t, DateTimeOffset now) => t.LastRun is { } d ? L.T("PerfLastRun", Format.Ago(d, now)) : L.T("PerfNeverRun");
    public string LastRunTextFor(MaintenanceTask t) => LastRunText(t, clock.Now);

    public async Task LoadAsync()
    {
        if (Tasks.Count > 0) return;
        try
        {
            foreach (var t in await service.GetMaintenanceTasksAsync(CancellationToken.None))
            {
                var row = new Selectable<MaintenanceTask>(t, t.Recommended);
                row.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(row.IsSelected)) RunCommand.NotifyCanExecuteChanged(); };
                Tasks.Add(row);
            }
            RunCommand.NotifyCanExecuteChanged();
        }
        catch (Exception e) { Message = UserMessages.Error(e); }
    }

    private bool CanRun() => !IsRunning && Tasks.Any(t => t.IsSelected);

    [RelayCommand(CanExecute = nameof(CanRun))]
    private async Task RunAsync()
    {
        var picked = Tasks.Where(t => t.IsSelected).ToList();
        IsRunning = true;
        foreach (var t in picked) { t.Progress = 0; t.Status = L.T("StatusWaiting"); }
        sound.Play(SoundEvent.Sweep);
        try
        {
            var r = await service.RunMaintenanceAsync(picked.Select(t => t.Model.Id).ToList(), new UiProgress<RunProgress>(p =>
            {
                var row = picked.FirstOrDefault(t => t.Model.Id == p.CardKey);
                if (row is null) return;
                row.Progress = p.Fraction;
                row.Status = p.Fraction >= 1 ? L.T("StatusDone") : L.T("StatusRunning");
                Progress = picked.Average(t => t.Progress);
            }), CancellationToken.None);
            var now = clock.Now;
            foreach (var t in picked) { t.Model = t.Model with { LastRun = now }; t.Status = L.T("StatusDone"); t.IsSelected = false; }
            RestartNeeded = r.RestartNeeded;
            Message = UserMessages.Success(L.Plural("PerfRanTasks", r.Succeeded) + (r.RestartNeeded ? L.T("RestartToFinish") : ""));
            sound.Play(SoundEvent.Done);
        }
        catch (Exception e)
        {
            foreach (var t in picked) if (t.Status != L.T("StatusDone")) t.Status = null;
            Message = HelperNoticeViewModel.Fail(helper, e, ModuleId.Performance);
            sound.Play(SoundEvent.Error);
        }
        finally { IsRunning = false; }
    }
}

public sealed partial class PresetsViewModel(IPerformanceService service, ISoundService sound, HelperNoticeViewModel? helper = null) : ObservableObject
{
    public ObservableCollection<PerformancePreset> Presets { get; } = [];

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ApplyCommand))]
    public partial PerformancePreset? SelectedPreset { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ApplyCommand))]
    public partial bool IsApplying { get; set; }

    /// <summary>Apply pressed once: show the confirmation sheet listing what will change.</summary>
    [ObservableProperty] public partial bool IsConfirming { get; set; }
    [ObservableProperty] public partial double Progress { get; set; }
    [ObservableProperty] public partial string? Message { get; set; }
    [ObservableProperty] public partial bool RestartNeeded { get; set; }

    public async Task LoadAsync()
    {
        if (Presets.Count > 0) return;
        try
        {
            foreach (var p in await service.GetPresetsAsync(CancellationToken.None)) Presets.Add(p);
            SelectedPreset ??= Presets.FirstOrDefault();
        }
        catch (Exception e) { Message = UserMessages.Error(e); }
    }

    private bool CanApply() => SelectedPreset is not null && !IsApplying;

    [RelayCommand(CanExecute = nameof(CanApply))]
    private async Task ApplyAsync()
    {
        if (SelectedPreset is null) return;
        if (!IsConfirming) { IsConfirming = true; sound.Play(SoundEvent.Open); return; }
        IsConfirming = false;
        IsApplying = true;
        sound.Play(SoundEvent.Sweep);
        try
        {
            var r = await service.ApplyPresetAsync(SelectedPreset.Id, new UiProgress<double>(p => Progress = p), CancellationToken.None);
            RestartNeeded = r.RestartNeeded || SelectedPreset.RestartAfter;
            Message = UserMessages.Success(L.Plural("PerfPresetApplied", r.Succeeded, SelectedPreset.Name) + (RestartNeeded ? L.T("RestartToFinish") : ""));
            sound.Play(SoundEvent.Done);
        }
        catch (Exception e) { Message = HelperNoticeViewModel.Fail(helper, e, ModuleId.Performance); sound.Play(SoundEvent.Error); }
        finally { IsApplying = false; Progress = 0; }
    }

    [RelayCommand]
    private void CancelConfirm() { IsConfirming = false; sound.Play(SoundEvent.Close); }
}
