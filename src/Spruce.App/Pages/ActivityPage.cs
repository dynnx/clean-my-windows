using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Spruce.App.Infrastructure;
using Spruce.App.Shell;
using Spruce.Presentation.Infrastructure;
using Spruce.Presentation.Models;
using Spruce.Presentation.ViewModels;

namespace Spruce.App.Pages;

/// <summary>
/// My Activity (brief 2; DESIGN.md §2): a grid page with the grid pages' header (bold white 32 px title, its sentence
/// under it) and three cards in the grid pages' card recipe: the undo history on the left (the very rows Settings ›
/// Undo history shows, with their Undo buttons), and on the right the recommendations (what the sidebar's
/// Recommendations row used to list; a click opens the module) and the cleanups still kept for 7 days (Put back).
/// No landing and no scan. Everything is read again each time the page is shown.
/// </summary>
public sealed partial class ActivityPage : ModulePage
{
    private readonly ActivityViewModel _vm;

    public ActivityPage(ShellViewModel shell, ActivityViewModel vm, IShellUi shellUi) : base(shell, vm, shellUi)
    {
        _vm = vm;
    }

    public override void OnShown()
    {
        base.OnShown();
        _ = _vm.RefreshAsync();
    }

    protected override FrameworkElement CreateOverview()
    {
        var g = Ui.Rows(Ui.Auto, Ui.Star());
        g.Padding = new Thickness(28, 18, 28, 24);

        var head = new StackPanel { Spacing = 4, Margin = new Thickness(0, 0, 0, 20) };
        head.Children.Add(GridPageStyle.HeaderTitle(_vm.Title));
        head.Children.Add(GridPageStyle.HeaderSentence(_vm.Sub));
        g.Children.Add(head.At(0));

        var body = Ui.Columns(Ui.Star(1.15), Ui.Star());
        body.ColumnSpacing = 14;
        body.Children.Add(HistoryCard().At(0, 0));
        var right = Ui.Rows(Ui.Star(), Ui.Auto);
        right.RowSpacing = 14;
        right.Children.Add(RecommendationsCard().At(0));
        right.Children.Add(HeldCard().At(1));
        body.Children.Add(right.At(0, 1));
        g.Children.Add(body.At(1));

        var message = MessageText(_vm, nameof(ActivityViewModel.Message), () => _vm.Message);
        g.Children.Add(message.At(1));
        return g;
    }

    private static StackPanel CardHead(string title, string intro)
    {
        var s = new StackPanel { Spacing = 3, Margin = new Thickness(0, 0, 0, 12) };
        s.Children.Add(new TextBlock { Text = title, FontSize = 16, FontWeight = FontWeights.Bold, FontFamily = Ui.Display, Foreground = Ui.White(1) });
        var t = Ui.Text(intro, 13, GridPageStyle.CardDescriptionOpacity);
        t.TextWrapping = TextWrapping.WrapWholeWords;
        t.TextTrimming = TextTrimming.None;
        s.Children.Add(t);
        return s;
    }

    private static TextBlock Empty(string text)
    {
        var t = Ui.Text(text, 13.5, 0.7);
        t.HorizontalAlignment = HorizontalAlignment.Center;
        t.VerticalAlignment = VerticalAlignment.Center;
        t.TextWrapping = TextWrapping.WrapWholeWords;
        t.TextAlignment = TextAlignment.Center;
        return t;
    }

    /// <summary>The undo history: Settings › Undo history's rows (title, "Interrupted" chip, detail, module · when, Undo).</summary>
    private Border HistoryCard()
    {
        var g = Ui.Rows(Ui.Auto, Ui.Star());
        g.Children.Add(CardHead(Loc.T("UndoHistory"), Loc.T("ActivityHistoryIntro")).At(0));
        var factory = RowFactory.For<Grid, HistoryEntryViewModel>(SettingsSheet.HistoryRow, SettingsSheet.BindHistoryRow);
        var (scroller, _) = RowFactory.List(factory, _vm.History, 6, new Thickness(0, 0, 8, 0));
        var empty = Empty(Loc.T("NoHistory"));
        var loading = new ProgressRing { IsActive = false, Width = 28, Height = 28 };
        g.Children.Add(scroller.At(1));
        g.Children.Add(empty.At(1));
        g.Children.Add(loading.At(1));
        void Apply()
        {
            loading.IsActive = _vm.IsHistoryLoading && !_vm.HasHistory;
            loading.Visibility = Ui.Show(loading.IsActive);
            empty.Visibility = Ui.Show(!_vm.IsHistoryLoading && _vm.History.Count == 0);
        }
        Binder.On(_vm, [nameof(ActivityViewModel.IsHistoryLoading), nameof(ActivityViewModel.HasHistory)], Apply);
        Binder.OnCollection(_vm.History, Apply);
        return GridPageStyle.Card(g, new Thickness(18, 16, 10, 14), hover: false);
    }

    /// <summary>Up to five suggestions; each opens its module (and tab).</summary>
    private Border RecommendationsCard()
    {
        var g = Ui.Rows(Ui.Auto, Ui.Star());
        g.Children.Add(CardHead(Loc.T("Recommendations"), Loc.T("ActivityRecommendationsIntro")).At(0));
        var list = new StackPanel { Spacing = 6 };
        var empty = Empty(Loc.T("NoRecommendations"));
        g.Children.Add(Ui.Scroll(list).At(1));
        g.Children.Add(empty.At(1));
        Binder.OnCollection(_vm.Recommendations, () =>
        {
            list.Children.Clear();
            foreach (var r in _vm.Recommendations) list.Children.Add(RecommendationRow(r));
            empty.Visibility = Ui.Show(_vm.Recommendations.Count == 0);
        });
        return GridPageStyle.Card(g, new Thickness(18, 16, 14, 14), hover: false);
    }

    private Button RecommendationRow(Recommendation r)
    {
        var texts = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
        texts.Children.Add(Ui.Text(r.Title, 14, 1, semibold: true));
        var d = Ui.Text(r.Detail, 12.5, 0.72);
        d.TextWrapping = TextWrapping.WrapWholeWords;
        d.TextTrimming = TextTrimming.None;
        texts.Children.Add(d);
        var row = Ui.Columns(Ui.Star(), Ui.Auto);
        row.ColumnSpacing = 10;
        row.Children.Add(texts.At(0, 0));
        var chev = Icons.Create("chevR", 12, Ui.White(0.6), 2);
        chev.VerticalAlignment = VerticalAlignment.Center;
        row.Children.Add(chev.At(0, 1));
        var b = Ui.Plain(row, _vm.OpenRecommendationCommand, r, radius: 12);
        b.Padding = new Thickness(12, 9, 10, 9);
        b.Background = Ui.White(0.06);
        AutomationProperties.SetName(b, r.Title);
        return b;
    }

    /// <summary>Cleanups still in the 7-day holding folder, newest first, each with Put back.</summary>
    private Border HeldCard()
    {
        var s = new StackPanel();
        s.Children.Add(CardHead(Loc.T("ActivityHeldTitle"), Loc.T("ActivityHeldIntro")));
        var list = new StackPanel { Spacing = 6 };
        var empty = Ui.Text(Loc.T("ActivityNoHeld"), 13, 0.7);
        s.Children.Add(list);
        s.Children.Add(empty);
        void Apply()
        {
            list.Children.Clear();
            foreach (var h in _vm.Held.Take(3)) list.Children.Add(HeldRow(h));
            empty.Visibility = Ui.Show(_vm.Held.Count == 0);
        }
        Binder.OnCollection(_vm.Held, Apply);
        Binder.On(_vm, nameof(ActivityViewModel.HasHeld), Apply);
        return GridPageStyle.Card(s, new Thickness(18, 16, 14, 14), hover: false);
    }

    private Grid HeldRow(HeldCleanup h)
    {
        var culture = System.Globalization.CultureInfo.CurrentCulture;
        var when = h.CleanedAt.LocalDateTime.ToString("d MMM", culture);
        var g = Ui.Columns(Ui.Star(), Ui.Auto);
        g.ColumnSpacing = 12;
        g.Padding = new Thickness(12, 8, 8, 8);
        g.CornerRadius = new CornerRadius(12);
        g.Background = Ui.White(0.06);
        var texts = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
        texts.Children.Add(Ui.Text(Loc.F("ActivityHeldOn", when), 14, 1, semibold: true));
        texts.Children.Add(Ui.Text(Loc.F("HeldUntil", Format.Bytes(h.Bytes), h.ExpiresAt.LocalDateTime.ToString("d MMM", culture)), 12.5, 0.72));
        g.Children.Add(texts.At(0, 0));
        var put = Ui.Pill(Loc.T("ActivityPutBack"), PillKind.Secondary, _vm.PutBackCommand, "undo", h, height: 30);
        put.VerticalAlignment = VerticalAlignment.Center;
        AutomationProperties.SetName(put, Loc.F("ActivityPutBackThis", when));
        g.Children.Add(put.At(0, 1));
        return g;
    }
}
