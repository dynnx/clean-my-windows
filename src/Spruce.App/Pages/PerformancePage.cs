using System.Globalization;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Spruce.App.Controls;
using Spruce.App.Infrastructure;
using Spruce.App.Shell;
using Spruce.Presentation.Infrastructure;
using Spruce.Presentation.Models;
using Spruce.Presentation.ViewModels;

namespace Spruce.App.Pages;

/// <summary>Performance: the flow, plus Optimization (startup apps, heavy consumers), Maintenance and Presets (mockup 17–21).</summary>
public sealed partial class PerformancePage(ShellViewModel shell, PerformanceViewModel vm, IShellUi shellUi) : ModulePage(shell, vm, shellUi)
{
    protected override FrameworkElement? CreateTab(string key) => key switch
    {
        "optimization" => Optimization(vm.Optimization),
        "maintenance" => Maintenance(vm.Maintenance),
        "presets" => Presets(vm.Presets),
        _ => null,
    };

    // ---------------- Optimization ----------------

    private Grid Optimization(OptimizationViewModel o)
    {
        var startupFactory = RowFactory.For<Grid, StartupItemViewModel>(
            () =>
            {
                var g = RowSurface(Ui.Auto, Ui.Star(), Ui.Auto, Ui.Auto);
                g.Children.Add(new Border().At(0, 0));
                g.Children.Add(TwoLines().At(0, 1));
                g.Children.Add(Ui.Badge("").At(0, 2));
                // One of three controls shows: a switch, Remove / Put back (run-once entries) or the admin note.
                var control = new Grid { VerticalAlignment = VerticalAlignment.Center };
                control.Children.Add(Ui.Switch());
                control.Children.Add(Ui.Pill(Loc.T("StartupRemove"), PillKind.Secondary, height: 28));
                var note = Ui.Text("", 12.5, 0.6);
                note.VerticalAlignment = VerticalAlignment.Center;
                control.Children.Add(note);
                g.Children.Add(control.At(0, 3));
                return g;
            },
            (g, s, b) =>
            {
                ((Border)g.Children[0]).Child = Ui.Tile("startup", s.Name, 32, s.Name);
                SetLines((StackPanel)g.Children[1], s.Name, $"{s.Publisher} · {s.Location}");
                var badge = (Border)g.Children[2];
                ((TextBlock)badge.Child).Text = s.ImpactText;
                badge.Visibility = Ui.Show(s.Impact >= StartupImpact.Medium);
                var control = (Grid)g.Children[3];
                var sw = (ToggleSwitch)control.Children[0];
                var remove = (Button)control.Children[1];
                var note = (TextBlock)control.Children[2];
                sw.Visibility = Ui.Show(s.ShowsSwitch);
                remove.Visibility = Ui.Show(s.ShowsRemove);
                note.Visibility = Ui.Show(s.NeedsAdmin);
                note.Text = s.NoteText;
                Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(sw, s.Name);
                BindSwitch(sw, b, s, nameof(StartupItemViewModel.IsEnabled), () => s.IsEnabled, v => s.IsEnabled = v);
                remove.Command = s.ToggleRemovedCommand;
                b.On(s, nameof(StartupItemViewModel.RemoveText), () =>
                {
                    Ui.SetPillLabel(remove, s.RemoveText);
                    Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(remove, $"{s.RemoveText} {s.Name}");
                });
                b.On(s, nameof(StartupItemViewModel.IsBusy), () => sw.IsEnabled = remove.IsEnabled = !s.IsBusy);
            });
        var (startupList, _) = RowFactory.List(startupFactory, o.StartupItems, 6);

        var heavyFactory = RowFactory.For<Grid, HeavyConsumer>(
            () =>
            {
                var g = RowSurface(Ui.Star(), Ui.Auto);
                g.Children.Add(TwoLines().At(0, 0));
                g.Children.Add(Ui.Pill(Loc.T("Quit"), PillKind.Secondary, height: 28).At(0, 1));
                return g;
            },
            (g, c, _) =>
            {
                SetLines((StackPanel)g.Children[0], c.Name, string.Format(CultureInfo.CurrentCulture, "{0:0}% CPU · {1}", c.CpuPercent, Format.Bytes(c.MemoryBytes)));
                var quit = (Button)g.Children[1];
                quit.Command = o.QuitCommand;
                quit.CommandParameter = c;
            });
        var (heavyList, _) = RowFactory.List(heavyFactory, o.HeavyConsumers, 6);

        var left = Ui.Rows(Ui.Auto, Ui.Star());
        var startupHead = Ui.Text("", 15, 1, semibold: true);
        startupHead.Margin = new Thickness(2, 0, 0, 10);
        left.Children.Add(startupHead.At(0));
        left.Children.Add(startupList.At(1));
        Binder.On(o, nameof(OptimizationViewModel.StartupSummary), () => startupHead.Text = o.StartupSummary);
        Binder.OnCollection(o.StartupItems, () => startupHead.Text = o.StartupSummary);

        var right = Ui.Rows(Ui.Auto, Ui.Star());
        var heavyHead = Ui.Columns(Ui.Star(), Ui.Auto);
        heavyHead.Margin = new Thickness(2, 0, 0, 10);
        heavyHead.Children.Add(Ui.Text(Loc.T("HeavyConsumers"), 15, 1, semibold: true).At(0, 0));
        heavyHead.Children.Add(Ui.IconButton("refresh", Loc.T("Refresh"), o.RefreshConsumersCommand, 28, 14).At(0, 1));
        right.Children.Add(heavyHead.At(0));
        right.Children.Add(heavyList.At(1));

        var body = Ui.Columns(Ui.Star(1.4), Ui.Star());
        body.ColumnSpacing = 22;
        body.Children.Add(left.At(0, 0));
        body.Children.Add(right.At(0, 1));
        var loading = LoadingView(Loc.T("Loading"));
        body.Children.Add(loading.At(0, 0, 1, 2));
        Binder.On(o, nameof(OptimizationViewModel.IsLoading), () => loading.Visibility = Ui.Show(o.IsLoading));
        MessageText(o, nameof(OptimizationViewModel.Message), () => o.Message);
        return ToolFrame(Loc.T("OptimizationTitle"), Loc.T("OptimizationSentence"), body);
    }

    // ---------------- Maintenance ----------------

    private Grid Maintenance(MaintenanceViewModel m)
    {
        var factory = RowFactory.For<Grid, Selectable<MaintenanceTask>>(
            () =>
            {
                var g = RowSurface(Ui.Auto, Ui.Star(), Ui.Auto);
                g.Children.Add(new RoundCheck(ShellUi).At(0, 0));
                g.Children.Add(TwoLines().At(0, 1));
                var right = new StackPanel { Spacing = 4, VerticalAlignment = VerticalAlignment.Center, Width = 150 };
                right.Children.Add(Ui.Text("", 12.5, 0.75));
                right.Children.Add(Ui.Meter(150));
                g.Children.Add(right.At(0, 2));
                return g;
            },
            (g, t, b) =>
            {
                BindCheck((RoundCheck)g.Children[0], b, t, nameof(Selectable<MaintenanceTask>.IsSelected), () => t.IsSelected, v => t.IsSelected = v, t.Model.Name);
                var right = (StackPanel)g.Children[2];
                var status = (TextBlock)right.Children[0];
                var meter = (ProgressBar)right.Children[1];
                b.On(t, [nameof(Selectable<MaintenanceTask>.Model), nameof(Selectable<MaintenanceTask>.Status), nameof(Selectable<MaintenanceTask>.Progress)], () =>
                {
                    var detail = t.Model.Description + (t.Model.RequiresRestart ? " " + Loc.T("NeedsRestart") : "");
                    SetLines((StackPanel)g.Children[1], t.Model.Name, detail);
                    status.Text = t.Status ?? m.LastRunTextFor(t.Model);
                    meter.Value = t.Progress;
                    meter.Visibility = Ui.Show(t.Status is "Running" or "Waiting");
                });
            });
        var (list, _) = RowFactory.List(factory, m.Tasks, 6);

        var (bar, summary, meter, buttons) = FooterBar();
        var run = Ui.Pill(Loc.T("RunTasks"), PillKind.White, m.RunCommand, height: 34);
        buttons.Children.Add(run);
        void Update()
        {
            var n = m.Tasks.Count(t => t.IsSelected);
            summary.Text = m.IsRunning ? Loc.T("RunningTasks") : n == 0 ? Loc.T("NothingSelected") : Loc.F("TasksSelected", n);
            meter.Visibility = Ui.Show(m.IsRunning);
            m.RunCommand.NotifyCanExecuteChanged();
        }
        Binder.On(m, [nameof(MaintenanceViewModel.IsRunning), nameof(MaintenanceViewModel.Progress)], () => { meter.Value = m.Progress; Update(); });
        Binder.OnCollection(m.Tasks, () =>
        {
            foreach (var t in m.Tasks)
            {
                t.PropertyChanged -= OnTaskChanged;
                t.PropertyChanged += OnTaskChanged;
            }
            Update();
        });
        void OnTaskChanged(object? s, System.ComponentModel.PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(Selectable<MaintenanceTask>.IsSelected)) Update();
        }
        MessageText(m, nameof(MaintenanceViewModel.Message), () => m.Message);
        return ToolFrame(Loc.T("MaintenanceTitle"), Loc.T("MaintenanceSentence"), list, footer: bar);
    }

    // ---------------- Presets ----------------

    private Grid Presets(PresetsViewModel p)
    {
        var cards = new Grid { ColumnSpacing = 14 };
        var cardButtons = new List<(Button Button, PerformancePreset Preset)>();
        Binder.OnCollection(p.Presets, () =>
        {
            cards.Children.Clear();
            cards.ColumnDefinitions.Clear();
            cardButtons.Clear();
            int i = 0;
            foreach (var preset in p.Presets)
            {
                cards.ColumnDefinitions.Add(new ColumnDefinition { Width = Ui.Star() });
                var s = new StackPanel { Spacing = 8, Padding = new Thickness(18, 16, 18, 16) };
                s.Children.Add(Icons.Create(i == 0 ? "sliders" : i == 1 ? "rocket" : "power", 26, Ui.White(1)));
                s.Children.Add(Ui.Text(preset.Name, 18, 1, semibold: true));
                var d = Ui.Text(preset.Description, 13, 0.78);
                d.TextWrapping = TextWrapping.WrapWholeWords;
                d.TextTrimming = TextTrimming.None;
                s.Children.Add(d);
                s.Children.Add(Ui.Text(Loc.F("ChangesCount", preset.TweakIds.Count) + (preset.RestartAfter ? " · " + Loc.T("NeedsRestart") : ""), 12.5, 0.6));
                var b = Ui.Plain(s, radius: 18);
                b.HorizontalAlignment = HorizontalAlignment.Stretch;
                b.VerticalAlignment = VerticalAlignment.Stretch;
                b.HorizontalContentAlignment = HorizontalAlignment.Left;
                b.VerticalContentAlignment = VerticalAlignment.Top;
                b.BorderThickness = new Thickness(1.5);
                var picked = preset;
                b.Click += (_, _) => p.SelectedPreset = picked;
                cardButtons.Add((b, preset));
                cards.Children.Add(b.At(0, i++));
            }
            Highlight();
        });
        void Highlight()
        {
            foreach (var (b, preset) in cardButtons)
            {
                bool on = p.SelectedPreset?.Id == preset.Id;
                Ui.Style(b, on ? Ui.White(0.18) : Ui.White(0.08), on ? Ui.White(0.22) : Ui.White(0.12), Ui.White(0.1), Ui.White(1), on ? Ui.White(0.85) : Ui.White(0.12));
            }
        }
        Binder.On(p, nameof(PresetsViewModel.SelectedPreset), Highlight);

        var (bar, summary, meter, buttons) = FooterBar();
        var apply = Ui.Pill(Loc.T("ApplyPreset"), PillKind.White, p.ApplyCommand, height: 34);
        buttons.Children.Add(apply);
        Binder.On(p, [nameof(PresetsViewModel.SelectedPreset), nameof(PresetsViewModel.IsApplying), nameof(PresetsViewModel.Progress)], () =>
        {
            summary.Text = p.SelectedPreset is { } sp ? Loc.F("PresetPicked", sp.Name) : Loc.T("PickPreset");
            meter.Visibility = Ui.Show(p.IsApplying);
            meter.Value = p.Progress;
        });
        MessageText(p, nameof(PresetsViewModel.Message), () => p.Message);

        BindConfirm(p, nameof(PresetsViewModel.IsConfirming), () => p.IsConfirming,
            () => Sheets.Confirm(
                Loc.F("ApplyPresetTitle", p.SelectedPreset?.Name ?? ""),
                Loc.T("ApplyPresetBody") + (p.SelectedPreset?.RestartAfter == true ? " " + Loc.T("NeedsRestart") : ""),
                null, Loc.T("ApplyPreset"), () => p.ApplyCommand.Execute(null), () => p.CancelConfirmCommand.Execute(null), icon: "rocket"),
            () => p.CancelConfirmCommand.Execute(null));

        var body = new StackPanel { Spacing = 0 };
        body.Children.Add(cards);
        return ToolFrame(Loc.T("PresetsTitle"), Loc.T("PresetsSentence"), body, footer: bar);
    }
}
