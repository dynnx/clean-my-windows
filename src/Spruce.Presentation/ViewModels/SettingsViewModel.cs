using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Spruce.Presentation.Infrastructure;
using Spruce.Presentation.Models;
using Spruce.Presentation.Services;

namespace Spruce.Presentation.ViewModels;

public sealed partial class HistoryEntryViewModel : ObservableObject
{
    private readonly SettingsViewModel _owner;

    internal HistoryEntryViewModel(HistoryEntry model, SettingsViewModel owner, DateTimeOffset now)
    {
        Model = model;
        _owner = owner;
        WhenText = Format.Ago(model.Timestamp, now);
        IsUndone = model.Undone;
    }

    public HistoryEntry Model { get; }
    public string Title => Model.Title;
    public string Detail => Model.Detail;
    public string ModuleName => ModuleCatalog.Get(Model.Module).Name;
    public string WhenText { get; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(UndoCommand))]
    [NotifyPropertyChangedFor(nameof(CanUndo))]
    public partial bool IsUndone { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(UndoCommand))]
    public partial bool IsBusy { get; set; }

    public bool CanUndo => Model.CanUndo && !IsUndone;

    private bool CanUndoNow() => CanUndo && !IsBusy;

    [RelayCommand(CanExecute = nameof(CanUndoNow))]
    private Task UndoAsync() => _owner.UndoAsync(this);
}

/// <summary>Settings sheet: appearance (bound to the shell), expert mode, scheduled care, undo history, onboarding.</summary>
public sealed partial class SettingsViewModel : ObservableObject
{
    private readonly IHistoryService _history;
    private readonly IClock _clock;
    private readonly ISoundService _sound;

    public SettingsViewModel(ShellViewModel shell, IHistoryService history, IClock clock, ISoundService sound)
    {
        Appearance = shell;
        _history = history;
        _clock = clock;
        _sound = sound;
        Schedule = new ScheduleSettingsViewModel(shell.Preferences, clock);
        _history.Changed += (_, _) => _ = LoadAsync();
    }

    /// <summary>Bind the switches to Appearance.HolidayMode / SnowEnabled / SoundEnabled / ReduceMotion / ExpertMode.</summary>
    public ShellViewModel Appearance { get; }

    /// <summary>Settings › Scheduled care.</summary>
    public ScheduleSettingsViewModel Schedule { get; }

    public IReadOnlyList<HolidayMode> HolidayModes { get; } = [HolidayMode.Auto, HolidayMode.On, HolidayMode.Off];

    public static string HolidayModeLabel(HolidayMode m) => m switch
    {
        HolidayMode.Auto => "Automatic",
        HolidayMode.On => "Always",
        _ => "Off",
    };

    public ObservableCollection<HistoryEntryViewModel> History { get; } = [];

    [ObservableProperty] public partial bool IsLoading { get; set; }
    [ObservableProperty] public partial string? Message { get; set; }

    public bool HasHistory => History.Count > 0;

    public bool OnboardingSeen => Appearance.Preferences.OnboardingSeen;

    public async Task LoadAsync()
    {
        IsLoading = true;
        try
        {
            var entries = await _history.GetEntriesAsync(CancellationToken.None);
            var now = _clock.Now;
            History.Clear();
            foreach (var e in entries.OrderByDescending(e => e.Timestamp)) History.Add(new HistoryEntryViewModel(e, this, now));
        }
        finally
        {
            IsLoading = false;
            OnPropertyChanged(nameof(HasHistory));
        }
    }

    internal async Task UndoAsync(HistoryEntryViewModel entry)
    {
        entry.IsBusy = true;
        try
        {
            await _history.UndoAsync(entry.Model.Id, CancellationToken.None);
            entry.IsUndone = true;
            Message = UserMessages.Success($"Undone: {entry.Title}");
            _sound.Play(SoundEvent.Done);
        }
        catch (Exception e)
        {
            Message = UserMessages.Error(e);
            _sound.Play(SoundEvent.Error);
        }
        finally
        {
            entry.IsBusy = false;
        }
    }

    /// <summary>"Show the welcome again".</summary>
    [RelayCommand]
    private void ShowOnboardingAgain()
    {
        Appearance.Preferences.OnboardingSeen = false;
        Appearance.Onboarding.Restart();
        OnPropertyChanged(nameof(OnboardingSeen));
    }

    [RelayCommand]
    private void SetHolidayMode(HolidayMode mode) => Appearance.HolidayMode = mode;
}
