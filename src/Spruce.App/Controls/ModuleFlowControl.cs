using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Spruce.App.Infrastructure;
using Spruce.Presentation.ViewModels;

namespace Spruce.App.Controls;

/// <summary>Per-module extras for the standard flow.</summary>
public sealed class FlowOptions
{
    /// <summary>Art id in assets\art (module id).</summary>
    public required string ArtKey { get; init; }
    /// <summary>A card's "Review details" link. Default: the flow's OpenReviewCommand(card key).</summary>
    public Action<string>? OnReview { get; init; }
    /// <summary>Shown under the landing sentence (Idle only).</summary>
    public FrameworkElement? LandingExtra { get; init; }
    /// <summary>Shown under the result cards (Results only), e.g. Smart Care's recommendation tiles.</summary>
    public FrameworkElement? ResultsExtra { get; init; }
}

/// <summary>
/// The standard module flow (DESIGN.md §1, §5; docs/PRESENTATION.md ModuleFlowViewModel):
/// landing art + title + sentence + the round button → scanning (ring fills, path ticker, art in motion) →
/// result cards that slide up one after another → review pane → running (cards count down) → a check that draws
/// itself, "Well done!", stats that count up. Everything is driven by the view-model's State.
/// </summary>
public sealed partial class ModuleFlowControl : UserControl
{
    private const double ArtLarge = 312, ArtSmall = 168;

    private readonly ModuleFlowViewModel _flow;
    private readonly ShellViewModel _shell;
    private readonly FlowOptions _options;
    private readonly Binder _binder = new();

    private readonly Grid _flowLayer;
    private readonly Grid _reviewLayer = new() { Visibility = Visibility.Collapsed };
    private readonly ArtView _art = new(ArtLarge);
    private readonly Ellipse _glow = new() { Width = 420, Height = 420, IsHitTestVisible = false };
    private readonly Grid _artArea = new();
    private readonly CheckDraw _check = new() { Visibility = Visibility.Collapsed, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 24, 0, 18) };
    private readonly TextBlock _title = Ui.Title("");
    private readonly TextBlock _sub = Ui.Sentence("");
    private readonly StackPanel _texts = new() { Spacing = 8, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(24, 0, 24, 0) };
    private readonly Grid _cardsRow = new() { ColumnSpacing = 14, HorizontalAlignment = HorizontalAlignment.Center, MaxWidth = 1060, Margin = new Thickness(28, 18, 28, 0) };
    private readonly StackPanel _doneBlock = new() { Spacing = 22, HorizontalAlignment = HorizontalAlignment.Center, Visibility = Visibility.Collapsed, Margin = new Thickness(0, 26, 0, 0) };
    private readonly StackPanel _stats = new() { Orientation = Orientation.Horizontal, Spacing = 0, HorizontalAlignment = HorizontalAlignment.Center };
    private readonly StackPanel _donePills = new() { Orientation = Orientation.Horizontal, Spacing = 14, HorizontalAlignment = HorizontalAlignment.Center };
    private readonly TextBlock _error = Ui.Sentence("", 15, 0.9);
    private readonly ScanButton _button = new();
    private readonly SnowCap _buttonCap;
    private readonly TextBlock _ticker = new() { FontSize = 12.5, Foreground = Ui.White(0.72), HorizontalAlignment = HorizontalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 560, Height = 18, FontFamily = new FontFamily("Cascadia Mono, Consolas") };
    private readonly Button _back;
    private readonly List<ResultCardView> _cardViews = [];
    private ReviewPane? _review;
    private FlowState _last = (FlowState)(-1);
    private bool _artSmall;

    public ModuleFlowControl(ModuleFlowViewModel flow, ShellViewModel shell, FlowOptions options)
    {
        _flow = flow;
        _shell = shell;
        _options = options;

        // Art with a soft lighter field behind it (inside the content, DESIGN.md §3).
        _glow.Fill = new RadialGradientBrush
        {
            GradientStops =
            {
                new GradientStop { Color = Ui.WithAlpha(Microsoft.UI.Colors.White, 0.25), Offset = 0 },
                new GradientStop { Color = Ui.WithAlpha(Microsoft.UI.Colors.White, 0), Offset = 1 },
            },
        };
        _artArea.Children.Add(_glow);
        _artArea.Children.Add(_art);
        _artArea.Children.Add(_check);
        _art.HorizontalAlignment = HorizontalAlignment.Center;
        _art.Margin = new Thickness(0, -20, 0, -28);

        _texts.Children.Add(_title);
        _texts.Children.Add(_sub);

        var middle = new StackPanel { Spacing = 14, HorizontalAlignment = HorizontalAlignment.Stretch };
        if (options.LandingExtra is { } le) { le.HorizontalAlignment = HorizontalAlignment.Center; middle.Children.Add(le); }
        middle.Children.Add(_cardsRow);
        if (options.ResultsExtra is { } re) { re.Margin = new Thickness(28, 0, 28, 0); middle.Children.Add(re); }
        _doneBlock.Children.Add(_stats);
        _doneBlock.Children.Add(_donePills);
        middle.Children.Add(_doneBlock);
        _error.Margin = new Thickness(0, 18, 0, 0);
        middle.Children.Add(_error);

        var buttonArea = new StackPanel { Spacing = 0, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, 0, 18) };
        var buttonHost = new Grid { HorizontalAlignment = HorizontalAlignment.Center };
        buttonHost.Children.Add(_button);
        buttonArea.Children.Add(buttonHost);
        buttonArea.Children.Add(_ticker);
        _buttonCap = SnowCap.Attach(_button.CapHost, 96, -5, _button);
        _button.Command = flow.PrimaryCommand;

        _flowLayer = Ui.Rows(Ui.Auto, Ui.Auto, Ui.Star(), Ui.Auto);
        _flowLayer.Padding = new Thickness(0, 30, 0, 0);
        _flowLayer.Children.Add(_artArea.At(0));
        _flowLayer.Children.Add(_texts.At(1));
        _flowLayer.Children.Add(middle.At(2));
        _flowLayer.Children.Add(buttonArea.At(3));

        _back = Ui.Pill(Loc.T("StartOver"), PillKind.Ghost, flow.BackCommand, "chevL", height: 32);
        _back.HorizontalAlignment = HorizontalAlignment.Left;
        _back.VerticalAlignment = VerticalAlignment.Top;
        _back.Margin = new Thickness(24, 4, 0, 0);
        _flowLayer.Children.Add(_back.At(0));

        var undo = Ui.Pill(Loc.T("UndoHistory"), PillKind.Ghost, null, "undo", height: 40);
        undo.Click += (_, _) => App.Window?.OpenSettings("undo");
        var done = Ui.Pill(Loc.T("Done"), PillKind.White, flow.DoneCommand, height: 40);
        done.Padding = new Thickness(36, 0, 36, 0);
        _donePills.Children.Add(undo);
        _donePills.Children.Add(done);

        var root = new Grid();
        root.Children.Add(_flowLayer);
        root.Children.Add(_reviewLayer);
        Content = root;

        _binder.On(flow, nameof(ModuleFlowViewModel.State), ApplyState);
        _binder.On(flow, nameof(ModuleFlowViewModel.Progress), () => _button.SetProgress(flow.Progress));
        _binder.On(flow, nameof(ModuleFlowViewModel.Ticker), () => _ticker.Text = flow.Ticker);
        _binder.On(flow, [nameof(ModuleFlowViewModel.Sub), nameof(ModuleFlowViewModel.ResultTitle), nameof(ModuleFlowViewModel.ResultSub), nameof(ModuleFlowViewModel.DoneTitle), nameof(ModuleFlowViewModel.DoneSub), nameof(ModuleFlowViewModel.ErrorMessage)], ApplyTexts);
        _binder.On(flow, nameof(ModuleFlowViewModel.Review), WatchReview);
        _binder.OnCollection(flow.Cards, RebuildCards);
        _binder.On(shell, [nameof(ShellViewModel.IsHoliday), nameof(ShellViewModel.CurrentPalette)], ApplyTheme);
        _binder.On(shell, nameof(ShellViewModel.EffectiveReduceMotion), () => { _button.RefreshMotion(); _art.ApplyMotion(); });
        Loaded += (_, _) => _button.RefreshMotion();
    }

    public ModuleFlowViewModel Flow => _flow;

    /// <summary>The module became visible: pop the art in (scale 0.92 → 1, spring) and fade the title up.</summary>
    public void OnShown()
    {
        if (!_flow.IsLanding) return;
        Motion.SpringFrom(_art, 0.92f, 0, _art.ArtSize / 2, _art.ArtSize / 2, 0.8f, 60);
        Motion.SlideIn(_texts, 8, 300, 60);
    }

    private Binder? _reviewBinder;

    private void WatchReview()
    {
        _reviewBinder?.Dispose();
        _reviewBinder = new Binder();
        _binder.Own(_reviewBinder);
        if (_flow.Review is { } review)
            _reviewBinder.On(review, [nameof(ReviewViewModel.TotalSelectedText), nameof(ReviewViewModel.SelectedCount)], ApplyButton);
        else ApplyButton();
    }

    private void ApplyTheme()
    {
        _button.SetPalette(_shell.CurrentPalette);
        _buttonCap.SetActive(_shell.IsHoliday);
        foreach (var c in _cardViews) c.Cap.SetActive(_shell.IsHoliday);
        _art.SetArt(_options.ArtKey, _flow.ArtState, _shell.IsHoliday);
        ApplyTexts();
    }

    private void ApplyTexts()
    {
        switch (_flow.State)
        {
            case FlowState.Results:
            case FlowState.Running:
            case FlowState.Review:
                _title.Text = _flow.ResultTitle;
                _sub.Text = _flow.ResultSub;
                _title.FontSize = 30;
                break;
            case FlowState.Done:
                _title.Text = _flow.DoneTitle;
                _sub.Text = _flow.DoneSub;
                _title.FontSize = 34;
                break;
            case FlowState.Error:
                _title.Text = _flow.Title;
                _sub.Text = _flow.Sub;
                _error.Text = _flow.ErrorMessage;
                _title.FontSize = 34;
                break;
            default:
                _title.Text = _flow.Title;
                _sub.Text = _flow.Sub;
                _title.FontSize = 34;
                break;
        }
    }

    private void ApplyButton()
    {
        _button.Label = _flow.PrimaryLabel;
        _button.IsBusy = _flow.IsBusy;
        _button.SubLabel = _flow.State is FlowState.Results or FlowState.Review && _flow.Review is { TotalSelectedBytes: > 0 } r
            ? r.TotalSelectedText
            : "";
    }

    private void ApplyState()
    {
        var s = _flow.State;
        var previous = _last;
        _last = s;
        ApplyTexts();
        ApplyButton();

        // Art: small on results, hidden behind the check on done.
        _art.SetArt(_options.ArtKey, _flow.ArtState, _shell.IsHoliday);
        var small = _flow.IsArtSmall;
        if (small != _artSmall)
        {
            _artSmall = small;
            var from = small ? (float)(ArtLarge / ArtSmall) : (float)(ArtSmall / ArtLarge);
            _art.ArtSize = small ? ArtSmall : ArtLarge;
            _art.Margin = small ? new Thickness(0, -16, 0, -18) : new Thickness(0, -20, 0, -28);
            _glow.Width = _glow.Height = small ? 260 : 420;
            Motion.SpringFrom(_art, from, small ? 80 : -60, _art.ArtSize / 2, _art.ArtSize / 2, 0.8f, 80);
        }
        var done = s == FlowState.Done;
        _art.Visibility = Ui.Show(!done);
        _check.Visibility = Ui.Show(done);

        // Middle blocks.
        if (_options.LandingExtra is { } le) le.Visibility = Ui.Show(s == FlowState.Idle);
        _cardsRow.Visibility = Ui.Show(_flow.ShowCards);
        if (_options.ResultsExtra is { } re) re.Visibility = Ui.Show(s == FlowState.Results);
        _doneBlock.Visibility = Ui.Show(done);
        _error.Visibility = Ui.Show(_flow.ShowError);
        _back.Visibility = Ui.Show(s == FlowState.Results);

        // Round button: everywhere except the done screen (that has its own Done pill).
        _button.Visibility = Ui.Show(!done);
        _ticker.Visibility = Ui.Show(_flow.IsBusy);

        // Review pane replaces the flow.
        if (_flow.ShowReview && _flow.Review is { } review)
        {
            if (_review?.ViewModel != review)
            {
                _review = new ReviewPane(review);
                _reviewLayer.Children.Clear();
                _reviewLayer.Children.Add(_review);
            }
            _flowLayer.Visibility = Visibility.Collapsed;
            _reviewLayer.Visibility = Visibility.Visible;
            Motion.SlideIn(_reviewLayer, 18, 360);
        }
        else
        {
            if (_reviewLayer.Visibility == Visibility.Visible) Motion.SlideIn(_flowLayer, 10, 300);
            _reviewLayer.Visibility = Visibility.Collapsed;
            _flowLayer.Visibility = Visibility.Visible;
        }

        // Entrances.
        if (s == FlowState.Results && previous == FlowState.Scanning)
        {
            Motion.SlideIn(_texts, 12, 360, 40);
            for (int i = 0; i < _cardViews.Count; i++) Motion.SlideIn(_cardViews[i], 24, 450, 120 + 70 * i);
            if (_options.ResultsExtra is { } extra) Motion.SlideIn(extra, 16, 400, 120 + 70 * _cardViews.Count);
        }
        if (done && previous != FlowState.Done)
        {
            _check.Play();
            Motion.SlideIn(_texts, 8, 360, 200);
            BuildStats();
            Motion.SlideIn(_doneBlock, 12, 400, 380);
            if (_shell.IsHoliday) App.Window?.Celebrate();
        }
        if (s == FlowState.Idle && previous is FlowState.Done or FlowState.Results or FlowState.Error)
            Motion.SlideIn(_texts, 8, 300);
    }

    private void RebuildCards()
    {
        foreach (var v in _cardViews) v.Detach();
        _cardViews.Clear();
        _cardsRow.Children.Clear();
        _cardsRow.ColumnDefinitions.Clear();
        var onReview = _options.OnReview ?? (key => { if (_flow.OpenReviewCommand.CanExecute(key)) _flow.OpenReviewCommand.Execute(key); });
        int i = 0;
        foreach (var card in _flow.Cards)
        {
            _cardsRow.ColumnDefinitions.Add(new ColumnDefinition { Width = Ui.Star(), MaxWidth = 230 });
            var view = new ResultCardView(card, onReview, _shell.IsHoliday);
            Grid.SetColumn(view, i++);
            _cardsRow.Children.Add(view);
            _cardViews.Add(view);
        }
    }

    private void BuildStats()
    {
        _stats.Children.Clear();
        int i = 0;
        foreach (var stat in _flow.DoneStats)
        {
            if (i++ > 0) _stats.Children.Add(new Rectangle { Width = 1, Height = 46, Fill = Ui.White(0.25), Margin = new Thickness(26, 6, 26, 0), VerticalAlignment = VerticalAlignment.Center });
            var value = new TextBlock { FontSize = 34, FontWeight = FontWeights.SemiBold, FontFamily = Ui.Display, Foreground = Ui.White(1), HorizontalAlignment = HorizontalAlignment.Center };
            var label = Ui.Text(stat.Label, 14, 0.78);
            label.HorizontalAlignment = HorizontalAlignment.Center;
            var col = new StackPanel { Spacing = 2 };
            col.Children.Add(value);
            col.Children.Add(label);
            _stats.Children.Add(col);
            CountUp.Run(value, stat.Value);
        }
    }
}
