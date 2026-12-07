using System.Collections.ObjectModel;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Spruce.App.Infrastructure;
using Spruce.App.Shell;
using Spruce.Presentation.ViewModels;

namespace Spruce.App.Pages;

/// <summary>
/// Tweaks (mockup 41–43): group list on the left, search and the Expert switch on top, one switch per tweak with its
/// risk, and a bar that collects pending changes (Discard / Apply). Turning Expert mode on, and applying Expert
/// changes, each ask first.
/// </summary>
public sealed partial class TweaksPage(ShellViewModel shell, TweaksViewModel vm, SheetHost sheets) : ModulePage(shell, vm, sheets)
{
    private readonly ObservableCollection<object> _flat = [];

    protected override FrameworkElement CreateOverview()
    {
        // Left: groups.
        var groups = new StackPanel { Spacing = 2, Width = 184 };
        Binder.OnCollection(vm.GroupNames, () =>
        {
            groups.Children.Clear();
            groups.Children.Add(GroupButton(null, Loc.T("AllTweaks")));
            foreach (var g in vm.GroupNames) groups.Children.Add(GroupButton(g, g));
            HighlightGroups(groups);
        });
        Binder.On(vm, nameof(TweaksViewModel.SelectedGroup), () => HighlightGroups(groups));

        // Top: search + Expert switch.
        var search = Ui.SearchBox(Loc.T("SearchTweaks"), 240);
        var setSearch = Ui.TwoWay(search, t => vm.SearchText = t);
        Binder.On(vm, nameof(TweaksViewModel.SearchText), () => setSearch(vm.SearchText));
        var expert = Ui.Switch(Loc.T("ExpertMode"));
        bool sync = false;
        expert.Toggled += (_, _) =>
        {
            if (sync || expert.IsOn == vm.ExpertMode) return;
            vm.ToggleExpertModeCommand.Execute(null);
            Resync();
        };
        void Resync()
        {
            sync = true;
            expert.IsOn = vm.ExpertMode;
            sync = false;
        }
        Binder.On(vm, [nameof(TweaksViewModel.ExpertMode), nameof(TweaksViewModel.IsExpertConfirmOpen)], Resync);
        var expertRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, VerticalAlignment = VerticalAlignment.Center };
        expertRow.Children.Add(Ui.Text(Loc.T("ExpertMode"), 13.5, 0.9));
        expertRow.Children.Add(expert);
        var tools = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 18 };
        tools.Children.Add(expertRow);
        tools.Children.Add(search);

        // Middle: flattened list of group headers and tweak rows (virtualized).
        var factory = new RowFactory(TweakRow, (el, data, b) => BindTweakRow((Grid)el, data, b));
        var (list, _) = RowFactory.List(factory, _flat, 6, new Thickness(0, 0, 10, 0));
        Binder.OnCollection(vm.Groups, Flatten);
        var hidden = Ui.Text("", 12.5, 0.65);
        hidden.Margin = new Thickness(2, 8, 0, 0);
        Binder.On(vm, nameof(TweaksViewModel.HiddenExpertCount), () =>
        {
            hidden.Text = vm.HiddenExpertCount > 0 ? Loc.F("HiddenExpert", vm.HiddenExpertCount) : "";
            hidden.Visibility = Ui.Show(vm.HiddenExpertCount > 0);
        });
        var loading = LoadingView(Loc.T("ReadingSettings"));
        Binder.On(vm, nameof(TweaksViewModel.IsLoading), () => loading.Visibility = Ui.Show(vm.IsLoading));

        var middle = Ui.Rows(Ui.Star(), Ui.Auto);
        middle.Children.Add(list.At(0));
        middle.Children.Add(loading.At(0));
        middle.Children.Add(hidden.At(1));

        var body = Ui.Columns(Ui.Auto, Ui.Star());
        body.ColumnSpacing = 20;
        body.Children.Add(Ui.Scroll(groups).At(0, 0));
        body.Children.Add(middle.At(0, 1));

        // Bottom: pending changes.
        var (bar, summary, meter, buttons) = FooterBar();
        buttons.Children.Add(Ui.Pill(Loc.T("Discard"), PillKind.Ghost, vm.DiscardCommand, height: 34));
        buttons.Children.Add(Ui.Pill(Loc.T("ApplyChanges"), PillKind.White, vm.ApplyCommand, height: 34));
        Binder.On(vm, [nameof(TweaksViewModel.PendingText), nameof(TweaksViewModel.HasPending), nameof(TweaksViewModel.IsApplying), nameof(TweaksViewModel.Progress)], () =>
        {
            summary.Text = vm.PendingText;
            meter.Visibility = Ui.Show(vm.IsApplying);
            meter.Value = vm.Progress;
            bar.Opacity = vm.HasPending || vm.IsApplying ? 1 : 0.6;
        });
        MessageText(vm, nameof(TweaksViewModel.Message), () => vm.Message);

        BindConfirm(vm, nameof(TweaksViewModel.IsExpertConfirmOpen), () => vm.IsExpertConfirmOpen,
            () => SheetHost.Confirm(Loc.T("ExpertModeConfirmTitle"), Loc.T("ExpertModeConfirmBody"), null, Loc.T("TurnOnExpert"),
                () => vm.ConfirmExpertModeCommand.Execute(null), () => vm.CancelExpertModeCommand.Execute(null), danger: true),
            () => vm.CancelExpertModeCommand.Execute(null));
        BindConfirm(vm, nameof(TweaksViewModel.IsApplyConfirmOpen), () => vm.IsApplyConfirmOpen,
            () => SheetHost.Confirm(Loc.T("ExpertConfirmTitle"), Loc.T("TweaksExpertBody"),
                vm.PendingChanges.Where(p => p.IsExpert).Select(p => p.Name), Loc.T("ApplyAnyway"),
                () => vm.ConfirmApplyCommand.Execute(null), () => vm.CancelApplyCommand.Execute(null), danger: true),
            () => vm.CancelApplyCommand.Execute(null));

        var frame = ToolFrame(vm.Descriptor.Title, Loc.T("TweaksSentence"), body, tools, bar);
        frame.Margin = new Thickness(0, -4, 0, 0);
        return frame;
    }

    private void Flatten()
    {
        _flat.Clear();
        foreach (var g in vm.Groups)
        {
            _flat.Add(g.Name);
            foreach (var t in g.Items) _flat.Add(t);
        }
    }

    private Button GroupButton(string? key, string label)
    {
        var b = Ui.Plain(Ui.Text(label, 14, 0.95), radius: 9);
        b.Padding = new Thickness(12, 7, 12, 7);
        b.HorizontalAlignment = HorizontalAlignment.Stretch;
        b.HorizontalContentAlignment = HorizontalAlignment.Left;
        b.Tag = key;
        AutomationProperties.SetName(b, label);
        b.Click += (_, _) => vm.SelectedGroup = key;
        return b;
    }

    private void HighlightGroups(StackPanel groups)
    {
        foreach (var b in groups.Children.OfType<Button>())
        {
            bool on = (b.Tag as string) == vm.SelectedGroup;
            Ui.Style(b, on ? Ui.White(0.16) : Ui.Transparent, on ? Ui.White(0.2) : Ui.White(0.07), Ui.White(0.1), Ui.White(1), Ui.Transparent);
        }
    }

    private static Grid TweakRow()
    {
        var root = new Grid();
        var header = Ui.Text("", 15, 1, semibold: true);
        header.Margin = new Thickness(2, 12, 0, 2);
        root.Children.Add(header);
        var row = RowSurface(Ui.Star(), Ui.Auto, Ui.Auto);
        var texts = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
        texts.Children.Add(Ui.Text("", 14, 1, semibold: true));
        var desc = Ui.Text("", 12.5, 0.72);
        desc.TextWrapping = TextWrapping.WrapWholeWords;
        desc.TextTrimming = TextTrimming.None;
        texts.Children.Add(desc);
        var warn = Ui.Text("", 12.5, 1);
        warn.Foreground = Ui.Warn;
        warn.TextWrapping = TextWrapping.WrapWholeWords;
        texts.Children.Add(warn);
        row.Children.Add(texts.At(0, 0));
        row.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, VerticalAlignment = VerticalAlignment.Center }.At(0, 1));
        row.Children.Add(Ui.Switch().At(0, 2));
        root.Children.Add(row);
        return root;
    }

    private static void BindTweakRow(Grid root, object data, Binder b)
    {
        var header = (TextBlock)root.Children[0];
        var row = (Grid)root.Children[1];
        if (data is string group)
        {
            header.Text = group;
            header.Visibility = Visibility.Visible;
            row.Visibility = Visibility.Collapsed;
            return;
        }
        if (data is not TweakItemViewModel t) return;
        header.Visibility = Visibility.Collapsed;
        row.Visibility = Visibility.Visible;
        var texts = (StackPanel)row.Children[0];
        ((TextBlock)texts.Children[0]).Text = t.Name;
        ((TextBlock)texts.Children[1]).Text = t.Description;
        var warn = (TextBlock)texts.Children[2];
        warn.Text = t.Warning ?? "";
        warn.Visibility = Ui.Show(!string.IsNullOrEmpty(t.Warning));
        var badges = (StackPanel)row.Children[1];
        badges.Children.Clear();
        if (t.IsExpert) badges.Children.Add(Ui.Badge(Loc.T("Expert"), "expert"));
        else if (t.IsModerate) badges.Children.Add(Ui.Badge(Loc.T("Moderate"), "moderate"));
        if (t.RequiresRestart) badges.Children.Add(Ui.Badge(Loc.T("Restart")));
        var pending = Ui.Badge(Loc.T("Pending"), "warn");
        badges.Children.Add(pending);
        var sw = (ToggleSwitch)row.Children[2];
        AutomationProperties.SetName(sw, t.Name);
        BindSwitch(sw, b, t, nameof(TweakItemViewModel.IsOn), () => t.IsOn, v => t.IsOn = v);
        b.On(t, [nameof(TweakItemViewModel.IsPending), nameof(TweakItemViewModel.CanChange)], () =>
        {
            pending.Visibility = Ui.Show(t.IsPending);
            sw.IsEnabled = t.CanChange;
            row.Background = t.IsPending ? Ui.White(0.13) : Ui.White(0.07);
        });
    }
}
