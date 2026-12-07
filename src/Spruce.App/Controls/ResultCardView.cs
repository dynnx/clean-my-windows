using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Spruce.App.Infrastructure;
using Spruce.Presentation.ViewModels;

namespace Spruce.App.Controls;

/// <summary>
/// One result card (DESIGN.md §1.6, §2): white 12% glass, radius 18, a small dial, the module label, a big number
/// with its unit, one line of detail and a "Review details" link. While running the number counts down (the
/// view-model's DisplayValue) and a small check appears when the card's part is done.
/// </summary>
public sealed partial class ResultCardView : UserControl
{
    private readonly ResultCardViewModel _card;
    private readonly RingDial _ring = new();
    private readonly TextBlock _value = new() { FontSize = 30, FontWeight = FontWeights.SemiBold, FontFamily = Ui.Display, Foreground = Ui.White(1), TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly TextBlock _unit = new() { FontSize = 15, FontWeight = FontWeights.SemiBold, Foreground = Ui.White(0.85), Margin = new Thickness(5, 0, 0, 5), VerticalAlignment = VerticalAlignment.Bottom };
    private readonly Border _done;
    private readonly Binder _binder = new();

    public ResultCardView(ResultCardViewModel card, Action<string>? onReview, bool holiday)
    {
        _card = card;
        var stack = new StackPanel { Spacing = 4 };
        if (card.HasRing)
        {
            _ring.Set(card.Ring ?? 0);
            _ring.HorizontalAlignment = HorizontalAlignment.Left;
            _ring.Margin = new Thickness(0, 0, 0, 6);
            stack.Children.Add(_ring);
        }
        var labelRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 7 };
        var icon = Icons.ForKey(card.Key);
        if (icon is not null) labelRow.Children.Add(Icons.Create(icon, 15, Ui.White(0.85)));
        labelRow.Children.Add(Ui.Text(card.Label, 14, 0.88, semibold: true));
        stack.Children.Add(labelRow);

        var valueRow = new StackPanel { Orientation = Orientation.Horizontal };
        valueRow.Children.Add(_value);
        valueRow.Children.Add(_unit);
        stack.Children.Add(valueRow);
        var sub = Ui.Text(card.Sub, 13, 0.72);
        stack.Children.Add(sub);

        if (card.HasReview && onReview is not null)
        {
            var linkContent = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4 };
            linkContent.Children.Add(Ui.Text(Loc.T("ReviewDetails"), 13.5, 0.95, semibold: true));
            linkContent.Children.Add(Icons.Create("chevR", 12, Ui.White(0.9), 2));
            var link = Ui.Plain(linkContent, radius: 8);
            link.HorizontalAlignment = HorizontalAlignment.Left;
            link.Padding = new Thickness(0, 4, 6, 4);
            link.Margin = new Thickness(-2, 6, 0, 0);
            AutomationProperties.SetName(link, Loc.F("ReviewDetailsFor", card.Label));
            link.Click += (_, _) => onReview(card.Key);
            stack.Children.Add(link);
        }

        _done = new Border
        {
            Width = 22,
            Height = 22,
            CornerRadius = new CornerRadius(11),
            Background = Ui.White(0.95),
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Top,
            Child = Icons.Create("check", 14, Ui.Brush("#1D1A2C"), 2.6),
            Visibility = Visibility.Collapsed,
        };

        var cardBorder = Ui.Card(stack, padding: new Thickness(18, 16, 18, 14));
        var host = new Grid { MinWidth = 150, MaxWidth = 230, Height = 186 };
        cardBorder.MinHeight = 186;
        host.Children.Add(cardBorder);
        var doneHost = new Grid { Margin = new Thickness(0, 12, 12, 0) };
        doneHost.Children.Add(_done);
        host.Children.Add(doneHost);
        Cap = SnowCap.Attach(host, 200, -8);
        Cap.SetActive(holiday);
        Content = host;
        AutomationProperties.SetName(this, card.Label);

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
