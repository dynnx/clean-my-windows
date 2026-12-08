using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Spruce.App.Controls;
using Spruce.App.Infrastructure;
using Spruce.App.Shell;
using Spruce.Presentation.Models;
using Spruce.Presentation.ViewModels;

namespace Spruce.App.Pages;

/// <summary>Protection: the flow, plus Malware (Microsoft Defender) and Privacy tabs (mockup 11–16).</summary>
public sealed partial class ProtectionPage(ShellViewModel shell, ProtectionViewModel vm, IShellUi shellUi) : ModulePage(shell, vm, shellUi)
{
    protected override FrameworkElement? CreateTab(string key) => key switch
    {
        "malware" => Malware(vm.Malware),
        "privacy" => Privacy(vm.Privacy),
        _ => null,
    };

    // ---------------- Malware ----------------

    private Grid Malware(MalwareViewModel m)
    {
        // Defender status card.
        var shield = new Border { Width = 46, Height = 46, CornerRadius = new CornerRadius(14), Background = Ui.White(0.16), Child = Icons.Create("shield", 26, Ui.White(1)) };
        var status = TwoLines();
        var last = Ui.Text("", 12.5, 0.65);
        var update = Ui.Pill(Loc.T("UpdateDefinitions"), PillKind.Secondary, m.UpdateDefinitionsCommand, "refresh", height: 32);
        var statusTexts = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
        statusTexts.Children.Add(status);
        statusTexts.Children.Add(last);
        var statusGrid = Ui.Columns(Ui.Auto, Ui.Star(), Ui.Auto);
        statusGrid.ColumnSpacing = 14;
        statusGrid.Children.Add(shield.At(0, 0));
        statusGrid.Children.Add(statusTexts.At(0, 1));
        statusGrid.Children.Add(update.At(0, 2));
        update.VerticalAlignment = VerticalAlignment.Center;
        var statusCard = Ui.Card(statusGrid, 16, 0.1, new Thickness(16, 12, 16, 12));
        Binder.On(m, [nameof(MalwareViewModel.Status), nameof(MalwareViewModel.IsUpdating)], () =>
        {
            SetLines(status, m.StatusText, m.DefinitionsText);
            last.Text = m.LastScanText;
            ((TextBlock)status.Children[1]).Foreground = m.DefinitionsOld ? Ui.Warn : Ui.White(0.7);
            Ui.SetPillLabel(update, m.IsUpdating ? Loc.T("Updating") : Loc.T("UpdateDefinitions"));
        });

        // Scan controls.
        var kind = new Segmented();
        kind.SetItems(new (string Key, string Label)[] { (nameof(DefenderScanKind.Quick), Loc.T("QuickScan")), (nameof(DefenderScanKind.Full), Loc.T("FullScan")) });
        kind.SelectionChanged += (_, k) => { if (Enum.TryParse<DefenderScanKind>(k, out var v)) m.ScanKind = v; };
        Binder.On(m, nameof(MalwareViewModel.ScanKind), () => kind.Select(m.ScanKind.ToString()));
        var scan = Ui.Pill(Loc.T("Scan"), PillKind.White, m.ScanCommand, "search", height: 36);
        var stop = Ui.Pill(Loc.T("Stop"), PillKind.Secondary, m.StopCommand, height: 36);
        var meter = Ui.Meter();
        var ticker = Ui.Text("", 12, 0.65);
        ticker.FontFamily = new Microsoft.UI.Xaml.Media.FontFamily("Cascadia Mono, Consolas");
        var result = Ui.Text("", 14, 0.95, semibold: true);
        var controls = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12 };
        controls.Children.Add(kind);
        controls.Children.Add(scan);
        controls.Children.Add(stop);
        var scanBlock = new StackPanel { Spacing = 8, Margin = new Thickness(0, 16, 0, 10) };
        scanBlock.Children.Add(controls);
        scanBlock.Children.Add(meter);
        scanBlock.Children.Add(ticker);
        scanBlock.Children.Add(result);
        Binder.On(m, [nameof(MalwareViewModel.IsScanning), nameof(MalwareViewModel.Progress), nameof(MalwareViewModel.Ticker), nameof(MalwareViewModel.ResultText)], () =>
        {
            scan.Visibility = Ui.Show(!m.IsScanning);
            stop.Visibility = Ui.Show(m.IsScanning);
            kind.IsEnabled = !m.IsScanning;
            meter.Visibility = Ui.Show(m.IsScanning);
            meter.Value = m.Progress;
            ticker.Text = m.IsScanning ? m.Ticker : "";
            ticker.Visibility = Ui.Show(m.IsScanning);
            result.Text = m.ResultText ?? "";
            result.Visibility = Ui.Show(!string.IsNullOrEmpty(m.ResultText));
        });

        // Threats.
        var factory = RowFactory.For<Grid, Selectable<Threat>>(
            () =>
            {
                var g = RowSurface(Ui.Auto, Ui.Auto, Ui.Star(), Ui.Auto);
                g.Children.Add(new RoundCheck(ShellUi).At(0, 0));
                g.Children.Add(new Border { Width = 32, Height = 32, CornerRadius = new CornerRadius(9), Background = Ui.Brush("#E5484D", 0.5), Child = Icons.Create("warn", 18, Ui.White(1)) }.At(0, 1));
                g.Children.Add(TwoLines().At(0, 2));
                g.Children.Add(Ui.Badge("", "expert").At(0, 3));
                return g;
            },
            (g, t, b) =>
            {
                BindCheck((RoundCheck)g.Children[0], b, t, nameof(Selectable<Threat>.IsSelected), () => t.IsSelected, v => t.IsSelected = v, t.Model.Name);
                b.On(t, nameof(Selectable<Threat>.Status), () => SetLines((StackPanel)g.Children[2], t.Model.Name, t.Status ?? t.Model.Path));
                ((TextBlock)((Border)g.Children[3]).Child).Text = t.Model.Severity;
            });
        var (list, _) = RowFactory.List(factory, m.Threats, 6);
        var noThreats = Ui.Text(Loc.T("NoThreats"), 13.5, 0.7);
        noThreats.HorizontalAlignment = HorizontalAlignment.Center;
        noThreats.VerticalAlignment = VerticalAlignment.Center;

        var body = Ui.Rows(Ui.Auto, Ui.Auto, Ui.Star());
        body.Children.Add(statusCard.At(0));
        body.Children.Add(scanBlock.At(1));
        body.Children.Add(list.At(2));
        body.Children.Add(noThreats.At(2));

        var (bar, summary, _, buttons) = FooterBar();
        var remove = Ui.Pill(Loc.T("RemoveThreats"), PillKind.Danger, m.RemoveThreatsCommand, height: 34);
        buttons.Children.Add(remove);
        Binder.OnCollection(m.Threats, () =>
        {
            noThreats.Visibility = Ui.Show(m.Threats.Count == 0 && !m.IsScanning && m.ResultText is not null);
            bar.Visibility = Ui.Show(m.Threats.Count > 0);
            summary.Text = Loc.F("ThreatsFound", m.Threats.Count);
        });
        MessageText(m, nameof(MalwareViewModel.Message), () => m.Message);
        return ToolFrame(Loc.T("MalwareTitle"), Loc.T("MalwareSentence"), body, footer: bar);
    }

    // ---------------- Privacy ----------------

    private Grid Privacy(PrivacyViewModel p)
    {
        var groups = new StackPanel { Spacing = 14 };
        Binder.OnCollection(p.Groups, () =>
        {
            groups.Children.Clear();
            foreach (var group in p.Groups) groups.Children.Add(PrivacyGroupCard(group));
        });

        var (bar, summary, meter, buttons) = FooterBar();
        var apply = Ui.Pill(Loc.T("Protect"), PillKind.White, p.ApplyCommand, "shield", height: 34);
        buttons.Children.Add(apply);
        Binder.On(p, [nameof(PrivacyViewModel.SelectedCount), nameof(PrivacyViewModel.IsBusy), nameof(PrivacyViewModel.Progress)], () =>
        {
            summary.Text = p.SelectedCount == 0 ? Loc.T("NothingSelected") : Loc.F("PrivacySelected", p.SelectedCount);
            meter.Visibility = Ui.Show(p.IsBusy);
            meter.Value = p.Progress;
            Ui.SetPillLabel(apply, p.IsBusy ? Loc.T("Applying") : Loc.T("Protect"));
        });
        MessageText(p, nameof(PrivacyViewModel.Message), () => p.Message);

        BindConfirm(p, nameof(PrivacyViewModel.NeedsExpertConfirm), () => p.NeedsExpertConfirm,
            () => Sheets.Confirm(Loc.T("ExpertConfirmTitle"), Loc.T("PrivacyExpertBody"),
                p.Groups.SelectMany(g => g.Items).Where(i => i.IsExpert && i.IsSelected && !i.IsProtected).Select(i => i.Name),
                Loc.T("ApplyAnyway"), () => p.ApplyCommand.Execute(null), () => p.CancelExpertConfirmCommand.Execute(null), danger: true),
            () => p.CancelExpertConfirmCommand.Execute(null));

        return ToolFrame(Loc.T("PrivacyTitle"), Loc.T("PrivacySentence"), Ui.Scroll(groups), footer: bar);
    }

    private Border PrivacyGroupCard(PrivacyGroup group)
    {
        var s = new StackPanel { Spacing = 4 };
        s.Children.Add(Ui.Text(group.Name, 15, 1, semibold: true));
        foreach (var item in group.Items)
        {
            var g = Ui.Columns(Ui.Auto, Ui.Star(), Ui.Auto);
            g.ColumnSpacing = 12;
            g.Padding = new Thickness(0, 6, 0, 6);
            var check = new RoundCheck(ShellUi);
            BindCheck(check, Binder, item, nameof(PrivacyItemViewModel.IsSelected), () => item.IsSelected, v => { if (!item.IsProtected && item.CanChange) item.IsSelected = v; }, item.Name);
            g.Children.Add(check.At(0, 0));
            var texts = TwoLines(item.Name, item.UnreadNote is { } unread ? item.Description + " " + unread : item.Description);
            ((TextBlock)texts.Children[1]).TextWrapping = TextWrapping.WrapWholeWords;
            g.Children.Add(texts.At(0, 1));
            var badges = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, VerticalAlignment = VerticalAlignment.Center };
            if (item.IsExpert) badges.Children.Add(Ui.Badge(Loc.T("Expert"), "expert"));
            else if (item.Risk == Risk.Moderate) badges.Children.Add(Ui.Badge(Loc.T("Moderate"), "moderate"));
            var done = Ui.Badge(Loc.T("Protected"), "safe");
            badges.Children.Add(done);
            g.Children.Add(badges.At(0, 2));
            Binder.On(item, nameof(PrivacyItemViewModel.IsProtected), () =>
            {
                done.Visibility = Ui.Show(item.IsProtected);
                check.SetEnabled(!item.IsProtected && item.CanChange);
                if (item.IsProtected) check.State = true;
            });
            s.Children.Add(g);
        }
        return Ui.Card(s, 16, 0.1, new Thickness(16, 12, 16, 12));
    }
}
