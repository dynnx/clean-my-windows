using Microsoft.UI.Xaml;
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
/// Turning Expert mode on, and applying Expert changes, each ask first.
/// </summary>
public sealed partial class TweaksPage(ShellViewModel shell, TweaksViewModel vm, SheetHost sheets) : ModulePage(shell, vm, sheets)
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
            () => SheetHost.Confirm(Loc.T("ExpertModeConfirmTitle"), Loc.T("ExpertModeConfirmBody"), null, Loc.T("TurnOnExpert"),
                () => vm.ConfirmExpertModeCommand.Execute(null), () => vm.CancelExpertModeCommand.Execute(null), danger: true),
            () => vm.CancelExpertModeCommand.Execute(null));
        BindConfirm(vm, nameof(TweaksViewModel.IsApplyConfirmOpen), () => vm.IsApplyConfirmOpen,
            () => SheetHost.Confirm(Loc.T("ExpertConfirmTitle"), Loc.T("TweaksExpertBody"),
                vm.PendingChanges.Where(p => p.IsExpert).Select(p => p.Name), Loc.T("ApplyAnyway"),
                () => vm.ConfirmApplyCommand.Execute(null), () => vm.CancelApplyCommand.Execute(null), danger: true),
            () => vm.CancelApplyCommand.Execute(null));

        var root = new Grid();
        root.Children.Add(flow);
        root.Children.Add(layer);
        return root;
    }

    /// <summary>Under the result cards: "Review all settings", for when no card is the place to start.</summary>
    private Button ReviewAllLink()
    {
        var link = Ui.Pill(Loc.T("ReviewAllSettings"), PillKind.Secondary, vm.OpenReviewCommand, height: 32);
        link.HorizontalAlignment = HorizontalAlignment.Center;
        return link;
    }
}
