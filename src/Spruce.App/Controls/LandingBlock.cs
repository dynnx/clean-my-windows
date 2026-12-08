using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Spruce.App.Infrastructure;
using Spruce.Presentation.Infrastructure;
using Spruce.Presentation.Models;

namespace Spruce.App.Controls;

/// <summary>
/// The right-hand column of a landing screen (CleanMyMac 2024 Smart Care layout, mockup app.css .fl-land): the module
/// name in regular weight (46/52), one sentence at 72% white (17.5/24, at most 350 wide), then three feature rows (a
/// 30 px lavender tile with a white line glyph + a 16.5 px semibold label, 54 px pitch), then optional extras (Cleanup's
/// "Undo cleanup", Space Lens's drive chips). Left-aligned. Type steps down on small windows (<see cref="Fit"/>).
/// </summary>
public sealed class LandingBlock
{
    private readonly (string Icon, string Label)[] _features;
    private readonly StackPanel _featureRows = new() { Spacing = 24, Margin = new Thickness(0, 40, 0, 0) };
    private readonly List<(Grid Host, string Icon)> _tiles = [];
    private readonly List<TextBlock> _labels = [];

    public LandingBlock(ModuleId module)
    {
        _features = For(module);
        Title.TextWrapping = TextWrapping.WrapWholeWords;
        Sub.TextWrapping = TextWrapping.WrapWholeWords;
        Root.Children.Add(Title);
        Root.Children.Add(Sub);
        foreach (var (icon, label) in _features)
        {
            var host = new Grid { Width = 30, Height = 30 };
            _tiles.Add((host, icon));
            var text = new TextBlock { Text = label, FontSize = 16.5, FontWeight = FontWeights.SemiBold, FontFamily = Ui.Body, Foreground = Ui.White(1), VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
            _labels.Add(text);
            var row = Ui.Columns(Ui.Auto, Ui.Star());
            row.Height = 30;
            row.ColumnSpacing = 20;
            row.Children.Add(host.At(0, 0));
            row.Children.Add(text.At(0, 1));
            _featureRows.Children.Add(row);
        }
        if (_features.Length > 0) Root.Children.Add(_featureRows);
        Root.Children.Add(Extra);
    }

    public StackPanel Root { get; } = new() { Spacing = 0, HorizontalAlignment = HorizontalAlignment.Left };

    public TextBlock Title { get; } = new() { FontSize = 46, FontWeight = FontWeights.Normal, FontFamily = Ui.Display, Foreground = Ui.White(1), CharacterSpacing = -12, LineHeight = 52, LineStackingStrategy = LineStackingStrategy.BlockLineHeight };

    public TextBlock Sub { get; } = new() { FontSize = 17.5, FontFamily = Ui.Body, Foreground = Ui.White(0.72), Margin = new Thickness(0, 10, 0, 0), MaxWidth = 350, HorizontalAlignment = HorizontalAlignment.Left, LineHeight = 24, LineStackingStrategy = LineStackingStrategy.BlockLineHeight };

    /// <summary>Holds extras under the feature rows; its own visibility belongs to the landing, not to the extra.</summary>
    public Border Extra { get; } = new() { Margin = new Thickness(0, 26, 0, 0), HorizontalAlignment = HorizontalAlignment.Left };

    public void SetExtra(FrameworkElement? extra)
    {
        Extra.Child = extra;
        Extra.Visibility = Ui.Show(extra is not null);
        if (extra is not null) extra.HorizontalAlignment = HorizontalAlignment.Left;
    }

    /// <summary>Feature tiles take the module's tile colours (holiday palettes too).</summary>
    public void SetPalette(ModulePalette palette)
    {
        foreach (var (host, icon) in _tiles)
        {
            host.Children.Clear();
            host.Children.Add(Ui.FeatureTile(icon, 30, palette, 17, 9));
        }
    }

    /// <summary>Steps the type down when the window is small (content area <paramref name="width"/> × <paramref name="height"/>).</summary>
    public void Fit(double width, double height)
    {
        // The minimum window (960 x 640, content 728 x 592) keeps the full sizes, as the mockup does; only a smaller
        // area (the tour never makes one) steps down.
        bool small = width < 700 || height < 560;
        Title.FontSize = small ? 38 : 46;
        Title.LineHeight = small ? 44 : 52;
        Sub.FontSize = small ? 16 : 17.5;
        Sub.LineHeight = small ? 22 : 24;
        _featureRows.Margin = new Thickness(0, small ? 28 : 40, 0, 0);
        _featureRows.Spacing = small ? 18 : 24;
        foreach (var l in _labels) l.FontSize = small ? 15 : 16.5;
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
