using System.Globalization;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Spruce.App.Controls;
using Spruce.App.Infrastructure;
using Spruce.Presentation.Infrastructure;
using Spruce.Presentation.Models;
using Spruce.Presentation.Services;
using Spruce.Presentation.ViewModels;
using Spruce.Presentation.ViewModels.Tools;

namespace Spruce.App.Pages;

/// <summary>My Tools panels that edit or remove: the hosts file editor, and in Expert mode the registry cleaner and shadow copies.</summary>
public sealed partial class ToolsPage
{
    // ---------------- Hosts file ----------------

    private FrameworkElement HostsPanel(HostsToolViewModel h)
    {
        // Add row: address, host name, Add; the helper's rules are checked as you type.
        var addr = Ui.SearchBox(Loc.T("ToolHostsAddress"), 170);
        var host = Ui.SearchBox(Loc.T("ToolHostsHost"), double.NaN);
        host.HorizontalAlignment = HorizontalAlignment.Stretch;
        var setAddr = Ui.TwoWay(addr, v => h.NewAddress = v);
        var setHost = Ui.TwoWay(host, v => h.NewHost = v);
        var add = Ui.Pill(Loc.T("ToolHostsAdd"), PillKind.White, h.AddCommand, "plus", height: 34);
        host.KeyDown += (_, e) =>
        {
            if (e.Key != global::Windows.System.VirtualKey.Enter || !h.AddCommand.CanExecute(null)) return;
            h.AddCommand.Execute(null);
            e.Handled = true;
        };
        var addError = Ui.Text("", 12.5, 0.9);
        addError.Foreground = Ui.Danger;
        Binder.On(h, [nameof(HostsToolViewModel.NewAddress), nameof(HostsToolViewModel.NewHost), nameof(HostsToolViewModel.NewAddressError), nameof(HostsToolViewModel.NewHostError)], () =>
        {
            setAddr(h.NewAddress);
            setHost(h.NewHost);
            var err = h.NewAddressError ?? h.NewHostError;
            addError.Text = err ?? "";
            addError.Visibility = Ui.Show(err is not null);
        });
        var addRow = Ui.Columns(Ui.Auto, Ui.Star(), Ui.Auto);
        addRow.ColumnSpacing = 10;
        addRow.Children.Add(addr.At(0, 0));
        addRow.Children.Add(host.At(0, 1));
        addRow.Children.Add(add.At(0, 2));
        var addBox = new StackPanel { Spacing = 6 };
        addBox.Children.Add(addRow);
        addBox.Children.Add(addError);

        // The entries.
        var factory = RowFactory.For<Grid, HostsEntryViewModel>(
            () =>
            {
                var g = Ui.Columns(Ui.Auto, Ui.Px(170), Ui.Star(), Ui.Auto);
                g.RowDefinitions.Add(new RowDefinition { Height = Ui.Auto });
                g.RowDefinitions.Add(new RowDefinition { Height = Ui.Auto });
                g.ColumnSpacing = 10;
                g.Padding = new Thickness(10, 6, 8, 6);
                g.CornerRadius = new CornerRadius(12);
                g.Background = Ui.White(0.05);
                g.Children.Add(Ui.Switch().At(0, 0));
                var a = Ui.SearchBox(Loc.T("ToolHostsAddress"), double.NaN);
                a.HorizontalAlignment = HorizontalAlignment.Stretch;
                g.Children.Add(a.At(0, 1));
                var n = Ui.SearchBox(Loc.T("ToolHostsHost"), double.NaN);
                n.HorizontalAlignment = HorizontalAlignment.Stretch;
                g.Children.Add(n.At(0, 2));
                g.Children.Add(Ui.IconButton("x", Loc.T("ToolHostsRemove"), null, 30, 14).At(0, 3));
                var err = Ui.Text("", 12.5, 0.9);
                err.Foreground = Ui.Danger;
                err.Margin = new Thickness(0, 4, 0, 2);
                g.Children.Add(err.At(1, 1, columnSpan: 3));
                return g;
            },
            (g, e, b) =>
            {
                var sw = (ToggleSwitch)g.Children[0];
                AutomationProperties.SetName(sw, Loc.F("ToolHostsEnabled", e.Host));
                BindSwitch(sw, b, e, nameof(HostsEntryViewModel.Enabled), () => e.Enabled, v => e.Enabled = v);
                BindBox((TextBox)g.Children[1], b, e, nameof(HostsEntryViewModel.Address), () => e.Address, v => e.Address = v);
                BindBox((TextBox)g.Children[2], b, e, nameof(HostsEntryViewModel.Host), () => e.Host, v => e.Host = v);
                var remove = (Button)g.Children[3];
                remove.Command = h.RemoveCommand;
                remove.CommandParameter = e;
                AutomationProperties.SetName(remove, Loc.T("ToolHostsRemove") + ", " + e.Host);
                var err = (TextBlock)g.Children[4];
                b.On(e, [nameof(HostsEntryViewModel.Address), nameof(HostsEntryViewModel.Host), nameof(HostsEntryViewModel.HasError)], () =>
                {
                    var text = e.AddressError ?? e.HostError;
                    err.Text = text ?? "";
                    err.Visibility = Ui.Show(text is not null);
                    g.Background = e.HasError ? Ui.Brush("#E5484D", 0.16) : Ui.White(0.05);
                });
                b.On(e, nameof(HostsEntryViewModel.Enabled), () => g.Opacity = e.Enabled ? 1 : 0.62);
            });
        var repeater = RowFactory.Stack(factory, h.Entries, 6);
        var listScroll = Ui.Scroll(repeater);
        listScroll.Padding = new Thickness(0, 0, 10, 0);
        var empty = Para(Loc.T("ToolHostsEmpty"), 13, 0.75);
        // Both: Fill() clears and refills while busy, so an empty file only shows its note once IsBusy goes false.
        void UpdateEmpty() => empty.Visibility = Ui.Show(h.Entries.Count == 0 && !h.IsBusy);
        Binder.OnCollection(h.Entries, UpdateEmpty);
        Binder.On(h, nameof(ToolPanelViewModel.IsBusy), UpdateEmpty);

        var (bar, summary, meter, buttons) = FooterBar();
        meter.Visibility = Visibility.Collapsed;
        buttons.Children.Add(BusyRing(h, () => h.IsBusy));
        buttons.Children.Add(Ui.Pill(Loc.T("ToolHostsRevert"), PillKind.Secondary, h.RevertCommand, height: 34));
        buttons.Children.Add(Ui.Pill(Loc.T("ToolHostsSave"), PillKind.White, h.SaveCommand, height: 34));
        Binder.On(h, [nameof(HostsToolViewModel.SummaryText), nameof(HostsToolViewModel.IsDirty), nameof(HostsToolViewModel.ErrorCount)], () =>
        {
            summary.Text = h.SummaryText;
            summary.Foreground = h.ErrorCount > 0 ? Ui.Danger : Ui.White(0.9);
        });

        BindConfirm(h, nameof(HostsToolViewModel.IsSaveConfirmOpen), () => h.IsSaveConfirmOpen,
            () => Sheets.Confirm(Loc.T("ToolHostsSaveTitle"), Loc.T("ToolHostsSaveBody"), null, Loc.T("ToolHostsSave"),
                () => h.ConfirmSaveCommand.Execute(null), () => h.CancelSaveCommand.Execute(null), icon: "file"),
            () => h.CancelSaveCommand.Execute(null));

        var g = Ui.Rows(Ui.Auto, Ui.Auto, Ui.Star(), Ui.Auto);
        addBox.Margin = new Thickness(0, 0, 0, 12);
        g.Children.Add(addBox.At(0));
        g.Children.Add(empty.At(1));
        g.Children.Add(listScroll.At(2));
        bar.Margin = new Thickness(0, 12, 0, 20);
        g.Children.Add(bar.At(3));
        return g;
    }

    /// <summary>A text box bound two-way to a string on a (possibly recycled) row item.</summary>
    private static void BindBox(TextBox box, Binder b, System.ComponentModel.INotifyPropertyChanged item, string prop, Func<string> get, Action<string> set)
    {
        bool sync = false;
        TextChangedEventHandler h = (_, _) => { if (!sync && box.Text != get()) set(box.Text); };
        b.Hook(() => box.TextChanged += h, () => box.TextChanged -= h);
        b.On(item, prop, () =>
        {
            if (box.Text == get()) return;
            sync = true;
            box.Text = get();
            sync = false;
        });
    }

    // ---------------- Registry cleaner (Expert) ----------------

    private FrameworkElement RegistryPanel(RegistryToolViewModel r)
    {
        var scan = Ui.Pill(Loc.T("Scan"), PillKind.White, r.ScanCommand, "search", height: 34);
        var meter = Ui.Meter(220);
        var ticker = Ui.Text("", 12.5, 0.75);
        ticker.FontFamily = Mono;
        Binder.On(r, [nameof(RegistryToolViewModel.Progress), nameof(RegistryToolViewModel.Ticker), nameof(ToolPanelViewModel.IsBusy)], () =>
        {
            meter.Value = r.Progress;
            meter.Visibility = Ui.Show(r.IsBusy && !r.HasScanned);
            ticker.Text = r.IsBusy ? r.Ticker : "";
        });
        var top = ButtonRow(scan, meter, ticker);
        foreach (var x in top.Children.OfType<FrameworkElement>()) x.VerticalAlignment = VerticalAlignment.Center;
        top.Spacing = 14;

        var result = Para("", 13.5, 0.92);
        result.IsTextSelectionEnabled = true;
        var resultBox = Surface(result);
        Binder.On(r, nameof(RegistryToolViewModel.Result), () =>
        {
            result.Text = r.ResultText ?? "";
            resultBox.Visibility = Ui.Show(r.ResultText is not null);
        });

        var groups = new StackPanel { Spacing = 14 };
        var rows = new Binder();
        Binder.Own(new DisposeLater(() => rows.Dispose()));
        Binder.OnCollection(r.Groups, () =>
        {
            rows.Dispose();
            rows = new Binder();
            groups.Children.Clear();
            foreach (var grp in r.Groups)
            {
                var list = new StackPanel { Spacing = 6 };
                foreach (var item in grp.Items)
                {
                    var row = RowSurface(Ui.Auto, Ui.Star());
                    var check = new RoundCheck(ShellUi);
                    BindCheck(check, rows, item, nameof(Selectable<RegistryIssue>.IsSelected), () => item.IsSelected, v => item.IsSelected = v, item.Model.Title);
                    row.Children.Add(check.At(0, 0));
                    var lines = TwoLines();
                    SetLines(lines, item.Model.Title, item.Model.Detail);
                    ToolTipService.SetToolTip(lines, item.Model.Detail);
                    row.Children.Add(lines.At(0, 1));
                    list.Children.Add(row);
                }
                groups.Children.Add(Section(grp.Name + "  ·  " + Format.Num(grp.Items.Count), list, grp.Detail));
            }
        });

        var (bar, summary, barMeter, buttons) = FooterBar();
        barMeter.Visibility = Visibility.Collapsed;
        var selectAll = Ui.Pill(Loc.T("ToolRegistrySelectAll"), PillKind.Ghost, r.SelectAllCommand, height: 34);
        var fix = Ui.Pill(Loc.T("ToolRegistryFix"), PillKind.Danger, r.FixCommand, height: 34);
        buttons.Children.Add(selectAll);
        buttons.Children.Add(fix);
        Binder.On(r, [nameof(RegistryToolViewModel.SummaryText), nameof(RegistryToolViewModel.SelectedCount), nameof(RegistryToolViewModel.HasScanned)], () =>
        {
            summary.Text = r.SummaryText;
            selectAll.Visibility = Ui.Show(r.HasScanned && r.Groups.Count > 0);
        });

        BindTwoStep(r, nameof(RegistryToolViewModel.Confirm), () => r.Confirm,
            () => Sheets.Confirm(Loc.T("ToolRegistryWarnTitle"), Loc.T("ToolRegistryWarnBody"),
                r.SelectedItems.Select(i => i.Model.Title), Loc.T("ToolsContinue"),
                () => r.ConfirmCommand.Execute(null), () => r.CancelConfirmCommand.Execute(null), danger: true),
            () => Sheets.Confirm(Loc.F("ToolRegistryFinalTitle", r.SelectedCount), Loc.T("ToolRegistryFinalBody"), null, Loc.T("ToolRegistryRemove"),
                () => r.ConfirmCommand.Execute(null), () => r.CancelConfirmCommand.Execute(null), danger: true, icon: "trash"),
            () => r.CancelConfirmCommand.Execute(null));

        var body = new StackPanel { Spacing = 14, Padding = new Thickness(0, 0, 10, 12) };
        body.Children.Add(ExpertStrip());
        body.Children.Add(resultBox);
        body.Children.Add(groups);

        var g = Ui.Rows(Ui.Auto, Ui.Star(), Ui.Auto);
        top.Margin = new Thickness(0, 0, 0, 14);
        g.Children.Add(top.At(0));
        g.Children.Add(Ui.Scroll(body).At(1));
        bar.Margin = new Thickness(0, 12, 0, 20);
        g.Children.Add(bar.At(2));
        return g;
    }

    /// <summary>The red line over an Expert tool.</summary>
    private static Border ExpertStrip()
    {
        var s = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
        s.Children.Add(Icons.Create("warn", 18, Ui.Brush("#FFD0D3")));
        var t = Para(Loc.T("ToolsExpertStrip"), 13, 0.95);
        t.Foreground = Ui.Brush("#FFD0D3");
        t.VerticalAlignment = VerticalAlignment.Center;
        s.Children.Add(t);
        return new Border
        {
            Child = s,
            Background = HighContrast.IsOn ? HighContrast.Window : Ui.Brush("#E5484D", 0.22),
            BorderBrush = HighContrast.IsOn ? HighContrast.WindowText : Ui.Brush("#E5484D", 0.5),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(12),
            Padding = new Thickness(14, 10, 14, 10),
        };
    }

    // ---------------- Shadow copies (Expert) ----------------

    private FrameworkElement ShadowCopiesPanel(ShadowCopiesToolViewModel sc)
    {
        var volumes = new StackPanel { Spacing = 14 };
        Binder.OnCollection(sc.Volumes, () =>
        {
            volumes.Children.Clear();
            foreach (var v in sc.Volumes)
            {
                var list = new StackPanel { Spacing = 6 };
                foreach (var c in v.Copies)
                {
                    var row = RowSurface(Ui.Auto, Ui.Star(), Ui.Auto);
                    row.Children.Add(Icons.Create("clock", 18, Ui.White(0.85)).At(0, 0));
                    var when = c.Created.ToLocalTime();
                    var lines = TwoLines();
                    SetLines(lines, Format.Day(when) + "  " + when.ToString("t", CultureInfo.CurrentCulture), Format.Ago(c.Created, DateTimeOffset.Now));
                    row.Children.Add(lines.At(0, 1));
                    row.Children.Add(Ui.Badge(c.IsNewest ? Loc.T("ToolShadowNewest") : Loc.T("ToolShadowOlder"), c.IsNewest ? "safe" : "info").At(0, 2));
                    list.Children.Add(row);
                }
                volumes.Children.Add(Section(Loc.F("ToolShadowVolume", v.Volume), list));
            }
        });

        var (bar, summary, meter, buttons) = FooterBar();
        meter.Visibility = Visibility.Collapsed;
        buttons.Children.Add(BusyRing(sc, () => sc.IsBusy));
        buttons.Children.Add(Ui.IconButton("refresh", Loc.T("Refresh"), new AsyncAction(sc.LoadAsync), 32, 15));
        buttons.Children.Add(Ui.Pill(Loc.T("ToolShadowDelete"), PillKind.Danger, sc.DeleteOlderCommand, "trash", height: 34));
        Binder.On(sc, [nameof(ShadowCopiesToolViewModel.SummaryText), nameof(ToolPanelViewModel.IsBusy)], () => summary.Text = sc.SummaryText);

        BindTwoStep(sc, nameof(ShadowCopiesToolViewModel.Confirm), () => sc.Confirm,
            () => Sheets.Confirm(Loc.T("ToolShadowWarnTitle"), Loc.T("ToolShadowWarnBody"),
                sc.Volumes.Where(v => v.OlderCount > 0).Select(v => Loc.F("ToolShadowWarnLine", v.Volume, v.OlderCount)), Loc.T("ToolsContinue"),
                () => sc.ConfirmCommand.Execute(null), () => sc.CancelConfirmCommand.Execute(null), danger: true),
            () => Sheets.Confirm(Loc.F("ToolShadowFinalTitle", sc.OlderCount), Loc.T("ToolShadowFinalBody"), null, Loc.T("ToolShadowDeleteNow"),
                () => sc.ConfirmCommand.Execute(null), () => sc.CancelConfirmCommand.Execute(null), danger: true, icon: "trash"),
            () => sc.CancelConfirmCommand.Execute(null));

        var body = new StackPanel { Spacing = 14, Padding = new Thickness(0, 0, 10, 12) };
        body.Children.Add(ExpertStrip());
        body.Children.Add(volumes);
        var g = Ui.Rows(Ui.Star(), Ui.Auto);
        g.Children.Add(Ui.Scroll(body).At(0));
        bar.Margin = new Thickness(0, 12, 0, 20);
        g.Children.Add(bar.At(1));
        return g;
    }
}
