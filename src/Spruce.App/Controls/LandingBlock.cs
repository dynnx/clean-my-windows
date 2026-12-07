using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Spruce.App.Infrastructure;
using Spruce.Presentation.Infrastructure;
using Spruce.Presentation.Models;

namespace Spruce.App.Controls;

/// <summary>
/// The right-hand column of a landing screen (CleanMyMac 2024 Smart Care layout): a very large title, one sentence,
/// then three feature rows (glossy module-colour tile + bold label), then optional extras (Cleanup's "Undo cleanup",
/// Space Lens's drive chips). Left-aligned. Type steps down on small windows (<see cref="Fit"/>).
/// </summary>
public sealed class LandingBlock
{
    private readonly (string Icon, string Label)[] _features;
    private readonly StackPanel _featureRows = new() { Spacing = 14, Margin = new Thickness(0, 30, 0, 0) };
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
            var host = new Grid { Width = 36, Height = 36 };
            _tiles.Add((host, icon));
            var text = new TextBlock { Text = label, FontSize = 19, FontWeight = FontWeights.SemiBold, FontFamily = Ui.Display, Foreground = Ui.White(1), VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
            _labels.Add(text);
            var row = Ui.Columns(Ui.Auto, Ui.Star());
            row.ColumnSpacing = 14;
            row.Children.Add(host.At(0, 0));
            row.Children.Add(text.At(0, 1));
            _featureRows.Children.Add(row);
        }
        if (_features.Length > 0) Root.Children.Add(_featureRows);
        Root.Children.Add(Extra);
    }

    public StackPanel Root { get; } = new() { Spacing = 0, HorizontalAlignment = HorizontalAlignment.Left, MaxWidth = 460 };

    public TextBlock Title { get; } = new() { FontSize = 56, FontWeight = FontWeights.SemiLight, FontFamily = Ui.Display, Foreground = Ui.White(1), CharacterSpacing = -20, LineHeight = 60, LineStackingStrategy = LineStackingStrategy.BlockLineHeight };

    public TextBlock Sub { get; } = new() { FontSize = 20, FontFamily = Ui.Body, Foreground = Ui.White(0.72), Margin = new Thickness(0, 14, 0, 0), LineHeight = 27, LineStackingStrategy = LineStackingStrategy.BlockLineHeight };

    /// <summary>Holds extras under the feature rows; its own visibility belongs to the landing, not to the extra.</summary>
    public Border Extra { get; } = new() { Margin = new Thickness(0, 22, 0, 0), HorizontalAlignment = HorizontalAlignment.Left };

    public void SetExtra(FrameworkElement? extra)
    {
        Extra.Child = extra;
        Extra.Visibility = Ui.Show(extra is not null);
        if (extra is not null) extra.HorizontalAlignment = HorizontalAlignment.Left;
    }

    /// <summary>Feature tiles take the module colour (holiday palettes too).</summary>
    public void SetPalette(ModulePalette palette)
    {
        foreach (var (host, icon) in _tiles)
        {
            host.Children.Clear();
            host.Children.Add(Ui.GlossTile(icon, 36, palette, 19, 10));
        }
    }

    /// <summary>Steps the type down when the window is small (content area <paramref name="width"/> × <paramref name="height"/>).</summary>
    public void Fit(double width, double height)
    {
        bool small = width < 820 || height < 560;
        Title.FontSize = small ? 42 : 56;
        Title.LineHeight = small ? 46 : 60;
        Sub.FontSize = small ? 17 : 20;
        Sub.LineHeight = small ? 23 : 27;
        _featureRows.Margin = new Thickness(0, small ? 20 : 30, 0, 0);
        _featureRows.Spacing = small ? 10 : 14;
        foreach (var l in _labels) l.FontSize = small ? 16.5 : 19;
    }

    /// <summary>Three things each module does, from FEATURES.md (icon key, label).</summary>
    public static (string Icon, string Label)[] For(ModuleId module) => module switch
    {
        ModuleId.Smart => [("search", Loc.T("FeatQuickScan")), ("rocket", Loc.T("FeatTuneUp")), ("shield", Loc.T("FeatSecurity"))],
        ModuleId.Cleanup => [("trash", Loc.T("FeatSystemJunk")), ("globe", Loc.T("FeatBrowserCaches")), ("refresh", Loc.T("FeatUpdateLeftovers"))],
        ModuleId.Protection => [("shield", Loc.T("FeatMalware")), ("eye", Loc.T("FeatPrivacy")), ("lock", Loc.T("FeatDefender"))],
        ModuleId.Performance => [("startup", Loc.T("FeatStartup")), ("gear", Loc.T("FeatMaintenance")), ("rocket", Loc.T("FeatPresets"))],
        ModuleId.Applications => [("trash", Loc.T("FeatUninstaller")), ("refresh", Loc.T("FeatUpdater")), ("applications", Loc.T("FeatBuiltIn"))],
        ModuleId.Clutter => [("archive", Loc.T("FeatLargeOld")), ("file", Loc.T("FeatDuplicates")), ("photo", Loc.T("FeatSimilarPhotos"))],
        ModuleId.Lens => [("disk", Loc.T("FeatFolderMap")), ("sort", Loc.T("FeatBiggest")), ("trash", Loc.T("FeatSafeRemoval"))],
        _ => [],
    };
}
