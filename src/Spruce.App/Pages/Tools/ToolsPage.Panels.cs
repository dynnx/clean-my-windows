using System.Collections.Specialized;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Spruce.App.Infrastructure;
using Spruce.Presentation.Services;
using Spruce.Presentation.ViewModels.Tools;
using Windows.ApplicationModel.DataTransfer;

namespace Spruce.App.Pages;

/// <summary>My Tools panels: CPU Parker, Windows 11 layout & debloat, DNS & network, System Repair, Check & optimize
/// drive, Restore point.</summary>
public sealed partial class ToolsPage
{
    // ---------------- CPU Parker ----------------

    private FrameworkElement CpuParkerPanel(CpuParkerViewModel p)
    {
        var body = new StackPanel { Spacing = 14, Padding = new Thickness(0, 0, 0, 24) };

        // Cores: the live grid.
        var parked = Ui.Text("", 13.5, 0.9, semibold: true);
        var limits = Para("", 12.5, 0.75);
        var note = Para("", 12.5, 0.8);
        note.Foreground = Ui.Warn;
        Binder.On(p, [nameof(CpuParkerViewModel.MinCoresPercent), nameof(CpuParkerViewModel.MaxCoresPercent),
            nameof(CpuParkerViewModel.MinCoresOnBatteryPercent), nameof(CpuParkerViewModel.Note)], () =>
        {
            parked.Text = p.ParkedText;
            limits.Text = p.CoresText;
            note.Text = p.Note ?? "";
            note.Visibility = Ui.Show(p.Note is not null);
        });

        var cells = new ToolGrid { MinItemWidth = 92, MaxColumns = 16, Spacing = 8 };
        var cellBinder = new Binder();
        Binder.Own(new DisposeLater(() => cellBinder.Dispose()));
        Binder.OnCollection(p.Cores, () =>
        {
            cellBinder.Dispose();
            cellBinder = new Binder();
            cells.Children.Clear();
            foreach (var core in p.Cores) cells.Children.Add(CoreCell(core, cellBinder));
            parked.Text = p.ParkedText;
        });

        var unpark = Ui.Pill(Loc.T("ToolCpuUnparkAll"), PillKind.White, p.UnparkAllCommand, height: 32);
        var def = Ui.Pill(Loc.T("ToolCpuWindowsDefault"), PillKind.Secondary, p.WindowsDefaultCommand, height: 32);
        ToolTipService.SetToolTip(def, Loc.T("ToolCpuWindowsDefaultTip"));

        var slider = new Slider { Minimum = 0, Maximum = 100, StepFrequency = 5, SmallChange = 5, LargeChange = 10, Width = 260, VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(slider, Loc.T("ToolCpuMinimum"));
        bool sync = false;
        slider.ValueChanged += (_, e) => { if (!sync) p.SliderValue = (int)Math.Round(e.NewValue); };
        var sliderText = Ui.Text("", 13, 0.85);
        sliderText.VerticalAlignment = VerticalAlignment.Center;
        Binder.On(p, nameof(CpuParkerViewModel.SliderValue), () =>
        {
            sync = true;
            slider.Value = p.SliderValue;
            sync = false;
            sliderText.Text = p.SliderText;
        });
        var applyMin = Ui.Pill(Loc.T("ToolsApply"), PillKind.Secondary, p.ApplyMinimumCommand, height: 32);
        // Label | slider (takes the room left) | value | Apply: a grid, so Apply never runs past the card at 960 px.
        slider.Width = double.NaN;
        slider.MinWidth = 120;
        slider.Margin = new Thickness(14, 0, 14, 0);
        sliderText.Margin = new Thickness(0, 0, 14, 0);
        var minLabel = Ui.Text(Loc.T("ToolCpuMinimum"), 13, 0.85);
        minLabel.VerticalAlignment = VerticalAlignment.Center;
        applyMin.VerticalAlignment = VerticalAlignment.Center;
        var minRow = Ui.Columns(Ui.Auto, Ui.Star(), Ui.Auto, Ui.Auto);
        minRow.Children.Add(minLabel.At(0, 0));
        minRow.Children.Add(slider.At(0, 1));
        minRow.Children.Add(sliderText.At(0, 2));
        minRow.Children.Add(applyMin.At(0, 3));

        var coreStack = new StackPanel { Spacing = 12 };
        coreStack.Children.Add(Row2(new StackPanel { Spacing = 2, Children = { parked, limits } }, ButtonRow(BusyRing(p, () => p.IsBusy), def, unpark)));
        coreStack.Children.Add(note);
        coreStack.Children.Add(cells);
        coreStack.Children.Add(minRow);
        body.Children.Add(Section(Loc.T("ToolCpuCoresTitle"), coreStack));

        // Power plans.
        var plans = new StackPanel { Spacing = 8 };
        foreach (var plan in p.Plans)
        {
            var lines = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
            lines.Children.Add(Ui.Text(plan.Title, 14, 1, semibold: true));
            lines.Children.Add(Para(plan.Description, 12.5, 0.75));
            var badge = Ui.Badge("");
            var use = Ui.Pill(Loc.T("ToolCpuUse"), PillKind.White, p.UsePlanCommand, parameter: plan, height: 30);
            AutomationProperties.SetName(use, Loc.T("ToolCpuUse") + ", " + plan.Title);
            var row = Ui.Columns(Ui.Star(), Ui.Auto, Ui.Auto);
            row.ColumnSpacing = 12;
            row.Padding = new Thickness(12, 10, 12, 10);
            row.CornerRadius = new CornerRadius(12);
            row.Background = Ui.White(0.05);
            row.Children.Add(lines.At(0, 0));
            row.Children.Add(badge.At(0, 1));
            row.Children.Add(use.At(0, 2));
            Binder.On(plan, [nameof(PowerPlanOption.Available), nameof(PowerPlanOption.IsOn)], () =>
            {
                ((TextBlock)badge.Child).Text = plan.StatusText;
                badge.Visibility = Ui.Show(plan.Available);
                use.Visibility = Ui.Show(plan.Available && !plan.IsOn);
                if (lines.Children[1] is TextBlock d) d.Text = plan.Available ? plan.Description : plan.Description + " " + plan.StatusText;
            });
            plans.Children.Add(row);
        }
        body.Children.Add(Section(Loc.T("ToolCpuPlansTitle"), plans, Loc.T("ToolCpuPlansNote")));

        // Timer.
        var timerText = Para("", 13.5, 0.88);
        var timerNote = Para("", 12.5, 0.78);
        var fix = Ui.Pill(Loc.T("ToolCpuRemoveHpet"), PillKind.Danger, p.FixTimerCommand, height: 32);
        fix.HorizontalAlignment = HorizontalAlignment.Left;
        Binder.On(p, [nameof(CpuParkerViewModel.Timer), nameof(CpuParkerViewModel.IsLoaded)], Timer);
        Binder.On(Shell.Preferences, nameof(Spruce.Presentation.ViewModels.PreferencesViewModel.ExpertMode), Timer);
        void Timer()
        {
            timerText.Text = p.TimerText;
            timerNote.Text = p.TimerFixNote ?? "";
            timerNote.Visibility = Ui.Show(p.TimerFixNote is not null);
            fix.Visibility = Ui.Show(p.CanFixTimer);
        }
        var timer = new StackPanel { Spacing = 10 };
        timer.Children.Add(timerText);
        timer.Children.Add(timerNote);
        timer.Children.Add(fix);
        body.Children.Add(Section(Loc.T("ToolCpuTimerTitle"), timer));

        BindConfirm(p, nameof(CpuParkerViewModel.IsTimerConfirmOpen), () => p.IsTimerConfirmOpen,
            () => Sheets.Confirm(Loc.T("ToolCpuHpetConfirmTitle"), Loc.T("ToolCpuHpetConfirmBody"), null, Loc.T("ToolCpuRemoveHpet"),
                () => p.ConfirmFixTimerCommand.Execute(null), () => p.CancelFixTimerCommand.Execute(null), danger: true),
            () => p.CancelFixTimerCommand.Execute(null));

        return Ui.Scroll(body);
    }

    /// <summary>One processor: its number, parked or active, and its load.</summary>
    private static Border CoreCell(CoreCellViewModel core, Binder b)
    {
        var s = new StackPanel { Spacing = 3 };
        s.Children.Add(Ui.Text(core.Label, 12, 0.78));
        var state = Ui.Text("", 13.5, 1, semibold: true);
        s.Children.Add(state);
        var meter = Ui.Meter();
        meter.Margin = new Thickness(0, 4, 0, 0);
        s.Children.Add(meter);
        var load = Ui.Text("", 12, 0.78);
        s.Children.Add(load);
        var cell = new Border
        {
            Child = s,
            Padding = new Thickness(10, 8, 10, 8),
            CornerRadius = new CornerRadius(10),
            BorderThickness = new Thickness(1),
        };
        b.On(core, [nameof(CoreCellViewModel.Parked), nameof(CoreCellViewModel.LoadPercent)], () =>
        {
            state.Text = core.StateText;
            load.Text = core.LoadText;
            meter.Value = Math.Clamp(core.LoadPercent / 100, 0, 1);
            bool active = core.Parked == false;
            cell.Background = HighContrast.IsOn ? HighContrast.Window : active ? Ui.Brush("#F97316", 0.28) : Ui.White(0.04);
            cell.BorderBrush = HighContrast.IsOn ? HighContrast.WindowText : active ? Ui.Brush("#FDBA74", 0.55) : Ui.White(0.1);
            AutomationProperties.SetName(cell, $"{core.Label}, {core.StateText}, {core.LoadText}");
        });
        return cell;
    }

    /// <summary>Texts on the left, controls on the right.</summary>
    private static Grid Row2(FrameworkElement left, FrameworkElement right)
    {
        var g = Ui.Columns(Ui.Star(), Ui.Auto);
        g.ColumnSpacing = 12;
        left.VerticalAlignment = VerticalAlignment.Center;
        right.VerticalAlignment = VerticalAlignment.Center;
        g.Children.Add(left.At(0, 0));
        g.Children.Add(right.At(0, 1));
        return g;
    }

    // ---------------- Windows 11 layout & debloat ----------------

    private FrameworkElement DebloatPanel(DebloatViewModel d)
    {
        var presets = Choices(d.Presets, x => (x.Name, x.Description, x.IconKey), x => d.SelectCommand.Execute(x),
            d, nameof(DebloatViewModel.SelectedPreset), () => d.SelectedPreset, 2);

        var factory = RowFactory.For<Grid, DebloatItemViewModel>(
            () =>
            {
                var g = RowSurface(Ui.Star(), Ui.Auto);
                g.Children.Add(TwoLines().At(0, 0));
                g.Children.Add(Ui.Badge("").At(0, 1));
                return g;
            },
            (g, item, b) =>
            {
                b.On(item, [nameof(DebloatItemViewModel.State), nameof(DebloatItemViewModel.Name)], () =>
                {
                    SetLines((StackPanel)g.Children[0], item.Name, item.Description);
                    var badge = Ui.Badge(item.StateText, item.State switch
                    {
                        DebloatItemState.AlreadyOn or DebloatItemState.Changed => "safe",
                        DebloatItemState.WillChange => "info",
                        _ => "warn",
                    });
                    Grid.SetColumn(badge, 1);
                    g.Children[1] = badge;
                });
            });
        var (list, _) = RowFactory.List(factory, d.Items, 6);

        var (bar, summary, meter, buttons) = FooterBar();
        buttons.Children.Add(BusyRing(d, () => d.IsBusy));
        buttons.Children.Add(Ui.Pill(Loc.T("ToolDebloatApply"), PillKind.White, d.ApplyCommand, height: 34));
        meter.Visibility = Visibility.Collapsed;
        Binder.On(d, [nameof(DebloatViewModel.SummaryText), nameof(DebloatViewModel.SelectedPreset), nameof(ToolPanelViewModel.IsBusy)], () => summary.Text = d.SummaryText);

        var g = Ui.Rows(Ui.Auto, Ui.Auto, Ui.Star(), Ui.Auto);
        g.Children.Add(presets.At(0));
        var note = Para(Loc.T("ToolDebloatNote"), 12.5, 0.75);
        note.Margin = new Thickness(2, 12, 0, 10);
        g.Children.Add(note.At(1));
        g.Children.Add(list.At(2));
        bar.Margin = new Thickness(0, 12, 0, 20);
        g.Children.Add(bar.At(3));
        return g;
    }

    // ---------------- DNS & network ----------------

    private FrameworkElement DnsPanel(DnsToolViewModel n)
    {
        var body = new StackPanel { Spacing = 14, Padding = new Thickness(0, 0, 0, 24) };

        var adapters = new StackPanel { Spacing = 8 };
        var noAdapters = Para(Loc.T("ToolDnsNoAdapters"), 13, 0.78);
        // Both: LoadAsync clears the list while busy, so "no adapters" can only show once IsBusy goes false.
        void UpdateEmpty() => noAdapters.Visibility = Ui.Show(n.Adapters.Count == 0 && !n.IsBusy);
        Binder.On(n, nameof(ToolPanelViewModel.IsBusy), UpdateEmpty);
        Binder.OnCollection(n.Adapters, () =>
        {
            adapters.Children.Clear();
            UpdateEmpty();
            foreach (var a in n.Adapters)
            {
                var row = RowSurface(Ui.Auto, Ui.Star(), Ui.Auto);
                row.Children.Add(Icons.Create("net", 20, Ui.White(0.9)).At(0, 0));
                var lines = TwoLines();
                SetLines(lines, a.Name, n.ServersText(a));
                row.Children.Add(lines.At(0, 1));
                if (n.ProviderName(a) is { } name) row.Children.Add(Ui.Badge(name, "safe").At(0, 2));
                adapters.Children.Add(row);
            }
        });
        var adaptersHead = Row2(Ui.Text(Loc.T("ToolDnsAdaptersTitle"), 15, 1, semibold: true),
            ButtonRow(BusyRing(n, () => n.IsBusy), Ui.IconButton("refresh", Loc.T("Refresh"), new AsyncAction(n.LoadAsync), 30, 15)));
        var adaptersBox = new StackPanel { Spacing = 10 };
        adaptersBox.Children.Add(adaptersHead);
        adaptersBox.Children.Add(noAdapters);
        adaptersBox.Children.Add(adapters);
        body.Children.Add(Surface(adaptersBox));

        var choices = Choices(n.Choices, c => (c.Name, c.Detail, null), c => n.ChooseCommand.Execute(c),
            n, nameof(DnsToolViewModel.Selected), () => n.Choices.FirstOrDefault(c => c.Provider == n.Selected), 4);
        var apply = Ui.Pill(Loc.T("ToolDnsApply"), PillKind.White, n.ApplyCommand, height: 32);
        apply.HorizontalAlignment = HorizontalAlignment.Left;
        var choose = new StackPanel { Spacing = 12 };
        choose.Children.Add(choices);
        choose.Children.Add(apply);
        body.Children.Add(Section(Loc.T("ToolDnsChooseTitle"), choose, Loc.T("ToolDnsChooseNote")));

        var flush = Ui.Pill(Loc.T("ToolDnsFlush"), PillKind.Secondary, n.FlushCommand, "refresh", height: 32);
        var reset = Ui.Pill(Loc.T("ToolDnsReset"), PillKind.Secondary, n.ResetNetworkCommand, "warn", height: 32);
        var restart = Para(Loc.T("ToolDnsRestartNotice"), 13, 0.9);
        restart.Foreground = Ui.Warn;
        Binder.On(n, nameof(DnsToolViewModel.RestartNeeded), () => restart.Visibility = Ui.Show(n.RestartNeeded));
        Binder.On(n, nameof(ToolPanelViewModel.IsBusy), () => { flush.IsEnabled = !n.IsBusy; reset.IsEnabled = !n.IsBusy; });
        var net = new StackPanel { Spacing = 10 };
        net.Children.Add(ButtonRow(flush, reset));
        net.Children.Add(restart);
        body.Children.Add(Section(Loc.T("ToolDnsNetworkTitle"), net, Loc.T("ToolDnsNetworkNote")));

        BindConfirm(n, nameof(DnsToolViewModel.IsResetConfirmOpen), () => n.IsResetConfirmOpen,
            () => Sheets.Confirm(Loc.T("ToolDnsResetTitle"), Loc.T("ToolDnsResetBody"), null, Loc.T("ToolDnsReset"),
                () => n.ConfirmResetCommand.Execute(null), () => n.CancelResetCommand.Execute(null), danger: true, icon: "net"),
            () => n.CancelResetCommand.Execute(null));
        return Ui.Scroll(body);
    }

    // ---------------- System Repair ----------------

    private FrameworkElement RepairPanel(RepairToolViewModel r)
    {
        var jobs = Choices(r.Jobs, j => (j.Name, j.Detail, null), j => r.PickCommand.Execute(j),
            r, nameof(RepairToolViewModel.SelectedJob), () => r.SelectedJob, 3);

        var consoleHost = LiveConsole(r.Lines);

        var status = Ui.Text("", 13.5, 0.9);
        status.VerticalAlignment = VerticalAlignment.Center;
        Binder.On(r, [nameof(RepairToolViewModel.Status), nameof(RepairToolViewModel.RanJob)], () =>
        {
            status.Text = r.StatusText;
            status.Foreground = r.Status == RepairStatus.Failed ? Ui.Danger : Ui.White(0.9);
        });
        var ring = new ProgressRing { Width = 18, Height = 18, Foreground = Ui.White(0.9), VerticalAlignment = VerticalAlignment.Center };
        Binder.On(r, nameof(RepairToolViewModel.Status), () => { ring.IsActive = r.IsRunning; ring.Visibility = Ui.Show(r.IsRunning); });

        var copy = CopyButton(() => r.Lines.Count == 0 ? null : r.ConsoleText, r.Copied);
        var stop = Ui.Pill(Loc.T("Stop"), PillKind.Secondary, r.StopCommand, height: 32);
        var run = Ui.Pill(Loc.T("ToolRepairRun"), PillKind.White, r.RunCommand, height: 32);
        var bar = Row2(ButtonRow(ring, status), ButtonRow(copy, stop, run));
        bar.Margin = new Thickness(0, 12, 0, 20);
        // SFC and DISM can't be stopped safely: Stop is hidden for them and this says why.
        var stopNote = Para("", 12.5, 0.78);
        stopNote.Margin = new Thickness(0, 10, 0, 0);
        Binder.On(r, [nameof(RepairToolViewModel.Status), nameof(RepairToolViewModel.RanJob), nameof(RepairToolViewModel.SelectedJob)], () =>
        {
            stopNote.Text = r.StopNote ?? "";
            stopNote.Visibility = Ui.Show(r.StopNote is not null);
            stop.Visibility = Ui.Show((r.IsRunning ? r.RanJob : r.SelectedJob) is { CanStop: true });
        });

        var g = Ui.Rows(Ui.Auto, Ui.Star(), Ui.Auto, Ui.Auto);
        g.Children.Add(jobs.At(0));
        g.Children.Add(consoleHost.At(1));
        g.Children.Add(stopNote.At(2));
        g.Children.Add(bar.At(3));
        return g;
    }

    /// <summary>A live console over <paramref name="lines"/>: monospace, selectable, follows the newest line unless the
    /// user scrolled up, with a placeholder while empty.</summary>
    private static Grid LiveConsole(System.Collections.ObjectModel.ObservableCollection<ConsoleLine> lines)
    {
        var text = new TextBlock
        {
            FontFamily = Mono,
            FontSize = 12.5,
            Foreground = Ui.White(0.92),
            TextWrapping = TextWrapping.Wrap,
            IsTextSelectionEnabled = true,
        };
        var scroller = new ScrollViewer
        {
            Content = text,
            Padding = new Thickness(14, 10, 14, 10),
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        };
        AutomationProperties.SetName(scroller, Loc.T("ToolRepairConsole"));
        var console = new Border
        {
            Child = scroller,
            Background = HighContrast.IsOn ? HighContrast.Window : Ui.Black(0.38),
            BorderBrush = HighContrast.IsOn ? HighContrast.WindowText : Ui.White(0.08),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(12),
            MinHeight = 180,
            Margin = new Thickness(0, 14, 0, 0),
        };
        var placeholder = Ui.Text(Loc.T("ToolRepairConsoleEmpty"), 13, 0.6);
        placeholder.HorizontalAlignment = HorizontalAlignment.Center;
        placeholder.VerticalAlignment = VerticalAlignment.Center;
        placeholder.IsHitTestVisible = false;
        var consoleHost = new Grid();
        consoleHost.Children.Add(console);
        consoleHost.Children.Add(placeholder);

        void AddRun(ConsoleLine line)
        {
            if (text.Inlines.Count > 0) text.Inlines.Add(new LineBreak());
            var run = new Run { Text = line.Text };
            if (line.IsError && !HighContrast.IsOn) run.Foreground = Ui.Brush("#FF9AA4");
            text.Inlines.Add(run);
        }
        void Follow(bool wasAtBottom)
        {
            if (!wasAtBottom) return;
            scroller.UpdateLayout();
            scroller.ChangeView(null, scroller.ScrollableHeight, null, true);
        }
        lines.CollectionChanged += (_, e) =>
        {
            // CollectionChanged comes on the UI thread (UiProgress posts there).
            bool atBottom = scroller.VerticalOffset >= scroller.ScrollableHeight - 24;
            if (e.Action == NotifyCollectionChangedAction.Add && e.NewItems is { } added)
                foreach (ConsoleLine l in added) AddRun(l);
            else
            {
                text.Inlines.Clear();
                foreach (var l in lines) AddRun(l);
            }
            placeholder.Visibility = Ui.Show(lines.Count == 0);
            Follow(atBottom);
        };
        return consoleHost;
    }

    /// <summary>A "Copy output" pill that puts <paramref name="text"/> on the clipboard and calls <paramref name="copied"/>.</summary>
    private Button CopyButton(Func<string?> text, Action copied)
    {
        var copy = Ui.Pill(Loc.T("ToolRepairCopy"), PillKind.Ghost, icon: "file", height: 32);
        copy.Click += (_, _) =>
        {
            if (text() is not { Length: > 0 } value) return;
            try
            {
                var data = new DataPackage();
                data.SetText(value);
                Clipboard.SetContent(data);
                copied();
            }
            catch (Exception ex) { ShellUi.ShowError(Spruce.Presentation.Infrastructure.UserMessages.Error(ex)); }
        };
        return copy;
    }

    // ---------------- Check & optimize drive ----------------

    private FrameworkElement DrivePanel(DriveToolViewModel d)
    {
        // The drives: one choice each ("C:\", its name, free space, SSD or hard disk).
        var drives = new Grid();
        var none = Para(Loc.T("ToolDriveNone"), 13, 0.78);
        void Rebuild()
        {
            drives.Children.Clear();
            if (d.Drives.Count == 0) { drives.Children.Add(none); return; }
            drives.Children.Add(Choices(d.Drives.ToList(), x => (DriveToolViewModel.Letter(x.Letter), DriveToolViewModel.Detail(x), "disk"),
                x => d.SelectDriveCommand.Execute(x), d, nameof(DriveToolViewModel.SelectedDrive), () => d.SelectedDrive, 4));
        }
        Binder.OnCollection(d.Drives, Rebuild);

        var consoleHost = LiveConsole(d.Lines);
        var status = Ui.Text("", 13.5, 0.9);
        status.VerticalAlignment = VerticalAlignment.Center;
        status.TextWrapping = TextWrapping.WrapWholeWords;
        var ring = new ProgressRing { Width = 18, Height = 18, Foreground = Ui.White(0.9), VerticalAlignment = VerticalAlignment.Center };
        Binder.On(d, [nameof(DriveToolViewModel.Status), nameof(DriveToolViewModel.RanDrive), nameof(DriveToolViewModel.SelectedDrive)], () =>
        {
            status.Text = d.StatusText;
            status.Foreground = d.Status == RepairStatus.Failed ? Ui.Danger : Ui.White(0.9);
            ring.IsActive = d.IsRunning;
            ring.Visibility = Ui.Show(d.IsRunning);
        });
        Binder.OnCollection(d.Drives, () => status.Text = d.StatusText);
        var copy = CopyButton(() => d.Lines.Count == 0 ? null : d.ConsoleText, d.Copied);
        var optimize = Ui.Pill(Loc.T("ToolDriveOptimize"), PillKind.White, d.OptimizeCommand, height: 32);
        var bar = Row2(ButtonRow(ring, status), ButtonRow(copy, optimize));
        bar.Margin = new Thickness(0, 12, 0, 0);
        var optimizeBox = new StackPanel { Spacing = 0 };
        optimizeBox.Children.Add(consoleHost);
        optimizeBox.Children.Add(bar);

        var check = Ui.Pill(Loc.T("ToolDriveCheck"), PillKind.Secondary, d.CheckAtRestartCommand, "refresh", height: 32);
        check.HorizontalAlignment = HorizontalAlignment.Left;
        var checkRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
        checkRow.Children.Add(check);
        checkRow.Children.Add(BusyRing(d, () => d.IsBusy));

        var body = new StackPanel { Spacing = 14, Padding = new Thickness(0, 0, 0, 24) };
        body.Children.Add(Section(Loc.T("ToolDriveDrivesTitle"), drives));
        body.Children.Add(Section(Loc.T("ToolDriveOptimizeTitle"), optimizeBox, Loc.T("ToolDriveOptimizeNote")));
        body.Children.Add(Section(Loc.T("ToolDriveCheckTitle"), checkRow, Loc.T("ToolDriveCheckNote")));

        BindConfirm(d, nameof(DriveToolViewModel.IsCheckConfirmOpen), () => d.IsCheckConfirmOpen,
            () => Sheets.Confirm(Loc.F("ToolDriveCheckConfirmTitle", d.SelectedLabel), Loc.T("ToolDriveCheckConfirmBody"), null, Loc.T("ToolDriveCheck"),
                () => d.ConfirmCheckCommand.Execute(null), () => d.CancelCheckCommand.Execute(null), icon: "disk"),
            () => d.CancelCheckCommand.Execute(null));
        return Ui.Scroll(body);
    }

    // ---------------- Restore point ----------------

    private FrameworkElement RestorePointPanel(RestorePointToolViewModel rp)
    {
        var s = new StackPanel { Spacing = 14 };
        s.Children.Add(Para(Loc.T("ToolRestoreIntro"), 14, 0.85));
        var create = Ui.Pill(Loc.T("ToolRestoreCreate"), PillKind.White, rp.CreateCommand, "undo", height: 36);
        s.Children.Add(ButtonRow(create, BusyRing(rp, () => rp.IsBusy)));
        var result = Para("", 13.5, 0.9);
        result.IsTextSelectionEnabled = true;
        Binder.On(rp, nameof(RestorePointToolViewModel.Result), () => result.Text = rp.ResultText);
        Binder.On(rp, nameof(ToolPanelViewModel.IsBusy), () => create.IsEnabled = !rp.IsBusy);
        s.Children.Add(result);
        var body = new StackPanel { Padding = new Thickness(0, 0, 0, 24) };
        body.Children.Add(Section(null, s));
        body.Children.Add(new Border { Height = 14 });
        body.Children.Add(Section(Loc.T("ToolRestoreHowTitle"), Para(Loc.T("ToolRestoreHow"), 13, 0.8)));
        return Ui.Scroll(body);
    }

    /// <summary>Runs an action when this object is disposed (ties a rebuilt binder's lifetime to the page's).</summary>
    private sealed class DisposeLater(Action action) : IDisposable
    {
        public void Dispose() => action();
    }

    /// <summary>An ICommand over an async method (the refresh buttons).</summary>
    private sealed class AsyncAction(Func<Task> run) : System.Windows.Input.ICommand
    {
        private bool _running;
        public event EventHandler? CanExecuteChanged;
        public bool CanExecute(object? parameter) => !_running;

        public void Execute(object? parameter) => _ = ExecuteAsync();

        private async Task ExecuteAsync()
        {
            if (_running) return;
            _running = true;
            CanExecuteChanged?.Invoke(this, EventArgs.Empty);
            try { await run(); }
            finally
            {
                _running = false;
                CanExecuteChanged?.Invoke(this, EventArgs.Empty);
            }
        }
    }
}
