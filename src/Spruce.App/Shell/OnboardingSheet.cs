using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Spruce.App.Controls;
using Spruce.App.Infrastructure;
using Spruce.Presentation.ViewModels;

namespace Spruce.App.Shell;

/// <summary>
/// First-run welcome (mockup 51–53): art, title, a sentence, page dots, Back / Skip / Continue. Not dismissable by
/// Esc or by clicking outside; Skip finishes it. Also the holiday greeting card (mockup 60).
/// </summary>
public static class OnboardingSheet
{
    public static FrameworkElement Create(OnboardingViewModel vm, ShellViewModel shell, SheetHost sheets)
    {
        var binder = new Binder();
        var art = new ArtView(220) { HorizontalAlignment = HorizontalAlignment.Center };
        var title = Ui.Title("", 28);
        var body = Ui.Sentence("", 15, 0.82);
        body.MaxWidth = 440;
        var dots = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, HorizontalAlignment = HorizontalAlignment.Center };
        var dotList = new List<Border>();
        foreach (var _ in vm.Pages)
        {
            var d = new Border { Width = 7, Height = 7, CornerRadius = new CornerRadius(3.5) };
            dotList.Add(d);
            dots.Children.Add(d);
        }

        var back = Ui.Pill(Loc.T("Back"), PillKind.Ghost, vm.BackCommand);
        var skip = Ui.Pill(Loc.T("Skip"), PillKind.Ghost, vm.SkipCommand);
        var next = Ui.Pill("", PillKind.White, vm.NextCommand, height: 40);
        next.MinWidth = 150;
        var buttons = Ui.Columns(Ui.Auto, Ui.Star(), Ui.Auto, Ui.Auto);
        buttons.ColumnSpacing = 10;
        buttons.Children.Add(back.At(0, 0));
        buttons.Children.Add(skip.At(0, 2));
        buttons.Children.Add(next.At(0, 3));

        var stack = new StackPanel { Spacing = 14, Width = 520 };
        stack.Children.Add(art);
        stack.Children.Add(title);
        stack.Children.Add(body);
        stack.Children.Add(dots);
        stack.Children.Add(new Border { Height = 6 });
        stack.Children.Add(buttons);
        var panel = sheets.Panel(stack, 28);

        int last = -1;
        binder.On(vm, nameof(OnboardingViewModel.Index), () =>
        {
            var page = vm.Current;
            art.SetArt(page.ArtKey, null, shell.IsHoliday);
            title.Text = page.Title;
            body.Text = page.Body;
            Ui.SetPillLabel(next, page.NextLabel);
            back.Visibility = vm.IsFirst ? Visibility.Collapsed : Visibility.Visible;
            skip.Visibility = vm.IsLast ? Visibility.Collapsed : Visibility.Visible;
            for (int i = 0; i < dotList.Count; i++)
            {
                dotList[i].Background = Ui.White(i == vm.Index ? 1 : 0.3);
                dotList[i].Width = i == vm.Index ? 18 : 7;
            }
            if (last >= 0)
            {
                Motion.SlideIn(art, 0, 260);
                Motion.SlideIn(title, 6, 260, 40);
                Motion.SlideIn(body, 6, 260, 80);
            }
            last = vm.Index;
            next.Focus(FocusState.Programmatic);
        });
        panel.Tag = binder;
        return panel;
    }

    /// <summary>"Happy holidays from Clean My Windows" (first open of the season, Automatic mode).</summary>
    public static FrameworkElement Greeting(ShellViewModel shell, SheetHost sheets)
    {
        var art = new ArtView(200) { HorizontalAlignment = HorizontalAlignment.Center };
        art.SetArt("smart", null, holiday: true);
        var stack = new StackPanel { Spacing = 12, Width = 440 };
        stack.Children.Add(art);
        stack.Children.Add(Ui.Title(Loc.T("HolidayGreetingTitle"), 28));
        var body = Ui.Sentence(Loc.T("HolidayGreetingBody"), 15, 0.82);
        body.MaxWidth = 400;
        stack.Children.Add(body);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 10, 0, 0) };
        var turnOff = Ui.Pill(Loc.T("TurnHolidayOff"), PillKind.Ghost);
        turnOff.Click += (_, _) =>
        {
            shell.DismissHolidayGreetingCommand.Execute(null);
            shell.HolidayMode = Spruce.Presentation.Models.HolidayMode.Off;
        };
        buttons.Children.Add(turnOff);
        buttons.Children.Add(Ui.Pill(Loc.T("HolidayGreetingOk"), PillKind.White, shell.DismissHolidayGreetingCommand, height: 40));
        stack.Children.Add(buttons);
        return sheets.Panel(stack, 28);
    }
}
