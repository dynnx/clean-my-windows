using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Spruce.App.Infrastructure;

namespace Spruce.App.Pages;

/// <summary>
/// The measurements the two grid pages (My Tools and App Installer) share, from DESIGN.md §2 "My Tools": header 26 px
/// semibold with its sentence at 78 % white, a 40 px badge with radius 12, a 15.5 px bold card title and a 2–3 line
/// description at 72 % white. Both pages build their header and card texts here so they cannot drift apart.
/// </summary>
internal static class GridPageStyle
{
    public const double HeaderSize = 26, SentenceSize = 14, SentenceOpacity = 0.78;
    public const double BadgeSize = 40, BadgeRadius = 12;
    public const double CardTitleSize = 15.5, CardDescriptionSize = 13, CardDescriptionOpacity = 0.72, CardDescriptionLineHeight = 18;

    /// <summary>The page title ("My Tools", "App Installer").</summary>
    public static TextBlock HeaderTitle(string text) => new()
    {
        Text = text,
        FontSize = HeaderSize,
        FontWeight = FontWeights.SemiBold,
        FontFamily = Ui.Display,
        Foreground = Ui.White(1),
        CharacterSpacing = -10,
        TextWrapping = TextWrapping.WrapWholeWords,
    };

    /// <summary>The one-line sentence under the title.</summary>
    public static TextBlock HeaderSentence(string text)
    {
        var t = Ui.Text(text, SentenceSize, SentenceOpacity);
        t.TextWrapping = TextWrapping.WrapWholeWords;
        t.TextTrimming = TextTrimming.None;
        return t;
    }

    /// <summary>A card's bold white title.</summary>
    public static TextBlock CardTitle(string text) => new()
    {
        Text = text,
        FontSize = CardTitleSize,
        FontWeight = FontWeights.Bold,
        FontFamily = Ui.Display,
        Foreground = Ui.White(1),
        TextWrapping = TextWrapping.WrapWholeWords,
        Margin = new Thickness(0, 14, 0, 4),
    };

    /// <summary>A card's description: up to three lines at 72 % white, the whole text in its tooltip.</summary>
    public static TextBlock CardDescription(string text)
    {
        var d = Ui.Text(text, CardDescriptionSize, CardDescriptionOpacity);
        d.TextWrapping = TextWrapping.WrapWholeWords;
        d.MaxLines = 3;
        d.TextTrimming = TextTrimming.CharacterEllipsis;
        d.LineHeight = CardDescriptionLineHeight;
        ToolTipService.SetToolTip(d, text);
        return d;
    }
}
