using System.ComponentModel;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Spruce.App.Infrastructure;

namespace Spruce.App.Shell;

/// <summary>
/// Modal sheets over the whole window (Settings, onboarding, the holiday greeting, confirmations): the window dims,
/// the panel slides up. No native dialogs. Esc closes the top sheet when it may be dismissed.
/// </summary>
public sealed partial class SheetHost : Grid
{
    private readonly Grid _dim = new() { Background = Ui.Black(0.5) };
    private readonly List<(FrameworkElement Panel, bool Dismissable, Action? OnDismiss)> _stack = [];

    public SheetHost()
    {
        Visibility = Visibility.Collapsed;
        Children.Add(_dim);
        _dim.Tapped += (_, _) => DismissTop();
    }

    public bool IsOpen => _stack.Count > 0;

    public void Open(FrameworkElement panel, bool dismissable = true, Action? onDismiss = null)
    {
        if (_stack.Any(s => s.Panel == panel)) return;
        panel.HorizontalAlignment = HorizontalAlignment.Center;
        panel.VerticalAlignment = VerticalAlignment.Center;
        _stack.Add((panel, dismissable, onDismiss));
        Children.Add(panel);
        Visibility = Visibility.Visible;
        Motion.Fade(_dim, 0, 1, 200);
        Motion.SlideIn(panel, 18, 380);
        if (panel is Control c) c.Focus(FocusState.Programmatic);
    }

    public void Close(FrameworkElement panel)
    {
        var i = _stack.FindIndex(s => s.Panel == panel);
        if (i < 0) return;
        _stack.RemoveAt(i);
        Children.Remove(panel);
        if (_stack.Count == 0) Visibility = Visibility.Collapsed;
    }

    /// <summary>Esc / click outside: asks the top sheet's owner to close it (so its view-model stays in step).</summary>
    public bool DismissTop()
    {
        if (_stack.Count == 0) return false;
        var top = _stack[^1];
        if (!top.Dismissable) return true;
        if (top.OnDismiss is not null) top.OnDismiss();
        else Close(top.Panel);
        return true;
    }

    /// <summary>Opens/closes <paramref name="build"/>'s sheet whenever a bool on the view-model flips.</summary>
    public void BindSheet(Binder binder, INotifyPropertyChanged vm, string property, Func<bool> isOpen, Func<FrameworkElement> build, Action dismiss)
    {
        FrameworkElement? panel = null;
        binder.On(vm, property, () =>
        {
            if (isOpen())
            {
                panel ??= build();
                Open(panel, true, dismiss);
            }
            else if (panel is not null)
            {
                Close(panel);
            }
        });
    }

    /// <summary>A standard confirmation panel: title, body, a list of lines, Cancel + a confirm button.</summary>
    public static Border Confirm(string title, string body, IEnumerable<string>? lines, string confirmLabel, Action confirm, Action cancel, bool danger = false, string icon = "warn")
    {
        var stack = new StackPanel { Spacing = 12, Width = 440 };
        var head = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12 };
        var iconBg = new Border
        {
            Width = 40,
            Height = 40,
            CornerRadius = new CornerRadius(12),
            Background = danger ? Ui.Brush("#E5484D", 0.85) : Ui.White(0.16),
            Child = Icons.Create(icon, 22, Ui.White(1)),
        };
        head.Children.Add(iconBg);
        head.Children.Add(new TextBlock { Text = title, FontSize = 20, FontWeight = FontWeights.SemiBold, Foreground = Ui.White(1), VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.WrapWholeWords, MaxWidth = 370 });
        stack.Children.Add(head);
        var text = Ui.Text(body, 14, 0.82);
        text.TextWrapping = TextWrapping.WrapWholeWords;
        text.TextTrimming = TextTrimming.None;
        stack.Children.Add(text);
        if (lines is not null)
        {
            var list = new StackPanel { Spacing = 6 };
            foreach (var l in lines.Take(12))
            {
                var t = Ui.Text("•  " + l, 13, danger ? 0.95 : 0.85);
                if (danger) t.Foreground = Ui.Brush("#FFC2C6");
                list.Children.Add(t);
            }
            stack.Children.Add(new Border { Child = list, Background = Ui.Black(0.18), CornerRadius = new CornerRadius(12), Padding = new Thickness(14, 10, 14, 10) });
        }
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 8, 0, 0) };
        var cancelButton = Ui.Pill(Loc.T("Cancel"), PillKind.Secondary);
        cancelButton.Click += (_, _) => cancel();
        var ok = Ui.Pill(confirmLabel, danger ? PillKind.Danger : PillKind.White);
        ok.Click += (_, _) => confirm();
        buttons.Children.Add(cancelButton);
        buttons.Children.Add(ok);
        stack.Children.Add(buttons);
        return Panel(stack);
    }

    /// <summary>The sheet surface: dark glass, 1 px rim, radius 18.</summary>
    public static Border Panel(UIElement child, double padding = 24) => new()
    {
        Child = child,
        Background = Ui.Brush("#24232B", 0.97),
        BorderBrush = Ui.White(0.12),
        BorderThickness = new Thickness(1),
        CornerRadius = new CornerRadius(18),
        Padding = new Thickness(padding),
    };
}
