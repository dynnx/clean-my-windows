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
public sealed partial class SmartCarePage(ShellViewModel shell, SmartCareViewModel vm, SheetHost sheets) : ModulePage(shell, vm, sheets)
{
    protected override FlowOptions FlowOptions() => new() { ArtKey = vm.Descriptor.ArtKey, ResultsExtra = Tips() };

    /// <summary>One row of tips that share the width (trimmed, never wider than the window).</summary>
    private Grid Tips()
    {
        var row = new Grid { ColumnSpacing = 10, HorizontalAlignment = HorizontalAlignment.Center, MaxWidth = 1100, Margin = new Thickness(0, 4, 0, 0) };
        Binder.OnCollection(vm.Recommendations, () =>
        {
            row.Children.Clear();
            row.ColumnDefinitions.Clear();
            int i = 0;
            foreach (var r in vm.Recommendations)
            {
                var content = Ui.Columns(Ui.Auto, Ui.Star());
                content.ColumnSpacing = 8;
                content.Padding = new Thickness(12, 7, 14, 7);
                content.Children.Add(Icons.Create("bulb", 16, Ui.Brush("#FFD66B")).At(0, 0));
                content.Children.Add(Ui.Text(r.Title, 13, 0.95).At(0, 1));
                var b = Ui.Plain(content, vm.OpenRecommendationCommand, r, 18);
                Ui.Style(b, Ui.White(0.1), Ui.White(0.16), Ui.White(0.08), Ui.White(1), Ui.White(0.14));
                b.BorderThickness = new Thickness(1);
                ToolTipService.SetToolTip(b, r.Detail);
                AutomationProperties.SetName(b, r.Title);
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                Grid.SetColumn(b, i++);
                row.Children.Add(b);
            }
        });
        // Auto columns until the row is too wide for the window, then equal shares (each tip trims its text).
        row.SizeChanged += (_, _) => FitTips(row);
        return row;
    }

    private static void FitTips(Grid row)
    {
        if (row.Parent is not FrameworkElement parent || row.ColumnDefinitions.Count == 0) return;
        double room = parent.ActualWidth - row.Margin.Left - row.Margin.Right;
        bool squeeze = row.DesiredSize.Width > room + 0.5;
        foreach (var c in row.ColumnDefinitions)
        {
            var want = squeeze ? new GridLength(1, GridUnitType.Star) : GridLength.Auto;
            if (c.Width != want) c.Width = want;
        }
        if (squeeze) row.Width = Math.Max(0, room);
    }
}

/// <summary>Cleanup: the standard flow, plus "Undo cleanup" on the landing while a recent run is still held.</summary>
public sealed partial class CleanupPage(ShellViewModel shell, CleanupViewModel vm, SheetHost sheets) : ModulePage(shell, vm, sheets)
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

/// <summary>My Clutter: the flow, then one review pane per tab (loaded the first time the tab is opened).</summary>
public sealed partial class ClutterPage(ShellViewModel shell, ClutterViewModel vm, SheetHost sheets) : ModulePage(shell, vm, sheets)
{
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

    protected override string ViewKeyFor(string tab) => "review";

    /// <summary>All four tabs share one host that shows the current TabReview.</summary>
    protected override FrameworkElement? CreateTab(string key)
    {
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
            _pane = new ReviewPane(review);
            _host.Children.Add(_pane);
            Motion.SlideIn(_pane, 10, 300);
        }
    }
}
