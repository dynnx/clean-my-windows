using Path = Microsoft.UI.Xaml.Shapes.Path;
using Microsoft.UI;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Spruce.App.Controls;
using Spruce.App.Infrastructure;
using Spruce.Presentation.Models;
using Spruce.Presentation.ViewModels;

namespace Spruce.App.Shell;

/// <summary>
/// The slim sidebar (DESIGN.md §1.8, §2; CleanMyMac 2024): 232 px, in-app acrylic over the module colour, a little
/// darker than the page, one 46 px row per module with a 28 px glossy colour icon and a 15 px name, no group titles;
/// the selected row is a rounded pill with a soft lighter fill and a faint rim.
/// Bottom: Recommendations, Settings, and quick sound / snow switches.
/// </summary>
public sealed partial class Sidebar : UserControl
{
    private readonly ShellViewModel _shell;
    private readonly Binder _binder = new();
    private readonly AcrylicBrush _acrylic = new() { TintOpacity = 0.42, TintLuminosityOpacity = 0.22, FallbackColor = Ui.Hex("#2A1E55") };

    public Sidebar(ShellViewModel shell)
    {
        _shell = shell;
        var root = Ui.Rows(Ui.Px(52), Ui.Star(), Ui.Auto, Ui.Auto);
        root.Padding = new Thickness(12, 0, 12, 12);

        // Header: mark, name, demo chip. Sits inside the drag region (not interactive).
        var header = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 4, 0, 0) };
        header.Children.Add(new MarkView(22));
        header.Children.Add(new TextBlock { Text = "Spruce", FontSize = 15, FontWeight = FontWeights.SemiBold, Foreground = Ui.White(1), VerticalAlignment = VerticalAlignment.Center });
        if (shell.IsDemo)
        {
            header.Children.Add(new Border
            {
                BorderBrush = Ui.White(0.35),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(9),
                Padding = new Thickness(8, 1, 8, 2),
                VerticalAlignment = VerticalAlignment.Center,
                Child = Ui.Text(Loc.T("DemoData"), 11.5, 0.9, semibold: true),
            });
        }
        root.Children.Add(header.At(0));

        // Module rows only, no group titles (CleanMyMac 2024): a tall row, a glossy colour icon, the name.
        var list = new StackPanel { Spacing = 4, Margin = new Thickness(0, 8, 0, 0) };
        int index = 0;
        foreach (var m in shell.Modules) list.Children.Add(Row(m, ++index));
        root.Children.Add(Ui.Scroll(list).At(1));

        root.Children.Add(RecommendationsCard().At(2));
        root.Children.Add(Footer().At(3));

        Content = new Border { Background = _acrylic, Child = root, BorderBrush = Ui.White(0.08), BorderThickness = new Thickness(0, 0, 1, 0) };
        Width = 232;

        _binder.On(shell, nameof(ShellViewModel.CurrentPalette), () =>
        {
            _acrylic.TintColor = Ui.Mix(Ui.Hex(shell.CurrentPalette.From), Colors.Black, 0.18);
            _acrylic.FallbackColor = Ui.Mix(Ui.Hex(shell.CurrentPalette.From), Colors.Black, 0.25);
        });
    }

    private Button Row(ModuleItemViewModel m, int number)
    {
        var name = new TextBlock { Text = m.Name, FontSize = 15, Foreground = Ui.White(0.95), VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
        var badge = Ui.Text("", 12.5, 0.7);
        badge.VerticalAlignment = VerticalAlignment.Center;
        var tile = new Grid { Width = 28, Height = 28, VerticalAlignment = VerticalAlignment.Center };
        var g = Ui.Columns(Ui.Auto, Ui.Star(), Ui.Auto);
        g.ColumnSpacing = 12;
        g.Height = 46;
        g.Padding = new Thickness(9, 0, 12, 0);
        g.Children.Add(tile.At(0, 0));
        g.Children.Add(name.At(0, 1));
        g.Children.Add(badge.At(0, 2));
        var b = Ui.Plain(g, _shell.SelectModuleCommand, m.Id, 12);
        AutomationProperties.SetName(b, m.Name);
        AutomationProperties.SetAcceleratorKey(b, "Control+" + number);
        ToolTipService.SetToolTip(b, $"{m.Name}  (Ctrl+{number})");
        _binder.On(m, nameof(ModuleItemViewModel.Palette), () =>
        {
            tile.Children.Clear();
            tile.Children.Add(Ui.GlossTile(m.IconKey, 28, m.Palette, 16, 8));
        });
        _binder.On(m, [nameof(ModuleItemViewModel.IsSelected), nameof(ModuleItemViewModel.Badge)], () =>
        {
            var on = m.IsSelected;
            name.FontWeight = on ? FontWeights.SemiBold : FontWeights.Normal;
            // Selected: a rounded pill with a soft lighter fill and a faint 1 px rim.
            Ui.Style(b, on ? Ui.White(0.16) : Ui.Transparent, on ? Ui.White(0.2) : Ui.White(0.07), Ui.White(0.12), Ui.White(1), on ? Ui.White(0.16) : Ui.Transparent);
            b.BorderThickness = new Thickness(1);
            badge.Text = m.Badge > 0 ? m.Badge.ToString(System.Globalization.CultureInfo.CurrentCulture) : "";
            AutomationProperties.SetItemStatus(b, on ? "Selected" : "");
        });
        return b;
    }

    private Button RecommendationsCard()
    {
        // The card is 208 px wide inside the 232 px sidebar. "Recommendations" must read in full: a 30 px tile,
        // 13 px type and tighter gaps leave the text column ~130 px; if a translation is longer it wraps to a second
        // line instead of being cut.
        var bulb = new Border
        {
            Width = 30,
            Height = 30,
            CornerRadius = new CornerRadius(9),
            VerticalAlignment = VerticalAlignment.Center,
            Background = Ui.Gradient(Ui.Hex("#FFD66B"), Ui.Hex("#F5A524")),
            Child = Icons.Create("bulb", 18, Ui.Brush("#4A3000"), 1.8),
        };
        var title = Ui.Text(Loc.T("Recommendations"), 13, 1, semibold: true);
        title.TextTrimming = TextTrimming.None;
        title.TextWrapping = TextWrapping.WrapWholeWords;
        title.MaxLines = 2;
        var count = Ui.Text("", 12, 0.75);
        var texts = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Spacing = 1 };
        texts.Children.Add(title);
        texts.Children.Add(count);
        var g = Ui.Columns(Ui.Auto, Ui.Star(), Ui.Auto);
        g.ColumnSpacing = 10;
        g.Padding = new Thickness(9, 9, 8, 9);
        g.Children.Add(bulb.At(0, 0));
        g.Children.Add(texts.At(0, 1));
        var chev = Icons.Create("chevR", 12, Ui.White(0.8), 2);
        chev.VerticalAlignment = VerticalAlignment.Center;
        g.Children.Add(chev.At(0, 2));
        var b = Ui.Plain(g, radius: 14);
        Ui.Style(b, Ui.White(0.1), Ui.White(0.15), Ui.White(0.08), Ui.White(1), Ui.White(0.14));
        b.BorderThickness = new Thickness(1);
        b.Margin = new Thickness(0, 8, 0, 8);
        AutomationProperties.SetName(b, Loc.T("Recommendations"));

        var flyoutList = new StackPanel { Spacing = 6, Width = 320 };
        var flyout = new Flyout { Content = flyoutList, Placement = FlyoutPlacementMode.RightEdgeAlignedBottom };
        b.Click += (_, _) =>
        {
            flyoutList.Children.Clear();
            flyoutList.Children.Add(new TextBlock { Text = Loc.T("Recommendations"), FontSize = 15, FontWeight = FontWeights.SemiBold, Margin = new Thickness(4, 0, 0, 4) });
            if (_shell.Recommendations.Count == 0)
                flyoutList.Children.Add(Ui.Text(Loc.T("NoRecommendations"), 13, 0.75));
            foreach (var r in _shell.Recommendations)
            {
                var t = new StackPanel { Spacing = 2 };
                t.Children.Add(Ui.Text(r.Title, 14, 1, semibold: true));
                var d = Ui.Text(r.Detail, 12.5, 0.75);
                d.TextWrapping = TextWrapping.WrapWholeWords;
                t.Children.Add(d);
                var item = Ui.Plain(t, radius: 10);
                item.Padding = new Thickness(10, 8, 10, 8);
                var rec = r;
                item.Click += (_, _) =>
                {
                    flyout.Hide();
                    _shell.OpenRecommendationCommand.Execute(rec);
                };
                flyoutList.Children.Add(item);
            }
            App.Sound?.Play(SoundEvent.Open);
            flyout.ShowAt(b);
        };
        _binder.On(_shell, nameof(ShellViewModel.RecommendationsCount), () =>
            count.Text = _shell.RecommendationsCount == 1 ? Loc.T("OneSuggestion") : Loc.F("NSuggestions", _shell.RecommendationsCount));
        return b;
    }

    private Grid Footer()
    {
        var gear = Icons.Create("gear", 18, Ui.White(0.9));
        var settingsContent = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, Padding = new Thickness(10, 6, 10, 6) };
        settingsContent.Children.Add(gear);
        settingsContent.Children.Add(Ui.Text(Loc.T("Settings"), 14, 0.95));
        var settings = Ui.Plain(settingsContent, _shell.OpenSettingsCommand, radius: 10);
        settings.HorizontalAlignment = HorizontalAlignment.Left;
        AutomationProperties.SetName(settings, Loc.T("Settings"));

        var sound = Ui.IconButton("speaker", Loc.T("Sound"));
        sound.Click += (_, _) => _shell.SoundEnabled = !_shell.SoundEnabled;
        var snow = Ui.IconButton("snow", Loc.T("FallingSnow"));
        snow.Click += (_, _) => _shell.SnowEnabled = !_shell.SnowEnabled;
        _binder.On(_shell, nameof(ShellViewModel.SoundEnabled), () =>
        {
            sound.Content = Icons.Create(_shell.SoundEnabled ? "speaker" : "mute", 16, Ui.White(0.85));
            AutomationProperties.SetName(sound, _shell.SoundEnabled ? Loc.T("TurnSoundOff") : Loc.T("TurnSoundOn"));
        });
        _binder.On(_shell, [nameof(ShellViewModel.IsHoliday), nameof(ShellViewModel.SnowEnabled)], () =>
        {
            snow.Visibility = Ui.Show(_shell.IsHoliday);
            snow.Opacity = _shell.SnowEnabled ? 1 : 0.45;
            AutomationProperties.SetName(snow, _shell.SnowEnabled ? Loc.T("TurnSnowOff") : Loc.T("TurnSnowOn"));
        });

        var g = Ui.Columns(Ui.Star(), Ui.Auto, Ui.Auto);
        g.Children.Add(settings.At(0, 0));
        g.Children.Add(sound.At(0, 1));
        g.Children.Add(snow.At(0, 2));
        return g;
    }
}

/// <summary>The Spruce mark: a green rounded tile with a white spruce (and a Santa hat in holiday mode).</summary>
public sealed partial class MarkView : UserControl
{
    private readonly Path _hat;

    public MarkView(double size)
    {
        var g = new Grid { Width = size, Height = size };
        g.Children.Add(new Border
        {
            CornerRadius = new CornerRadius(size * 0.27),
            Background = Ui.Gradient(Ui.Hex("#3ED38D"), Ui.Hex("#0B6E47"), diagonal: false),
            BorderBrush = Ui.White(0.28),
            BorderThickness = new Thickness(1),
        });
        var c = new Canvas { Width = 32, Height = 32 };
        c.Children.Add(new Path { Data = Icons.Parse("M16 5.6l4.4 5.6h-2.1l4.2 5.4h-2.6l4.3 5.6H7.8l4.3-5.6H9.5l4.2-5.4h-2.1z"), Fill = Ui.White(1), Stroke = Ui.White(1), StrokeThickness = 1.2, StrokeLineJoin = PenLineJoin.Round });
        c.Children.Add(new Rectangle { Width = 2.8, Height = 4, RadiusX = 0.8, RadiusY = 0.8, Fill = Ui.White(0.9), Margin = new Thickness(14.6, 22.2, 0, 0) });
        _hat = new Path
        {
            Data = Icons.Parse("M10.7 6.2C11.5 1 15.1-2.4 20.5-2c2.6.2 4.4 1.6 5.4 4.2-1.8-1.2-3.4-1.4-4.8-.6-1.6 1.2-1.2 3-.2 4.6z"),
            Fill = Ui.Brush("#E0384C"),
            Visibility = Visibility.Collapsed,
        };
        c.Children.Add(_hat);
        g.Children.Add(new Viewbox { Child = c, Width = size, Height = size });
        Content = g;
        if (App.Shell is { } shell)
        {
            var b = new Binder();
            b.On(shell, nameof(ShellViewModel.ShowSantaHat), () => _hat.Visibility = Ui.Show(shell.ShowSantaHat));
        }
    }
}
