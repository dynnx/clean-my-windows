using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Spruce.App.Infrastructure;
using Spruce.App.Shell;
using Spruce.Presentation.ViewModels;

namespace Spruce.App.Controls;

/// <summary>
/// One result card (DESIGN.md §1.6, §2): white 12% glass, radius 18, the module label, a small dial beside, a big number
/// with its unit, one line of detail and a "Review details" link. While running the number counts down (the
/// view-model's DisplayValue) and a small check appears when the card's part is done.
/// </summary>
public sealed partial class ResultCardView : UserControl
{
    private readonly ResultCardViewModel _card;
    private readonly RingDial _ring = new(38);
    private readonly TextBlock _value = new() { FontSize = 30, FontWeight = FontWeights.SemiBold, FontFamily = Ui.Display, Foreground = Ui.White(1), TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly TextBlock _unit = new() { FontSize = 15, FontWeight = FontWeights.SemiBold, Foreground = Ui.White(0.85), Margin = new Thickness(5, 0, 0, 5), VerticalAlignment = VerticalAlignment.Bottom };
    private readonly Border _done;
    private readonly Binder _binder = new();

    /// <summary>DESIGN.md §2: cards are 200 × 156 (a little wider on wide windows, narrower when five share a small one);
    /// the height leaves room for a two-line detail.</summary>
    public const double MaxCardWidth = 212, CardHeight = 156;

    public ResultCardView(ResultCardViewModel card, Action<string>? onReview, bool holiday, IShellUi ui)
    {
        _card = card;
        // Rows: label, big number (+ dial beside it), one line of detail, the link pinned to the bottom.
        var g = Ui.Rows(Ui.Auto, Ui.Auto, Ui.Auto, Ui.Star(), Ui.Auto);

        var labelRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 7, VerticalAlignment = VerticalAlignment.Center };
        var icon = Icons.ForKey(card.Key);
        if (icon is not null) labelRow.Children.Add(Icons.Create(icon, 15, Ui.White(0.85)));
        labelRow.Children.Add(Ui.Text(card.Label, 13.5, 0.88, semibold: true));
        // The label row gets the card's full width; the dial sits beside the big number, where the number already
        // shrinks to fit, so narrow cards never cut the label ("Protectio", "My Clutte").
        labelRow.MinHeight = 22;
        g.Children.Add(labelRow.At(0));

        // The number shrinks to the card's width rather than being cut ("16.75 GB" in a narrow card).
        var valueRow = new StackPanel { Orientation = Orientation.Horizontal };
        valueRow.Children.Add(_value);
        valueRow.Children.Add(_unit);
        var valueBox = new Viewbox { Child = valueRow, Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Bottom, Height = 38 };
        _done = new Border
        {
            Width = 22,
            Height = 22,
            CornerRadius = new CornerRadius(11),
            Background = Ui.White(0.95),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Child = Icons.Create("check", 14, Ui.Brush("#1D1A2C"), 2.6),
            Visibility = Visibility.Collapsed,
        };
        var valueLine = Ui.Columns(Ui.Star(), Ui.Auto);
        valueLine.ColumnSpacing = 6;
        valueLine.Margin = new Thickness(0, 8, -4, 0);
        valueLine.Children.Add(valueBox.At(0, 0));
        var dialCell = new Grid { Width = 38, Height = 38, VerticalAlignment = VerticalAlignment.Center };
        if (card.HasRing)
        {
            _ring.Set(card.Ring ?? 0);
            dialCell.Children.Add(_ring);
        }
        dialCell.Children.Add(_done);
        valueLine.Children.Add(dialCell.At(0, 1));
        g.Children.Add(valueLine.At(1));
        // The detail wraps to a second line instead of being cut ("maintenance tasks t…"); the copy is written to fit
        // two lines of the narrowest card, so the ellipsis is only a last resort.
        var sub = Ui.Text(card.Sub, 12.5, 0.72);
        sub.TextWrapping = TextWrapping.WrapWholeWords;
        sub.MaxLines = 2;
        sub.LineHeight = 16;
        sub.LineStackingStrategy = LineStackingStrategy.BlockLineHeight;
        sub.Margin = new Thickness(0, 3, 0, 0);
        ToolTipService.SetToolTip(sub, card.Sub);
        g.Children.Add(sub.At(2));

        if (card.HasReview && onReview is not null)
        {
            var linkContent = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4 };
            linkContent.Children.Add(Ui.Text(Loc.T("ReviewDetails"), 13, 0.95, semibold: true));
            linkContent.Children.Add(Icons.Create("chevR", 12, Ui.White(0.9), 2));
            var link = Ui.Plain(linkContent, radius: 8);
            link.HorizontalAlignment = HorizontalAlignment.Left;
            link.Padding = new Thickness(0, 3, 6, 3);
            link.Margin = new Thickness(-2, 0, 0, 0);
            link.MinHeight = 0;
            AutomationProperties.SetName(link, Loc.F("ReviewDetailsFor", card.Label));
            link.Click += (_, _) => onReview(card.Key);
            g.Children.Add(link.At(4));
        }

        var cardBorder = Ui.Card(g, padding: new Thickness(16, 14, 14, 10));
        var host = new Grid { MaxWidth = MaxCardWidth, Height = CardHeight };
        host.Children.Add(cardBorder);
        Cap = SnowCap.Attach(host, ui, 180, -8);
        host.SizeChanged += (_, e) => Cap.SetWidth(Math.Max(60, e.NewSize.Width - 12));
        Cap.SetActive(holiday);
        Content = host;
        AutomationProperties.SetName(this, card.Label);

        _binder.On(card, nameof(ResultCardViewModel.IsDone), () => _ring.Opacity = card.IsDone ? 0 : 1);
        _binder.On(card, [nameof(ResultCardViewModel.ValueText), nameof(ResultCardViewModel.UnitText), nameof(ResultCardViewModel.DisplayValue)], () =>
        {
            _value.Text = card.ValueText;
            _unit.Text = card.UnitText ?? "";
            _unit.Visibility = Ui.Show(!string.IsNullOrEmpty(card.UnitText));
        });
        _binder.On(card, nameof(ResultCardViewModel.IsDone), () =>
        {
            var was = _done.Visibility == Visibility.Visible;
            _done.Visibility = Ui.Show(card.IsDone);
            if (card.IsDone && !was) Motion.SpringFrom(_done, 0.4f, 0, 11, 11, 0.55f, 50);
        });
    }

    /// <summary>Unhooks from the card view-model (the flow calls this when it rebuilds the row).</summary>
    public void Detach() => _binder.Dispose();

    public SnowCap Cap { get; }
    public ResultCardViewModel Card => _card;
}
