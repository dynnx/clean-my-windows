using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Spruce.App.Controls;
using Spruce.App.Infrastructure;
using Spruce.App.Shell;
using Spruce.Presentation.Infrastructure;
using Spruce.Presentation.Models;
using Spruce.Presentation.ViewModels;

namespace Spruce.App.Pages;

/// <summary>Smart Care: the standard flow, with up to five recommendation tiles under the result cards.</summary>
public sealed partial class SmartCarePage(ShellViewModel shell, SmartCareViewModel vm, IShellUi shellUi) : ModulePage(shell, vm, shellUi)
{
    protected override FlowOptions FlowOptions() => new() { ArtKey = vm.Descriptor.ArtKey, ResultsExtra = Tips() };

    /// <summary>One row of tips that share the width. Each tip keeps its whole title: at its natural width while the row
    /// fits, then equal shares with the title wrapping onto a second (or third) line, never an ellipsis.</summary>
    private Grid Tips()
    {
        var row = new Grid { ColumnSpacing = 10, HorizontalAlignment = HorizontalAlignment.Center, MaxWidth = 1100, Margin = new Thickness(0, 4, 0, 0) };
        var natural = new List<double>();
        Binder.OnCollection(vm.Recommendations, () =>
        {
            row.Children.Clear();
            row.ColumnDefinitions.Clear();
            natural.Clear();
            int i = 0;
            foreach (var r in vm.Recommendations)
            {
                var content = Ui.Columns(Ui.Auto, Ui.Star());
                content.ColumnSpacing = 8;
                content.Padding = new Thickness(12, 7, 14, 7);
                var bulb = Icons.Create("bulb", 16, Ui.Brush("#FFD66B"));
                bulb.VerticalAlignment = VerticalAlignment.Center;
                content.Children.Add(bulb.At(0, 0));
                var text = Ui.Text(r.Title, 13, 0.95);
                text.TextWrapping = TextWrapping.WrapWholeWords;
                text.MaxLines = 3;
                text.VerticalAlignment = VerticalAlignment.Center;
                content.Children.Add(text.At(0, 1));
                var b = Ui.Plain(content, vm.OpenRecommendationCommand, r, 18);
                Ui.Style(b, Ui.White(0.1), Ui.White(0.16), Ui.White(0.08), Ui.White(1), Ui.White(0.14));
                b.BorderThickness = new Thickness(1);
                b.VerticalAlignment = VerticalAlignment.Stretch;
                b.HorizontalAlignment = HorizontalAlignment.Stretch;
                b.HorizontalContentAlignment = HorizontalAlignment.Stretch;
                ToolTipService.SetToolTip(b, r.Detail);
                AutomationProperties.SetName(b, r.Title);
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                Grid.SetColumn(b, i++);
                row.Children.Add(b);
                // padding + bulb + gap + one line of the title + border
                natural.Add(12 + 16 + 8 + LineWidth(text) + 14 + 2);
            }
            FitTips(row, natural);
        });
        FrameworkElement? watched = null;
        row.Loaded += (_, _) =>
        {
            if (watched is null && row.Parent is FrameworkElement parent)
            {
                watched = parent;
                parent.SizeChanged += (_, _) => FitTips(row, natural);
            }
            FitTips(row, natural);
        };
        return row;
    }

    private static double LineWidth(TextBlock like)
    {
        var probe = new TextBlock { Text = like.Text, FontSize = like.FontSize, FontFamily = like.FontFamily, FontWeight = like.FontWeight };
        probe.Measure(new global::Windows.Foundation.Size(double.PositiveInfinity, double.PositiveInfinity));
        return Math.Ceiling(probe.DesiredSize.Width) + 1;
    }

    /// <summary>Natural widths when they fit in the window; otherwise equal shares of the room (titles wrap).</summary>
    private static void FitTips(Grid row, List<double> natural)
    {
        if (row.Parent is not FrameworkElement parent || parent.ActualWidth <= 0 || row.ColumnDefinitions.Count == 0) return;
        double room = Math.Min(row.MaxWidth, parent.ActualWidth - 56); // 28 px each side, like the cards
        double want = natural.Sum() + row.ColumnSpacing * Math.Max(0, natural.Count - 1);
        bool squeeze = want > room + 0.5;
        foreach (var c in row.ColumnDefinitions)
        {
            var w = squeeze ? new GridLength(1, GridUnitType.Star) : GridLength.Auto;
            if (c.Width != w) c.Width = w;
        }
        var width = squeeze ? Math.Max(0, room) : double.NaN;
        if (!(double.IsNaN(width) && double.IsNaN(row.Width)) && row.Width != width) row.Width = width;
    }
}

/// <summary>Cleanup: the standard flow, plus "Undo cleanup" on the landing while a recent run is still held.</summary>
public sealed partial class CleanupPage(ShellViewModel shell, CleanupViewModel vm, IShellUi shellUi) : ModulePage(shell, vm, shellUi)
{
    protected override FlowOptions FlowOptions() => new() { ArtKey = vm.Descriptor.ArtKey, LandingExtra = Undo() };

    private StackPanel Undo()
    {
        var s = new StackPanel { Spacing = 6, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 10, 0, 0) };
        var button = Ui.Pill(Loc.T("UndoCleanup"), PillKind.Ghost, vm.UndoCleanupCommand, "undo", height: 32);
        var note = Ui.Text("", 12.5, 0.7);
        note.HorizontalAlignment = HorizontalAlignment.Center;
        s.Children.Add(button);
        s.Children.Add(note);
        Binder.On(vm, nameof(CleanupViewModel.HasHeld), () =>
        {
            s.Visibility = Ui.Show(vm.HasHeld);
            if (vm.Held.FirstOrDefault() is { } h)
                note.Text = Loc.F("HeldUntil", Format.Bytes(h.Bytes), h.ExpiresAt.LocalDateTime.ToString("d MMM", System.Globalization.CultureInfo.CurrentCulture));
        });
        MessageText(vm, nameof(CleanupViewModel.Message), () => vm.Message);
        return s;
    }
}

/// <summary>My Clutter: the flow, then one review pane per tab (loaded the first time the tab is opened), and the
/// Space Lens tab, whose body is the whole <see cref="SpaceLensPage"/> (owner 2026-12-08).</summary>
public sealed partial class ClutterPage(ShellViewModel shell, ClutterViewModel vm, IShellUi shellUi) : ModulePage(shell, vm, shellUi)
{
    private SpaceLensPage? _lens;
    private Grid? _host;
    private ReviewPane? _pane;
    private FrameworkElement? _loading;
    private ProgressBar? _loadMeter;

    protected override FlowOptions FlowOptions() => new()
    {
        ArtKey = vm.Descriptor.ArtKey,
        // A card's "Review details" opens the matching tab (card key = tab key).
        OnReview = key => vm.ShowSub(key),
    };

    protected override string ViewKeyFor(string tab) => tab == ClutterViewModel.LensTab ? tab : "review";

    /// <summary>Space Lens's landing runs under the tab switch, like the flow's; its map keeps clear of the switch.</summary>
    protected override bool UsesFullHeight(string key) => key == ClutterViewModel.LensTab;

    public override void OnShown()
    {
        base.OnShown();
        if (vm.IsLensTab) _lens?.OnShown();
    }

    protected override void OnTabShown(string key)
    {
        if (key == ClutterViewModel.LensTab) _lens?.OnShown();
    }

    /// <summary>The four review tabs share one host that shows the current TabReview; Space Lens is its own page.</summary>
    protected override FrameworkElement? CreateTab(string key)
    {
        if (key == ClutterViewModel.LensTab)
        {
            _lens = new SpaceLensPage(Shell, vm.Lens, ShellUi) { MapTop = 44 };
            return _lens;
        }
        _host = new Grid { Padding = new Thickness(20, 0, 20, 16) };
        _loadMeter = Ui.Meter(220);
        var loading = new StackPanel { Spacing = 12, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        loading.Children.Add(Ui.Text(Loc.T("LookingThrough"), 14, 0.85));
        loading.Children.Add(_loadMeter);
        _loading = loading;
        _host.Children.Add(loading);
        Binder.On(vm, [nameof(ClutterViewModel.TabReview), nameof(ClutterViewModel.IsLoading)], Apply);
        Binder.On(vm, nameof(ClutterViewModel.LoadProgress), () => _loadMeter.Value = vm.LoadProgress);
        MessageText(vm, nameof(ClutterViewModel.Message), () => vm.Message);
        return _host;
    }

    private void Apply()
    {
        if (_host is null || _loading is null) return;
        _loading.Visibility = Ui.Show(vm.IsLoading || vm.TabReview is null);
        if (_pane is not null && _pane.ViewModel != vm.TabReview)
        {
            _host.Children.Remove(_pane);
            _pane = null;
        }
        if (vm.TabReview is { } review && _pane is null)
        {
            _pane = new ReviewPane(ShellUi, review);
            _host.Children.Add(_pane);
            Motion.SlideIn(_pane, 10, 300);
        }
    }
}
