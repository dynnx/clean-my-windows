using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Spruce.App.Infrastructure;

/// <summary>
/// Code-built item template for ItemsRepeater: creates rows, binds them to their item with a fresh
/// <see cref="Binder"/>, and pools them on recycle. Inside a ScrollViewer with a StackLayout this virtualizes,
/// so long review lists only realise the rows on screen.
/// </summary>
public sealed partial class RowFactory : IElementFactory
{
    private readonly Func<FrameworkElement> _create;
    private readonly Action<FrameworkElement, object, Binder> _bind;
    private readonly Stack<FrameworkElement> _pool = new();

    public RowFactory(Func<FrameworkElement> create, Action<FrameworkElement, object, Binder> bind)
    {
        _create = create;
        _bind = bind;
    }

    /// <summary>Typed convenience: rows of <typeparamref name="TRow"/> for items of <typeparamref name="TItem"/>.</summary>
    public static RowFactory For<TRow, TItem>(Func<TRow> create, Action<TRow, TItem, Binder> bind)
        where TRow : FrameworkElement where TItem : class
        => new(() => create(), (el, data, b) => { if (data is TItem item) bind((TRow)el, item, b); });

    public UIElement GetElement(ElementFactoryGetArgs args)
    {
        var el = _pool.Count > 0 ? _pool.Pop() : _create();
        if (el.Tag is Binder old) old.Dispose();
        var binder = new Binder();
        el.Tag = binder;
        if (args.Data is not null) _bind(el, args.Data, binder);
        return el;
    }

    public void RecycleElement(ElementFactoryRecycleArgs args)
    {
        if (args.Element is not FrameworkElement el) return;
        if (el.Tag is Binder b) b.Dispose();
        el.Tag = null;
        _pool.Push(el);
    }

    /// <summary>A virtualizing vertical list: ScrollViewer + ItemsRepeater(StackLayout).</summary>
    public static (ScrollViewer Scroller, ItemsRepeater Repeater) List(RowFactory factory, object? source, double spacing = 4, Thickness? padding = null)
    {
        var repeater = new ItemsRepeater
        {
            Layout = new StackLayout { Spacing = spacing },
            ItemTemplate = factory,
            ItemsSource = source,
        };
        var scroller = new ScrollViewer
        {
            Content = repeater,
            Padding = padding ?? new Thickness(0),
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        };
        return (scroller, repeater);
    }

    /// <summary>A non-scrolling repeater (short lists inside a page that scrolls as a whole).</summary>
    public static ItemsRepeater Stack(RowFactory factory, object? source, double spacing = 4, bool horizontal = false) => new()
    {
        Layout = new StackLayout { Spacing = spacing, Orientation = horizontal ? Orientation.Horizontal : Orientation.Vertical },
        ItemTemplate = factory,
        ItemsSource = source,
    };
}
