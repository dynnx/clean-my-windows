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

    /// <summary>The entry's detail; for an interrupted run, the note that it stopped part-way comes first.</summary>
    public string Detail => IsInterrupted
        ? (string.IsNullOrWhiteSpace(Model.Detail) ? UserMessages.InterruptedNote : $"{UserMessages.InterruptedNote} {Model.Detail}")
        : Model.Detail;

    /// <summary>The run never finished (the PC or Clean My Windows stopped while it ran); it can still be undone.</summary>
    public bool IsInterrupted => Model.Interrupted;

    /// <summary>The chip beside the title ("Interrupted"), or null for none.</summary>
    public string? ChipText => IsInterrupted ? UserMessages.InterruptedChip : null;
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
        shell.Preferences.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(PreferencesViewModel.StartsWithWindows)) OnPropertyChanged(nameof(StartWithWindows));
        };
        _history.Changed += (_, _) => _ = LoadAsync();
    }

    /// <summary>Bind the switches to Appearance.HolidayMode / SnowEnabled / SoundEnabled / ReduceMotion / ExpertMode.</summary>
    public ShellViewModel Appearance { get; }

    /// <summary>Settings › Scheduled care.</summary>
    public ScheduleSettingsViewModel Schedule { get; }

    /// <summary>Settings › About › Check for updates. Set by the app once it has an update service (null in tests and
    /// wherever there is none: the row is then hidden).</summary>
    public UpdateViewModel? Updates { get; set; }

    /// <summary>Settings › General: "Start Clean My Windows when I sign in (in the tray)".</summary>
    public bool StartWithWindows
    {
        get => Appearance.Preferences.StartsWithWindows;
        set => Appearance.Preferences.StartWithWindows = value;
    }

    public IReadOnlyList<HolidayMode> HolidayModes { get; } = [HolidayMode.Auto, HolidayMode.On, HolidayMode.Off];

    public static string HolidayModeLabel(HolidayMode m) => m switch
    {
        HolidayMode.Auto => L.T("HolidayModeAuto"),
        HolidayMode.On => L.T("HolidayModeOn"),
        _ => L.T("HolidayModeOff"),
    };

    /// <summary>Settings › General › Language: "" follows Windows; the others are the languages that have strings
    /// (Strings\&lt;lang&gt;\Strings.resw). The app applies the choice (PrimaryLanguageOverride) when it next starts.</summary>
    public IReadOnlyList<string> Languages { get; } = ["", "en-US"];

    public static string LanguageLabel(string code) => code switch
    {
        "" => L.T("LanguageSystemDefault"),
        "en-US" => L.T("LanguageEnglish"),
        _ => code,
    };

    /// <summary>The chosen language ("" = the Windows display language).</summary>
    public string Language
    {
        get => Appearance.Preferences.Language ?? "";
        set
        {
            if (value == Language) return;
            Appearance.Preferences.Language = value.Length == 0 ? null : value;
            OnPropertyChanged();
        }
    }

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
            Message = UserMessages.Success(L.T("SettingsUndone", entry.Title));
            _sound.Play(SoundEvent.Done);
        }
        catch (Exception e)
        {
            // Undoing a machine-wide change needs an administrator, like making it did: offer to restart as one.
            Message = HelperNoticeViewModel.Fail(Appearance.HelperNotice, e, Appearance.Current);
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
