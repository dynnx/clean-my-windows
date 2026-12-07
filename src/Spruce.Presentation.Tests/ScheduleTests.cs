using Spruce.Presentation.Infrastructure;
using Spruce.Presentation.Models;
using Spruce.Presentation.ViewModels;

namespace Spruce.Presentation.Tests;

public class ScheduleTests
{
    private static readonly TimeSpan Offset = TimeSpan.FromHours(-5);

    private static DateTimeOffset At(int y, int m, int d, int h = 10, int min = 0) => new(y, m, d, h, min, 0, Offset);

    private static (ScheduleSettingsViewModel Vm, InMemorySettingsStore Store, FakeClock Clock) Make(DateTimeOffset now, AppSettings? settings = null)
    {
        var store = new InMemorySettingsStore(settings ?? new AppSettings(OnboardingSeen: true));
        var clock = new FakeClock(now);
        return (new ScheduleSettingsViewModel(new PreferencesViewModel(store), clock), store, clock);
    }

    [Fact]
    public void Defaults_match_the_prototype_and_notify_only()
    {
        var s = new AppSettings();
        Assert.Equal(ScheduleFrequency.Weekly, s.ScheduleFrequency);
        Assert.Equal(DayOfWeek.Sunday, s.ScheduleDay);
        Assert.Equal(19, s.ScheduleHour);
        Assert.True(s.ScheduleNotifyOnly);
        Assert.False(s.ScheduleOnBattery);
        Assert.Null(s.ScheduleLastChecked);
    }

    [Fact]
    public void Weekly_next_run_is_the_next_chosen_day_at_the_hour()
    {
        // Monday 7 Dec 2026 10:00 → Sunday 13 Dec 19:00.
        Assert.Equal(At(2026, 12, 13, 19), ScheduleSettingsViewModel.NextAfter(ScheduleFrequency.Weekly, DayOfWeek.Sunday, 19, At(2026, 12, 7)));
        // Same day, before the hour → today; at or after the hour → a week later.
        Assert.Equal(At(2026, 12, 13, 19), ScheduleSettingsViewModel.NextAfter(ScheduleFrequency.Weekly, DayOfWeek.Sunday, 19, At(2026, 12, 13, 18, 59)));
        Assert.Equal(At(2026, 12, 20, 19), ScheduleSettingsViewModel.NextAfter(ScheduleFrequency.Weekly, DayOfWeek.Sunday, 19, At(2026, 12, 13, 19)));
    }

    [Fact]
    public void Monthly_next_run_is_the_first_chosen_day_of_the_month()
    {
        // After Sunday 6 Dec 2026 → first Sunday of January is the 3rd.
        Assert.Equal(At(2027, 1, 3, 8), ScheduleSettingsViewModel.NextAfter(ScheduleFrequency.Monthly, DayOfWeek.Sunday, 8, At(2026, 12, 6, 9)));
        // 1 Dec 2026 is a Tuesday: first Tuesday of December is that same day.
        Assert.Equal(At(2026, 12, 1, 12), ScheduleSettingsViewModel.NextAfter(ScheduleFrequency.Monthly, DayOfWeek.Tuesday, 12, At(2026, 11, 30)));
        Assert.Null(ScheduleSettingsViewModel.NextAfter(ScheduleFrequency.Off, DayOfWeek.Sunday, 8, At(2026, 12, 6)));
    }

    [Fact]
    public void Changes_are_saved_at_once_and_keep_other_preferences()
    {
        var (vm, store, _) = Make(At(2026, 12, 7), new AppSettings(OnboardingSeen: true, ExpertMode: true));
        vm.Frequency = ScheduleFrequency.Monthly;
        vm.Day = DayOfWeek.Friday;
        vm.Hour = 8;
        vm.NotifyOnly = false;
        vm.OnBattery = true;
        var saved = store.Current;
        Assert.Equal(ScheduleFrequency.Monthly, saved.ScheduleFrequency);
        Assert.Equal(DayOfWeek.Friday, saved.ScheduleDay);
        Assert.Equal(8, saved.ScheduleHour);
        Assert.False(saved.ScheduleNotifyOnly);
        Assert.True(saved.ScheduleOnBattery);
        Assert.True(saved.ExpertMode);
        Assert.True(saved.OnboardingSeen);
    }

    [Fact]
    public void Settings_view_model_shares_the_shell_preferences()
    {
        var (shell, _, store, _) = TestEnv.Shell(FakeClock.On(2026, 12, 7), new AppSettings(OnboardingSeen: true));
        shell.Settings.Schedule.Frequency = ScheduleFrequency.Off;
        shell.ExpertMode = true;
        Assert.Equal(ScheduleFrequency.Off, store.Current.ScheduleFrequency);
        Assert.True(store.Current.ExpertMode);
        Assert.False(shell.Settings.Schedule.IsOn);
    }

    [Fact]
    public void Next_run_text_never_promises_cleaning_on_its_own()
    {
        var (vm, _, _) = Make(At(2026, 12, 7));
        const string expected = "Next check: Sunday, December 13 at 7:00 PM. Clean My Windows will tell you the check is due and wait; nothing is cleaned until you review it.";
        Assert.Equal(expected, vm.NextRunText);
        var changed = new List<string?>();
        vm.PropertyChanged += (_, e) => changed.Add(e.PropertyName);
        // No scheduled task exists yet, so "Only notify" off changes nothing today and the note must not say otherwise.
        vm.NotifyOnly = false;
        Assert.Contains(nameof(ScheduleSettingsViewModel.NotifyOnly), changed);
        Assert.Equal(expected, vm.NextRunText);
        Assert.DoesNotContain("on its own", vm.NextRunText);
        Assert.Contains("nothing is cleaned", vm.DueMessage);
        vm.Frequency = ScheduleFrequency.Off;
        Assert.Equal("Scheduled care is off.", vm.NextRunText);
        Assert.Null(vm.NextRun);
    }

    [Fact]
    public void Labels()
    {
        Assert.Equal("7:00 PM", ScheduleSettingsViewModel.HourLabel(19));
        Assert.Equal("8:00 AM", ScheduleSettingsViewModel.HourLabel(8));
        Assert.Equal("12:00 PM", ScheduleSettingsViewModel.HourLabel(12));
        Assert.Equal("Sunday", ScheduleSettingsViewModel.DayLabel(DayOfWeek.Sunday));
        Assert.Equal("Monthly", ScheduleSettingsViewModel.FrequencyLabel(ScheduleFrequency.Monthly));
        var (vm, _, _) = Make(At(2026, 12, 7));
        Assert.Equal(DayOfWeek.Monday, vm.Days[0]);
        Assert.Equal([8, 12, 17, 19, 21], vm.Hours);
        var (odd, _, _) = Make(At(2026, 12, 7), new AppSettings(ScheduleHour: 6));
        Assert.Equal([6, 8, 12, 17, 19, 21], odd.Hours);
    }

    [Fact]
    public void First_check_only_starts_the_count()
    {
        var (vm, store, _) = Make(At(2026, 12, 7));
        Assert.False(vm.CheckDue());
        Assert.Equal(At(2026, 12, 7), store.Current.ScheduleLastChecked);
    }

    [Fact]
    public void Missed_run_is_reported_once()
    {
        // Last looked on Monday 7 Dec; Sunday 13 Dec 19:00 passed; app starts on Tuesday 15 Dec.
        var (vm, store, clock) = Make(At(2026, 12, 15), new AppSettings(ScheduleLastChecked: At(2026, 12, 7)));
        Assert.True(vm.CheckDue());
        Assert.Equal(At(2026, 12, 15), store.Current.ScheduleLastChecked);
        Assert.Equal("Scheduled care", vm.DueTitle);
        Assert.StartsWith("Your weekly Smart Care check is due.", vm.DueMessage);
        Assert.False(vm.CheckDue());
        clock.Now = At(2026, 12, 20, 18);
        Assert.False(vm.CheckDue());
        clock.Now = At(2026, 12, 20, 19, 30);
        Assert.True(vm.CheckDue());
    }

    [Fact]
    public void Not_due_before_the_time_or_when_off()
    {
        var (vm, store, _) = Make(At(2026, 12, 13, 18), new AppSettings(ScheduleLastChecked: At(2026, 12, 7)));
        Assert.False(vm.CheckDue());
        Assert.Equal(At(2026, 12, 7), store.Current.ScheduleLastChecked);

        var (off, offStore, _) = Make(At(2027, 2, 1), new AppSettings(ScheduleFrequency: ScheduleFrequency.Off, ScheduleLastChecked: At(2026, 12, 7)));
        Assert.False(off.CheckDue());
        Assert.Equal(At(2026, 12, 7), offStore.Current.ScheduleLastChecked);
    }

    [Fact]
    public void Changing_the_time_restarts_the_count()
    {
        // A run was missed, but the user picks a new time first: nothing is reported for the old schedule.
        var (vm, store, _) = Make(At(2026, 12, 15), new AppSettings(ScheduleLastChecked: At(2026, 12, 7)));
        vm.Hour = 21;
        Assert.Equal(At(2026, 12, 15), store.Current.ScheduleLastChecked);
        Assert.False(vm.CheckDue());
    }

    [Fact]
    public void Clock_going_back_restarts_the_count()
    {
        var (vm, store, _) = Make(At(2026, 12, 7), new AppSettings(ScheduleLastChecked: At(2027, 6, 1)));
        Assert.False(vm.CheckDue());
        Assert.Equal(At(2026, 12, 7), store.Current.ScheduleLastChecked);
    }

    [Fact]
    public void Schedule_survives_the_json_store_and_old_files_get_defaults()
    {
        var dir = Path.Combine(Path.GetTempPath(), "spruce-tests-" + Guid.NewGuid().ToString("N"));
        var path = Path.Combine(dir, "settings.json");
        try
        {
            var store = new JsonFileSettingsStore(path);
            var s = new AppSettings(ScheduleFrequency: ScheduleFrequency.Monthly, ScheduleDay: DayOfWeek.Wednesday, ScheduleHour: 8,
                ScheduleNotifyOnly: false, ScheduleOnBattery: true, ScheduleLastChecked: At(2026, 12, 7));
            store.Save(s);
            Assert.Equal(s, store.Load());

            // A settings file from before scheduled care existed.
            File.WriteAllText(path, """{ "HolidayMode": "Off", "ExpertMode": true }""");
            var old = store.Load();
            Assert.Equal(HolidayMode.Off, old.HolidayMode);
            Assert.True(old.ExpertMode);
            Assert.Equal(ScheduleFrequency.Weekly, old.ScheduleFrequency);
            Assert.True(old.ScheduleNotifyOnly);
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
    }
}
