using System.ComponentModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using Spruce.Presentation.Models;
using Spruce.Presentation.Services;

namespace Spruce.Presentation.ViewModels;

/// <summary>
/// Settings › Scheduled care (mockup extras.js "schedule"): Off / Weekly / Monthly, day, time, "only notify" (the
/// default) or "clean safe items on its own", and "also run on battery". Saved at once through
/// <see cref="PreferencesViewModel"/>, like every other preference.
///
/// There is no Windows scheduled task yet (a later item). Until there is, the app checks once at start-up
/// (<see cref="CheckDue"/>) whether a scheduled run was missed since it last looked, and the tray shows a
/// notification. That check never cleans anything, whatever <see cref="NotifyOnly"/> says.
/// </summary>
public sealed class ScheduleSettingsViewModel : ObservableObject
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    private readonly PreferencesViewModel _prefs;
    private readonly IClock _clock;

    public ScheduleSettingsViewModel(PreferencesViewModel prefs, IClock clock)
    {
        _prefs = prefs;
        _clock = clock;
        // The prototype's times; a stored hour that isn't one of them (an edited file) is kept and listed too.
        int[] hours = [8, 12, 17, 19, 21];
        Hours = hours.Contains(prefs.ScheduleHour) ? hours : [.. hours.Append(prefs.ScheduleHour).Order()];
        _prefs.PropertyChanged += OnPreferenceChanged;
    }

    public IReadOnlyList<ScheduleFrequency> Frequencies { get; } = [ScheduleFrequency.Off, ScheduleFrequency.Weekly, ScheduleFrequency.Monthly];

    /// <summary>Monday first, as in the prototype's menu.</summary>
    public IReadOnlyList<DayOfWeek> Days { get; } =
        [DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday, DayOfWeek.Friday, DayOfWeek.Saturday, DayOfWeek.Sunday];

    /// <summary>Hours of the day (0–23) offered in the time menu.</summary>
    public IReadOnlyList<int> Hours { get; }

    public static string FrequencyLabel(ScheduleFrequency f) => f switch
    {
        ScheduleFrequency.Weekly => "Weekly",
        ScheduleFrequency.Monthly => "Monthly",
        _ => "Off",
    };

    public static string DayLabel(DayOfWeek d) => Inv.DateTimeFormat.GetDayName(d);

    /// <summary>"7:00 PM".</summary>
    public static string HourLabel(int hour) => new TimeOnly(Math.Clamp(hour, 0, 23), 0).ToString("h:mm tt", Inv);

    /// <summary>Changing when it runs starts the count again from now, so a time that already passed today is not "missed".</summary>
    public ScheduleFrequency Frequency
    {
        get => _prefs.ScheduleFrequency;
        set { if (value != _prefs.ScheduleFrequency) { _prefs.ScheduleFrequency = value; Restart(); } }
    }

    public DayOfWeek Day
    {
        get => _prefs.ScheduleDay;
        set { if (value != _prefs.ScheduleDay) { _prefs.ScheduleDay = value; Restart(); } }
    }

    public int Hour
    {
        get => _prefs.ScheduleHour;
        set
        {
            value = Math.Clamp(value, 0, 23);
            if (value != _prefs.ScheduleHour) { _prefs.ScheduleHour = value; Restart(); }
        }
    }

    /// <summary>"Only notify, never clean on its own". On by default.</summary>
    public bool NotifyOnly { get => _prefs.ScheduleNotifyOnly; set => _prefs.ScheduleNotifyOnly = value; }

    public bool OnBattery { get => _prefs.ScheduleOnBattery; set => _prefs.ScheduleOnBattery = value; }

    public bool IsOn => Frequency != ScheduleFrequency.Off;

    /// <summary>The next scheduled time after now, or null when scheduled care is off.</summary>
    public DateTimeOffset? NextRun => NextAfter(Frequency, Day, Hour, _clock.Now);

    /// <summary>
    /// The note under the section. One sentence whatever <see cref="NotifyOnly"/> says: until the Windows scheduled
    /// task exists, Spruce only reminds (<see cref="CheckDue"/>) and never scans or cleans on its own, so promising
    /// "clean safe items on its own" would be false.
    /// </summary>
    public string NextRunText
    {
        get
        {
            if (NextRun is not { } next) return "Scheduled care is off.";
            return $"Next check: {next.ToString("dddd, MMMM d", Inv)} at {HourLabel(Hour)}. {ReminderSentence}";
        }
    }

    /// <summary>What a scheduled check does today (the start-up reminder only).</summary>
    public const string ReminderSentence = "Clean My Windows will tell you the check is due and wait; nothing is cleaned until you review it.";

    public string DueTitle => "Scheduled care";

    public string DueMessage => (Frequency == ScheduleFrequency.Monthly ? "Your monthly" : "Your weekly")
        + " Smart Care check is due. Open Clean My Windows to scan; nothing is cleaned until you review it.";

    /// <summary>
    /// Start-up check: true when a scheduled time passed since the last check (show <see cref="DueTitle"/> /
    /// <see cref="DueMessage"/>). Either way the check time moves to now, so each missed run is reported once.
    /// The first check after scheduled care is set up only starts the count.
    /// </summary>
    public bool CheckDue()
    {
        if (!IsOn) return false;
        var now = _clock.Now;
        var last = _prefs.ScheduleLastChecked;
        if (last is null || last.Value > now)
        {
            // First start, or the clock went back: count from now.
            _prefs.ScheduleLastChecked = now;
            return false;
        }
        var next = NextAfter(Frequency, Day, Hour, last.Value.ToOffset(now.Offset));
        if (next is null || next.Value > now) return false;
        _prefs.ScheduleLastChecked = now;
        return true;
    }

    /// <summary>Re-reads the note (the time moves on while Settings is closed).</summary>
    public void Refresh()
    {
        OnPropertyChanged(nameof(NextRun));
        OnPropertyChanged(nameof(NextRunText));
    }

    /// <summary>
    /// The first scheduled time strictly after <paramref name="after"/>, in <paramref name="after"/>'s offset.
    /// Weekly: every <paramref name="day"/>. Monthly: the first <paramref name="day"/> of each month.
    /// </summary>
    public static DateTimeOffset? NextAfter(ScheduleFrequency frequency, DayOfWeek day, int hour, DateTimeOffset after)
    {
        if (frequency == ScheduleFrequency.Off) return null;
        var time = new TimeOnly(Math.Clamp(hour, 0, 23), 0);
        var start = DateOnly.FromDateTime(after.DateTime);
        // A month holds at most 5 weeks, so the first weekday of next month is never more than ~70 days away.
        for (int i = 0; i < 80; i++)
        {
            var d = start.AddDays(i);
            if (d.DayOfWeek != day) continue;
            if (frequency == ScheduleFrequency.Monthly && d.Day > 7) continue;
            var slot = new DateTimeOffset(d.ToDateTime(time), after.Offset);
            if (slot > after) return slot;
        }
        return null;
    }

    private void Restart() => _prefs.ScheduleLastChecked = _clock.Now;

    private void OnPreferenceChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(PreferencesViewModel.ScheduleFrequency):
                OnPropertyChanged(nameof(Frequency));
                OnPropertyChanged(nameof(IsOn));
                Refresh();
                break;
            case nameof(PreferencesViewModel.ScheduleDay):
                OnPropertyChanged(nameof(Day));
                Refresh();
                break;
            case nameof(PreferencesViewModel.ScheduleHour):
                OnPropertyChanged(nameof(Hour));
                Refresh();
                break;
            case nameof(PreferencesViewModel.ScheduleNotifyOnly):
                OnPropertyChanged(nameof(NotifyOnly));
                break;
            case nameof(PreferencesViewModel.ScheduleOnBattery):
                OnPropertyChanged(nameof(OnBattery));
                break;
        }
    }
}
