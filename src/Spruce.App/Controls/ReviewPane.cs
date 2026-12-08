using Path = Microsoft.UI.Xaml.Shapes.Path;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Spruce.App.Infrastructure;
using Spruce.Presentation.Infrastructure;
using Spruce.Presentation.ViewModels;

namespace Spruce.App.Controls;

/// <summary>
/// "Review details" (DESIGN.md §1.6, docs/PRESENTATION.md ReviewViewModel): categories on the left, the selected
/// category's items on the right, a footer with the selection total and the run button ("Clean 4.21 GB").
/// Both lists are virtualizing ItemsViews, so a category with thousands of files stays smooth. Keyboard: Up/Down
/// move through a list, Space ticks the focused row, Enter opens a category, Ctrl+A ticks every item of the category,
/// Ctrl+F goes to the search box.
/// </summary>
public sealed partial class ReviewPane : UserControl
{
    private readonly ReviewViewModel _vm;
    private readonly Binder _binder = new();
    private ItemsView? _categoryList, _itemList;
    private TextBox? _search;

    /// <param name="tabStrip">The module's tab switch, top right of the page over this pane's header row (null when the
    /// module has no tabs). When Back + title would run into it, the header steps down under the strip.</param>
    public ReviewPane(ReviewViewModel vm, string? title = null, FrameworkElement? tabStrip = null)
    {
        _vm = vm;
        var root = Ui.Rows(Ui.Auto, Ui.Star(), Ui.Auto);
        root.RowSpacing = 12;

        // ----- header: Back + title -----
        var back = Ui.Pill(Loc.T("Back"), PillKind.Secondary, vm.BackCommand, "chevL", height: 34);
        var header = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 16 };
        header.Children.Add(back);
        var heading = new TextBlock { Text = title ?? Loc.F("DetailsTitle", vm.Title), FontSize = 24, FontWeight = FontWeights.SemiBold, FontFamily = Ui.Display, Foreground = Ui.White(1), VerticalAlignment = VerticalAlignment.Center };
        header.Children.Add(heading);
        root.Children.Add(header.At(0));
        if (tabStrip is not null) AvoidTabs(header, back, heading, tabStrip);

        // ----- body: two columns in one glass panel -----
        var body = Ui.Columns(Ui.Star(2), Ui.Star(3));
        body.ColumnDefinitions[0].MaxWidth = 340;
        var left = BuildCategories();
        var right = BuildItems();
        body.Children.Add(left.At(0, 0));
        body.Children.Add(right.At(0, 1));
        var panel = new Border
        {
            Child = body,
            Background = HighContrast.IsOn ? HighContrast.Window : Ui.White(0.10),
            BorderBrush = HighContrast.IsOn ? HighContrast.WindowText : Ui.White(0.14),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(18),
        };
        body.CornerRadius = new CornerRadius(17);
        root.Children.Add(panel.At(1));

        // ----- footer: selection text over a thin meter on the left, the run button on the right -----
        var summary = new TextBlock { FontSize = 13.5, Foreground = Ui.White(0.92), TextTrimming = TextTrimming.CharacterEllipsis };
        // The meter sits under the summary, left-aligned (mockup .rv-sum .meter-t, 240 px). It used to stretch with a
        // MaxWidth, which centres it in the footer: the stray white bar at the bottom of every review screen.
        var meter = Ui.Meter(240);
        meter.HorizontalAlignment = HorizontalAlignment.Left;
        var info = new StackPanel { Spacing = 7, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 0, 0) };
        info.Children.Add(summary);
        info.Children.Add(meter);
        var run = Ui.Pill(vm.FooterText, PillKind.White, vm.RunCommand, "check", height: 44);
        run.Padding = new Thickness(20, 0, 24, 0);
        run.VerticalAlignment = VerticalAlignment.Center;
        var footer = Ui.Columns(Ui.Star(), Ui.Auto);
        footer.ColumnSpacing = 20;
        footer.MinHeight = 48;
        footer.Children.Add(info.At(0, 0));
        footer.Children.Add(run.At(0, 1));
        root.Children.Add(footer.At(2));

        _binder.On(vm, [nameof(ReviewViewModel.SelectedCount), nameof(ReviewViewModel.TotalSelectedText), nameof(ReviewViewModel.FooterText)], () =>
        {
            var total = vm.AllItems.Count();
            bool sized = vm.AllItems.Any(i => i.SizeBytes > 0);
            // Items with no size (privacy settings, tasks) say "6 selected of 10", not "…, 0 bytes".
            summary.Text = sized
                ? Loc.F("ReviewSummary", vm.SelectedCount, total, vm.TotalSelectedText)
                : Loc.F("ReviewSummaryCount", vm.SelectedCount, total);
            meter.Value = total == 0 ? 0 : (double)vm.SelectedCount / total;
            Ui.SetPillLabel(run, vm.FooterText);
        });

        // UserControl has no padding of its own: the margin goes on the content.
        root.Margin = new Thickness(28, 4, 28, 16);
        Content = root;

        // Ctrl+F and Ctrl+A anywhere in the pane (the lists handle them too when they have focus).
        root.KeyDown += (_, e) =>
        {
            var ctrl = (Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(global::Windows.System.VirtualKey.Control) & global::Windows.UI.Core.CoreVirtualKeyStates.Down) != 0;
            if (!ctrl || e.Handled) return;
            if (e.Key == global::Windows.System.VirtualKey.F && _search is not null)
            {
                _search.Focus(FocusState.Keyboard);
                e.Handled = true;
            }
            else if (e.Key == global::Windows.System.VirtualKey.A && e.OriginalSource is not TextBox)
            {
                SelectAllInCategory();
                e.Handled = true;
            }
        };
    }

    public ReviewViewModel ViewModel => _vm;

    private void SelectAllInCategory() => _vm.SelectedCategory?.SetAll(true);

    /// <summary>Keyboard focus to the items list (first row), else the categories; for the flow's state change.</summary>
    public bool FocusList()
    {
        if (_itemList is not null && RowLists.FocusFirst(_itemList)) return true;
        return _categoryList is not null && RowLists.FocusFirst(_categoryList);
    }

    private Grid BuildCategories()
    {
        var factory = RowFactory.For<CategoryRow, ReviewCategoryViewModel>(() => new CategoryRow(_vm), (row, cat, b) => row.Bind(cat, b));
        factory.SelectAll = SelectAllInCategory;
        var (scroller, _) = RowFactory.List(factory, _vm.Categories, 2, new Thickness(8, 8, 8, 16));
        _categoryList = scroller;
        AutomationProperties.SetName(scroller, Loc.T("A11yCategories"));
        SyncSelection(scroller, _vm.Categories, () => _vm.SelectedCategory, c => _vm.SelectedCategory = c, _vm, nameof(ReviewViewModel.SelectedCategory), _binder);
        var g = new Grid();
        g.Children.Add(scroller);
        // More rows below: a soft shade at the bottom says the list scrolls (it is cut by the panel otherwise).
        var more = new Rectangle
        {
            Height = 40,
            VerticalAlignment = VerticalAlignment.Bottom,
            IsHitTestVisible = false,
            Visibility = Visibility.Collapsed,
            Fill = new LinearGradientBrush
            {
                StartPoint = new global::Windows.Foundation.Point(0.5, 0),
                EndPoint = new global::Windows.Foundation.Point(0.5, 1),
                GradientStops =
                {
                    new GradientStop { Color = Ui.WithAlpha(Microsoft.UI.Colors.Black, 0), Offset = 0 },
                    new GradientStop { Color = Ui.WithAlpha(Microsoft.UI.Colors.Black, 0.22), Offset = 1 },
                },
            },
        };
        void Hint()
        {
            if (scroller.ScrollView is not { } sv) return;
            more.Visibility = Ui.Show(sv.ScrollableHeight > 1 && sv.VerticalOffset < sv.ScrollableHeight - 1);
        }
        scroller.Loaded += (_, _) => { if (scroller.ScrollView is { } sv) sv.ViewChanged += (_, _) => Hint(); Hint(); };
        scroller.SizeChanged += (_, _) => Hint();
        scroller.LayoutUpdated += (_, _) => Hint();
        g.Children.Add(more);
        g.Children.Add(new Rectangle { Width = 1, Fill = Ui.White(0.12), HorizontalAlignment = HorizontalAlignment.Right });
        return g;
    }

    private Grid BuildItems()
    {
        var g = Ui.Rows(Ui.Auto, Ui.Auto, Ui.Star());
        // Category title + note, sort, search
        // The category name and note are never cut: they wrap, and the sort and search controls move under them when
        // the name would not fit beside them ("User te…", "Mainte…", "Diagno…" in a narrow pane).
        var name = new TextBlock { FontSize = 20, FontWeight = FontWeights.SemiBold, Foreground = Ui.White(1), TextWrapping = TextWrapping.WrapWholeWords, TextTrimming = TextTrimming.None };
        var note = new TextBlock { FontSize = 13, Foreground = Ui.White(0.72), TextWrapping = TextWrapping.WrapWholeWords, TextTrimming = TextTrimming.None, MaxLines = 3 };
        var titles = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
        titles.Children.Add(name);
        titles.Children.Add(note);
        var sort = new ComboBox { MinWidth = 140, VerticalAlignment = VerticalAlignment.Center, CornerRadius = new CornerRadius(10) };
        sort.Items.Add(Loc.T("SortSize"));
        sort.Items.Add(Loc.T("SortName"));
        sort.Items.Add(Loc.T("SortDate"));
        AutomationProperties.SetName(sort, Loc.T("SortBy"));
        sort.SelectionChanged += (_, _) =>
        {
            if (sort.SelectedIndex >= 0) _vm.Sort = (ReviewSort)sort.SelectedIndex;
        };
        var search = Ui.SearchBox(Loc.T("Search"), SearchWidth);
        _search = search;
        var setSearch = Ui.TwoWay(search, v => _vm.SearchText = v);
        // Enter in the box: no need to wait for the search pause.
        search.KeyDown += (_, e) => { if (e.Key == global::Windows.System.VirtualKey.Enter) _vm.FlushSearch(); };
        var tools = Ui.Columns(Ui.Auto, Ui.Auto);
        tools.ColumnSpacing = 10;
        tools.VerticalAlignment = VerticalAlignment.Top;
        tools.Children.Add(sort.At(0, 0));
        tools.Children.Add(search.At(0, 1));
        var head = Ui.Rows(Ui.Auto, Ui.Auto);
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = Ui.Star() });
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = Ui.Auto });
        head.ColumnSpacing = 14;
        head.Padding = new Thickness(22, 18, 18, 10);
        head.Children.Add(titles.At(0, 0));
        head.Children.Add(tools.At(0, 1));
        g.Children.Add(head.At(0));
        void Arrange() => ArrangeItemsHead(head, titles, name, tools, sort, search);
        head.SizeChanged += (_, _) => Arrange();

        // "Select all" for the shown category + column titles
        var all = new RoundCheck(Loc.T("SelectAll"));
        all.Click += (_, _) => _vm.SelectedCategory?.ToggleCommand.Execute(null);
        var allRow = Ui.Columns(Ui.Auto, Ui.Star(), Ui.Px(ItemRow.SizeWidth), Ui.Px(ItemRow.DateWidth));
        allRow.ColumnSpacing = 10;
        allRow.Padding = new Thickness(14, 0, 22, 6);
        allRow.Children.Add(all.At(0, 0));
        var allText = Ui.Text(Loc.T("SelectAll"), 13.5, 0.75);
        allText.VerticalAlignment = VerticalAlignment.Center;
        allText.Margin = new Thickness(0);
        allRow.Children.Add(allText.At(0, 1));
        var sizeHead = Ui.Text(Loc.T("ColumnSize"), 12.5, 0.6);
        sizeHead.HorizontalAlignment = HorizontalAlignment.Right;
        sizeHead.VerticalAlignment = VerticalAlignment.Center;
        var dateHead = Ui.Text(Loc.T("ColumnModified"), 12.5, 0.6);
        dateHead.HorizontalAlignment = HorizontalAlignment.Right;
        dateHead.VerticalAlignment = VerticalAlignment.Center;
        allRow.Children.Add(sizeHead.At(0, 2));
        allRow.Children.Add(dateHead.At(0, 3));
        g.Children.Add(allRow.At(1));

        var factory = RowFactory.For<ItemRow, ReviewItemViewModel>(() => new ItemRow(), (row, item, b) => row.Bind(item, b));
        factory.SelectAll = SelectAllInCategory;
        factory.SearchBox = search;
        var (scroller, _) = RowFactory.List(factory, _vm.VisibleItems, 0, new Thickness(8, 0, 8, 10));
        _itemList = scroller;
        AutomationProperties.SetName(scroller, Loc.T("A11yItems"));
        var empty = Ui.Text(Loc.T("NothingHere"), 14, 0.6);
        empty.HorizontalAlignment = HorizontalAlignment.Center;
        empty.VerticalAlignment = VerticalAlignment.Center;
        var listHost = new Grid();
        listHost.Children.Add(scroller);
        listHost.Children.Add(empty);
        g.Children.Add(listHost.At(2));

        ReviewCategoryViewModel? watched = null;
        var catBinder = new Binder();
        _binder.Own(catBinder);
        _binder.On(_vm, nameof(ReviewViewModel.SelectedCategory), () =>
        {
            var cat = _vm.SelectedCategory;
            name.Text = cat?.Name ?? "";
            note.Text = cat?.Note ?? "";
            Arrange();
            var (sizes, dates) = ItemRow.ColumnsFor(cat);
            allRow.ColumnDefinitions[2].Width = Ui.Px(sizes ? ItemRow.SizeWidth : 0);
            allRow.ColumnDefinitions[3].Width = Ui.Px(dates ? ItemRow.DateWidth : 0);
            sizeHead.Visibility = Ui.Show(sizes);
            dateHead.Visibility = Ui.Show(dates);
            note.Visibility = Ui.Show(!string.IsNullOrEmpty(cat?.Note));
            if (watched != cat)
            {
                catBinder.Dispose();
                catBinder = new Binder();
                _binder.Own(catBinder);
                watched = cat;
                catBinder.On(cat, nameof(ReviewCategoryViewModel.IsChecked), () => all.State = cat?.IsChecked ?? false);
            }
        });
        _binder.On(_vm, nameof(ReviewViewModel.Sort), () => sort.SelectedIndex = (int)_vm.Sort);
        _binder.On(_vm, nameof(ReviewViewModel.SearchText), () => setSearch(_vm.SearchText));
        _binder.OnCollection(_vm.VisibleItems, () => empty.Visibility = Ui.Show(_vm.VisibleItems.Count == 0));
        return g;
    }

    private const double SearchWidth = 200;

    /// <summary>
    /// Real list selection for a master list (the categories): the ItemsView selects the view-model's current item, so
    /// Narrator reads "selected" and the arrows move the selection; picking a row (click, arrows) sets it back. The
    /// container's own selection fills are cleared (<see cref="RowContainer"/>): the row draws the selected look.
    /// </summary>
    internal static void SyncSelection<T>(ItemsView view, IList<T> items, Func<T?> get, Action<T> set, System.ComponentModel.INotifyPropertyChanged vm, string property, Binder binder)
        where T : class
    {
        view.SelectionMode = ItemsViewSelectionMode.Single;
        bool sync = false;
        void Push()
        {
            var current = get();
            int index = current is null ? -1 : items.IndexOf(current);
            if (index < 0 || ReferenceEquals(view.SelectedItem, current)) return;
            sync = true;
            try { view.Select(index); }
            catch (Exception) { /* not realised yet: Loaded pushes again */ }
            finally { sync = false; }
        }
        view.SelectionChanged += (_, _) =>
        {
            if (sync || view.SelectedItem is not T picked || ReferenceEquals(picked, get())) return;
            set(picked);
        };
        view.Loaded += (_, _) => Push();
        binder.On(vm, property, Push);
        if (items is System.Collections.Specialized.INotifyCollectionChanged ncc) binder.OnCollection(ncc, Push);
    }

    /// <summary>Width a single line of <paramref name="like"/>'s text would take (an off-screen probe, so the real
    /// block's own measure is untouched).</summary>
    private static double LineWidth(TextBlock like)
    {
        var probe = new TextBlock { Text = like.Text, FontSize = like.FontSize, FontWeight = like.FontWeight, FontFamily = like.FontFamily, TextWrapping = TextWrapping.NoWrap };
        probe.Measure(new global::Windows.Foundation.Size(double.PositiveInfinity, double.PositiveInfinity));
        return Math.Ceiling(probe.DesiredSize.Width) + 2;
    }

    /// <summary>
    /// The items pane's heading: the category name with sort and search beside it when the whole name fits there;
    /// otherwise the name (and note) take the full row and sort and search go on a row underneath, the search box
    /// filling what is left. Never an ellipsis on the name.
    /// </summary>
    private static void ArrangeItemsHead(Grid head, FrameworkElement titles, TextBlock name, Grid tools, ComboBox sort, TextBox search)
    {
        double room = head.ActualWidth - head.Padding.Left - head.Padding.Right;
        if (room <= 0) return;
        double sortWidth = Math.Max(sort.ActualWidth, sort.MinWidth);
        double toolsWidth = sortWidth + tools.ColumnSpacing + SearchWidth;
        bool beside = LineWidth(name) + head.ColumnSpacing + toolsWidth <= room;
        if (beside)
        {
            Grid.SetRow(tools, 0);
            Grid.SetColumn(tools, 1);
            Grid.SetColumnSpan(titles, 1);
            tools.Margin = new Thickness(0);
            tools.HorizontalAlignment = HorizontalAlignment.Right;
            tools.ColumnDefinitions[1].Width = Ui.Auto;
            search.Width = SearchWidth;
        }
        else
        {
            Grid.SetRow(tools, 1);
            Grid.SetColumn(tools, 0);
            Grid.SetColumnSpan(tools, 2);
            Grid.SetColumnSpan(titles, 2);
            tools.Margin = new Thickness(0, 10, 0, 0);
            tools.HorizontalAlignment = HorizontalAlignment.Stretch;
            tools.ColumnDefinitions[1].Width = Ui.Star();
            search.Width = double.NaN;
        }
    }

    /// <summary>
    /// Keeps Back + title clear of the module's tab switch (it lives in the page's top strip, over this header row):
    /// when both fit side by side the header stays in the strip; otherwise it steps down under the strip, so the six
    /// Applications tabs never sit on top of the title at any window width.
    /// </summary>
    private static void AvoidTabs(StackPanel header, FrameworkElement back, TextBlock heading, FrameworkElement tabs)
    {
        const double Gap = 16, Strip = 44;
        void Check()
        {
            if (header.ActualWidth <= 0) return;
            bool clash = false;
            if (tabs.Visibility == Visibility.Visible && tabs.ActualWidth > 0)
            {
                double tabsLeft;
                try { tabsLeft = tabs.TransformToVisual(header).TransformPoint(new global::Windows.Foundation.Point(0, 0)).X; }
                catch (ArgumentException) { return; } // not in the same tree yet
                double need = back.ActualWidth + header.Spacing + LineWidth(heading);
                clash = need + Gap > tabsLeft;
            }
            // The pane's own top margin is 4; the strip is 44 tall.
            var want = clash ? new Thickness(0, Strip - 4, 0, 0) : new Thickness(0);
            if (header.Margin != want) header.Margin = want;
        }
        header.SizeChanged += (_, _) => Check();
        tabs.SizeChanged += (_, _) => Check();
        header.Loaded += (_, _) => Check();
        tabs.RegisterPropertyChangedCallback(VisibilityProperty, (_, _) => Check());
    }

    /// <summary>Left column row: tri-state check, icon tile, name + note, size (selected, else total) or "n of m".</summary>
    private sealed partial class CategoryRow : UserControl, IListRow
    {
        private readonly ReviewViewModel _owner;
        private readonly RoundCheck _check = new();
        private readonly Grid _tileHost = new() { Width = 30, Height = 30 };
        private readonly TextBlock _name = Ui.Text("", 13.5, 1, semibold: true);
        private readonly TextBlock _note = Ui.Text("", 11.5, 0.62);
        private readonly TextBlock _size = Ui.Text("", 12.5, 0.85, semibold: true);
        private readonly Button _button;
        private ReviewCategoryViewModel? _cat;

        public CategoryRow(ReviewViewModel owner)
        {
            _owner = owner;
            // Category names wrap onto a second line rather than lose their end ("Windows Update leftov…").
            _name.TextWrapping = TextWrapping.WrapWholeWords;
            _name.MaxLines = 2;
            var texts = new StackPanel { Spacing = 0, VerticalAlignment = VerticalAlignment.Center };
            texts.Children.Add(_name);
            texts.Children.Add(_note);
            _size.VerticalAlignment = VerticalAlignment.Center;
            var row = Ui.Columns(Ui.Auto, Ui.Auto, Ui.Star(), Ui.Auto);
            row.ColumnSpacing = 10;
            row.MinHeight = 46;
            row.Padding = new Thickness(6, 6, 10, 6);
            row.Children.Add(_check.At(0, 0));
            row.Children.Add(_tileHost.At(0, 1));
            row.Children.Add(texts.At(0, 2));
            row.Children.Add(_size.At(0, 3));
            _button = Ui.Plain(row, radius: 10);
            _button.Click += (_, _) => { if (_cat is not null) _owner.SelectedCategory = _cat; };
            _check.Click += (_, _) => _cat?.ToggleCommand.Execute(null);
            Content = _button;
        }

        public void Bind(ReviewCategoryViewModel cat, Binder b)
        {
            _cat = cat;
            _name.Text = cat.Name;
            _note.Text = cat.Note ?? "";
            _note.Visibility = Ui.Show(!string.IsNullOrEmpty(cat.Note));
            _tileHost.Children.Clear();
            _tileHost.Children.Add(Ui.IconTile(ReviewIcons.ForCategory(cat), 30, 17, 0.2, 8));
            _check.SetName(cat.Name);
            AutomationProperties.SetName(_button, cat.Name);
            b.On(cat, [nameof(ReviewCategoryViewModel.IsChecked), nameof(ReviewCategoryViewModel.SelectedBytesText)], () =>
            {
                _check.State = cat.IsChecked;
                _size.Text = SizeText(cat);
                _size.Opacity = cat.SelectedCount > 0 ? 1 : 0.7;
            });
            b.On(_owner, nameof(ReviewViewModel.SelectedCategory), () =>
            {
                var on = _owner.SelectedCategory == cat;
                Ui.Style(_button, on ? Ui.White(0.16) : Ui.Transparent, on ? Ui.White(0.2) : Ui.White(0.08), Ui.White(0.06), Ui.White(1), Ui.Transparent);
            });
        }

        public string AccessibleName => _cat is null ? "" : $"{_cat.Name}, {_size.Text}";

        public ToggleState? CheckState => _cat?.IsChecked switch { true => ToggleState.On, false => ToggleState.Off, _ => ToggleState.Indeterminate };

        public string? BlockedReason => null;

        public bool Toggle()
        {
            _check.Toggle.RequestToggle();
            return true;
        }

        public bool Invoke()
        {
            if (_cat is not null) _owner.SelectedCategory = _cat;
            return true;
        }

        /// <summary>Mockup: the selected size when some are chosen, the category's total when none; "n of m" without sizes.</summary>
        internal static string SizeText(ReviewCategoryViewModel cat) =>
            cat.TotalBytes <= 0 ? Loc.F("CountOfTotal", cat.SelectedCount, cat.Count)
            : cat.SelectedCount > 0 ? cat.SelectedBytesText
            : Format.Bytes(cat.TotalBytes);
    }

    /// <summary>Right column row: check, icon or photo thumbnail, name + detail (paths trimmed in the middle), Expert
    /// badge, size, date. The size and date columns close for a category that has none.</summary>
    private sealed partial class ItemRow : UserControl, IListRow
    {
        internal const double SizeWidth = 84, DateWidth = 104;
        private readonly RoundCheck _check = new();
        private readonly Grid _tileHost = new() { Width = 30, Height = 30 };
        private readonly MiddleTrimText _name = new(13.5, 1, semibold: true);
        private readonly MiddleTrimText _detail = new(12, 0.62);
        private readonly TextBlock _size = Ui.Text("", 13, 0.92, semibold: true);
        private readonly TextBlock _date = Ui.Text("", 12.5, 0.7);
        private readonly Border _expert = Ui.Badge(Loc.T("Expert"), "expert");
        private readonly Grid _row;
        private readonly Button _button;
        private ReviewItemViewModel? _item;

        public ItemRow()
        {
            var texts = new StackPanel { Spacing = 1, VerticalAlignment = VerticalAlignment.Center };
            texts.Children.Add(_name);
            texts.Children.Add(_detail);
            _size.HorizontalAlignment = HorizontalAlignment.Right;
            _size.VerticalAlignment = VerticalAlignment.Center;
            _date.HorizontalAlignment = HorizontalAlignment.Right;
            _date.VerticalAlignment = VerticalAlignment.Center;
            _row = Ui.Columns(Ui.Auto, Ui.Auto, Ui.Star(), Ui.Auto, Ui.Px(SizeWidth), Ui.Px(DateWidth));
            _row.ColumnSpacing = 10;
            _row.MinHeight = 46;
            _row.Padding = new Thickness(6, 6, 14, 6);
            _row.Children.Add(_check.At(0, 0));
            _row.Children.Add(_tileHost.At(0, 1));
            _row.Children.Add(texts.At(0, 2));
            _row.Children.Add(_expert.At(0, 3));
            _row.Children.Add(_size.At(0, 4));
            _row.Children.Add(_date.At(0, 5));
            var button = Ui.Plain(_row, radius: 10);
            button.Click += (_, _) => Flip();
            _check.Click += (_, _) => Flip();
            _button = button;
            Content = button;
        }

        /// <summary>Whether a category's items have sizes and dates (the columns close otherwise).</summary>
        internal static (bool Sizes, bool Dates) ColumnsFor(ReviewCategoryViewModel? cat) =>
            cat is null ? (true, true) : (cat.TotalBytes > 0, cat.Items.Any(i => i.DateText is not null));

        private void Flip()
        {
            if (_item is { CanRemove: true }) _item.IsSelected = !_item.IsSelected;
        }

        public string AccessibleName => _item is null ? ""
            : string.Join(", ", new[] { _item.Name, _item.Detail, _item.SizeText, _item.DateText }.Where(t => !string.IsNullOrEmpty(t)));

        public ToggleState? CheckState => _item is null ? null : _item.IsSelected ? ToggleState.On : ToggleState.Off;

        public string? BlockedReason => _item?.NotRemovableReason;

        public bool Toggle()
        {
            Flip();
            return true;
        }

        public bool Invoke() => Toggle();

        public void Bind(ReviewItemViewModel item, Binder b)
        {
            _item = item;
            _name.Text = item.Name;
            _detail.Text = item.Detail ?? "";
            _detail.Visibility = Ui.Show(!string.IsNullOrEmpty(item.Detail));
            _size.Text = item.SizeText ?? "";
            _date.Text = item.DateText ?? "";
            _expert.Visibility = Ui.Show(item.IsExpert);
            var (sizes, dates) = ColumnsFor(item.Category);
            _row.ColumnDefinitions[4].Width = Ui.Px(sizes ? SizeWidth : 0);
            _row.ColumnDefinitions[5].Width = Ui.Px(dates ? DateWidth : 0);
            _size.Visibility = Ui.Show(sizes);
            _date.Visibility = Ui.Show(dates);
            _tileHost.Children.Clear();
            _tileHost.Children.Add(item.IconKey is { } k && k.StartsWith("photo:", StringComparison.Ordinal)
                ? PhotoThumb.Create(k[6..], 30)
                : Ui.IconTile(ReviewIcons.ForItem(item), 30, 16, 0.12, 8));
            _check.SetName(item.Name);
            AutomationProperties.SetName(_button, item.Name);
            // An item the delete guard refuses: greyed, no check, the reason as tooltip and description.
            RowState.Block(_row, _check, item.NotRemovableReason);
            b.On(item, nameof(ReviewItemViewModel.IsSelected), () =>
            {
                _check.State = item.IsSelected;
                // Unticked names step back a little, never below the small-text floor (POLISH_PLAN Phase 2).
                _name.Opacity = item.IsSelected ? 1 : 0.78;
            });
        }
    }
}

/// <summary>Procedural "photo" thumbnail for similar-photo items (IconKey "photo:&lt;seed&gt;"): sky, sun and hills.</summary>
public static class PhotoThumb
{
    public static FrameworkElement Create(string seed, double size)
    {
        var h = Ui.StableHash(seed);
        var hue = h % 360;
        var sky = Ui.Gradient(Ui.Hsl(hue, 0.55, 0.72), Ui.Hsl((hue + 30) % 360, 0.6, 0.5), diagonal: false);
        var g = new Grid { Width = size, Height = size };
        g.Children.Add(new Border { Background = sky, CornerRadius = new CornerRadius(size * 0.22) });
        var c = new Canvas { Width = size, Height = size };
        var sun = new Ellipse { Width = size * 0.22, Height = size * 0.22, Fill = Ui.White(0.9) };
        Canvas.SetLeft(sun, size * (0.55 + (h >> 8) % 20 / 100.0));
        Canvas.SetTop(sun, size * 0.18);
        c.Children.Add(sun);
        var hill = new Path
        {
            Data = Icons.Parse(string.Create(System.Globalization.CultureInfo.InvariantCulture, $"M0 {size * 0.72:0.#} Q {size * 0.3:0.#} {size * 0.48:0.#} {size * 0.6:0.#} {size * 0.7:0.#} T {size:0.#} {size * 0.62:0.#} L {size:0.#} {size:0.#} L 0 {size:0.#} Z")),
            Fill = new SolidColorBrush(Ui.Hsl((hue + 120) % 360, 0.45, 0.35)),
        };
        c.Children.Add(hill);
        g.Children.Add(c);
        g.Clip = new RectangleGeometry { Rect = new global::Windows.Foundation.Rect(0, 0, size, size) };
        return g;
    }
}
