using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Spruce.App.Infrastructure;
using Spruce.App.Shell;
using Spruce.Presentation.ViewModels;

namespace Spruce.App.Controls;

/// <summary>Per-module extras for the standard flow.</summary>
public sealed class FlowOptions
{
    /// <summary>Art id in assets\art (module id).</summary>
    public required string ArtKey { get; init; }
    /// <summary>A card's "Review details" link. Default: the flow's OpenReviewCommand(card key).</summary>
    public Action<string>? OnReview { get; init; }
    /// <summary>Shown under the landing's feature rows (Idle only).</summary>
    public FrameworkElement? LandingExtra { get; init; }
    /// <summary>Shown under the result cards (Results only), e.g. Smart Care's recommendation tiles.</summary>
    public FrameworkElement? ResultsExtra { get; init; }
    /// <summary>The round button's command. Default: the flow's PrimaryCommand (Tweaks asks first for Expert changes).</summary>
    public System.Windows.Input.ICommand? Primary { get; init; }
    /// <summary>The page's tab switch (top right, over the review header), so the review pane can keep clear of it. Set
    /// by <c>ModulePage</c>.</summary>
    public FrameworkElement? TabStrip { get; set; }
}

/// <summary>
/// The standard module flow (DESIGN.md §1, §5; docs/PRESENTATION.md ModuleFlowViewModel):
/// landing (tilting art on the left; title, sentence, three feature badges and Configure Scan on the right; the 86 px
/// round button floating at the bottom centre) → scanning (one column: ring fills, path ticker, art in
/// motion) → result cards that slide up one after another → review pane → running (cards count down) → a check
/// that draws itself, "Well done!", stats that count up. Everything is driven by the view-model's State; the
/// arrangement is <see cref="FlowLayout"/>, which always fits the window.
/// </summary>
public sealed partial class ModuleFlowControl : UserControl
{
    private const double ArtLarge = LandingStage.ArtLarge, ArtSmall = 168;

    private readonly ModuleFlowViewModel _flow;
    private readonly ShellViewModel _shell;
    private readonly IShellUi _ui;
    private readonly FlowOptions _options;
    private readonly Binder _binder = new();

    private readonly LandingStage _stage;
    private readonly Grid _reviewLayer = new() { Visibility = Visibility.Collapsed };
    private readonly ArtView _art;
    private readonly CheckDraw _check = new() { Visibility = Visibility.Collapsed, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 8, 0, 8) };
    private readonly LandingBlock _landing;
    private readonly TextBlock _title;
    private readonly TextBlock _sub;
    private readonly StackPanel _texts;
    private readonly StackPanel _middle = new() { Spacing = 12, HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly Grid _cardsRow = new() { ColumnSpacing = 14, HorizontalAlignment = HorizontalAlignment.Center, MaxWidth = 1100, Margin = new Thickness(28, 14, 28, 0) };
    private readonly StackPanel _doneBlock = new() { Spacing = 18, HorizontalAlignment = HorizontalAlignment.Center, Visibility = Visibility.Collapsed, Margin = new Thickness(0, 14, 0, 0) };
    private readonly StackPanel _stats = new() { Orientation = Orientation.Horizontal, Spacing = 0, HorizontalAlignment = HorizontalAlignment.Center };
    private readonly StackPanel _donePills = new() { Orientation = Orientation.Horizontal, Spacing = 14, HorizontalAlignment = HorizontalAlignment.Center };
    private readonly TextBlock _error = Ui.Sentence("", 15, 0.9);
    private readonly Grid _buttonHost;
    private readonly ScanButton _button;
    private readonly TextBlock _ticker;
    private readonly Button _back;
    private readonly List<ResultCardView> _cardViews = [];
    private ReviewPane? _review;
    private FlowState _last = (FlowState)(-1);
    private bool _artSmall;
    private readonly Button _done;
    private int _milestone; // last progress quarter announced (1..3) in this scan or run

    public ModuleFlowControl(ModuleFlowViewModel flow, ShellViewModel shell, IShellUi ui, FlowOptions options)
    {
        _flow = flow;
        _shell = shell;
        _ui = ui;
        _options = options;

        _middle.Children.Add(_cardsRow);
        if (options.ResultsExtra is { } re) { re.Margin = new Thickness(28, 0, 28, 0); _middle.Children.Add(re); }
        _doneBlock.Children.Add(_stats);
        _doneBlock.Children.Add(_donePills);
        _middle.Children.Add(_doneBlock);
        _error.Margin = new Thickness(0, 12, 0, 0);
        _middle.Children.Add(_error);

        _stage = new LandingStage(flow.Module.Id, _check, _middle);
        _art = _stage.Art;
        _landing = _stage.Landing;
        _title = _stage.ColumnTitle;
        _sub = _stage.ColumnSub;
        _texts = _stage.ColumnTexts;
        _buttonHost = _stage.ButtonHost;
        _button = _stage.Button;
        _ticker = _stage.Ticker;

        _title.FontWeight = FontWeights.Normal; // mockup .fl-title: regular weight, like the landing title
        _title.CharacterSpacing = -12;
        if (flow.CanConfigureScan)
        {
            // Configure Scan (brief 2): the frosted pill under the feature rows and the sheet it opens.
            _landing.SetConfigure(ConfigureScan.Pill(flow, _binder));
            ui.Sheets.BindSheet(_binder, flow, nameof(ModuleFlowViewModel.IsConfigureOpen), () => flow.IsConfigureOpen,
                () => ConfigureScan.Sheet(flow, ui, _binder, shell.CurrentPalette), () => flow.CancelConfigureCommand.Execute(null));
        }
        // Expert items ticked in the review (Cleanup's Prefetch rule): red second confirmation before the run.
        ui.Sheets.BindSheet(_binder, flow, nameof(ModuleFlowViewModel.IsExpertConfirmOpen), () => flow.IsExpertConfirmOpen,
            () => ui.Sheets.Confirm(Loc.T("ExpertConfirmTitle"), Loc.T("FlowExpertBody"), flow.ExpertPendingNames, Loc.T("CleanAnyway"),
                () => flow.ConfirmExpertRunCommand.Execute(null), () => flow.CancelExpertRunCommand.Execute(null), danger: true),
            () => flow.CancelExpertRunCommand.Execute(null));
        _landing.SetExtra(options.LandingExtra);
        _button.Command = options.Primary ?? flow.PrimaryCommand;

        _back = Ui.Pill(Loc.T("StartOver"), PillKind.Ghost, flow.BackCommand, "chevL", height: 32);
        _back.HorizontalAlignment = HorizontalAlignment.Left;
        _back.VerticalAlignment = VerticalAlignment.Top;
        _back.Margin = new Thickness(24, 4, 0, 0);

        var undo = Ui.Pill(Loc.T("UndoHistory"), PillKind.Ghost, null, "undo", height: 40);
        // The undo history lives on My Activity (brief 2).
        undo.Click += (_, _) => _shell.GoTo(Spruce.Presentation.Models.ModuleId.Activity);
        var done = Ui.Pill(Loc.T("Done"), PillKind.White, flow.DoneCommand, height: 40);
        done.Padding = new Thickness(36, 0, 36, 0);
        _done = done;
        _donePills.Children.Add(undo);
        _donePills.Children.Add(done);

        if (options.TabStrip is { } tabs) KeepBackClearOf(tabs);

        var root = new Grid();
        root.Children.Add(_stage);
        root.Children.Add(_back);
        root.Children.Add(_reviewLayer);
        Content = root;

        _binder.On(flow, nameof(ModuleFlowViewModel.State), ApplyState);
        _binder.On(flow, nameof(ModuleFlowViewModel.Progress), () =>
        {
            _button.SetProgress(flow.Progress);
            AnnounceProgress();
        });
        _binder.On(flow, nameof(ModuleFlowViewModel.Ticker), () => _ticker.Text = flow.Ticker);
        _binder.On(flow, [nameof(ModuleFlowViewModel.Sub), nameof(ModuleFlowViewModel.ResultTitle), nameof(ModuleFlowViewModel.ResultSub), nameof(ModuleFlowViewModel.DoneTitle), nameof(ModuleFlowViewModel.DoneSub), nameof(ModuleFlowViewModel.ErrorMessage)], ApplyTexts);
        _binder.On(flow, nameof(ModuleFlowViewModel.Review), WatchReview);
        _binder.OnCollection(flow.Cards, RebuildCards);
        _binder.On(shell, [nameof(ShellViewModel.IsHoliday), nameof(ShellViewModel.CurrentPalette)], ApplyTheme);
        _binder.On(shell, nameof(ShellViewModel.EffectiveReduceMotion), () =>
        {
            _button.RefreshMotion();
            _art.ApplyMotion();
            if (Motion.Reduced) _stage.Tilt.Rest(instant: true);
        });
        Loaded += (_, _) => _button.RefreshMotion();
    }

    public ModuleFlowViewModel Flow => _flow;

    /// <summary>
    /// "Start over" shares the top strip with the page's tab switch. When the full pill would reach the tabs (six
    /// Applications tabs in a 960 px window) it drops to its chevron, with the words as its tooltip and name.
    /// </summary>
    private void KeepBackClearOf(FrameworkElement tabs)
    {
        const double Gap = 12;
        var content = (StackPanel)_back.Content;
        var label = content.Children.OfType<TextBlock>().Last();
        var full = _back.Padding;
        ToolTipService.SetToolTip(_back, label.Text);
        void Check()
        {
            if (ActualWidth <= 0 || tabs.ActualWidth <= 0 || tabs.Visibility != Visibility.Visible) return;
            double tabsLeft;
            try { tabsLeft = tabs.TransformToVisual(this).TransformPoint(new global::Windows.Foundation.Point(0, 0)).X; }
            catch (ArgumentException) { return; }
            var probe = new TextBlock { Text = label.Text, FontSize = label.FontSize, FontWeight = label.FontWeight };
            probe.Measure(new global::Windows.Foundation.Size(double.PositiveInfinity, double.PositiveInfinity));
            double fullWidth = full.Left + 16 + content.Spacing + probe.DesiredSize.Width + full.Right;
            bool compact = _back.Margin.Left + fullWidth + Gap > tabsLeft;
            label.Visibility = Ui.Show(!compact);
            _back.Padding = compact ? new Thickness(9, 0, 9, 0) : full;
        }
        SizeChanged += (_, _) => Check();
        tabs.SizeChanged += (_, _) => Check();
        Loaded += (_, _) => Check();
    }

    /// <summary>The module became visible: pop the art in (scale 0.92 → 1, spring) and fade the texts up.</summary>
    public void OnShown()
    {
        if (_flow.State != FlowState.Idle) return;
        _stage.PopInArt();
        Motion.SlideIn(_landing.Root, 10, 320, 60);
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
        _stage.SetGlow(Ui.Hex(_shell.CurrentPalette.Glow));
        foreach (var c in _cardViews) c.Cap.SetActive(_shell.IsHoliday);
        _art.SetArt(_options.ArtKey, _flow.ArtState, _shell.IsHoliday);
        _landing.SetPalette(_shell.CurrentPalette);
        ApplyTexts();
    }

    private void ApplyTexts()
    {
        _landing.Title.Text = _flow.Title;
        _landing.Sub.Text = _flow.Sub;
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
        _art.SetArt(_options.ArtKey, _flow.ArtState, _shell.IsHoliday);

        bool landing = s == FlowState.Idle;
        bool modeChanges = landing != _stage.IsLanding;
        var done = s == FlowState.Done;
        _stage.SetLanding(landing, animate: previous != (FlowState)(-1), () =>
        {
            // Art: small on results, hidden behind the check on done.
            var small = _flow.IsArtSmall;
            if (small != _artSmall)
            {
                _artSmall = small;
                var from = small ? (float)(ArtLarge / ArtSmall) : (float)(ArtSmall / ArtLarge);
                _art.ArtSize = small ? ArtSmall : ArtLarge;
                _art.Margin = small ? new Thickness(0, -16, 0, -18) : new Thickness(0, -20, 0, -28);
                SizeGlow(landing);
                // A change of arrangement moves the art as a whole (FLIP); otherwise spring the size change.
                if (!modeChanges) Motion.SpringFrom(_art, from, small ? 80 : -60, _art.ArtSize / 2, _art.ArtSize / 2, 0.8f, 80);
            }
            SizeGlow(landing);
            _button.IsLanding = landing;
            _art.Visibility = Ui.Show(!done);
            _check.Visibility = Ui.Show(done);

            _landing.Root.Visibility = Ui.Show(landing);
            _texts.Visibility = Ui.Show(!landing);
            _middle.Visibility = Ui.Show(!landing);
            _cardsRow.Visibility = Ui.Show(_flow.ShowCards);
            if (_options.ResultsExtra is { } re) re.Visibility = Ui.Show(s == FlowState.Results);
            _doneBlock.Visibility = Ui.Show(done);
            _error.Visibility = Ui.Show(_flow.ShowError);
            _back.Visibility = Ui.Show(s == FlowState.Results);

            // Round button: everywhere except the done screen (that has its own Done pill).
            _buttonHost.Visibility = Ui.Show(!done);
            _ticker.Visibility = Ui.Show(_flow.IsBusy);
        });

        // Review pane replaces the flow.
        if (_flow.ShowReview && _flow.Review is { } review)
        {
            if (_review?.ViewModel != review)
            {
                _review = new ReviewPane(_ui, review, tabStrip: _options.TabStrip);
                _reviewLayer.Children.Clear();
                _reviewLayer.Children.Add(_review);
            }
            _stage.Visibility = Visibility.Collapsed;
            _reviewLayer.Visibility = Visibility.Visible;
            Motion.SlideIn(_reviewLayer, 18, 360);
        }
        else
        {
            if (_reviewLayer.Visibility == Visibility.Visible) Motion.SlideIn(_stage, 10, 300);
            _reviewLayer.Visibility = Visibility.Collapsed;
            _stage.Visibility = Visibility.Visible;
        }

        // Entrances.
        if (s == FlowState.Scanning && previous == FlowState.Idle)
            Motion.SlideIn(_texts, 12, 360, 80);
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
            if (_shell.IsHoliday)
            {
                // Burst from the check mark: lay out first so its place on screen is known.
                UpdateLayout();
                _ui.Celebrate(_check);
            }
        }
        if (landing && previous is FlowState.Done or FlowState.Results or FlowState.Error)
            Motion.SlideIn(_landing.Root, 8, 300);

        if (previous != (FlowState)(-1) && previous != s)
        {
            AnnounceState(s);
            // After this pass's layout, so the new state's controls exist and are visible.
            DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () => FocusFor(s));
        }
    }

    // ---------------- screen readers and keyboard (POLISH_PLAN Phase 2) ----------------

    /// <summary>Says what just happened: the scan started, what it found, that the run is done, or the error.</summary>
    private void AnnounceState(FlowState s)
    {
        _milestone = 0;
        switch (s)
        {
            case FlowState.Scanning:
                Announce.Say(this, Loc.F("A11yScanStarted", _flow.Title));
                break;
            case FlowState.Running:
                Announce.Say(this, Loc.T("A11yRunStarted"));
                break;
            case FlowState.Results:
                Announce.Say(this, Join(_flow.ResultTitle, _flow.ResultSub), important: true);
                break;
            case FlowState.Done:
                Announce.Say(this, Loc.F("A11yDone", Join(_flow.DoneTitle, _flow.DoneSub)), important: true);
                break;
            case FlowState.Error:
                Announce.Say(this, _flow.ErrorMessage, important: true);
                break;
        }
    }

    private static string Join(string a, string b) =>
        string.IsNullOrWhiteSpace(b) ? a : string.IsNullOrWhiteSpace(a) ? b : a.TrimEnd('.', '!') + ". " + b;

    /// <summary>A quarter, a half and three quarters of the way through a scan or run, once each.</summary>
    private void AnnounceProgress()
    {
        if (_flow.State is not (FlowState.Scanning or FlowState.Running)) return;
        int quarter = (int)Math.Floor(Math.Clamp(_flow.Progress, 0, 1) * 4);
        if (quarter <= _milestone || quarter is < 1 or > 3) return;
        _milestone = quarter;
        Announce.Say(this, Loc.F("A11yProgress", quarter * 25));
    }

    /// <summary>
    /// Keyboard focus follows the flow: the round button while scanning and on the results (Stop, Clean), the items
    /// list in the review, Done on the done screen. Only when focus was in this flow or has been lost (the control
    /// that had it went away); a user working elsewhere keeps their place.
    /// </summary>
    private void FocusFor(FlowState s)
    {
        if (_flow.State != s || XamlRoot is null || Visibility != Visibility.Visible) return;
        if (!FocusIsOursOrLost()) return;
        switch (s)
        {
            case FlowState.Review:
                if (_review?.FocusList() != true) _button.FocusButton();
                break;
            case FlowState.Done:
                _done.Focus(FocusState.Programmatic);
                break;
            default:
                _button.FocusButton();
                break;
        }
    }

    private bool FocusIsOursOrLost()
    {
        if (Microsoft.UI.Xaml.Input.FocusManager.GetFocusedElement(XamlRoot) is not DependencyObject focused) return true;
        for (var p = focused; p is not null; p = VisualTreeHelper.GetParent(p))
        {
            if (p == this) return true;
            if (p is UIElement { Visibility: Visibility.Collapsed }) return true; // focus sits in something now hidden
        }
        return false;
    }

    /// <summary>Glow behind the art (mockup .glow 620 × 520; half size behind the small art). On the landing FlowLayout
    /// sizes it with the art box.</summary>
    private void SizeGlow(bool landing)
    {
        if (landing) return;
        double k = _artSmall ? 0.5 : 1;
        _stage.Glow.Width = 620 * k;
        _stage.Glow.Height = 520 * k;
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
            _cardsRow.ColumnDefinitions.Add(new ColumnDefinition { Width = Ui.Star(), MaxWidth = ResultCardView.MaxCardWidth });
            var view = new ResultCardView(card, onReview, _shell.IsHoliday, _ui);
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
            var value = new TextBlock { FontSize = 32, FontWeight = FontWeights.SemiBold, FontFamily = Ui.Display, Foreground = Ui.White(1), HorizontalAlignment = HorizontalAlignment.Center };
            var label = Ui.Text(stat.Label, 13, 0.78);
            label.HorizontalAlignment = HorizontalAlignment.Center;
            var col = new StackPanel { Spacing = 2 };
            col.Children.Add(value);
            col.Children.Add(label);
            _stats.Children.Add(col);
            CountUp.Run(value, stat.Value);
        }
    }
}
