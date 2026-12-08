using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Spruce.App.Controls;
using Spruce.App.Infrastructure;
using Spruce.App.Shell;
using Spruce.Presentation.Infrastructure;
using Spruce.Presentation.Models;
using Spruce.Presentation.ViewModels;

namespace Spruce.App.Pages;

/// <summary>Applications: the flow, plus Uninstaller, Updater, Built-in apps, Install and Windows features (mockup 22–28).</summary>
public sealed partial class ApplicationsPage(ShellViewModel shell, ApplicationsViewModel vm, IShellUi shellUi) : ModulePage(shell, vm, shellUi)
{
    /// <summary>Result cards open the matching tool (card key = tab key).</summary>
    protected override FlowOptions FlowOptions() => new() { ArtKey = vm.Descriptor.ArtKey, OnReview = key => vm.OpenToolCommand.Execute(key) };

    protected override FrameworkElement? CreateTab(string key) => key switch
    {
        "uninstaller" => Uninstaller(vm.Uninstaller),
        "updater" => Updater(vm.Updater),
        "builtin" => BuiltIn(vm.BuiltIn),
        "install" => Install(vm.Install),
        "features" => Features(vm.Features),
        _ => null,
    };

    // ---------------- Uninstaller ----------------

    private Grid Uninstaller(UninstallerViewModel u)
    {
        var search = Ui.SearchBox(Loc.T("SearchApps"), 220);
        var setSearch = Ui.TwoWay(search, t => u.SearchText = t);
        Binder.On(u, nameof(UninstallerViewModel.SearchText), () => setSearch(u.SearchText));
        var sort = new Segmented();
        sort.SetItems(new (string Key, string Label)[] { (nameof(AppSort.Name), Loc.T("SortName")), (nameof(AppSort.Size), Loc.T("SortSize")), (nameof(AppSort.LastUsed), Loc.T("SortLastUsed")) });
        sort.SelectionChanged += (_, k) => { if (Enum.TryParse<AppSort>(k, out var v)) u.Sort = v; };
        Binder.On(u, nameof(UninstallerViewModel.Sort), () => sort.Select(u.Sort.ToString()));
        var tools = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
        tools.Children.Add(sort);
        tools.Children.Add(search);

        var factory = RowFactory.For<Button, InstalledApp>(
            () =>
            {
                var g = Ui.Columns(Ui.Auto, Ui.Star(), Ui.Auto);
                g.ColumnSpacing = 12;
                g.Children.Add(new Border().At(0, 0));
                g.Children.Add(TwoLines().At(0, 1));
                var size = Ui.Text("", 13, 0.85);
                size.VerticalAlignment = VerticalAlignment.Center;
                g.Children.Add(size.At(0, 2));
                var b = Ui.Plain(g, radius: 12);
                b.Padding = new Thickness(10, 7, 14, 7);
                b.HorizontalAlignment = HorizontalAlignment.Stretch;
                b.HorizontalContentAlignment = HorizontalAlignment.Stretch;
                return b;
            },
            (b, app, binder) =>
            {
                var g = (Grid)b.Content;
                ((Border)g.Children[0]).Child = Ui.Tile(app.IconKey, app.Name, 32, app.Name);
                SetLines((StackPanel)g.Children[1], app.Name, $"{app.Publisher} · {app.Version}");
                ((TextBlock)g.Children[2]).Text = Format.Bytes(app.SizeBytes);
                AutomationProperties.SetName(b, app.Name);
                RoutedEventHandler click = (_, _) => { u.SelectedApp = app; ShellUi.PlaySound(SoundEvent.Select); };
                binder.Hook(() => b.Click += click, () => b.Click -= click);
                binder.On(u, nameof(UninstallerViewModel.SelectedApp), () =>
                {
                    bool on = u.SelectedApp == app;
                    Ui.Style(b, on ? Ui.White(0.18) : Ui.White(0.06), on ? Ui.White(0.22) : Ui.White(0.11), Ui.White(0.08), Ui.White(1), on ? Ui.White(0.3) : Ui.Transparent);
                    b.BorderThickness = new Thickness(on ? 1 : 0);
                });
            });
        var (list, _) = RowFactory.List(factory, u.VisibleApps, 4);

        // Detail pane: the picked app + its leftovers.
        var detailHead = TwoLines();
        var detailSize = Ui.Text("", 13, 0.75);
        var leftoverFactory = RowFactory.For<Grid, Selectable<AppLeftover>>(
            () =>
            {
                var g = RowSurface(Ui.Auto, Ui.Star(), Ui.Auto);
                g.MinHeight = 44;
                g.Children.Add(new RoundCheck(ShellUi).At(0, 0));
                g.Children.Add(TwoLines().At(0, 1));
                g.Children.Add(Ui.Text("", 12.5, 0.8).At(0, 2));
                return g;
            },
            (g, l, b) =>
            {
                BindCheck((RoundCheck)g.Children[0], b, l, nameof(Selectable<AppLeftover>.IsSelected), () => l.IsSelected, v => l.IsSelected = v, l.Model.Path);
                // A leftover the delete guard refuses: greyed, no check, the reason as tooltip and description.
                RowState.Block(g, (RoundCheck)g.Children[0], l.Model.NotRemovableReason);
                SetLines((StackPanel)g.Children[1], l.Model.Kind, l.Model.Path);
                var size = (TextBlock)g.Children[2];
                size.Text = Format.Bytes(l.Model.SizeBytes);
                size.VerticalAlignment = VerticalAlignment.Center;
            });
        var (leftovers, _) = RowFactory.List(leftoverFactory, u.Leftovers, 4);
        var uninstall = Ui.Pill(Loc.T("Uninstall"), PillKind.Danger, u.UninstallCommand, "trash", height: 34);
        var meter = Ui.Meter();
        var detail = Ui.Rows(Ui.Auto, Ui.Auto, Ui.Star(), Ui.Auto);
        detail.RowSpacing = 8;
        var headStack = new StackPanel { Spacing = 4 };
        headStack.Children.Add(detailHead);
        headStack.Children.Add(detailSize);
        detail.Children.Add(headStack.At(0));
        detail.Children.Add(Ui.Text(Loc.T("Leftovers"), 13.5, 0.9, semibold: true).At(1));
        detail.Children.Add(leftovers.At(2));
        var actions = new StackPanel { Spacing = 8 };
        actions.Children.Add(meter);
        actions.Children.Add(uninstall);
        detail.Children.Add(actions.At(3));
        var pick = Ui.Text(Loc.T("PickAnApp"), 13.5, 0.7);
        pick.HorizontalAlignment = HorizontalAlignment.Center;
        pick.VerticalAlignment = VerticalAlignment.Center;
        var detailCard = new Grid();
        detailCard.Children.Add(Ui.Card(detail, 18, 0.1, new Thickness(16)));
        detailCard.Children.Add(pick);
        Binder.On(u, [nameof(UninstallerViewModel.SelectedApp), nameof(UninstallerViewModel.LeftoverText), nameof(UninstallerViewModel.IsBusy), nameof(UninstallerViewModel.Progress)], () =>
        {
            var app = u.SelectedApp;
            detail.Visibility = Ui.Show(app is not null);
            pick.Visibility = Ui.Show(app is null);
            if (app is null) return;
            SetLines(detailHead, app.Name, app.Publisher);
            detailSize.Text = $"{u.SelectedSizeText} · {u.SelectedLastUsedText} · {Loc.F("LeftoversSize", u.LeftoverText)}";
            meter.Visibility = Ui.Show(u.IsBusy);
            meter.Value = u.Progress;
        });

        var body = Ui.Columns(Ui.Star(1.3), Ui.Star());
        body.ColumnSpacing = 18;
        body.Children.Add(list.At(0, 0));
        body.Children.Add(detailCard.At(0, 1));
        var loading = LoadingView(Loc.T("Loading"));
        body.Children.Add(loading.At(0, 0));
        Binder.On(u, nameof(UninstallerViewModel.IsLoading), () => loading.Visibility = Ui.Show(u.IsLoading));
        var total = Ui.Text("", 12.5, 0.7);
        total.Margin = new Thickness(2, 10, 0, 0);
        Binder.On(u, nameof(UninstallerViewModel.TotalText), () => total.Text = u.TotalText);
        MessageText(u, nameof(UninstallerViewModel.Message), () => u.Message);
        return ToolFrame(Loc.T("UninstallerTitle"), Loc.T("UninstallerSentence"), body, tools, total);
    }

    // ---------------- Updater ----------------

    private Grid Updater(UpdaterViewModel up)
    {
        var factory = RowFactory.For<Grid, Selectable<AppUpdate>>(
            () =>
            {
                var g = RowSurface(Ui.Auto, Ui.Auto, Ui.Star(), Ui.Auto);
                g.Children.Add(new RoundCheck(ShellUi).At(0, 0));
                g.Children.Add(new Border().At(0, 1));
                g.Children.Add(TwoLines().At(0, 2));
                var right = new StackPanel { Spacing = 4, Width = 140, VerticalAlignment = VerticalAlignment.Center };
                right.Children.Add(Ui.Text("", 12.5, 0.8));
                right.Children.Add(Ui.Meter(140));
                g.Children.Add(right.At(0, 3));
                return g;
            },
            (g, row, b) =>
            {
                var m = row.Model;
                BindCheck((RoundCheck)g.Children[0], b, row, nameof(Selectable<AppUpdate>.IsSelected), () => row.IsSelected, v => row.IsSelected = v, m.Name);
                ((Border)g.Children[1]).Child = Ui.Tile(null, m.Name, 32, m.Name);
                SetLines((StackPanel)g.Children[2], m.Name, $"{m.Publisher} · {m.FromVersion} → {m.ToVersion}");
                var right = (StackPanel)g.Children[3];
                b.On(row, [nameof(Selectable<AppUpdate>.Status), nameof(Selectable<AppUpdate>.Progress)], () =>
                {
                    ((TextBlock)right.Children[0]).Text = row.Status ?? Format.Bytes(m.DownloadBytes);
                    var meter = (ProgressBar)right.Children[1];
                    meter.Value = row.Progress;
                    meter.Visibility = Ui.Show(row.Progress > 0 && row.Progress < 1);
                });
            });
        var (list, _) = RowFactory.List(factory, up.Updates, 6);
        var (bar, summary, _, buttons) = FooterBar();
        buttons.Children.Add(Ui.Pill(Loc.T("UpdateSelected"), PillKind.Secondary, up.UpdateSelectedCommand, height: 34));
        buttons.Children.Add(Ui.Pill(Loc.T("UpdateAll"), PillKind.White, up.UpdateAllCommand, height: 34));
        Binder.On(up, [nameof(UpdaterViewModel.SummaryText), nameof(UpdaterViewModel.SelectedCount)], () =>
            summary.Text = up.SelectedCount > 0 ? $"{up.SummaryText} · {Loc.F("NSelected", up.SelectedCount)}" : up.SummaryText);
        var loading = LoadingView(Loc.T("CheckingUpdates"));
        var body = new Grid();
        body.Children.Add(list);
        body.Children.Add(loading);
        Binder.On(up, nameof(UpdaterViewModel.IsLoading), () => loading.Visibility = Ui.Show(up.IsLoading));
        MessageText(up, nameof(UpdaterViewModel.Message), () => up.Message);
        return ToolFrame(Loc.T("UpdaterTitle"), Loc.T("UpdaterSentence"), body, footer: bar);
    }

    // ---------------- Built-in apps ----------------

    private Grid BuiltIn(BuiltInAppsViewModel bi)
    {
        var factory = RowFactory.For<Grid, Selectable<BuiltInApp>>(
            () =>
            {
                var g = RowSurface(Ui.Auto, Ui.Auto, Ui.Star(), Ui.Auto, Ui.Auto);
                g.Children.Add(new RoundCheck(ShellUi).At(0, 0));
                g.Children.Add(new Border().At(0, 1));
                g.Children.Add(TwoLines().At(0, 2));
                g.Children.Add(Ui.Badge(Loc.T("Suggested"), "safe").At(0, 3));
                g.Children.Add(Ui.Pill(Loc.T("Reinstall"), PillKind.Secondary, height: 28).At(0, 4));
                return g;
            },
            (g, row, b) =>
            {
                var m = row.Model;
                var check = (RoundCheck)g.Children[0];
                BindCheck(check, b, row, nameof(Selectable<BuiltInApp>.IsSelected), () => row.IsSelected, v => { if (row.Model.Installed) row.IsSelected = v; }, m.Name);
                ((Border)g.Children[1]).Child = Ui.Tile(null, m.Name, 32, m.PackageName);
                var reinstall = (Button)g.Children[4];
                reinstall.Command = bi.ReinstallCommand;
                reinstall.CommandParameter = row;
                b.On(row, [nameof(Selectable<BuiltInApp>.Model), nameof(Selectable<BuiltInApp>.Status)], () =>
                {
                    var model = row.Model;
                    SetLines((StackPanel)g.Children[2], model.Name, row.Status ?? model.Description);
                    g.Children[3].Visibility = Ui.Show(model.Recommended && model.Installed);
                    reinstall.Visibility = Ui.Show(!model.Installed);
                    check.SetEnabled(model.Installed);
                    g.Opacity = model.Installed ? 1 : 0.7;
                });
            });
        var (list, _) = RowFactory.List(factory, bi.Apps, 6);
        var (bar, summary, meter, buttons) = FooterBar();
        buttons.Children.Add(Ui.Pill(Loc.T("RemoveSelected"), PillKind.Danger, bi.RemoveSelectedCommand, height: 34));
        Binder.On(bi, [nameof(BuiltInAppsViewModel.SelectedCount), nameof(BuiltInAppsViewModel.IsBusy), nameof(BuiltInAppsViewModel.Progress)], () =>
        {
            summary.Text = bi.SelectedCount == 0 ? Loc.T("NothingSelected") : Loc.F("AppsSelected", bi.SelectedCount);
            meter.Visibility = Ui.Show(bi.IsBusy);
            meter.Value = bi.Progress;
        });
        MessageText(bi, nameof(BuiltInAppsViewModel.Message), () => bi.Message);
        return ToolFrame(Loc.T("BuiltInTitle"), Loc.T("BuiltInSentence"), list, footer: bar);
    }

    // ---------------- Install ----------------

    private Grid Install(InstallViewModel inst)
    {
        var search = Ui.SearchBox(Loc.T("SearchCatalog"), 240);
        var setSearch = Ui.TwoWay(search, t => inst.SearchText = t);
        Binder.On(inst, nameof(InstallViewModel.SearchText), () => setSearch(inst.SearchText));

        var presets = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Margin = new Thickness(0, 0, 0, 12) };
        Binder.OnCollection(inst.Presets, () =>
        {
            presets.Children.Clear();
            foreach (var p in inst.Presets)
            {
                var b = Ui.Pill(p.Name, PillKind.Secondary, inst.ApplyPresetCommand, null, p, 30);
                ToolTipService.SetToolTip(b, p.Description);
                presets.Children.Add(b);
            }
            if (inst.Presets.Count > 0) presets.Children.Add(Ui.Pill(Loc.T("ClearSelection"), PillKind.Ghost, inst.ClearSelectionCommand, height: 30));
        });

        var categories = new StackPanel { Spacing = 14 };
        Binder.OnCollection(inst.Categories, () =>
        {
            categories.Children.Clear();
            foreach (var cat in inst.Categories)
            {
                var s = new StackPanel { Spacing = 4 };
                s.Children.Add(Ui.Text(cat.Name, 15, 1, semibold: true));
                var grid = new VariableSizedWrapGrid { Orientation = Orientation.Horizontal, ItemWidth = 300, ItemHeight = 60 };
                foreach (var a in cat.Apps) grid.Children.Add(CatalogTile(a));
                s.Children.Add(grid);
                categories.Children.Add(Ui.Card(s, 16, 0.08, new Thickness(14, 10, 14, 10)));
            }
        });

        var body = Ui.Rows(Ui.Auto, Ui.Star());
        body.Children.Add(presets.At(0));
        body.Children.Add(Ui.Scroll(categories).At(1));
        var (bar, summary, _, buttons) = FooterBar();
        buttons.Children.Add(Ui.Pill(Loc.T("InstallSelected"), PillKind.White, inst.InstallSelectedCommand, "download", height: 34));
        Binder.On(inst, [nameof(InstallViewModel.SelectedCount), nameof(InstallViewModel.IsBusy)], () =>
            summary.Text = inst.IsBusy ? Loc.T("Installing") : inst.SelectedCount == 0 ? Loc.T("TickAppsOrPreset") : Loc.F("AppsSelected", inst.SelectedCount));
        MessageText(inst, nameof(InstallViewModel.Message), () => inst.Message);
        return ToolFrame(Loc.T("InstallTitle"), Loc.T("InstallSentence"), body, search, bar);
    }

    private Grid CatalogTile(Selectable<CatalogApp> a)
    {
        var g = Ui.Columns(Ui.Auto, Ui.Auto, Ui.Star());
        g.ColumnSpacing = 10;
        g.Padding = new Thickness(0, 4, 10, 4);
        var check = new RoundCheck(ShellUi);
        BindCheck(check, Binder, a, nameof(Selectable<CatalogApp>.IsSelected), () => a.IsSelected, v => { if (!a.Model.Installed) a.IsSelected = v; }, a.Model.Name);
        g.Children.Add(check.At(0, 0));
        g.Children.Add(Ui.Tile(null, a.Model.Name, 30, a.Model.WingetId).At(0, 1));
        var lines = TwoLines();
        g.Children.Add(lines.At(0, 2));
        Binder.On(a, [nameof(Selectable<CatalogApp>.Model), nameof(Selectable<CatalogApp>.Status)], () =>
        {
            SetLines(lines, a.Model.Name, a.Status ?? (a.Model.Installed ? Loc.T("Installed") : a.Model.Description));
            check.SetEnabled(!a.Model.Installed);
            if (a.Model.Installed) check.State = true;
        });
        return g;
    }

    // ---------------- Windows features ----------------

    private Grid Features(FeaturesViewModel f)
    {
        var factory = RowFactory.For<Grid, FeatureViewModel>(
            () =>
            {
                var g = RowSurface(Ui.Star(), Ui.Auto, Ui.Auto);
                g.Children.Add(TwoLines().At(0, 0));
                g.Children.Add(Ui.Badge(Loc.T("Pending"), "moderate").At(0, 1));
                g.Children.Add(Ui.Switch().At(0, 2));
                return g;
            },
            (g, feat, b) =>
            {
                var lines = (StackPanel)g.Children[0];
                SetLines(lines, feat.Name, feat.Description + (feat.Model.RequiresRestart ? " " + Loc.T("NeedsRestart") : "")
                    + (feat.UnreadNote is { } unread ? " " + unread : ""));
                ((TextBlock)lines.Children[1]).TextWrapping = TextWrapping.WrapWholeWords;
                var sw = (ToggleSwitch)g.Children[2];
                AutomationProperties.SetName(sw, feat.Name);
                sw.IsEnabled = feat.CanChange; // a feature that couldn't be read can't be switched
                RowState.Block(g, null, feat.UnreadNote);
                BindSwitch(sw, b, feat, nameof(FeatureViewModel.IsEnabled), () => feat.IsEnabled, v => feat.IsEnabled = v);
                b.On(feat, nameof(FeatureViewModel.IsPending), () => g.Children[1].Visibility = Ui.Show(feat.IsPending));
            });
        var (list, _) = RowFactory.List(factory, f.Features, 6);
        var (bar, summary, meter, buttons) = FooterBar();
        buttons.Children.Add(Ui.Pill(Loc.T("Discard"), PillKind.Ghost, f.DiscardCommand, height: 34));
        buttons.Children.Add(Ui.Pill(Loc.T("ApplyChanges"), PillKind.White, f.ApplyCommand, height: 34));
        Binder.On(f, [nameof(FeaturesViewModel.PendingCount), nameof(FeaturesViewModel.IsBusy), nameof(FeaturesViewModel.Progress)], () =>
        {
            summary.Text = f.PendingCount == 0 ? Loc.T("NoChanges") : Loc.F("ChangesToApply", f.PendingCount);
            meter.Visibility = Ui.Show(f.IsBusy);
            meter.Value = f.Progress;
        });
        MessageText(f, nameof(FeaturesViewModel.Message), () => f.Message);
        return ToolFrame(Loc.T("FeaturesTitle"), Loc.T("FeaturesSentence"), list, footer: bar);
    }
}
