using Path = Microsoft.UI.Xaml.Shapes.Path;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Spruce.App.Infrastructure;
using Spruce.Presentation.ViewModels;

namespace Spruce.App.Controls;

/// <summary>
/// "Review details" (DESIGN.md §1.6, docs/PRESENTATION.md ReviewViewModel): categories on the left, the selected
/// category's items on the right, a footer with the selection total and the run button ("Clean 4.21 GB").
/// Both lists are virtualizing ItemsRepeaters, so a category with thousands of files stays smooth.
/// </summary>
public sealed partial class ReviewPane : UserControl
{
    private readonly ReviewViewModel _vm;
    private readonly Binder _binder = new();

    public ReviewPane(ReviewViewModel vm, string? title = null)
    {
        _vm = vm;
        var root = Ui.Rows(Ui.Auto, Ui.Star(), Ui.Auto);
        root.RowSpacing = 14;

        // ----- header: Back + title -----
        var back = Ui.Pill(Loc.T("Back"), PillKind.Secondary, vm.BackCommand, "chevL", height: 34);
        var header = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 16 };
        header.Children.Add(back);
        header.Children.Add(new TextBlock { Text = title ?? Loc.F("DetailsTitle", vm.Title), FontSize = 26, FontWeight = FontWeights.SemiBold, FontFamily = Ui.Display, Foreground = Ui.White(1), VerticalAlignment = VerticalAlignment.Center });
        root.Children.Add(header.At(0));

        // ----- body: two columns in one glass panel -----
        var body = Ui.Columns(Ui.Star(2), Ui.Star(3));
        var left = BuildCategories();
        var right = BuildItems();
        body.Children.Add(left.At(0, 0));
        body.Children.Add(right.At(0, 1));
        var panel = new Border
        {
            Child = body,
            Background = Ui.White(0.10),
            BorderBrush = Ui.White(0.14),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(18),
        };
        root.Children.Add(panel.At(1));

        // ----- footer -----
        var summary = new TextBlock { FontSize = 14, Foreground = Ui.White(0.92), VerticalAlignment = VerticalAlignment.Center };
        var meter = Ui.Meter(360);
        meter.HorizontalAlignment = HorizontalAlignment.Left;
        var info = new StackPanel { Spacing = 8, VerticalAlignment = VerticalAlignment.Center };
        info.Children.Add(summary);
        info.Children.Add(meter);
        var run = Ui.Pill(vm.FooterText, PillKind.White, vm.RunCommand, "check", height: 46);
        run.Padding = new Thickness(22, 0, 26, 0);
        run.HorizontalAlignment = HorizontalAlignment.Right;
        var footer = Ui.Columns(Ui.Star(), Ui.Auto);
        footer.Children.Add(info.At(0, 0));
        footer.Children.Add(run.At(0, 1));
        root.Children.Add(footer.At(2));

        _binder.On(vm, [nameof(ReviewViewModel.SelectedCount), nameof(ReviewViewModel.TotalSelectedText), nameof(ReviewViewModel.FooterText)], () =>
        {
            var total = vm.AllItems.Count();
            summary.Text = Loc.F("ReviewSummary", vm.SelectedCount, total, vm.TotalSelectedText);
            meter.Value = total == 0 ? 0 : (double)vm.SelectedCount / total;
            Ui.SetPillLabel(run, vm.FooterText);
        });

        Content = root;
        Padding = new Thickness(32, 8, 32, 24);
    }

    public ReviewViewModel ViewModel => _vm;

    private Grid BuildCategories()
    {
        var factory = RowFactory.For<CategoryRow, ReviewCategoryViewModel>(() => new CategoryRow(_vm), (row, cat, b) => row.Bind(cat, b));
        var (scroller, _) = RowFactory.List(factory, _vm.Categories, 2, new Thickness(10));
        var g = new Grid();
        g.Children.Add(scroller);
        g.Children.Add(new Rectangle { Width = 1, Fill = Ui.White(0.12), HorizontalAlignment = HorizontalAlignment.Right });
        return g;
    }

    private Grid BuildItems()
    {
        var g = Ui.Rows(Ui.Auto, Ui.Auto, Ui.Star());
        // Category title + note, sort, search
        var name = new TextBlock { FontSize = 20, FontWeight = FontWeights.SemiBold, Foreground = Ui.White(1), TextTrimming = TextTrimming.CharacterEllipsis };
        var note = new TextBlock { FontSize = 13, Foreground = Ui.White(0.72), TextTrimming = TextTrimming.CharacterEllipsis };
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
        var search = Ui.SearchBox(Loc.T("Search"), 200);
        var setSearch = Ui.TwoWay(search, v => _vm.SearchText = v);
        var head = Ui.Columns(Ui.Star(), Ui.Auto, Ui.Auto);
        head.ColumnSpacing = 10;
        head.Padding = new Thickness(22, 18, 18, 10);
        head.Children.Add(titles.At(0, 0));
        head.Children.Add(sort.At(0, 1));
        head.Children.Add(search.At(0, 2));
        g.Children.Add(head.At(0));

        // "Select all" for the shown category + column titles
        var all = new RoundCheck(Loc.T("SelectAll"));
        all.Click += (_, _) => _vm.SelectedCategory?.ToggleCommand.Execute(null);
        var allRow = Ui.Columns(Ui.Auto, Ui.Star(), Ui.Px(90), Ui.Px(110));
        allRow.Padding = new Thickness(14, 0, 22, 6);
        allRow.Children.Add(all.At(0, 0));
        var allText = Ui.Text(Loc.T("SelectAll"), 13.5, 0.75);
        allText.VerticalAlignment = VerticalAlignment.Center;
        allText.Margin = new Thickness(8, 0, 0, 0);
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
        var (scroller, _) = RowFactory.List(factory, _vm.VisibleItems, 0, new Thickness(8, 0, 8, 10));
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

    /// <summary>Left column row: tri-state check, icon tile, name + note, selected size.</summary>
    private sealed partial class CategoryRow : UserControl
    {
        private readonly ReviewViewModel _owner;
        private readonly RoundCheck _check = new();
        private readonly Grid _tileHost = new() { Width = 34, Height = 34 };
        private readonly TextBlock _name = Ui.Text("", 14.5, 1, semibold: true);
        private readonly TextBlock _note = Ui.Text("", 12.5, 0.66);
        private readonly TextBlock _size = Ui.Text("", 13.5, 0.92, semibold: true);
        private readonly Button _button;
        private ReviewCategoryViewModel? _cat;

        public CategoryRow(ReviewViewModel owner)
        {
            _owner = owner;
            var texts = new StackPanel { Spacing = 1, VerticalAlignment = VerticalAlignment.Center };
            texts.Children.Add(_name);
            texts.Children.Add(_note);
            _size.VerticalAlignment = VerticalAlignment.Center;
            var row = Ui.Columns(Ui.Auto, Ui.Auto, Ui.Star(), Ui.Auto);
            row.ColumnSpacing = 10;
            row.Padding = new Thickness(6, 8, 12, 8);
            row.Children.Add(_check.At(0, 0));
            row.Children.Add(_tileHost.At(0, 1));
            row.Children.Add(texts.At(0, 2));
            row.Children.Add(_size.At(0, 3));
            _button = Ui.Plain(row);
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
            _tileHost.Children.Add(Ui.Tile(cat.IconKey, cat.Name, 34));
            _check.SetName(cat.Name);
            AutomationProperties.SetName(_button, cat.Name);
            b.On(cat, [nameof(ReviewCategoryViewModel.IsChecked), nameof(ReviewCategoryViewModel.SelectedBytesText)], () =>
            {
                _check.State = cat.IsChecked;
                _size.Text = cat.SelectedBytes > 0 || cat.TotalBytes > 0 ? cat.SelectedBytesText : Loc.F("CountOfTotal", cat.SelectedCount, cat.Count);
            });
            b.On(_owner, nameof(ReviewViewModel.SelectedCategory), () =>
            {
                var on = _owner.SelectedCategory == cat;
                Ui.Style(_button, on ? Ui.White(0.16) : Ui.Transparent, on ? Ui.White(0.2) : Ui.White(0.08), Ui.White(0.06), Ui.White(1), Ui.Transparent);
                AutomationProperties.SetItemStatus(_button, on ? "Selected" : "");
            });
        }
    }

    /// <summary>Right column row: check, icon or photo thumbnail, name + detail (path), Expert badge, size, date.</summary>
    private sealed partial class ItemRow : UserControl
    {
        private readonly RoundCheck _check = new();
        private readonly Grid _tileHost = new() { Width = 34, Height = 34 };
        private readonly TextBlock _name = Ui.Text("", 14, 1, semibold: true);
        private readonly TextBlock _detail = Ui.Text("", 12.5, 0.62);
        private readonly StackPanel _nameRow = new() { Orientation = Orientation.Horizontal, Spacing = 8 };
        private readonly TextBlock _size = Ui.Text("", 13.5, 0.92, semibold: true);
        private readonly TextBlock _date = Ui.Text("", 13, 0.7);
        private readonly Border _expert = Ui.Badge(Loc.T("Expert"), "expert");
        private ReviewItemViewModel? _item;

        public ItemRow()
        {
            _nameRow.Children.Add(_name);
            _nameRow.Children.Add(_expert);
            _detail.TextTrimming = TextTrimming.CharacterEllipsis;
            var texts = new StackPanel { Spacing = 1, VerticalAlignment = VerticalAlignment.Center };
            texts.Children.Add(_nameRow);
            texts.Children.Add(_detail);
            _size.HorizontalAlignment = HorizontalAlignment.Right;
            _size.VerticalAlignment = VerticalAlignment.Center;
            _date.HorizontalAlignment = HorizontalAlignment.Right;
            _date.VerticalAlignment = VerticalAlignment.Center;
            var row = Ui.Columns(Ui.Auto, Ui.Auto, Ui.Star(), Ui.Px(90), Ui.Px(110));
            row.ColumnSpacing = 10;
            row.Padding = new Thickness(6, 7, 14, 7);
            row.Children.Add(_check.At(0, 0));
            row.Children.Add(_tileHost.At(0, 1));
            row.Children.Add(texts.At(0, 2));
            row.Children.Add(_size.At(0, 3));
            row.Children.Add(_date.At(0, 4));
            var button = Ui.Plain(row);
            button.Click += (_, _) => Toggle();
            _check.Click += (_, _) => Toggle();
            Content = button;
        }

        private void Toggle()
        {
            if (_item is not null) _item.IsSelected = !_item.IsSelected;
        }

        public void Bind(ReviewItemViewModel item, Binder b)
        {
            _item = item;
            _name.Text = item.Name;
            _detail.Text = item.Detail ?? "";
            _detail.Visibility = Ui.Show(!string.IsNullOrEmpty(item.Detail));
            _size.Text = item.SizeText ?? "";
            _date.Text = item.DateText ?? "";
            _expert.Visibility = Ui.Show(item.IsExpert);
            _tileHost.Children.Clear();
            _tileHost.Children.Add(item.IconKey is { } k && k.StartsWith("photo:", StringComparison.Ordinal)
                ? PhotoThumb.Create(k[6..], 34)
                : Ui.Tile(item.IconKey is { } key && key.StartsWith("path:", StringComparison.Ordinal) ? "file" : item.IconKey, item.Category.Name, 34));
            _check.SetName(item.Name);
            b.On(item, nameof(ReviewItemViewModel.IsSelected), () => _check.State = item.IsSelected);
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
