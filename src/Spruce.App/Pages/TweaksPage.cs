using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Spruce.App.Controls;
using Spruce.App.Infrastructure;
using Spruce.App.Shell;
using Spruce.Presentation.ViewModels;

namespace Spruce.App.Pages;

/// <summary>
/// Tweaks in the CleanMyMac flow, like every other module: the landing (art, title, three feature rows, the round
/// Scan button) → a scan that reads every setting → results ("7 recommended changes", one card per area, Apply or
/// Review) → <see cref="TweakReviewPane"/> (groups on the left, switches on the right, Apply n) → apply → done.
/// Turning Expert mode on, and applying Expert changes, each ask first. Tweaks opens from its card in My Tools (owner
/// 2026-12-08), so the landing has a small "‹ My Tools" pill top left (where "Start over" sits in the later states).
/// </summary>
public sealed partial class TweaksPage(ShellViewModel shell, TweaksViewModel vm, IShellUi shellUi) : ModulePage(shell, vm, shellUi)
{
    protected override FlowOptions FlowOptions() => new()
    {
        ArtKey = vm.Descriptor.ArtKey,
        OnReview = key => vm.OpenReviewCommand.Execute(key),
        Primary = vm.FlowPrimaryCommand,
        ResultsExtra = ReviewAllLink(),
    };

    /// <summary>The review pane sits over the flow (as the standard review does) and replaces it while open.</summary>
    protected override FrameworkElement WrapFlow(ModuleFlowControl flow)
    {
        var layer = new Grid { Visibility = Visibility.Collapsed };
        TweakReviewPane? review = null;
        Binder.On(vm, nameof(TweaksViewModel.IsReviewOpen), () =>
        {
            if (vm.IsReviewOpen)
            {
                if (review is null)
                {
                    review = new TweakReviewPane(vm);
                    layer.Children.Add(review);
                }
                flow.Visibility = Visibility.Collapsed;
                layer.Visibility = Visibility.Visible;
                Motion.SlideIn(layer, 18, 360);
            }
            else if (layer.Visibility == Visibility.Visible)
            {
                layer.Visibility = Visibility.Collapsed;
                flow.Visibility = Visibility.Visible;
                Motion.SlideIn(flow, 10, 300);
            }
        });

        MessageText(vm, nameof(TweaksViewModel.Message), () => vm.Message);
        BindConfirm(vm, nameof(TweaksViewModel.IsExpertConfirmOpen), () => vm.IsExpertConfirmOpen,
            () => Sheets.Confirm(Loc.T("ExpertModeConfirmTitle"), Loc.T("ExpertModeConfirmBody"), null, Loc.T("TurnOnExpert"),
                () => vm.ConfirmExpertModeCommand.Execute(null), () => vm.CancelExpertModeCommand.Execute(null), danger: true),
            () => vm.CancelExpertModeCommand.Execute(null));
        BindConfirm(vm, nameof(TweaksViewModel.IsApplyConfirmOpen), () => vm.IsApplyConfirmOpen,
            () => Sheets.Confirm(Loc.T("ExpertConfirmTitle"), Loc.T("TweaksExpertBody"),
                vm.PendingChanges.Where(p => p.IsExpert).Select(p => p.Name), Loc.T("ApplyAnyway"),
                () => vm.ConfirmApplyCommand.Execute(null), () => vm.CancelApplyCommand.Execute(null), danger: true),
            () => vm.CancelApplyCommand.Execute(null));

        var root = new Grid();
        root.Children.Add(flow);
        root.Children.Add(layer);
        root.Children.Add(BackToTools());
        return root;
    }

    /// <summary>"‹ My Tools", top left, on the landing only: Start over takes the spot once a scan has run, and the
    /// review pane has its own Back.</summary>
    private Button BackToTools()
    {
        var back = Ui.Pill(Loc.T("ModuleTools"), PillKind.Ghost, Shell.BackToToolsCommand, "chevL", height: 32);
        back.HorizontalAlignment = HorizontalAlignment.Left;
        back.VerticalAlignment = VerticalAlignment.Top;
        back.Margin = new Thickness(24, 4, 0, 0);
        AutomationProperties.SetName(back, Loc.T("BackToTools"));
        ToolTipService.SetToolTip(back, Loc.T("BackToTools"));
        var flow = vm.Flow!;
        Binder.On(flow, nameof(ModuleFlowViewModel.State), Apply);
        Binder.On(vm, nameof(TweaksViewModel.IsReviewOpen), Apply);
        void Apply() => back.Visibility = Ui.Show(flow.State == FlowState.Idle && !vm.IsReviewOpen);
        return back;
    }

    /// <summary>Under the result cards: "Review all settings", for when no card is the place to start.</summary>
    private Button ReviewAllLink()
    {
        var link = Ui.Pill(Loc.T("ReviewAllSettings"), PillKind.Secondary, vm.OpenReviewCommand, height: 32);
        link.HorizontalAlignment = HorizontalAlignment.Center;
        return link;
    }
}
