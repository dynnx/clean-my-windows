using System.Collections;
using System.Collections.Specialized;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Spruce.App.Controls;
using Windows.System;

namespace Spruce.App.Infrastructure;

/// <summary>
/// A list row that knows its own keyboard and Narrator behaviour (the review panes' rows). Rows built elsewhere get
/// the same behaviour found from their content: the first round check or switch is the row's toggle, the row's
/// button its main action.
/// </summary>
public interface IListRow
{
    /// <summary>What Narrator reads for the row.</summary>
    string AccessibleName { get; }

    /// <summary>The row's check state for Narrator and Space; null when the row has nothing to toggle.</summary>
    ToggleState? CheckState { get; }

    /// <summary>Space: toggles the row's check. False when there is nothing to toggle.</summary>
    bool Toggle();

    /// <summary>Enter: the row's main action (opens the category, toggles the item). False when it has none.</summary>
    bool Invoke();

    /// <summary>Why the row can't be removed (it is greyed and its check does nothing), or null.</summary>
    string? BlockedReason { get; }
}

/// <summary>
/// Code-built item template for ItemsView: each row sits in a <see cref="RowContainer"/> (an ItemContainer), is bound
/// to its item with a fresh <see cref="Binder"/>, and is pooled on recycle. ItemsView virtualizes, so long review lists
/// only realise the rows on screen, and gives the list its semantics: Narrator reads "item 3 of 240", Up/Down/Home/End
/// move between rows, and Tab stops on the list once (the controls inside a row are not Tab stops).
/// </summary>
public sealed partial class RowFactory : IElementFactory
{
    private readonly Func<FrameworkElement> _create;
    private readonly Action<FrameworkElement, object, Binder> _bind;
    private readonly Stack<RowContainer> _pool = new();

    public RowFactory(Func<FrameworkElement> create, Action<FrameworkElement, object, Binder> bind)
    {
        _create = create;
        _bind = bind;
    }

    /// <summary>Typed convenience: rows of <typeparamref name="TRow"/> for items of <typeparamref name="TItem"/>.</summary>
    public static RowFactory For<TRow, TItem>(Func<TRow> create, Action<TRow, TItem, Binder> bind)
        where TRow : FrameworkElement where TItem : class
        => new(() => create(), (el, data, b) => { if (data is TItem item) bind((TRow)el, item, b); });

    /// <summary>Ctrl+A in the list. Default: every item with a writable IsSelected that can be removed is selected.</summary>
    public Action? SelectAll { get; set; }

    /// <summary>Ctrl+F in the list focuses this box.</summary>
    public Control? SearchBox { get; set; }

    public UIElement GetElement(ElementFactoryGetArgs args)
    {
        var container = _pool.Count > 0 ? _pool.Pop() : new RowContainer(_create());
        if (container.Tag is Binder old) old.Dispose();
        var binder = new Binder();
        container.Tag = binder;
        if (args.Data is not null) _bind(container.Row, args.Data, binder);
        container.Prepare();
        return container;
    }

    public void RecycleElement(ElementFactoryRecycleArgs args)
    {
        if (args.Element is not RowContainer c) return;
        if (c.Tag is Binder b) b.Dispose();
        c.Tag = null;
        _pool.Push(c);
    }

    /// <summary>A virtualizing vertical list: ItemsView (StackLayout) with no item selection of its own.</summary>
    public static (ItemsView List, RowFactory Factory) List(RowFactory factory, object? source, double spacing = 4, Thickness? padding = null)
    {
        var view = new ItemsView
        {
            Layout = new StackLayout { Spacing = spacing },
            ItemTemplate = factory,
            ItemsSource = source,
            SelectionMode = ItemsViewSelectionMode.None,
            Padding = padding ?? new Thickness(0),
            CornerRadius = new CornerRadius(0),
        };
        RowContainer.Neutralise(view.Resources);
        RowLists.Attach(view, factory, source);
        return (view, factory);
    }

    /// <summary>A non-scrolling repeater (short lists inside a page that scrolls as a whole).</summary>
    public static ItemsRepeater Stack(RowFactory factory, object? source, double spacing = 4, bool horizontal = false) => new()
    {
        Layout = new StackLayout { Spacing = spacing, Orientation = horizontal ? Orientation.Horizontal : Orientation.Vertical },
        ItemTemplate = factory,
        ItemsSource = source,
    };
}

/// <summary>
/// One list row's container. Draws nothing of its own (the row keeps its look; only the keyboard focus ring shows),
/// takes keyboard focus for the row, and tells Narrator the row's name, its place in the list, its check state and,
/// for a row that can't be removed, why.
/// </summary>
public sealed partial class RowContainer : ItemContainer
{
    private CheckToggle? _check;
    private ToggleSwitch? _switch;
    private ButtonBase? _button;

    public RowContainer(FrameworkElement row)
    {
        Row = row;
        Child = row;
        Background = Ui.Transparent;
        CornerRadius = new CornerRadius(10);
        IsTabStop = true;
        UseSystemFocusVisuals = true;
        Neutralise(Resources);
    }

    public FrameworkElement Row { get; }

    /// <summary>The container's own hover, press and selection fills, all clear: the row draws its own states.</summary>
    internal static void Neutralise(ResourceDictionary r)
    {
        foreach (var key in new[]
        {
            "ItemContainerBackground", "ItemContainerPointerOverBackground", "ItemContainerPressedBackground",
            "ItemContainerBorderBrush", "ItemContainerPointerOverBorderBrush", "ItemContainerPressedBorderBrush",
            "ItemContainerSelectedBackground", "ItemContainerSelectedPointerOverBackground", "ItemContainerSelectedPressedBackground",
            "ItemContainerSelectionVisualBackground", "ItemContainerSelectionVisualPointerOverBackground", "ItemContainerSelectionVisualPressedBackground",
            "ItemContainerSelectedInnerBorderBrush",
        })
            r[key] = Ui.Transparent;
    }

    /// <summary>After a bind: finds the row's check, switch and button, keeps them out of the Tab order, and copies
    /// the row's name and blocked reason onto the container.</summary>
    internal void Prepare()
    {
        _check = null;
        _switch = null;
        _button = Row as ButtonBase;
        Walk(Row);
        AutomationProperties.SetName(this, AccessibleName());
        var reason = Blocked;
        AutomationProperties.SetFullDescription(this, reason ?? "");
        AutomationProperties.SetHelpText(this, reason ?? "");
        Hook();
        StateChanged(null, null);
    }

    private readonly HashSet<object> _hooked = [];

    /// <summary>Narrator hears "checked" / "on" when the row's check or switch changes, however it changed.</summary>
    private void Hook()
    {
        if (_check is not null && _hooked.Add(_check))
        {
            _check.Checked += StateChanged;
            _check.Unchecked += StateChanged;
            _check.Indeterminate += StateChanged;
        }
        if (_switch is not null && _hooked.Add(_switch)) _switch.Toggled += StateChanged;
    }

    private void StateChanged(object? sender, RoutedEventArgs? e)
    {
        if (FrameworkElementAutomationPeer.FromElement(this) is RowContainerPeer peer) peer.Refresh();
    }

    private void Walk(DependencyObject? node)
    {
        switch (node)
        {
            case null:
                return;
            case CheckToggle c:
                _check ??= c;
                c.IsTabStop = false;
                return;
            case ToggleSwitch s:
                _switch ??= s;
                s.IsTabStop = false;
                return;
            case ButtonBase b:
                _button ??= b;
                b.IsTabStop = false;
                break;
            case Control { IsTabStop: true } other when other is not UserControl and not ContentControl:
                other.IsTabStop = false;
                break;
        }
        switch (node)
        {
            case Panel p:
                foreach (var child in p.Children) Walk(child);
                break;
            case Border b:
                Walk(b.Child);
                break;
            case UserControl u:
                Walk(u.Content as DependencyObject);
                break;
            case ContentControl cc:
                Walk(cc.Content as DependencyObject);
                break;
            case Viewbox v:
                Walk(v.Child);
                break;
        }
    }

    private string AccessibleName()
    {
        if (Row is IListRow r) return r.AccessibleName;
        foreach (var e in new UIElement?[] { _check, _switch, _button, Row })
        {
            if (e is null) continue;
            var n = AutomationProperties.GetName(e);
            if (!string.IsNullOrWhiteSpace(n)) return n;
        }
        return string.Join(", ", Texts(Row).Where(t => !string.IsNullOrWhiteSpace(t)).Take(3));
    }

    private static IEnumerable<string> Texts(DependencyObject? node)
    {
        switch (node)
        {
            case TextBlock { Visibility: Visibility.Visible } t:
                yield return t.Text;
                yield break;
            case Panel p:
                foreach (var c in p.Children) foreach (var s in Texts(c)) yield return s;
                break;
            case Border b:
                foreach (var s in Texts(b.Child)) yield return s;
                break;
            case UserControl u:
                foreach (var s in Texts(u.Content as DependencyObject)) yield return s;
                break;
            case ContentControl cc:
                foreach (var s in Texts(cc.Content as DependencyObject)) yield return s;
                break;
        }
    }

    /// <summary>The row's blocked reason: from the row itself, or set on its content with <see cref="RowState.Block"/>.</summary>
    public string? Blocked => Row is IListRow r ? r.BlockedReason : RowState.ReasonOf(Row);

    /// <summary>The check state Narrator reads; null when the row has nothing to toggle.</summary>
    public ToggleState? CheckState
    {
        get
        {
            if (Row is IListRow r) return r.CheckState;
            if (_check is not null) return _check.IsChecked switch { true => ToggleState.On, false => ToggleState.Off, _ => ToggleState.Indeterminate };
            if (_switch is not null) return _switch.IsOn ? ToggleState.On : ToggleState.Off;
            return null;
        }
    }

    /// <summary>Space.</summary>
    public bool Toggle()
    {
        if (Blocked is not null) return true; // nothing to do, but the key is ours
        if (Row is IListRow r) return r.Toggle();
        if (_check is not null) { _check.RequestToggle(); return true; }
        if (_switch is not null) { if (_switch.IsEnabled) _switch.IsOn = !_switch.IsOn; return true; }
        return Invoke();
    }

    /// <summary>Enter.</summary>
    public bool Invoke()
    {
        if (Row is IListRow r) return r.Invoke();
        if (_button is Button b && b.IsEnabled)
        {
            new ButtonAutomationPeer(b).Invoke();
            return true;
        }
        if (_check is not null || _switch is not null) return Toggle();
        return false;
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new RowContainerPeer(this);
}

/// <summary>Narrator's view of a row: a list item named for the row, with the Toggle pattern when it has a check.</summary>
public sealed partial class RowContainerPeer(RowContainer owner) : ItemContainerAutomationPeer(owner), IToggleProvider
{
    private readonly RowContainer _owner = owner;
    private ToggleState? _last;

    protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.ListItem;
    protected override string GetClassNameCore() => "ListViewItem";
    protected override bool IsKeyboardFocusableCore() => true;

    protected override object GetPatternCore(PatternInterface patternInterface) =>
        patternInterface == PatternInterface.Toggle && _owner.CheckState is not null ? this : base.GetPatternCore(patternInterface);

    public ToggleState ToggleState => _owner.CheckState ?? ToggleState.Off;

    public void Toggle()
    {
        if (_owner.Blocked is not null) throw new ElementNotEnabledException();
        _owner.Toggle();
    }

    /// <summary>Raises the toggle-state change (a row's check changed, or a recycled row now shows another item).</summary>
    internal void Refresh()
    {
        var now = _owner.CheckState;
        if (now == _last) return;
        var old = _last;
        _last = now;
        if (now is null || old is null || !ListenerExists(AutomationEvents.PropertyChanged)) return;
        RaisePropertyChangedEvent(TogglePatternIdentifiers.ToggleStateProperty, old.Value, now.Value);
    }
}

/// <summary>Rows that can't be removed (POLISH_PLAN Phase 2): greyed, their check off and disabled, the reason as
/// tooltip and as the row's accessible description.</summary>
public static class RowState
{
    private static readonly DependencyProperty ReasonProperty =
        DependencyProperty.RegisterAttached("BlockedReason", typeof(string), typeof(RowState), new PropertyMetadata(null));

    /// <summary>Opacity of a row that can't be removed.</summary>
    public const double BlockedOpacity = 0.5;

    public static string? ReasonOf(FrameworkElement row) => row.GetValue(ReasonProperty) as string;

    /// <summary>Marks <paramref name="row"/> blocked with <paramref name="reason"/>, or clears it (null) for a
    /// recycled row. <paramref name="check"/> is disabled while blocked.</summary>
    public static void Block(FrameworkElement row, RoundCheck? check, string? reason)
    {
        bool blocked = !string.IsNullOrEmpty(reason);
        row.SetValue(ReasonProperty, blocked ? reason : null);
        row.Opacity = blocked ? BlockedOpacity : 1;
        ToolTipService.SetToolTip(row, blocked ? reason : null);
        AutomationProperties.SetFullDescription(row, blocked ? reason : "");
        AutomationProperties.SetHelpText(row, blocked ? reason : "");
        if (check is not null)
        {
            check.SetEnabled(!blocked);
            if (blocked) check.State = false;
            AutomationProperties.SetHelpText(check.Toggle, blocked ? reason : "");
        }
        if (FindContainer(row) is { } c) c.Prepare();
    }

    private static RowContainer? FindContainer(DependencyObject e)
    {
        for (var p = VisualTreeHelper.GetParent(e); p is not null; p = VisualTreeHelper.GetParent(p))
            if (p is RowContainer c) return c;
        return null;
    }
}

/// <summary>The keyboard and Narrator plumbing every row list shares.</summary>
internal static class RowLists
{
    public static void Attach(ItemsView view, RowFactory factory, object? source)
    {
        ItemsRepeater? repeater = null;

        void Number(RowContainer c, int index)
        {
            int count = repeater?.ItemsSourceView?.Count ?? (source as ICollection)?.Count ?? 0;
            if (index < 0) return;
            AutomationProperties.SetPositionInSet(c, index + 1);
            AutomationProperties.SetSizeOfSet(c, count);
        }

        void Renumber()
        {
            if (repeater is null) return;
            int n = VisualTreeHelper.GetChildrenCount(repeater);
            for (int i = 0; i < n; i++)
                if (VisualTreeHelper.GetChild(repeater, i) is RowContainer c) Number(c, repeater.GetElementIndex(c));
        }

        view.Loaded += (_, _) =>
        {
            if (repeater is not null) return;
            repeater = Find<ItemsRepeater>(view);
            if (repeater is null) return;
            repeater.ElementPrepared += (_, e) => { if (e.Element is RowContainer c) Number(c, e.Index); };
            repeater.ElementIndexChanged += (_, e) => { if (e.Element is RowContainer c) Number(c, e.NewIndex); };
            Renumber();
        };
        if (source is INotifyCollectionChanged ncc)
        {
            NotifyCollectionChangedEventHandler h = (_, _) => view.DispatcherQueue?.TryEnqueue(Renumber);
            view.Loaded += (_, _) => { ncc.CollectionChanged -= h; ncc.CollectionChanged += h; };
            view.Unloaded += (_, _) => ncc.CollectionChanged -= h;
        }

        view.AddHandler(UIElement.KeyDownEvent, new KeyEventHandler((_, e) =>
        {
            var ctrl = (Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Control) & global::Windows.UI.Core.CoreVirtualKeyStates.Down) != 0;
            var container = ContainerOf(e.OriginalSource as DependencyObject);
            if (ctrl && e.Key == VirtualKey.A)
            {
                (factory.SelectAll ?? (() => SelectAllDefault(source)))();
                e.Handled = true;
                return;
            }
            if (ctrl && e.Key == VirtualKey.F && factory.SearchBox is { } box)
            {
                box.Focus(FocusState.Keyboard);
                e.Handled = true;
                return;
            }
            if (container is null || ctrl) return;
            switch (e.Key)
            {
                case VirtualKey.Space:
                    if (container.Toggle()) e.Handled = true;
                    break;
                case VirtualKey.Enter:
                    if (container.Invoke()) e.Handled = true;
                    break;
                case VirtualKey.Up or VirtualKey.Down when !e.Handled && repeater is not null:
                    // ItemsView moves focus itself; this only covers a key it left alone.
                    int i = repeater.GetElementIndex(container) + (e.Key == VirtualKey.Down ? 1 : -1);
                    if (i >= 0 && i < (repeater.ItemsSourceView?.Count ?? 0) && repeater.GetOrCreateElement(i) is Control next)
                    {
                        next.StartBringIntoView();
                        e.Handled = next.Focus(FocusState.Keyboard);
                    }
                    break;
            }
        }), true);
    }

    /// <summary>Puts keyboard focus on the first row (after a state change), if there is one.</summary>
    public static bool FocusFirst(ItemsView view)
    {
        if (Find<ItemsRepeater>(view) is not { } repeater || (repeater.ItemsSourceView?.Count ?? 0) == 0) return false;
        return repeater.GetOrCreateElement(0) is Control c && c.Focus(FocusState.Programmatic);
    }

    private static RowContainer? ContainerOf(DependencyObject? e)
    {
        for (var p = e; p is not null; p = VisualTreeHelper.GetParent(p))
            if (p is RowContainer c) return c;
        return null;
    }

    internal static T? Find<T>(DependencyObject from) where T : DependencyObject
    {
        int n = VisualTreeHelper.GetChildrenCount(from);
        for (int i = 0; i < n; i++)
        {
            var child = VisualTreeHelper.GetChild(from, i);
            if (child is T t) return t;
            if (Find<T>(child) is { } found) return found;
        }
        return null;
    }

    /// <summary>Ctrl+A without a list-specific rule: select every item that has a writable IsSelected, skipping items
    /// whose model can't be removed (a NotRemovableReason).</summary>
    private static void SelectAllDefault(object? source)
    {
        if (source is not IEnumerable items) return;
        foreach (var item in items)
        {
            if (item is null) continue;
            var type = item.GetType();
            var prop = type.GetProperty("IsSelected");
            if (prop is null || prop.PropertyType != typeof(bool) || !prop.CanWrite) continue;
            var model = type.GetProperty("Model")?.GetValue(item);
            if (model?.GetType().GetProperty("NotRemovableReason")?.GetValue(model) is string) continue;
            if (type.GetProperty("NotRemovableReason")?.GetValue(item) is string) continue;
            prop.SetValue(item, true);
        }
    }
}
