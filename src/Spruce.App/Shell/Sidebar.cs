using Path = Microsoft.UI.Xaml.Shapes.Path;
using Microsoft.UI;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Microsoft.UI.Xaml.Shapes;
using Spruce.App.Controls;
using Spruce.App.Infrastructure;
using Spruce.Presentation.Infrastructure;
using Spruce.Presentation.Models;
using Spruce.Presentation.ViewModels;

namespace Spruce.App.Shell;

/// <summary>
/// The sidebar (DESIGN.md §1.8, §2; CleanMyMac 2024 Smart Care; mockup app.css .side): 232 px, no panel of its own
/// (the window gradient runs through it, with a near-clear shade and a 1 px white 7% line on its right edge), no
/// header. One 50 px row per module 10 px apart, in <see cref="ModuleCatalog.Sidebar"/> order (Smart Care … My Clutter,
/// My Tools, App Installer; owner 2026-12-08): a 26 px white icon (the rendered image in assets\art\sidebar when
/// there is one, else the white line glyph) and a 15.5 px medium name. The selected row is a 16 px rounded pill, white
/// 12% with a 1 px white 18% rim, its icon at full white (the redesign brief). Recommendations (with its count) sits at
/// the bottom. Settings, sound and snow live in the title bar (<see cref="TitleBarTools"/>).
/// </summary>
public sealed partial class Sidebar : UserControl
{
    public const double RowHeight = 50;
    private static readonly string SideArtDir = System.IO.Path.Combine(AppContext.BaseDirectory, "assets", "art", "sidebar");

    private readonly ShellViewModel _shell;
    private readonly IShellUi _ui;
    private readonly Binder _binder = new();
    private readonly List<SelectItemButton> _rows = [];

    public Sidebar(ShellViewModel shell, IShellUi ui)
    {
        _shell = shell;
        _ui = ui;
        var root = Ui.Rows(Ui.Auto, Ui.Star(), Ui.Auto);
        root.Padding = new Thickness(10, 51, 9, 12);

        var main = new StackPanel { Spacing = 10 };
        var bottom = new StackPanel { Spacing = 10, Margin = new Thickness(0, 10, 0, 0) };
        int index = 0;
        foreach (var m in shell.Modules)
        {
            var row = Row(m, ++index);
            _rows.Add(row);
            main.Children.Add(row);
        }
        // The module rows are one list for Narrator ("Cleanup, list item, 2 of 8, selected") and one Tab stop: the
        // arrows move between them, Space or Enter opens the focused one.
        for (int i = 0; i < _rows.Count; i++)
        {
            AutomationProperties.SetPositionInSet(_rows[i], i + 1);
            AutomationProperties.SetSizeOfSet(_rows[i], _rows.Count);
        }
        Roving.Attach(root, () => _rows, vertical: true);
        Roving.Reset(_rows);
        bottom.Children.Add(RecommendationsRow());
        root.Children.Add(Ui.Scroll(main).At(0));
        root.Children.Add(bottom.At(2));

        Content = new Border
        {
            Background = new SolidColorBrush(Ui.Hex("#080018", 0.04)),
            BorderBrush = Ui.White(0.07),
            BorderThickness = new Thickness(0, 0, 1, 0),
            Child = root,
        };
        Width = 232;
        AutomationProperties.SetName(this, Loc.T("A11yModules"));
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new SelectGroupPeer(this, AutomationControlType.List, () => _rows);

    /// <summary>The row's icon: the rendered white image for <paramref name="key"/> when the art set has it, else the glyph.</summary>
    private static FrameworkElement SideIcon(string key, string glyphKey)
    {
        var file = System.IO.Path.Combine(SideArtDir, key + ".png");
        if (File.Exists(file))
            return new Image { Width = 26, Height = 26, Stretch = Stretch.Uniform, Source = new BitmapImage(new Uri(file)) { DecodePixelWidth = 64 } };
        var glyph = Icons.Create(glyphKey, 26, Ui.White(1), 1.7);
        glyph.HorizontalAlignment = HorizontalAlignment.Center;
        glyph.VerticalAlignment = VerticalAlignment.Center;
        return glyph;
    }

    private static Grid RowContent(string iconKey, string glyphKey, UIElement label, UIElement? trailing, double iconGap = 15)
    {
        var icon = new Grid { Width = 26, Height = 26, VerticalAlignment = VerticalAlignment.Center };
        icon.Children.Add(SideIcon(iconKey, glyphKey));
        var g = Ui.Columns(Ui.Auto, Ui.Star(), Ui.Auto);
        g.Height = RowHeight;
        g.Padding = new Thickness(16, 0, 6, 0);
        g.Children.Add(icon.At(0, 0));
        if (label is FrameworkElement fe) fe.Margin = new Thickness(iconGap, 0, 0, 0);
        g.Children.Add(((FrameworkElement)label).At(0, 1));
        if (trailing is FrameworkElement t) g.Children.Add(t.At(0, 2));
        return g;
    }

    private static TextBlock Label(string text) => new()
    {
        Text = text,
        FontSize = 15.5,
        FontWeight = FontWeights.Medium,
        Foreground = Ui.White(1),
        VerticalAlignment = VerticalAlignment.Center,
        TextTrimming = TextTrimming.CharacterEllipsis,
    };

    /// <summary>"Recommendations" plus its badge only just fit the row: a 10 px icon gap, 4 px before the badge and
    /// tighter tracking (mockup .side-reco). If a font or a translation is still wider, the word shrinks a little
    /// instead of being cut.</summary>
    private static FrameworkElement RecoLabel()
    {
        var t = Label(Loc.T("Recommendations"));
        t.CharacterSpacing = -20;
        t.TextTrimming = TextTrimming.None;
        return new Viewbox
        {
            Child = t,
            Stretch = Stretch.Uniform,
            StretchDirection = StretchDirection.DownOnly,
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Center,
        };
    }

    /// <summary>The selected pill's fill: white 12% (rgba(255,255,255,0.12), the redesign brief).</summary>
    private static SolidColorBrush PillFill() => new(Ui.WithAlpha(Colors.White, 0.12));

    /// <summary>A row's icon at full white when selected, a touch dimmer otherwise.</summary>
    private const double IdleIconOpacity = 0.86;

    private SelectItemButton Row(ModuleItemViewModel m, int number)
    {
        var meta = Ui.Text("", 11.5, 0.5);
        meta.FontWeight = FontWeights.Medium;
        meta.VerticalAlignment = VerticalAlignment.Center;
        var label = Label(m.Name);
        var content = RowContent(m.IconKey, m.IconKey, label, meta);
        var icon = (FrameworkElement)content.Children[0];
        // Ui.Plain's look on a selectable button (the same brushes, set by Ui.Style below).
        var b = new SelectItemButton(AutomationControlType.ListItem)
        {
            Content = content,
            Padding = new Thickness(0),
            CornerRadius = new CornerRadius(16),
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            VerticalContentAlignment = VerticalAlignment.Stretch,
            Command = _shell.SelectModuleCommand,
            CommandParameter = m.Id,
            Group = this,
        };
        b.SelectAction = () => { if (_shell.SelectModuleCommand.CanExecute(m.Id)) _shell.SelectModuleCommand.Execute(m.Id); };
        b.BorderThickness = new Thickness(1);
        AutomationProperties.SetName(b, m.Name);
        AutomationProperties.SetAcceleratorKey(b, "Control+" + number);
        ToolTipService.SetToolTip(b, $"{m.Name}  (Ctrl+{number})");
        _binder.On(m, [nameof(ModuleItemViewModel.IsSelected), nameof(ModuleItemViewModel.Badge)], () =>
        {
            var on = m.IsSelected;
            if (HighContrast.IsOn)
            {
                // System selection colours instead of the white pill.
                var bg = on ? HighContrast.Highlight : HighContrast.Window;
                var fg = on ? HighContrast.HighlightText : HighContrast.WindowText;
                Ui.Style(b, bg, bg, bg, fg, bg);
                foreach (var state in new[] { "", "PointerOver", "Pressed" })
                {
                    b.Resources["ButtonBackground" + state] = bg;
                    b.Resources["ButtonForeground" + state] = fg;
                }
                b.Background = bg;
                label.Foreground = fg;
                meta.Foreground = fg;
            }
            else if (on) Ui.Style(b, PillFill(), PillFill(), PillFill(), Ui.White(1), Ui.White(0.18));
            else Ui.Style(b, Ui.Transparent, Ui.White(0.05), Ui.White(0.04), Ui.White(1), Ui.Transparent);
            icon.Opacity = on || HighContrast.IsOn ? 1 : IdleIconOpacity;
            meta.Text = m.Badge > 0 ? m.Badge.ToString(System.Globalization.CultureInfo.CurrentCulture) : "";
            b.IsSelected = on;
            if (b.FocusState == FocusState.Unfocused && !_rows.Exists(r => r.FocusState != FocusState.Unfocused)) Roving.Reset(_rows);
        });
        return b;
    }

    /// <summary>Recommendations as a sidebar row (the reference has no card): bulb icon, the word, the count as a small
    /// trailing badge. Opens the list in a flyout to the right.</summary>
    private Button RecommendationsRow()
    {
        var count = new TextBlock { FontSize = 11, FontWeight = FontWeights.SemiBold, Foreground = Ui.White(1), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        var badge = new Border
        {
            MinWidth = 20,
            Height = 18,
            CornerRadius = new CornerRadius(9),
            Padding = new Thickness(6, 0, 6, 0),
            Margin = new Thickness(4, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center,
            Background = Ui.White(0.16),
            Child = count,
        };
        var b = Ui.Plain(RowContent("recommendations", "bulb", RecoLabel(), badge, iconGap: 10), radius: 16);
        b.BorderThickness = new Thickness(1);
        Ui.Style(b, Ui.Transparent, Ui.White(0.05), Ui.White(0.04), Ui.White(1), Ui.Transparent);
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
            _ui.PlaySound(SoundEvent.Open);
            flyout.ShowAt(b);
        };
        _binder.On(_shell, nameof(ShellViewModel.RecommendationsCount), () =>
        {
            int n = _shell.RecommendationsCount;
            count.Text = n.ToString(System.Globalization.CultureInfo.CurrentCulture);
            badge.Visibility = Ui.Show(n > 0);
            ToolTipService.SetToolTip(b, n == 1 ? Loc.T("OneSuggestion") : Loc.F("NSuggestions", n));
        });
        return b;
    }
}

/// <summary>
/// The title bar's right-hand tools, left of the caption buttons (CleanMyMac keeps them in the window's top bar;
/// mockup .tb-util): small round translucent buttons (30 px, white 10%
/// with a 1 px white 12% rim, a 15 px glyph): snow (holiday only), sound, settings.
/// </summary>
public sealed partial class TitleBarTools : StackPanel
{
    private readonly Binder _binder = new();

    public TitleBarTools(ShellViewModel shell)
    {
        Orientation = Orientation.Horizontal;
        VerticalAlignment = VerticalAlignment.Center;
        Margin = new Thickness(0, 0, 10, 0);
        // The faint "Demo data" note that sat here is gone: the example-data strip across the top of every page says it
        // plainly, with the button that fixes it (HelperStrip, POLISH_PLAN 0.13).
        var tools = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, VerticalAlignment = VerticalAlignment.Center };
        Children.Add(tools);

        // Sound and snow are on/off switches: ToggleButtons, so Narrator reads "Sound, toggle button, on".
        var snow = RoundToggle("snow", Loc.T("FallingSnow"));
        snow.Click += (_, _) => shell.SnowEnabled = snow.IsChecked == true;
        var sound = RoundToggle("speaker", Loc.T("Sound"));
        sound.Click += (_, _) => shell.SoundEnabled = sound.IsChecked == true;
        var settings = Round("gear", Loc.T("Settings"), shell.OpenSettingsCommand);
        tools.Children.Add(snow);
        tools.Children.Add(sound);
        tools.Children.Add(settings);

        _binder.On(shell, nameof(ShellViewModel.SoundEnabled), () =>
        {
            sound.Content = Glyph(shell.SoundEnabled ? "speaker" : "mute", shell.SoundEnabled ? 0.86 : 0.5);
            sound.IsChecked = shell.SoundEnabled;
            ToolTipService.SetToolTip(sound, shell.SoundEnabled ? Loc.T("TurnSoundOff") : Loc.T("TurnSoundOn"));
        });
        _binder.On(shell, [nameof(ShellViewModel.IsHoliday), nameof(ShellViewModel.SnowEnabled)], () =>
        {
            snow.Visibility = Ui.Show(shell.IsHoliday);
            snow.Content = Glyph("snow", shell.SnowEnabled ? 0.86 : 0.5);
            snow.IsChecked = shell.SnowEnabled;
            ToolTipService.SetToolTip(snow, shell.SnowEnabled ? Loc.T("TurnSnowOff") : Loc.T("TurnSnowOn"));
        });
    }

    private static FrameworkElement Glyph(string key, double opacity)
    {
        // The "off" glyph is dimmer; in high contrast both use the button text colour (the toggle state says which).
        var g = Icons.Create(key, 15, HighContrast.IsOn ? HighContrast.ButtonText : Ui.White(opacity), 1.6);
        g.HorizontalAlignment = HorizontalAlignment.Center;
        g.VerticalAlignment = VerticalAlignment.Center;
        return g;
    }

    /// <summary><see cref="Round"/>'s look on a ToggleButton (the same brushes whether on or off: the glyph shows it).</summary>
    private static ToggleButton RoundToggle(string icon, string label)
    {
        var b = new ToggleButton
        {
            Content = Glyph(icon, 0.86),
            Width = 30,
            Height = 30,
            Padding = new Thickness(0),
            CornerRadius = new CornerRadius(15),
            BorderThickness = new Thickness(1),
        };
        Ui.StyleToggle(b, Ui.White(0.10), Ui.White(0.16), Ui.White(0.08), Ui.White(1), Ui.White(0.12));
        AutomationProperties.SetName(b, label);
        ToolTipService.SetToolTip(b, label);
        return b;
    }

    private static Button Round(string icon, string label, System.Windows.Input.ICommand? command = null)
    {
        var b = new Button
        {
            Content = Glyph(icon, 0.86),
            Width = 30,
            Height = 30,
            Padding = new Thickness(0),
            CornerRadius = new CornerRadius(15),
            BorderThickness = new Thickness(1),
            Command = command,
        };
        Ui.Style(b, Ui.White(0.10), Ui.White(0.16), Ui.White(0.08), Ui.White(1), Ui.White(0.12));
        AutomationProperties.SetName(b, label);
        ToolTipService.SetToolTip(b, label);
        return b;
    }
}
