using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Spruce.App.Infrastructure;
using Spruce.App.Pages;
using Spruce.App.Shell;
using Spruce.Presentation.Infrastructure;
using Spruce.Presentation.ViewModels;

namespace Spruce.App.Controls;

/// <summary>
/// Configure Scan (the owner's brief 2): the frosted pill under a landing's feature rows, and the sheet it opens, where
/// the user ticks which parts this module's scan covers (Smart Care: Cleanup, Protection, Performance, Applications,
/// My Clutter; Cleanup: its junk groups; the others: their scan's parts). The choice is saved in the settings and the
/// scan honours it (ModuleFlowViewModel.Scope). At least one part stays ticked.
/// </summary>
internal static class ConfigureScan
{
    /// <summary>The frosted pill (white 10% fill, 1 px white 18% rim, radius 16, sliders glyph) with, beside it, how much
    /// of the scan is switched on when it is not everything ("Scans 3 of 5 parts").</summary>
    public static FrameworkElement Pill(ModuleFlowViewModel flow, Binder binder)
    {
        var pill = Ui.Pill(Loc.T("ConfigureScan"), PillKind.Ghost, flow.OpenConfigureCommand, "sliders", height: 32);
        pill.BorderThickness = new Thickness(1);
        pill.Padding = new Thickness(14, 0, 16, 0);
        if (!HighContrast.IsOn) Ui.Style(pill, Ui.White(0.10), Ui.White(0.16), Ui.White(0.07), Ui.White(1), Ui.White(0.18));
        var note = Ui.Text("", 12.5, 0.72);
        note.VerticalAlignment = VerticalAlignment.Center;
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12 };
        row.Children.Add(pill);
        row.Children.Add(note);
        binder.On(flow, nameof(ModuleFlowViewModel.Scope), () =>
        {
            var scope = flow.Scope;
            int total = flow.ScanParts.Count, on = flow.ScanParts.Count(p => scope.Includes(p.Key));
            note.Text = scope.IsEverything ? "" : Loc.F("ConfigureScanPartial", on, total);
            note.Visibility = Ui.Show(!scope.IsEverything);
            AutomationProperties.SetHelpText(pill, note.Text);
        });
        return row;
    }

    /// <summary>The sheet: a badge and "Configure Smart Care scan", a sentence, one round check box per part, then
    /// Select all on the left and Cancel / Save on the right. Rows follow <see cref="ModuleFlowViewModel.ConfigureParts"/>
    /// (rebuilt from the saved choice each time the sheet opens).</summary>
    public static Border Sheet(ModuleFlowViewModel flow, IShellUi ui, Binder binder, ModulePalette palette)
    {
        var stack = new StackPanel { Spacing = 12, Width = 420 };
        var head = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 14 };
        head.Children.Add(GridPageStyle.Badge("sliders", palette.Tile2, 36));
        head.Children.Add(new TextBlock
        {
            Text = Loc.F("ConfigureScanTitle", flow.Module.Name),
            FontSize = 20,
            FontWeight = FontWeights.SemiBold,
            Foreground = Ui.White(1),
            VerticalAlignment = VerticalAlignment.Center,
            TextWrapping = TextWrapping.WrapWholeWords,
            MaxWidth = 360,
        });
        stack.Children.Add(head);
        var intro = Ui.Text(Loc.T("ConfigureScanIntro"), 13.5, 0.8);
        intro.TextWrapping = TextWrapping.WrapWholeWords;
        intro.TextTrimming = TextTrimming.None;
        stack.Children.Add(intro);

        var list = new StackPanel { Spacing = 4 };
        var rowsBinder = new Binder();
        binder.Own(rowsBinder);
        binder.OnCollection(flow.ConfigureParts, () =>
        {
            rowsBinder.Dispose();
            rowsBinder = new Binder();
            binder.Own(rowsBinder);
            list.Children.Clear();
            foreach (var choice in flow.ConfigureParts) list.Children.Add(PartRow(choice, ui, rowsBinder));
        });
        stack.Children.Add(new Border { Child = list, Background = Ui.Black(0.18), CornerRadius = new CornerRadius(14), Padding = new Thickness(8, 6, 8, 6) });

        var needOne = Ui.Text(Loc.T("ConfigureScanNeedOne"), 12.5, 0.85);
        needOne.TextWrapping = TextWrapping.WrapWholeWords;
        stack.Children.Add(needOne);

        var buttons = Ui.Columns(Ui.Auto, Ui.Star(), Ui.Auto);
        buttons.Margin = new Thickness(0, 6, 0, 0);
        var all = Ui.Pill(Loc.T("ConfigureScanSelectAll"), PillKind.Ghost, flow.IncludeAllPartsCommand, height: 34);
        buttons.Children.Add(all.At(0, 0));
        var right = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
        var cancel = Ui.Pill(Loc.T("Cancel"), PillKind.Secondary, flow.CancelConfigureCommand, height: 34);
        var save = Ui.Pill(Loc.T("ConfigureScanSave"), PillKind.White, flow.SaveConfigureCommand, height: 34);
        save.Padding = new Thickness(26, 0, 26, 0);
        right.Children.Add(cancel);
        right.Children.Add(save);
        buttons.Children.Add(right.At(0, 2));
        stack.Children.Add(buttons);

        // "Leave at least one part" shows only while nothing is ticked (Save is disabled then).
        void ApplyNeedOne() => needOne.Visibility = Ui.Show(!flow.SaveConfigureCommand.CanExecute(null));
        flow.SaveConfigureCommand.CanExecuteChanged += (_, _) => ApplyNeedOne();
        ApplyNeedOne();

        var panel = ui.Sheets.Panel(stack);
        SheetHost.SetInitialFocus(panel, save);
        return panel;
    }

    /// <summary>One part: the round check box (Narrator: "Cleanup, check box, checked"; Space flips it) and its name;
    /// a click on the name flips it too.</summary>
    private static Grid PartRow(ScanPartChoice choice, IShellUi ui, Binder b)
    {
        var check = new RoundCheck(ui, choice.Label);
        EventHandler flip = (_, _) => choice.IsIncluded = !choice.IsIncluded;
        b.Hook(() => check.Click += flip, () => check.Click -= flip);
        var g = Ui.Columns(Ui.Auto, Ui.Star());
        g.ColumnSpacing = 6;
        g.Padding = new Thickness(2, 2, 10, 2);
        g.Background = Ui.Transparent;
        g.Children.Add(check.At(0, 0));
        var label = Ui.Text(choice.Label, 14.5, 1, semibold: true);
        label.VerticalAlignment = VerticalAlignment.Center;
        g.Children.Add(label.At(0, 1));
        label.Tapped += (_, _) =>
        {
            ui.PlaySound(Spruce.Presentation.Models.SoundEvent.Select);
            choice.IsIncluded = !choice.IsIncluded;
        };
        b.On(choice, nameof(ScanPartChoice.IsIncluded), () => check.State = choice.IsIncluded);
        return g;
    }
}
