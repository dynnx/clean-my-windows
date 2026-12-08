using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Spruce.App.Infrastructure;
using Spruce.Presentation.ViewModels;

namespace Spruce.App.Shell;

/// <summary>
/// "The helper isn't running: changes that need administrator rights are off" (POLISH_PLAN 0.13; with --demo, "Showing
/// example data"): a quiet glass strip across the top of every page while the helper is missing, with the button that
/// says what's needed (Install helper, Start helper, Repair helper; Restart Clean My Windows once the helper answers but
/// this run can't use it). It follows the notice live and goes away when the helper comes up. It takes its own row, so pages move down under it rather than being covered.
/// The screenshot tour hides it (HelperNoticeViewModel.IsHidden).
/// </summary>
public sealed partial class HelperStrip : UserControl
{
    private readonly Binder _binder = new();

    public HelperStrip(HelperNoticeViewModel vm)
    {
        var tile = new Border
        {
            Width = 24,
            Height = 24,
            CornerRadius = new CornerRadius(7),
            Background = Ui.Brush("#F5A524", 0.9),
            VerticalAlignment = VerticalAlignment.Center,
        };
        var glyph = Icons.Create("info", 14, Ui.White(1), 1.9);
        glyph.HorizontalAlignment = HorizontalAlignment.Center;
        glyph.VerticalAlignment = VerticalAlignment.Center;
        tile.Child = glyph;

        var text = new TextBlock
        {
            Text = vm.StripText,
            FontSize = 13.5,
            FontWeight = FontWeights.SemiBold,
            Foreground = Ui.White(0.96),
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
        };
        ToolTipService.SetToolTip(text, vm.StripText);

        var action = Ui.Pill(vm.ActionLabel, PillKind.White, vm.ExplainCommand, height: 28);
        action.Padding = new Thickness(14, 0, 14, 0);
        action.VerticalAlignment = VerticalAlignment.Center;

        var row = Ui.Columns(Ui.Auto, Ui.Star(), Ui.Auto);
        row.ColumnSpacing = 12;
        row.Children.Add(tile.At(0, 0));
        row.Children.Add(text.At(0, 1));
        row.Children.Add(action.At(0, 2));

        Content = new Border
        {
            Child = row,
            Background = Ui.White(0.10),
            BorderBrush = Ui.White(0.14),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(12),
            Padding = new Thickness(10, 6, 6, 6),
        };
        Margin = new Thickness(16, 2, 20, 8);
        AutomationProperties.SetName(this, vm.StripText);
        AutomationProperties.SetLandmarkType(this, Microsoft.UI.Xaml.Automation.Peers.AutomationLandmarkType.Custom);

        // The notice is live: the app re-checks the helper, so the issue (and with it the text) can change mid-run.
        _binder.On(vm, [nameof(HelperNoticeViewModel.ShowStrip), nameof(HelperNoticeViewModel.StripText), nameof(HelperNoticeViewModel.ActionLabel)], () =>
        {
            Visibility = Ui.Show(vm.ShowStrip);
            text.Text = vm.StripText;
            ToolTipService.SetToolTip(text, vm.StripText);
            AutomationProperties.SetName(this, vm.StripText);
            Ui.SetPillLabel(action, vm.ActionLabel);
        });
    }
}

/// <summary>
/// The sheet behind the strip's button and the blocked Clean / Run buttons: what is missing, what it means, and what
/// the app can do about it (start the stopped service, check again). When it can't do anything (the helper isn't
/// installed: there is no installer to run from here yet) it only explains. After a successful start it offers a
/// restart, which brings the real services in.
/// </summary>
public static class HelperSheet
{
    public static Border Create(HelperNoticeViewModel vm, SheetHost sheets)
    {
        var binder = new Binder();
        var stack = new StackPanel { Spacing = 12, Width = 460 };

        var head = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12 };
        var tile = new Border { Width = 40, Height = 40, CornerRadius = new CornerRadius(12), Background = Ui.White(0.16) };
        head.Children.Add(tile);
        var title = new TextBlock { FontSize = 20, FontWeight = FontWeights.SemiBold, Foreground = Ui.White(1), VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.WrapWholeWords, MaxWidth = 390 };
        head.Children.Add(title);
        stack.Children.Add(head);

        var body = Ui.Text("", 14, 0.82);
        body.TextWrapping = TextWrapping.WrapWholeWords;
        body.TextTrimming = TextTrimming.None;
        stack.Children.Add(body);

        var outcome = Ui.Text("", 13, 0.9);
        outcome.TextWrapping = TextWrapping.WrapWholeWords;
        outcome.TextTrimming = TextTrimming.None;
        var outcomeBox = new Border { Child = outcome, Background = Ui.Black(0.18), CornerRadius = new CornerRadius(12), Padding = new Thickness(14, 10, 14, 10) };
        stack.Children.Add(outcomeBox);

        var busy = new ProgressRing { IsActive = false, Width = 20, Height = 20, Foreground = Ui.White(0.9), VerticalAlignment = VerticalAlignment.Center };
        var close = Ui.Pill(Loc.T("Close"), PillKind.Secondary, vm.CloseExplainCommand);
        var repair = Ui.Pill(vm.ActionLabel, PillKind.White, vm.RepairCommand);
        var restart = Ui.Pill(Loc.T("RestartApp"), PillKind.White, vm.RestartCommand);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 8, 0, 0) };
        buttons.Children.Add(busy);
        buttons.Children.Add(close);
        buttons.Children.Add(repair);
        buttons.Children.Add(restart);
        stack.Children.Add(buttons);

        binder.On(vm, [nameof(HelperNoticeViewModel.Fixed), nameof(HelperNoticeViewModel.IsRepairing), nameof(HelperNoticeViewModel.Outcome),
            nameof(HelperNoticeViewModel.CanRestart), nameof(HelperNoticeViewModel.ExplainTitle), nameof(HelperNoticeViewModel.ExplainBody),
            nameof(HelperNoticeViewModel.CanRepair), nameof(HelperNoticeViewModel.ActionLabel)], () =>
        {
            title.Text = vm.ExplainTitle;
            Ui.SetPillLabel(repair, vm.ActionLabel);
            body.Text = vm.ExplainBody;
            outcome.Text = vm.Outcome ?? "";
            outcomeBox.Visibility = Ui.Show(!string.IsNullOrEmpty(vm.Outcome) && !vm.Fixed);
            busy.IsActive = vm.IsRepairing;
            busy.Visibility = Ui.Show(vm.IsRepairing);
            repair.Visibility = Ui.Show(vm.CanRepair && !vm.Fixed);
            repair.IsEnabled = !vm.IsRepairing;
            restart.Visibility = Ui.Show(vm.CanRestart);
            Ui.SetPillLabel(close, vm.CanRepair || vm.Fixed ? Loc.T("NotNow") : Loc.T("Close"));
            var icon = Icons.Create(vm.Fixed ? "check" : "info", 22, Ui.White(1));
            icon.HorizontalAlignment = HorizontalAlignment.Center;
            icon.VerticalAlignment = VerticalAlignment.Center;
            tile.Child = icon;
        });

        var panel = sheets.Panel(stack);
        SheetHost.SetInitialFocus(panel, vm.CanRepair ? repair : close);
        return panel;
    }
}
