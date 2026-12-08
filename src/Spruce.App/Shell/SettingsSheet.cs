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
/// Scheduled care, Undo history, About, Licences — and the section on the right. Everything writes straight to the
/// view-models (saved at once). The sheet is the app's glass over the current module's colours, its rows sit in glass
/// groups, and it sizes itself to the window so it fits 1366 × 768 at 125 % (POLISH_PLAN 1.8).
/// </summary>
public sealed partial class SettingsSheet : UserControl
{
    private readonly ShellViewModel _shell;
    private readonly IShellUi _ui;
    private readonly SettingsViewModel _vm;
    private readonly Binder _binder = new();
    private readonly Grid _content = new();
    private readonly Dictionary<string, (Button Nav, FrameworkElement Page)> _sections = [];
    private string _selected = "";

    private const double MaxSheetWidth = 760, MaxSheetHeight = 520, MinSheetWidth = 560, MinSheetHeight = 300;
    private readonly Grid _layout;

    public SettingsSheet(ShellViewModel shell, IShellUi ui)
    {
        _shell = shell;
        _ui = ui;
        _vm = shell.Settings;

        var nav = new StackPanel { Spacing = 4, Width = 176 };
        nav.Children.Add(new TextBlock { Text = Loc.T("Settings"), FontSize = 20, FontWeight = FontWeights.SemiBold, Foreground = Ui.White(1), Margin = new Thickness(10, 0, 0, 14) });
        Add(nav, "general", Loc.T("SettingsGeneral"), "gear", General());
        Add(nav, "appearance", Loc.T("SettingsAppearance"), "snow", Appearance());
        Add(nav, "schedule", Loc.T("ScheduledCare"), "calendar", Schedule());
        Add(nav, "undo", Loc.T("UndoHistory"), "undo", Undo());
        Add(nav, "about", Loc.T("SettingsAbout"), "info", About());
        Add(nav, "licences", Loc.T("SettingsLicences"), "file", Licences());

        var close = Ui.IconButton("x", Loc.T("Close"), shell.CloseSettingsCommand);
        close.HorizontalAlignment = HorizontalAlignment.Right;
        close.VerticalAlignment = VerticalAlignment.Top;

        var g = Ui.Columns(Ui.Auto, Ui.Star());
        g.ColumnSpacing = 22;
        g.Width = MaxSheetWidth;
        g.Height = MaxSheetHeight;
        g.Children.Add(Ui.Scroll(nav).At(0, 0));
        g.Children.Add(new Border { Width = 1, Background = Ui.White(0.10), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(-12, 0, 0, 0) }.At(0, 1));
        g.Children.Add(_content.At(0, 1));
        g.Children.Add(close.At(0, 1));
        _layout = g;
        var panel = ui.Sheets.Panel(g, 22);
        Content = panel;
        // The glass follows the module colours (and the holiday palettes) while the sheet is open.
        _binder.On(shell, nameof(ShellViewModel.CurrentPalette), () => SheetHost.Tint(panel, shell.CurrentPalette));
        // Never taller or wider than the window: 1366 × 768 at 125 % leaves about 1090 × 570 DIPs.
        var host = ui.Sheets;
        host.SizeChanged += (_, e) => Fit(e.NewSize.Width, e.NewSize.Height);
        Loaded += (_, _) => Fit(host.ActualWidth, host.ActualHeight);
        ShowSection("general");
    }

    /// <summary>Sizes the sheet to the window: up to 760 × 520, at least 560 × 300, 16 px clear of each edge.</summary>
    private void Fit(double width, double height)
    {
        if (width <= 0 || height <= 0) return;
        const double chrome = 2 * 16 + 2 * 22 + 2; // window margin, panel padding, rim
        _layout.Width = Math.Clamp(width - chrome, MinSheetWidth, MaxSheetWidth);
        _layout.Height = Math.Clamp(height - chrome, MinSheetHeight, MaxSheetHeight);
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
            // The sidebar's selected pill: white 11% → 7.5% left to right with a white 15% rim (DESIGN.md §2).
            if (on) Ui.Style(nav, NavPill(), NavPill(), NavPill(), Ui.White(1), Ui.White(0.15));
            else Ui.Style(nav, Ui.Transparent, Ui.White(0.06), Ui.White(0.04), Ui.White(1), Ui.Transparent);
            nav.BorderThickness = new Thickness(on ? 1 : 0);
            AutomationProperties.SetItemStatus(nav, on ? "Selected" : "");
        }
        if (key == "undo") _ = _vm.LoadAsync();
        if (key == "schedule") _vm.Schedule.Refresh();
    }

    private static Microsoft.UI.Xaml.Media.LinearGradientBrush NavPill() => new()
    {
        StartPoint = new global::Windows.Foundation.Point(0, 0.5),
        EndPoint = new global::Windows.Foundation.Point(1, 0.5),
        GradientStops =
        {
            new Microsoft.UI.Xaml.Media.GradientStop { Color = Ui.WithAlpha(Microsoft.UI.Colors.White, 0.11), Offset = 0 },
            new Microsoft.UI.Xaml.Media.GradientStop { Color = Ui.WithAlpha(Microsoft.UI.Colors.White, 0.075), Offset = 1 },
        },
    };

    // ---------------- sections ----------------

    private static StackPanel Section(string title)
    {
        var s = new StackPanel { Spacing = 14, Margin = new Thickness(0, 4, 40, 8) };
        s.Children.Add(new TextBlock { Text = title, FontSize = 20, FontFamily = Ui.Display, FontWeight = FontWeights.SemiBold, Foreground = Ui.White(1) });
        return s;
    }

    /// <summary>Rows in one glass group (white 7% fill, 1 px white 10% rim, radius 14), a hairline between rows.</summary>
    private static Border Group(params FrameworkElement[] rows)
    {
        var stack = new StackPanel();
        for (int i = 0; i < rows.Length; i++)
        {
            if (i > 0) stack.Children.Add(new Border { Height = 1, Background = Ui.White(0.08), Margin = new Thickness(0, 12, 0, 12) });
            stack.Children.Add(rows[i]);
        }
        return new Border
        {
            Child = stack,
            Background = Ui.White(0.07),
            BorderBrush = Ui.White(0.10),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(14),
            Padding = new Thickness(16, 14, 16, 14),
        };
    }

    /// <summary>A note in a quiet glass box.</summary>
    private static Border Note(string text)
    {
        var t = Ui.Text(text, 12.5, 0.78);
        t.TextWrapping = TextWrapping.WrapWholeWords;
        t.TextTrimming = TextTrimming.None;
        return new Border { Child = t, Background = Ui.Black(0.14), BorderBrush = Ui.White(0.08), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(12), Padding = new Thickness(14, 10, 14, 10) };
    }

    /// <summary>A switch in the app's colours: white track with a dark knob when on, a white outline when off,
    /// 40% when disabled (the WinUI default is the system accent blue).</summary>
    private static ToggleSwitch GlassSwitch(string name)
    {
        var sw = Ui.Switch(name);
        var r = sw.Resources;
        var knobOn = Ui.Brush("#1E1B2E");
        r["ToggleSwitchFillOn"] = Ui.White(0.92);
        r["ToggleSwitchFillOnPointerOver"] = Ui.White(1);
        r["ToggleSwitchFillOnPressed"] = Ui.White(0.8);
        r["ToggleSwitchFillOnDisabled"] = Ui.White(0.92 * Ui.DisabledAlpha);
        r["ToggleSwitchStrokeOn"] = Ui.Transparent;
        r["ToggleSwitchStrokeOnPointerOver"] = Ui.Transparent;
        r["ToggleSwitchStrokeOnPressed"] = Ui.Transparent;
        r["ToggleSwitchStrokeOnDisabled"] = Ui.Transparent;
        r["ToggleSwitchKnobFillOn"] = knobOn;
        r["ToggleSwitchKnobFillOnPointerOver"] = knobOn;
        r["ToggleSwitchKnobFillOnPressed"] = knobOn;
        r["ToggleSwitchKnobFillOnDisabled"] = Ui.Brush("#1E1B2E", Ui.DisabledAlpha);
        r["ToggleSwitchFillOff"] = Ui.Black(0.16);
        r["ToggleSwitchFillOffPointerOver"] = Ui.White(0.08);
        r["ToggleSwitchFillOffPressed"] = Ui.White(0.12);
        r["ToggleSwitchFillOffDisabled"] = Ui.Transparent;
        r["ToggleSwitchStrokeOff"] = Ui.White(0.55);
        r["ToggleSwitchStrokeOffPointerOver"] = Ui.White(0.7);
        r["ToggleSwitchStrokeOffPressed"] = Ui.White(0.7);
        r["ToggleSwitchStrokeOffDisabled"] = Ui.White(0.55 * Ui.DisabledAlpha);
        r["ToggleSwitchKnobFillOff"] = Ui.White(0.85);
        r["ToggleSwitchKnobFillOffPointerOver"] = Ui.White(0.95);
        r["ToggleSwitchKnobFillOffPressed"] = Ui.White(0.95);
        r["ToggleSwitchKnobFillOffDisabled"] = Ui.White(0.85 * Ui.DisabledAlpha);
        return sw;
    }

    /// <summary>A setting row: title, one-line explanation (optional), control on the right, or under the text when
    /// <paramref name="stacked"/> (wide controls such as a segmented choice, so the text keeps its width).</summary>
    private static FrameworkElement SettingRow(string title, string? detail, FrameworkElement control, bool stacked = false)
    {
        if (stacked)
        {
            var col = new StackPanel { Spacing = 10 };
            col.Children.Add(SettingRow(title, detail, new Border()));
            control.HorizontalAlignment = HorizontalAlignment.Left;
            col.Children.Add(control);
            return col;
        }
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
        var expert = GlassSwitch(Loc.T("ExpertMode"));
        var setExpert = Ui.TwoWay(expert, v => _shell.ExpertMode = v);
        _binder.On(_shell, nameof(ShellViewModel.ExpertMode), () => setExpert(_shell.ExpertMode));

        // "When I close the window": keep running in the tray (the default) or quit.
        var close = new Segmented();
        close.SetItems(new[] { ("tray", Loc.T("CloseToTray")), ("quit", Loc.T("CloseQuits")) });
        close.SelectionChanged += (_, key) => _shell.CloseToTray = key == "tray";
        _binder.On(_shell, nameof(ShellViewModel.CloseToTray), () => close.Select(_shell.CloseToTray ? "tray" : "quit"));

        // "Start Clean My Windows when I sign in (in the tray)": App keeps the Windows sign-in entry in step.
        var startup = GlassSwitch(Loc.T("StartWithWindows"));
        var setStartup = Ui.TwoWay(startup, v => _vm.StartWithWindows = v);
        _binder.On(_vm, nameof(SettingsViewModel.StartWithWindows), () => setStartup(_vm.StartWithWindows));

        // Language: System default or one with strings; MRT Core and the view-models pick it up at the next start.
        var language = new Segmented();
        language.SetItems(_vm.Languages.Select(code => (code.Length == 0 ? "system" : code, SettingsViewModel.LanguageLabel(code))));
        language.SelectionChanged += (_, key) => _vm.Language = key == "system" ? "" : key;
        _binder.On(_vm, nameof(SettingsViewModel.Language), () => language.Select(_vm.Language.Length == 0 ? "system" : _vm.Language));

        var welcome = Ui.Pill(Loc.T("ShowWelcome"), PillKind.Secondary);
        welcome.Click += (_, _) =>
        {
            _shell.CloseSettingsCommand.Execute(null);
            _vm.ShowOnboardingAgainCommand.Execute(null);
        };

        s.Children.Add(Group(
            SettingRow(Loc.T("ExpertMode"), Loc.T("ExpertModeDetail"), expert),
            SettingRow(Loc.T("StartWithWindows"), Loc.T("StartWithWindowsDetail"), startup),
            SettingRow(Loc.T("CloseWindowTitle"), Loc.T("CloseWindowDetail"), close, stacked: true),
            SettingRow(Loc.T("LanguageTitle"), Loc.T("LanguageDetail"), language, stacked: true),
            SettingRow(Loc.T("WelcomeTitle"), Loc.T("WelcomeDetail"), welcome)));

        // "Example data" (demo services) or "helper limited" (real data, no helper): built always and shown while the
        // notice says so, so the row goes away when the helper starts with Settings open. The app stops checking once
        // the helper answers, so a helper that stops later doesn't bring the row (or the top strip) back.
        var notice = _shell.HelperNotice;
        var exampleFix = Ui.Pill(notice.ActionLabel, PillKind.White, notice.ExplainCommand, height: 32);
        var limitedFix = Ui.Pill(notice.ActionLabel, PillKind.White, notice.ExplainCommand, height: 32);
        var example = Group(SettingRow(Loc.T("ExampleDataTitle"), Loc.T("ExampleDataDetail"), exampleFix));
        var limited = Group(SettingRow(Loc.T("HelperLimitedTitle"), Loc.T("HelperLimitedDetail"), limitedFix));
        s.Children.Add(example);
        s.Children.Add(limited);
        _binder.On(notice, [nameof(HelperNoticeViewModel.IsLimited), nameof(HelperNoticeViewModel.IsExampleData),
            nameof(HelperNoticeViewModel.ActionLabel)], () =>
        {
            example.Visibility = Ui.Show(notice.IsExampleData);
            limited.Visibility = Ui.Show(notice.IsLimited && !notice.IsExampleData);
            Ui.SetPillLabel(exampleFix, notice.ActionLabel);
            Ui.SetPillLabel(limitedFix, notice.ActionLabel);
        });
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

        var snow = GlassSwitch(Loc.T("FallingSnow"));
        var setSnow = Ui.TwoWay(snow, v => _shell.SnowEnabled = v);
        _binder.On(_shell, [nameof(ShellViewModel.SnowEnabled), nameof(ShellViewModel.IsHoliday)], () =>
        {
            setSnow(_shell.SnowEnabled);
            snow.IsEnabled = _shell.IsHoliday;
        });

        var sound = GlassSwitch(Loc.T("Sound"));
        var setSound = Ui.TwoWay(sound, v => _shell.SoundEnabled = v);
        _binder.On(_shell, nameof(ShellViewModel.SoundEnabled), () => setSound(_shell.SoundEnabled));

        var motion = GlassSwitch(Loc.T("ReduceMotion"));
        var setMotion = Ui.TwoWay(motion, v => _shell.ReduceMotion = v);
        var systemNote = Note(Loc.T("SystemReduceMotion"));
        _binder.On(_shell, [nameof(ShellViewModel.ReduceMotion), nameof(ShellViewModel.SystemReduceMotion)], () =>
        {
            setMotion(_shell.ReduceMotion);
            systemNote.Visibility = Ui.Show(_shell.SystemReduceMotion);
        });

        s.Children.Add(Group(
            SettingRow(Loc.T("HolidayLook"), Loc.T("HolidayLookDetail"), holiday, stacked: true),
            SettingRow(Loc.T("FallingSnow"), Loc.T("FallingSnowDetail"), snow)));
        s.Children.Add(Group(
            SettingRow(Loc.T("Sound"), Loc.T("SoundDetail"), sound),
            SettingRow(Loc.T("ReduceMotion"), Loc.T("ReduceMotionDetail"), motion)));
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

        var day = Combo(Loc.T("ScheduleDay"), vm.Days.Select(ScheduleSettingsViewModel.DayLabel), 130);
        day.SelectionChanged += (_, _) => { if (day.SelectedIndex >= 0) vm.Day = vm.Days[day.SelectedIndex]; };
        var time = Combo(Loc.T("ScheduleTime"), vm.Hours.Select(ScheduleSettingsViewModel.HourLabel), 116);
        time.SelectionChanged += (_, _) => { if (time.SelectedIndex >= 0) vm.Hour = vm.Hours[time.SelectedIndex]; };
        var when = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        when.Children.Add(day);
        when.Children.Add(time);

        var notify = GlassSwitch(Loc.T("ScheduleNotifyOnly"));
        var setNotify = Ui.TwoWay(notify, v => vm.NotifyOnly = v);
        var battery = GlassSwitch(Loc.T("ScheduleOnBattery"));
        var setBattery = Ui.TwoWay(battery, v => vm.OnBattery = v);

        var next = Ui.Text("", 12.5, 0.75);
        next.TextWrapping = TextWrapping.WrapWholeWords;
        next.TextTrimming = TextTrimming.None;

        s.Children.Add(Group(
            SettingRow(Loc.T("ScheduleRun"), Loc.T("ScheduleRunDetail"), frequency, stacked: true),
            SettingRow(Loc.T("ScheduleDayAndTime"), null, when)));
        s.Children.Add(Group(
            SettingRow(Loc.T("ScheduleNotifyOnly"), Loc.T("ScheduleNotifyOnlyDetail"), notify),
            SettingRow(Loc.T("ScheduleOnBattery"), Loc.T("ScheduleOnBatteryDetail"), battery)));
        s.Children.Add(next);
        s.Children.Add(Note(Loc.T("ScheduleStartupNote")));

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
        // The glass look instead of the default grey field.
        var r = c.Resources;
        r["ComboBoxBackground"] = Ui.White(0.10);
        r["ComboBoxBackgroundPointerOver"] = Ui.White(0.16);
        r["ComboBoxBackgroundPressed"] = Ui.White(0.08);
        r["ComboBoxBackgroundFocused"] = Ui.White(0.12);
        r["ComboBoxBackgroundUnfocused"] = Ui.White(0.10);
        r["ComboBoxBackgroundDisabled"] = Ui.White(0.10 * Ui.DisabledAlpha);
        r["ComboBoxBorderBrush"] = Ui.White(0.14);
        r["ComboBoxBorderBrushPointerOver"] = Ui.White(0.22);
        r["ComboBoxBorderBrushPressed"] = Ui.White(0.14);
        r["ComboBoxBorderBrushFocused"] = Ui.White(0.3);
        r["ComboBoxBorderBrushDisabled"] = Ui.White(0.14 * Ui.DisabledAlpha);
        r["ComboBoxForeground"] = Ui.White(1);
        r["ComboBoxForegroundDisabled"] = Ui.White(Ui.DisabledAlpha);
        r["ComboBoxForegroundFocused"] = Ui.White(1);
        r["ComboBoxDropDownGlyphForeground"] = Ui.White(0.8);
        r["ComboBoxDropDownGlyphForegroundDisabled"] = Ui.White(0.8 * Ui.DisabledAlpha);
        r["ComboBoxDropDownBackground"] = Ui.Brush("#24232B", 0.98);
        r["ComboBoxDropDownBorderBrush"] = Ui.White(0.14);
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
        // Title, then the "Interrupted" chip (HistoryEntryViewModel.ChipText) when the run stopped part-way.
        var titleRow = Ui.Columns(Ui.Star(), Ui.Auto);
        titleRow.ColumnSpacing = 8;
        titleRow.Children.Add(Ui.Text("", 14, 1, semibold: true).At(0, 0));
        titleRow.Children.Add(Ui.Badge("", "warn").At(0, 1));
        texts.Children.Add(titleRow);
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
        var titleRow = (Grid)texts.Children[0];
        ((TextBlock)titleRow.Children[0]).Text = e.Title;
        var chip = (Border)titleRow.Children[1];
        ((TextBlock)chip.Child).Text = e.ChipText ?? "";
        chip.Visibility = Ui.Show(e.ChipText is not null);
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

    private ScrollViewer About()
    {
        var s = Section(Loc.T("SettingsAbout"));
        var head = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 14 };
        head.Children.Add(new Spruce.App.Tray.BrandMark(48, _shell));
        var name = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Spacing = 2 };
        name.Children.Add(Ui.Text(Loc.T("AppName"), 18, 1, semibold: true));
        // The build's own version (release builds take it from the tag: tools/release/stage.ps1 -p:Version).
        name.Children.Add(Ui.Text(Loc.F("VersionText", Spruce.App.Diagnostics.AppInfo.Version), 13, 0.7));
        head.Children.Add(name);
        s.Children.Add(head);
        foreach (var text in new[] { Loc.T("AboutBody"), Loc.T("AboutPrivacy") })
        {
            var t = Ui.Text(text, 13, 0.8);
            t.TextWrapping = TextWrapping.WrapWholeWords;
            t.TextTrimming = TextTrimming.None;
            s.Children.Add(t);
        }

        var logs = Ui.Pill(Loc.T("OpenLogsFolder"), PillKind.Secondary, icon: "folder", height: 32);
        logs.Click += (_, _) => OpenLogsFolder();
        var licences = Ui.Pill(Loc.T("ViewLicences"), PillKind.Secondary, height: 32);
        licences.Click += (_, _) => ShowSection("licences");
        if (_vm.Updates is { } updates) s.Children.Add(UpdatesGroup(updates));

        var diagnostics = Ui.Pill(Loc.T("ExportDiagnostics"), PillKind.Secondary, height: 32);
        var diagnosticsNote = Ui.Text(Loc.T("ExportDiagnosticsDetail"), 12.5, 0.7);
        diagnosticsNote.TextWrapping = TextWrapping.WrapWholeWords;
        diagnosticsNote.TextTrimming = TextTrimming.None;
        diagnostics.Click += async (_, _) =>
        {
            diagnostics.IsEnabled = false;
            Ui.SetPillLabel(diagnostics, Loc.T("ExportingDiagnostics"));
            try
            {
                var path = await _ui.ExportDiagnosticsAsync(CancellationToken.None);
                diagnosticsNote.Text = Loc.F("DiagnosticsSaved", Path.GetFileName(path));
                Spruce.App.Diagnostics.DiagnosticsExporter.Reveal(path);
            }
            catch (Exception e)
            {
                CrashLog.Write("export-diagnostics", e);
                _ui.ShowError(Loc.T("DiagnosticsFailed"));
            }
            finally
            {
                diagnostics.IsEnabled = true;
                Ui.SetPillLabel(diagnostics, Loc.T("ExportDiagnostics"));
            }
        };
        var diagnosticsRow = new StackPanel { Spacing = 6 };
        diagnosticsRow.Children.Add(SettingRow(Loc.T("DiagnosticsTitle"), null, diagnostics));
        diagnosticsRow.Children.Add(diagnosticsNote);

        s.Children.Add(Group(
            SettingRow(Loc.T("LogsTitle"), Loc.T("LogsDetail"), logs),
            diagnosticsRow,
            SettingRow(Loc.T("SettingsLicences"), Loc.T("AboutCredits"), licences)));
        return Ui.Scroll(s);
    }

    /// <summary>
    /// About › Updates: "Check for updates"; when a newer release is out, its version and notes and "Download and
    /// install" (with progress and Cancel while downloading). The verified installer then starts and the app quits
    /// (UpdateViewModel.InstallerStarted, App).
    /// </summary>
    private Border UpdatesGroup(UpdateViewModel vm)
    {
        var check = Ui.Pill(Loc.T("CheckForUpdates"), PillKind.Secondary, vm.CheckCommand, height: 32);
        var install = Ui.Pill(Loc.T("InstallUpdate"), PillKind.White, vm.InstallCommand, height: 32);
        var cancel = Ui.Pill(Loc.T("Cancel"), PillKind.Secondary, vm.CancelDownloadCommand, height: 32);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        buttons.Children.Add(check);
        buttons.Children.Add(install);
        buttons.Children.Add(cancel);

        var status = Ui.Text("", 12.5, 0.75);
        status.TextWrapping = TextWrapping.WrapWholeWords;
        status.TextTrimming = TextTrimming.None;
        var progress = new ProgressBar { Minimum = 0, Maximum = 1, Height = 4 };
        var notes = Ui.Text("", 12.5, 0.72);
        notes.TextWrapping = TextWrapping.WrapWholeWords;
        notes.TextTrimming = TextTrimming.None;
        notes.IsTextSelectionEnabled = true;
        notes.MaxLines = 12;

        var col = new StackPanel { Spacing = 8 };
        col.Children.Add(SettingRow(Loc.T("UpdatesTitle"), null, buttons, stacked: true));
        col.Children.Add(status);
        col.Children.Add(progress);
        col.Children.Add(notes);

        _binder.On(vm, [nameof(UpdateViewModel.Stage), nameof(UpdateViewModel.StatusText), nameof(UpdateViewModel.Progress),
            nameof(UpdateViewModel.Notes), nameof(UpdateViewModel.AvailableVersion)], () =>
        {
            status.Text = vm.StatusText;
            progress.Value = vm.Progress;
            progress.IsIndeterminate = vm.Stage is UpdateStage.Checking or UpdateStage.Installing;
            progress.Visibility = Ui.Show(vm.IsBusy);
            install.Visibility = Ui.Show(vm.CanInstall);
            cancel.Visibility = Ui.Show(vm.IsDownloading);
            check.Visibility = Ui.Show(!vm.CanInstall && !vm.IsDownloading);
            if (vm.AvailableVersion is { } v) Ui.SetPillLabel(install, Loc.F("InstallUpdateVersion", v));
            notes.Text = vm.Notes ?? "";
            notes.Visibility = Ui.Show(vm.Notes is not null && vm.Stage is UpdateStage.Available or UpdateStage.Downloading);
        });
        return Group(col);
    }

    /// <summary>Opens %LocalAppData%\Clean My Windows\logs in Explorer (created first, so it always opens).</summary>
    private void OpenLogsFolder()
    {
        try
        {
            var dir = CrashLog.Folder;
            Directory.CreateDirectory(dir);
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe", "\"" + dir + "\"") { UseShellExecute = true });
        }
        catch (Exception e)
        {
            CrashLog.Write("open-logs", e);
            _ui.ShowError(Loc.T("OpenLogsFailed"));
        }
    }

    /// <summary>Third-party components that ship with the app (from the .csproj files), each under the MIT License.</summary>
    private static readonly (string Name, string Use, string Copyright)[] Components =
    [
        (".NET runtime and libraries", "Runtime, System.Management, ServiceController, IO.Hashing", "Copyright (c) .NET Foundation and Contributors"),
        ("Windows App SDK 1.8", "WinUI 3, windowing, notifications", "Copyright (c) Microsoft Corporation"),
        ("Win2D 1.4", "Snow, confetti and the Space Lens chart", "Copyright (c) Microsoft Corporation"),
        ("H.NotifyIcon 2.4", "The notification-area icon", "Copyright (c) HavenDV and contributors"),
        ("CommunityToolkit.Mvvm 8.4", "View-models", "Copyright (c) .NET Foundation and Contributors"),
        ("Microsoft.Extensions.DependencyInjection and Hosting 10", "App composition and the helper service host", "Copyright (c) .NET Foundation and Contributors"),
        ("Windows11-Optimizer-Debloater (vukilis)", "Tweak and preset data, adapted", "Copyright (c) 2023 Vuk Lekić"),
    ];

    private static ScrollViewer Licences()
    {
        var s = Section(Loc.T("SettingsLicences"));
        var intro = Ui.Text(Loc.T("LicencesIntro"), 13, 0.8);
        intro.TextWrapping = TextWrapping.WrapWholeWords;
        intro.TextTrimming = TextTrimming.None;
        s.Children.Add(intro);

        var rows = new List<FrameworkElement>();
        foreach (var (name, use, copyright) in Components)
        {
            var texts = new StackPanel { Spacing = 2 };
            texts.Children.Add(Ui.Text(name, 14, 1, semibold: true));
            var detail = Ui.Text(use, 12.5, 0.72);
            detail.TextWrapping = TextWrapping.WrapWholeWords;
            detail.TextTrimming = TextTrimming.None;
            texts.Children.Add(detail);
            texts.Children.Add(Ui.Text(copyright, 12, 0.58));
            var row = Ui.Columns(Ui.Star(), Ui.Auto);
            row.ColumnSpacing = 12;
            row.Children.Add(texts.At(0, 0));
            var badge = Ui.Badge(Loc.T("MitLicence"));
            badge.VerticalAlignment = VerticalAlignment.Top;
            row.Children.Add(badge.At(0, 1));
            AutomationProperties.SetName(row, $"{name}. {use}. {copyright}. {Loc.T("MitLicence")}");
            rows.Add(row);
        }
        s.Children.Add(Group([.. rows]));

        var mitTitle = Ui.Text(Loc.T("MitLicenceTitle"), 14, 1, semibold: true);
        var mit = Ui.Text(Loc.T("MitLicenceText"), 12, 0.72);
        mit.TextWrapping = TextWrapping.WrapWholeWords;
        mit.TextTrimming = TextTrimming.None;
        mit.IsTextSelectionEnabled = true;
        var mitStack = new StackPanel { Spacing = 8 };
        mitStack.Children.Add(mitTitle);
        mitStack.Children.Add(mit);
        s.Children.Add(Group(mitStack));
        return Ui.Scroll(s);
    }
}
