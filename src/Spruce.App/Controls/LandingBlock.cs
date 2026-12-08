using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Spruce.App.Infrastructure;
using Spruce.App.Pages;
using Spruce.Presentation.Infrastructure;
using Spruce.Presentation.Models;

namespace Spruce.App.Controls;

/// <summary>
/// The right-hand column of a landing screen (the owner's brief 2): the module name as a large crisp white title (40 px,
/// light), a muted two-line sentence (15 px at 78% white), a stack of three feature rows (each a mini 3D badge, a
/// rounded hexagon or a shield in its own colour with a glossy top and a soft coloured shadow, then a 15 px semibold
/// label), then the frosted "Configure Scan" pill (<see cref="SetConfigure"/>) and optional extras (Cleanup's "Undo
/// cleanup", Space Lens's drive chips). Left-aligned. Type steps down on small windows (<see cref="Fit"/>).
/// </summary>
public sealed class LandingBlock
{
    public const double TitleSize = 40, SubSize = 15, SubOpacity = 0.78, BadgeSize = 30, FeatureLabelSize = 15;

    private readonly (string Icon, string Label)[] _features;
    private readonly StackPanel _featureRows = new() { Spacing = 16, Margin = new Thickness(0, 30, 0, 0) };
    private readonly List<(Grid Host, string Icon, int Index)> _badges = [];
    private readonly List<TextBlock> _labels = [];
    private readonly Border _configure = new() { Margin = new Thickness(0, 26, 0, 0), HorizontalAlignment = HorizontalAlignment.Left, Visibility = Visibility.Collapsed };

    public LandingBlock(ModuleId module)
    {
        _features = For(module);
        Title.TextWrapping = TextWrapping.WrapWholeWords;
        Sub.TextWrapping = TextWrapping.WrapWholeWords;
        Root.Children.Add(Title);
        Root.Children.Add(Sub);
        int i = 0;
        foreach (var (icon, label) in _features)
        {
            var host = new Grid { Width = BadgeSize, Height = BadgeSize };
            _badges.Add((host, icon, i++));
            var text = new TextBlock { Text = label, FontSize = FeatureLabelSize, FontWeight = FontWeights.SemiBold, FontFamily = Ui.Body, Foreground = Ui.White(1), VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
            _labels.Add(text);
            var row = Ui.Columns(Ui.Auto, Ui.Star());
            row.Height = BadgeSize + 2;
            row.ColumnSpacing = 14;
            row.Children.Add(host.At(0, 0));
            row.Children.Add(text.At(0, 1));
            _featureRows.Children.Add(row);
        }
        if (_features.Length > 0) Root.Children.Add(_featureRows);
        Root.Children.Add(_configure);
        Root.Children.Add(Extra);
    }

    public StackPanel Root { get; } = new() { Spacing = 0, HorizontalAlignment = HorizontalAlignment.Left };

    public TextBlock Title { get; } = new() { FontSize = TitleSize, FontWeight = FontWeights.Light, FontFamily = Ui.Display, Foreground = Ui.White(1), CharacterSpacing = -10, LineHeight = 46, LineStackingStrategy = LineStackingStrategy.BlockLineHeight };

    /// <summary>Two lines at most widths (max 340 px).</summary>
    public TextBlock Sub { get; } = new() { FontSize = SubSize, FontFamily = Ui.Body, Foreground = Ui.White(SubOpacity), Margin = new Thickness(0, 10, 0, 0), MaxWidth = 340, HorizontalAlignment = HorizontalAlignment.Left, LineHeight = 21, LineStackingStrategy = LineStackingStrategy.BlockLineHeight };

    /// <summary>Holds extras under the feature rows; its own visibility belongs to the landing, not to the extra.</summary>
    public Border Extra { get; } = new() { Margin = new Thickness(0, 26, 0, 0), HorizontalAlignment = HorizontalAlignment.Left };

    public void SetExtra(FrameworkElement? extra)
    {
        Extra.Child = extra;
        Extra.Visibility = Ui.Show(extra is not null);
        if (extra is not null) extra.HorizontalAlignment = HorizontalAlignment.Left;
        if (extra is not null && _configure.Visibility == Visibility.Visible) Extra.Margin = new Thickness(0, 14, 0, 0);
    }

    /// <summary>The "Configure Scan" pill (and its note) under the feature rows; null hides it.</summary>
    public void SetConfigure(FrameworkElement? pill)
    {
        _configure.Child = pill;
        _configure.Visibility = Ui.Show(pill is not null);
        Extra.Margin = new Thickness(0, pill is null ? 26 : 14, 0, 0);
    }

    /// <summary>Feature badges take the module's colours: the first in the module's own hue, the other two turned 32°
    /// either side of it, so each row has its own colour that still belongs to the tab.</summary>
    public void SetPalette(ModulePalette palette)
    {
        var (h, sat, _) = ModulePalette.ToHsl(palette.Top);
        double s = Math.Max(sat, 0.55);
        foreach (var (host, icon, index) in _badges)
        {
            var hue = ModulePalette.Hsl(h + index switch { 0 => 0, 1 => 32, _ => -32 }, s, 0.56);
            var shape = icon is "shield" or "lock" or "eye" or "check" ? GridPageStyle.BadgeShape.Shield : GridPageStyle.BadgeShape.Hexagon;
            host.Children.Clear();
            host.Children.Add(GridPageStyle.Badge(icon, hue, BadgeSize, shape));
        }
    }

    /// <summary>Steps the type down when the window is small (content area <paramref name="width"/> × <paramref name="height"/>).</summary>
    public void Fit(double width, double height)
    {
        // The minimum window (960 x 640, content 740 x 592) keeps the full sizes; only a smaller area steps down.
        bool small = width < 700 || height < 560;
        Title.FontSize = small ? 34 : TitleSize;
        Title.LineHeight = small ? 40 : 46;
        Sub.FontSize = small ? 14 : SubSize;
        Sub.LineHeight = small ? 19 : 21;
        _featureRows.Margin = new Thickness(0, small ? 22 : 30, 0, 0);
        _featureRows.Spacing = small ? 12 : 16;
        foreach (var l in _labels) l.FontSize = small ? 14 : FeatureLabelSize;
    }

    /// <summary>Three things each module does, from FEATURES.md (icon key, label); same icons as mockup S.landingCopy.
    /// My Tools and App Installer are grid pages with no landing: none.</summary>
    public static (string Icon, string Label)[] For(ModuleId module) => module switch
    {
        ModuleId.Smart => [("clock", Loc.T("FeatQuickScan")), ("gear", Loc.T("FeatTuneUp")), ("shield", Loc.T("FeatSecurity"))],
        ModuleId.Cleanup => [("trash", Loc.T("FeatSystemJunk")), ("globe", Loc.T("FeatBrowserCaches")), ("download", Loc.T("FeatUpdateLeftovers"))],
        ModuleId.Protection => [("shield", Loc.T("FeatMalware")), ("eye", Loc.T("FeatPrivacy")), ("lock", Loc.T("FeatDefender"))],
        ModuleId.Performance => [("startup", Loc.T("FeatStartup")), ("gear", Loc.T("FeatMaintenance")), ("rocket", Loc.T("FeatPresets"))],
        ModuleId.Applications => [("trash", Loc.T("FeatUninstaller")), ("download", Loc.T("FeatUpdater")), ("applications", Loc.T("FeatBuiltIn"))],
        ModuleId.Clutter => [("file", Loc.T("FeatLargeOld")), ("archive", Loc.T("FeatDuplicates")), ("photo", Loc.T("FeatSimilarPhotos"))],
        ModuleId.Lens => [("folder", Loc.T("FeatFolderMap")), ("sort", Loc.T("FeatBiggest")), ("check", Loc.T("FeatSafeRemoval"))],
        ModuleId.Tweaks => [("taskbar", Loc.T("FeatTaskbarStart")), ("folder", Loc.T("FeatExplorerMenus")), ("undo", Loc.T("FeatUndoAny"))],
        // Grid pages (their own header and cards): no landing, so no feature rows.
        ModuleId.Tools or ModuleId.Installer => [],
        _ => [],
    };
}
