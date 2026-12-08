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
using Windows.Foundation;

namespace Spruce.App.Shell;

/// <summary>
/// The sidebar (DESIGN.md §1.8, §2; the owner's brief 2): 220 px, no panel of its own (the window gradient runs through
/// it), a 1 px white 8% line on its right edge, no header. The main tabs on top (Smart Care … Space Lens, App
/// Installer), a clear spacer, then the utilities (My Tools, My Activity) and a subtle settings gear pinned bottom
/// left. Each row: a rendered 3D icon (assets\art\sidebar\&lt;key&gt;.png; the white line glyph when the art set lacks
/// it) left of a white 14 px medium label. The selected row is a full-width frosted pill (white 13% fill, 1 px white 22%
/// rim, radius 14) with a soft inner glow along its top, and its icon brightens over a glow tinted in the module's
/// colour. All ten rows are one list for Narrator and the arrow keys (Ctrl+1 … Ctrl+9, Ctrl+0).
/// </summary>
public sealed partial class Sidebar : UserControl
{
    public const double SidebarWidth = 220;
    public const double RowHeight = 40;
    public const double RowSpacing = 6;
    public const double PillRadius = 14;
    public const double LabelSize = 14;
    private const double IconSize = 26;
    /// <summary>The icon's cell: room for its tinted glow around the 26 px image.</summary>
    private const double IconCell = 40;
    private static readonly string SideArtDir = System.IO.Path.Combine(AppContext.BaseDirectory, "assets", "art", "sidebar");

    private readonly ShellViewModel _shell;
    private readonly Binder _binder = new();
    private readonly List<SelectItemButton> _rows = [];

    public Sidebar(ShellViewModel shell, IShellUi ui)
    {
        _ = ui;
        _shell = shell;
        var root = Ui.Rows(Ui.Star(), Ui.Auto);
        root.Padding = new Thickness(10, 51, 9, 10);

        var main = new StackPanel { Spacing = RowSpacing };
        // The clear spacer between the groups is the star row; it never closes below 18 px.
        var bottom = new StackPanel { Spacing = RowSpacing, Margin = new Thickness(0, 18, 0, 0) };
        int index = 0;
        foreach (var m in shell.Modules)
        {
            var row = Row(m, ++index);
            _rows.Add(row);
            (m.IsBottom ? bottom : main).Children.Add(row);
        }
        // The module rows are one list for Narrator ("Cleanup, list item, 2 of 10, selected") and one Tab stop: the
        // arrows move between them, Space or Enter opens the focused one.
        for (int i = 0; i < _rows.Count; i++)
        {
            AutomationProperties.SetPositionInSet(_rows[i], i + 1);
            AutomationProperties.SetSizeOfSet(_rows[i], _rows.Count);
        }
        Roving.Attach(root, () => _rows, vertical: true);
        Roving.Reset(_rows);
        bottom.Children.Add(SettingsGear());
        var scroll = Ui.Scroll(main);
        scroll.VerticalAlignment = VerticalAlignment.Top;
        root.Children.Add(scroll.At(0));
        root.Children.Add(bottom.At(1));

        Content = new Border
        {
            Background = Ui.Transparent,
            BorderBrush = HighContrast.IsOn ? HighContrast.WindowText : Ui.White(0.08),
            BorderThickness = new Thickness(0, 0, 1, 0),
            Child = root,
        };
        Width = SidebarWidth;
        AutomationProperties.SetName(this, Loc.T("A11yModules"));
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new SelectGroupPeer(this, AutomationControlType.List, () => _rows);

    /// <summary>The row's icon: the rendered image for <paramref name="key"/> when the art set has it, else the glyph.</summary>
    private static FrameworkElement SideIcon(string key, double size)
    {
        var file = System.IO.Path.Combine(SideArtDir, key + ".png");
        if (File.Exists(file))
            return new Image { Width = size, Height = size, Stretch = Stretch.Uniform, Source = new BitmapImage(new Uri(file)) { DecodePixelWidth = 64 } };
        var glyph = Icons.Create(key, size, Ui.White(1), 1.7);
        glyph.HorizontalAlignment = HorizontalAlignment.Center;
        glyph.VerticalAlignment = VerticalAlignment.Center;
        return glyph;
    }

    /// <summary>The selected icon's glow: a soft disc in the module's light tint (Tile1), strongest in the middle.</summary>
    private static Ellipse IconGlow(ModulePalette palette)
    {
        var c = Ui.Hex(palette.Tile1);
        return new Ellipse
        {
            Width = IconCell,
            Height = IconCell,
            IsHitTestVisible = false,
            Fill = new RadialGradientBrush
            {
                GradientStops =
                {
                    new GradientStop { Color = Ui.WithAlpha(c, 0.62), Offset = 0 },
                    new GradientStop { Color = Ui.WithAlpha(c, 0.26), Offset = 0.5 },
                    new GradientStop { Color = Ui.WithAlpha(c, 0), Offset = 1 },
                },
            },
        };
    }

    /// <summary>The pill's soft inner glow: white 10% along the inside top, gone by 60% of the height, plus a faint
    /// light from the left where the icon sits.</summary>
    private static Grid InnerGlow()
    {
        var g = new Grid { IsHitTestVisible = false, CornerRadius = new CornerRadius(PillRadius - 1) };
        g.Children.Add(new Border
        {
            Background = new LinearGradientBrush
            {
                StartPoint = new Point(0.5, 0),
                EndPoint = new Point(0.5, 1),
                GradientStops =
                {
                    new GradientStop { Color = Ui.WithAlpha(Colors.White, 0.10), Offset = 0 },
                    new GradientStop { Color = Ui.WithAlpha(Colors.White, 0.03), Offset = 0.45 },
                    new GradientStop { Color = Ui.WithAlpha(Colors.White, 0), Offset = 0.6 },
                },
            },
        });
        g.Children.Add(new Border
        {
            Background = new RadialGradientBrush
            {
                Center = new Point(0.12, 0.5),
                GradientOrigin = new Point(0.12, 0.5),
                RadiusX = 0.45,
                RadiusY = 1.2,
                GradientStops =
                {
                    new GradientStop { Color = Ui.WithAlpha(Colors.White, 0.07), Offset = 0 },
                    new GradientStop { Color = Ui.WithAlpha(Colors.White, 0), Offset = 1 },
                },
            },
        });
        return g;
    }

    private static TextBlock Label(string text) => new()
    {
        Text = text,
        FontSize = LabelSize,
        FontWeight = FontWeights.Medium,
        Foreground = Ui.White(1),
        VerticalAlignment = VerticalAlignment.Center,
        TextTrimming = TextTrimming.CharacterEllipsis,
    };

    /// <summary>The selected pill's fill: white 13% (rgba(255,255,255,0.13), brief 2).</summary>
    private static SolidColorBrush PillFill() => new(Ui.WithAlpha(Colors.White, 0.13));

    /// <summary>A row's icon at full white when selected, a touch dimmer otherwise.</summary>
    private const double IdleIconOpacity = 0.8;

    private SelectItemButton Row(ModuleItemViewModel m, int number)
    {
        // Count badge (My Activity: the recommendations waiting).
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
            Visibility = Visibility.Collapsed,
        };
        var label = Label(m.Name);
        label.Margin = new Thickness(5, 0, 0, 0); // 12 px from the 26 px image (it sits 7 px inside its 40 px cell)

        var glow = IconGlow(m.Palette);
        var image = SideIcon(m.IconKey, IconSize);
        var icon = new Grid { Width = IconCell, Height = IconCell, VerticalAlignment = VerticalAlignment.Center };
        icon.Children.Add(glow);
        icon.Children.Add(image);
        image.HorizontalAlignment = HorizontalAlignment.Center;
        image.VerticalAlignment = VerticalAlignment.Center;

        var inner = InnerGlow();
        var content = Ui.Columns(Ui.Auto, Ui.Star(), Ui.Auto);
        content.Height = RowHeight;
        content.Children.Add(inner.At(0, 0, columnSpan: 3));
        var cells = Ui.Columns(Ui.Auto, Ui.Star(), Ui.Auto);
        cells.Padding = new Thickness(7, 0, 8, 0);
        cells.Children.Add(icon.At(0, 0));
        cells.Children.Add(label.At(0, 1));
        cells.Children.Add(badge.At(0, 2));
        content.Children.Add(cells.At(0, 0, columnSpan: 3));

        var b = new SelectItemButton(AutomationControlType.ListItem)
        {
            Content = content,
            Padding = new Thickness(0),
            CornerRadius = new CornerRadius(PillRadius),
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            VerticalContentAlignment = VerticalAlignment.Stretch,
            Command = _shell.SelectModuleCommand,
            CommandParameter = m.Id,
            Group = this,
        };
        b.SelectAction = () => { if (_shell.SelectModuleCommand.CanExecute(m.Id)) _shell.SelectModuleCommand.Execute(m.Id); };
        b.BorderThickness = new Thickness(1);
        var key = number == 10 ? "0" : number.ToString(System.Globalization.CultureInfo.InvariantCulture);
        AutomationProperties.SetName(b, m.Name);
        AutomationProperties.SetAcceleratorKey(b, "Control+" + key);
        ToolTipService.SetToolTip(b, $"{m.Name}  (Ctrl+{key})");
        _binder.On(m, nameof(ModuleItemViewModel.Palette), () => icon.Children[0] = glow = IconGlow(m.Palette));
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
                count.Foreground = fg;
                inner.Visibility = Visibility.Collapsed;
                glow.Visibility = Visibility.Collapsed;
            }
            else
            {
                if (on) Ui.Style(b, PillFill(), PillFill(), PillFill(), Ui.White(1), Ui.White(0.22));
                else Ui.Style(b, Ui.Transparent, Ui.White(0.05), Ui.White(0.04), Ui.White(1), Ui.Transparent);
                inner.Visibility = Ui.Show(on);
                glow.Visibility = Ui.Show(on);
            }
            image.Opacity = on || HighContrast.IsOn ? 1 : IdleIconOpacity;
            count.Text = m.Badge.ToString(System.Globalization.CultureInfo.CurrentCulture);
            badge.Visibility = Ui.Show(m.Badge > 0);
            b.IsSelected = on;
            if (b.FocusState == FocusState.Unfocused && !_rows.Exists(r => r.FocusState != FocusState.Unfocused)) Roving.Reset(_rows);
        });
        return b;
    }

    /// <summary>The subtle settings gear pinned bottom left (brief 2): the rendered gear, no fill until hovered; it
    /// opens Settings (as Ctrl+, does). The only settings button: the title bar has none.</summary>
    private Button SettingsGear()
    {
        var gear = SideIcon("settings", 22);
        gear.Opacity = 0.78;
        var b = new Button
        {
            Content = gear,
            Width = 34,
            Height = 34,
            Padding = new Thickness(0),
            Margin = new Thickness(10, 4, 0, 0),
            CornerRadius = new CornerRadius(17),
            BorderThickness = new Thickness(0),
            HorizontalAlignment = HorizontalAlignment.Left,
            Command = _shell.OpenSettingsCommand,
        };
        Ui.Style(b, Ui.Transparent, Ui.White(0.08), Ui.White(0.05), Ui.White(1), Ui.Transparent);
        b.PointerEntered += (_, _) => gear.Opacity = 1;
        b.PointerExited += (_, _) => gear.Opacity = 0.78;
        AutomationProperties.SetName(b, Loc.T("Settings"));
        AutomationProperties.SetAcceleratorKey(b, "Control+Comma");
        ToolTipService.SetToolTip(b, Loc.T("Settings") + "  (Ctrl+,)");
        return b;
    }
}

/// <summary>
/// The title bar's right-hand tools, left of the caption buttons (CleanMyMac keeps them in the window's top bar;
/// mockup .tb-util): small round translucent buttons (30 px, white 10%
/// with a 1 px white 12% rim, a 15 px glyph): snow (holiday only) and sound. Settings is the gear at the bottom of the
/// sidebar (brief 2).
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
        tools.Children.Add(snow);
        tools.Children.Add(sound);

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

    /// <summary>A small round translucent toggle (30 px, white 10%, 1 px white 12% rim; the glyph shows on or off).</summary>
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
}
