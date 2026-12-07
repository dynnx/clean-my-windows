using Binder = Spruce.App.Infrastructure.Binder;
using System.Reflection;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Spruce.App.Controls;
using Spruce.App.Infrastructure;
using Spruce.Presentation.Models;
using Spruce.Presentation.ViewModels;

namespace Spruce.App.Shell;

/// <summary>
/// Settings (DESIGN.md §2.7, mockup 44–47): a sheet with a short section list on the left — General, Appearance,
/// Scheduled care, Undo history, About — and the section on the right. Everything writes straight to the view-models (saved at once).
/// </summary>
public sealed partial class SettingsSheet : UserControl
{
    private readonly ShellViewModel _shell;
    private readonly SettingsViewModel _vm;
    private readonly Binder _binder = new();
    private readonly Grid _content = new();
    private readonly Dictionary<string, (Button Nav, FrameworkElement Page)> _sections = [];
    private string _selected = "";

    public SettingsSheet(ShellViewModel shell, MainWindow window)
    {
        _shell = shell;
        _vm = shell.Settings;
        _ = window;

        var nav = new StackPanel { Spacing = 2, Width = 176 };
        nav.Children.Add(new TextBlock { Text = Loc.T("Settings"), FontSize = 20, FontWeight = FontWeights.SemiBold, Foreground = Ui.White(1), Margin = new Thickness(10, 0, 0, 14) });
        Add(nav, "general", Loc.T("SettingsGeneral"), "gear", General());
        Add(nav, "appearance", Loc.T("SettingsAppearance"), "snow", Appearance());
        Add(nav, "schedule", Loc.T("ScheduledCare"), "calendar", Schedule());
        Add(nav, "undo", Loc.T("UndoHistory"), "undo", Undo());
        Add(nav, "about", Loc.T("SettingsAbout"), "info", About());

        var close = Ui.IconButton("x", Loc.T("Close"), shell.CloseSettingsCommand);
        close.HorizontalAlignment = HorizontalAlignment.Right;
        close.VerticalAlignment = VerticalAlignment.Top;

        var g = Ui.Columns(Ui.Auto, Ui.Star());
        g.ColumnSpacing = 22;
        g.Width = 760;
        g.Height = 520;
        g.Children.Add(nav.At(0, 0));
        g.Children.Add(new Border { Width = 1, Background = Ui.White(0.08), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(-12, 0, 0, 0) }.At(0, 1));
        g.Children.Add(_content.At(0, 1));
        g.Children.Add(close.At(0, 1));
        Content = SheetHost.Panel(g, 22);
        ShowSection("general");
    }

    private void Add(StackPanel nav, string key, string label, string icon, FrameworkElement page)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, Padding = new Thickness(10, 7, 10, 7) };
        row.Children.Add(Icons.Create(icon, 16, Ui.White(0.9)));
        row.Children.Add(Ui.Text(label, 14, 0.95));
        var b = Ui.Plain(row, radius: 9);
        b.HorizontalAlignment = HorizontalAlignment.Stretch;
        b.HorizontalContentAlignment = HorizontalAlignment.Left;
        AutomationProperties.SetName(b, label);
        b.Click += (_, _) => ShowSection(key);
        nav.Children.Add(b);
        page.Visibility = Visibility.Collapsed;
        _content.Children.Add(page);
        _sections[key] = (b, page);
    }

    /// <summary>Shows one section ("general", "appearance", "schedule", "undo", "about").</summary>
    public void ShowSection(string key)
    {
        if (!_sections.ContainsKey(key)) key = "general";
        if (_selected == key) return;
        _selected = key;
        foreach (var (k, (nav, page)) in _sections)
        {
            bool on = k == key;
            page.Visibility = Ui.Show(on);
            Ui.Style(nav, on ? Ui.White(0.14) : Ui.Transparent, on ? Ui.White(0.18) : Ui.White(0.07), Ui.White(0.1), Ui.White(1), Ui.Transparent);
        }
        if (key == "undo") _ = _vm.LoadAsync();
        if (key == "schedule") _vm.Schedule.Refresh();
    }

    // ---------------- sections ----------------

    private static StackPanel Section(string title)
    {
        var s = new StackPanel { Spacing = 14, Margin = new Thickness(0, 4, 40, 0) };
        s.Children.Add(new TextBlock { Text = title, FontSize = 17, FontWeight = FontWeights.SemiBold, Foreground = Ui.White(1) });
        return s;
    }

    /// <summary>A setting row: title, one-line explanation (optional), control on the right.</summary>
    private static Grid SettingRow(string title, string? detail, FrameworkElement control)
    {
        var texts = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
        texts.Children.Add(Ui.Text(title, 14, 1, semibold: true));
        if (!string.IsNullOrEmpty(detail))
        {
            var d = Ui.Text(detail, 12.5, 0.7);
            d.TextWrapping = TextWrapping.WrapWholeWords;
            d.TextTrimming = TextTrimming.None;
            texts.Children.Add(d);
        }
        var g = Ui.Columns(Ui.Star(), Ui.Auto);
        g.ColumnSpacing = 16;
        g.Children.Add(texts.At(0, 0));
        control.VerticalAlignment = VerticalAlignment.Center;
        g.Children.Add(control.At(0, 1));
        return g;
    }

    private ScrollViewer General()
    {
        var s = Section(Loc.T("SettingsGeneral"));
        var expert = Ui.Switch(Loc.T("ExpertMode"));
        var setExpert = Ui.TwoWay(expert, v => _shell.ExpertMode = v);
        _binder.On(_shell, nameof(ShellViewModel.ExpertMode), () => setExpert(_shell.ExpertMode));
        s.Children.Add(SettingRow(Loc.T("ExpertMode"), Loc.T("ExpertModeDetail"), expert));

        var welcome = Ui.Pill(Loc.T("ShowWelcome"), PillKind.Secondary);
        welcome.Click += (_, _) =>
        {
            _shell.CloseSettingsCommand.Execute(null);
            _vm.ShowOnboardingAgainCommand.Execute(null);
        };
        s.Children.Add(SettingRow(Loc.T("WelcomeTitle"), Loc.T("WelcomeDetail"), welcome));

        if (_shell.IsDemo)
        {
            var demo = Ui.Text(Loc.T("DemoModeNote"), 12.5, 0.75);
            demo.TextWrapping = TextWrapping.WrapWholeWords;
            s.Children.Add(Ui.Card(demo, 12, 0.08, new Thickness(14, 10, 14, 10)));
        }
        return Ui.Scroll(s);
    }

    private ScrollViewer Appearance()
    {
        var s = Section(Loc.T("SettingsAppearance"));

        var holiday = new Segmented();
        holiday.SetItems(_vm.HolidayModes.Select(m => (m.ToString(), SettingsViewModel.HolidayModeLabel(m))));
        holiday.SelectionChanged += (_, key) =>
        {
            if (Enum.TryParse<HolidayMode>(key, out var mode) && mode != _shell.HolidayMode)
                _vm.SetHolidayModeCommand.Execute(mode);
        };
        _binder.On(_shell, nameof(ShellViewModel.HolidayMode), () => holiday.Select(_shell.HolidayMode.ToString()));
        s.Children.Add(SettingRow(Loc.T("HolidayLook"), Loc.T("HolidayLookDetail"), holiday));

        var snow = Ui.Switch(Loc.T("FallingSnow"));
        var setSnow = Ui.TwoWay(snow, v => _shell.SnowEnabled = v);
        _binder.On(_shell, [nameof(ShellViewModel.SnowEnabled), nameof(ShellViewModel.IsHoliday)], () =>
        {
            setSnow(_shell.SnowEnabled);
            snow.IsEnabled = _shell.IsHoliday;
        });
        s.Children.Add(SettingRow(Loc.T("FallingSnow"), Loc.T("FallingSnowDetail"), snow));

        var sound = Ui.Switch(Loc.T("Sound"));
        var setSound = Ui.TwoWay(sound, v => _shell.SoundEnabled = v);
        _binder.On(_shell, nameof(ShellViewModel.SoundEnabled), () => setSound(_shell.SoundEnabled));
        s.Children.Add(SettingRow(Loc.T("Sound"), Loc.T("SoundDetail"), sound));

        var motion = Ui.Switch(Loc.T("ReduceMotion"));
        var setMotion = Ui.TwoWay(motion, v => _shell.ReduceMotion = v);
        var motionRow = SettingRow(Loc.T("ReduceMotion"), Loc.T("ReduceMotionDetail"), motion);
        var systemNote = Ui.Text(Loc.T("SystemReduceMotion"), 12.5, 0.7);
        systemNote.TextWrapping = TextWrapping.WrapWholeWords;
        _binder.On(_shell, [nameof(ShellViewModel.ReduceMotion), nameof(ShellViewModel.SystemReduceMotion)], () =>
        {
            setMotion(_shell.ReduceMotion);
            systemNote.Visibility = Ui.Show(_shell.SystemReduceMotion);
        });
        s.Children.Add(motionRow);
        s.Children.Add(systemNote);
        return Ui.Scroll(s);
    }

    /// <summary>
    /// Scheduled care (mockup extras.js "schedule"): how often, day and time, notify-only (the default), on battery,
    /// and the next-check note. There is no Windows scheduled task yet: the tray checks at start-up (TrayHost).
    /// </summary>
    private ScrollViewer Schedule()
    {
        var vm = _vm.Schedule;
        var s = Section(Loc.T("ScheduledCare"));

        var frequency = new Segmented();
        frequency.SetItems(vm.Frequencies.Select(f => (f.ToString(), ScheduleSettingsViewModel.FrequencyLabel(f))));
        frequency.SelectionChanged += (_, key) =>
        {
            if (Enum.TryParse<ScheduleFrequency>(key, out var f)) vm.Frequency = f;
        };
        s.Children.Add(SettingRow(Loc.T("ScheduleRun"), Loc.T("ScheduleRunDetail"), frequency));

        var day = Combo(Loc.T("ScheduleDay"), vm.Days.Select(ScheduleSettingsViewModel.DayLabel), 130);
        day.SelectionChanged += (_, _) => { if (day.SelectedIndex >= 0) vm.Day = vm.Days[day.SelectedIndex]; };
        var time = Combo(Loc.T("ScheduleTime"), vm.Hours.Select(ScheduleSettingsViewModel.HourLabel), 116);
        time.SelectionChanged += (_, _) => { if (time.SelectedIndex >= 0) vm.Hour = vm.Hours[time.SelectedIndex]; };
        var when = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        when.Children.Add(day);
        when.Children.Add(time);
        s.Children.Add(SettingRow(Loc.T("ScheduleDayAndTime"), null, when));

        var notify = Ui.Switch(Loc.T("ScheduleNotifyOnly"));
        var setNotify = Ui.TwoWay(notify, v => vm.NotifyOnly = v);
        s.Children.Add(SettingRow(Loc.T("ScheduleNotifyOnly"), Loc.T("ScheduleNotifyOnlyDetail"), notify));

        var battery = Ui.Switch(Loc.T("ScheduleOnBattery"));
        var setBattery = Ui.TwoWay(battery, v => vm.OnBattery = v);
        s.Children.Add(SettingRow(Loc.T("ScheduleOnBattery"), Loc.T("ScheduleOnBatteryDetail"), battery));

        var next = Ui.Text("", 12.5, 0.75);
        next.TextWrapping = TextWrapping.WrapWholeWords;
        next.TextTrimming = TextTrimming.None;
        s.Children.Add(next);
        var startup = Ui.Text(Loc.T("ScheduleStartupNote"), 12.5, 0.75);
        startup.TextWrapping = TextWrapping.WrapWholeWords;
        startup.TextTrimming = TextTrimming.None;
        s.Children.Add(Ui.Card(startup, 12, 0.08, new Thickness(14, 10, 14, 10)));

        _binder.On(vm, [nameof(ScheduleSettingsViewModel.Frequency), nameof(ScheduleSettingsViewModel.Day), nameof(ScheduleSettingsViewModel.Hour),
            nameof(ScheduleSettingsViewModel.NotifyOnly), nameof(ScheduleSettingsViewModel.OnBattery), nameof(ScheduleSettingsViewModel.NextRunText)], () =>
        {
            frequency.Select(vm.Frequency.ToString());
            Pick(day, IndexOf(vm.Days, vm.Day));
            Pick(time, IndexOf(vm.Hours, vm.Hour));
            day.IsEnabled = time.IsEnabled = notify.IsEnabled = battery.IsEnabled = vm.IsOn;
            setNotify(vm.NotifyOnly);
            setBattery(vm.OnBattery);
            next.Text = vm.NextRunText;
        });
        return Ui.Scroll(s);
    }

    private static ComboBox Combo(string name, IEnumerable<string> items, double minWidth)
    {
        var c = new ComboBox { MinWidth = minWidth, CornerRadius = new CornerRadius(10), VerticalAlignment = VerticalAlignment.Center };
        foreach (var item in items) c.Items.Add(item);
        AutomationProperties.SetName(c, name);
        return c;
    }

    private static void Pick(ComboBox box, int index)
    {
        if (box.SelectedIndex != index) box.SelectedIndex = index;
    }

    private static int IndexOf<T>(IReadOnlyList<T> list, T value)
    {
        for (int i = 0; i < list.Count; i++)
            if (EqualityComparer<T>.Default.Equals(list[i], value)) return i;
        return -1;
    }

    private Grid Undo()
    {
        var g = Ui.Rows(Ui.Auto, Ui.Star(), Ui.Auto);
        var head = Section(Loc.T("UndoHistory"));
        var intro = Ui.Text(Loc.T("UndoIntro"), 13, 0.75);
        intro.TextWrapping = TextWrapping.WrapWholeWords;
        head.Children.Add(intro);
        head.Margin = new Thickness(0, 4, 40, 12);
        g.Children.Add(head.At(0));

        var factory = RowFactory.For<Grid, HistoryEntryViewModel>(HistoryRow, BindHistoryRow);
        var (scroller, _) = RowFactory.List(factory, _vm.History, 6, new Thickness(0, 0, 8, 0));
        var empty = Ui.Text(Loc.T("NoHistory"), 13.5, 0.7);
        empty.HorizontalAlignment = HorizontalAlignment.Center;
        empty.VerticalAlignment = VerticalAlignment.Center;
        var loading = new ProgressRing { IsActive = false, Width = 28, Height = 28 };
        g.Children.Add(scroller.At(1));
        g.Children.Add(empty.At(1));
        g.Children.Add(loading.At(1));

        var message = Ui.Text("", 12.5, 0.85);
        message.Margin = new Thickness(0, 10, 0, 0);
        g.Children.Add(message.At(2));

        _binder.On(_vm, [nameof(SettingsViewModel.IsLoading), nameof(SettingsViewModel.HasHistory)], () =>
        {
            loading.IsActive = _vm.IsLoading;
            loading.Visibility = Ui.Show(_vm.IsLoading);
            empty.Visibility = Ui.Show(!_vm.IsLoading && !_vm.HasHistory);
        });
        _binder.OnCollection(_vm.History, () => empty.Visibility = Ui.Show(!_vm.IsLoading && _vm.History.Count == 0));
        _binder.On(_vm, nameof(SettingsViewModel.Message), () => message.Text = _vm.Message ?? "");
        return g;
    }

    private static Grid HistoryRow()
    {
        var g = Ui.Columns(Ui.Star(), Ui.Auto);
        g.ColumnSpacing = 12;
        g.Padding = new Thickness(14, 10, 10, 10);
        g.CornerRadius = new CornerRadius(12);
        g.Background = Ui.White(0.07);
        var texts = new StackPanel { Spacing = 2 };
        texts.Children.Add(Ui.Text("", 14, 1, semibold: true));
        texts.Children.Add(Ui.Text("", 12.5, 0.72));
        texts.Children.Add(Ui.Text("", 12, 0.55));
        g.Children.Add(texts.At(0, 0));
        var undo = Ui.Pill(Loc.T("Undo"), PillKind.Secondary, height: 30);
        undo.VerticalAlignment = VerticalAlignment.Center;
        g.Children.Add(undo.At(0, 1));
        return g;
    }

    private static void BindHistoryRow(Grid row, HistoryEntryViewModel e, Binder b)
    {
        var texts = (StackPanel)row.Children[0];
        ((TextBlock)texts.Children[0]).Text = e.Title;
        ((TextBlock)texts.Children[1]).Text = e.Detail;
        ((TextBlock)texts.Children[2]).Text = $"{e.ModuleName} · {e.WhenText}";
        var undo = (Button)row.Children[1];
        undo.Command = e.UndoCommand;
        AutomationProperties.SetName(undo, Loc.F("UndoThis", e.Title));
        b.On(e, [nameof(HistoryEntryViewModel.IsUndone), nameof(HistoryEntryViewModel.IsBusy)], () =>
        {
            Ui.SetPillLabel(undo, e.IsUndone ? Loc.T("Undone") : e.IsBusy ? Loc.T("Undoing") : Loc.T("Undo"));
            undo.Visibility = Ui.Show(e.Model.CanUndo);
        });
    }

    private static ScrollViewer About()
    {
        var s = Section(Loc.T("SettingsAbout"));
        var head = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 14 };
        head.Children.Add(new MarkView(48));
        var name = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Spacing = 2 };
        name.Children.Add(Ui.Text(Loc.T("AppName"), 18, 1, semibold: true));
        var version = Assembly.GetExecutingAssembly().GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "0.1.0";
        var plus = version.IndexOf('+', StringComparison.Ordinal);
        if (plus > 0) version = version[..plus];
        name.Children.Add(Ui.Text(Loc.F("VersionText", version), 13, 0.7));
        head.Children.Add(name);
        s.Children.Add(head);
        foreach (var text in new[] { Loc.T("AboutBody"), Loc.T("AboutCredits"), Loc.T("AboutPrivacy") })
        {
            var t = Ui.Text(text, 13, 0.8);
            t.TextWrapping = TextWrapping.WrapWholeWords;
            t.TextTrimming = TextTrimming.None;
            s.Children.Add(t);
        }
        return Ui.Scroll(s);
    }
}
