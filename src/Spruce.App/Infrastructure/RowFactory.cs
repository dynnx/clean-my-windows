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

    /// <summary>Master lists (categories): whether this row is the current one. Null for rows not chosen that way.</summary>
    bool? IsCurrent { get; }
}

/// <summary>
/// Code-built item template for ItemsRepeater: each row sits in a <see cref="RowHost"/> (a ContentControl), is bound to
/// its item with a fresh <see cref="Binder"/>, and is pooled on recycle. Inside a ScrollViewer with a StackLayout this
/// virtualizes, so long review lists only realise the rows on screen. The list has its own semantics and keys
/// (<see cref="RowLists"/>): Narrator reads "item 3 of 240", Up/Down/Home/End/PageUp/PageDown move between rows, Space
/// ticks, Enter acts, Ctrl+A selects all, Ctrl+F goes to search, and Tab stops on the list once (the controls inside a
/// row are not Tab stops).
/// </summary>
public sealed partial class RowFactory : IElementFactory
{
    private readonly Func<FrameworkElement> _create;
    private readonly Action<FrameworkElement, object, Binder> _bind;
    private readonly Stack<RowHost> _pool = new();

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
        var host = _pool.Count > 0 ? _pool.Pop() : new RowHost(_create());
        if (host.Tag is Binder old) old.Dispose();
        var binder = new Binder();
        host.Tag = binder;
        if (args.Data is not null) _bind(host.Row, args.Data, binder);
        host.Prepare();
        return host;
    }

    public void RecycleElement(ElementFactoryRecycleArgs args)
    {
        if (args.Element is not RowHost h) return;
        if (h.Tag is Binder b) b.Dispose();
        h.Tag = null;
        _pool.Push(h);
    }

    /// <summary>A virtualizing vertical list: ScrollViewer + list host + ItemsRepeater(StackLayout).</summary>
    public static (ScrollViewer Scroller, ItemsRepeater Repeater) List(RowFactory factory, object? source, double spacing = 4, Thickness? padding = null)
    {
        var repeater = new ItemsRepeater
        {
            Layout = new StackLayout { Spacing = spacing },
            ItemTemplate = factory,
            ItemsSource = source,
        };
        var host = new RowListHost(repeater);
        var scroller = new ScrollViewer
        {
            Content = host,
            Padding = padding ?? new Thickness(0),
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        };
        RowLists.Attach(host, repeater, factory, source);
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

/// <summary>The element around a list's repeater: Narrator's list (and its selection, for master lists), and the
/// list's single Tab stop.</summary>
public sealed partial class RowListHost : Grid
{
    public RowListHost(ItemsRepeater repeater)
    {
        Repeater = repeater;
        Children.Add(repeater);
        TabFocusNavigation = KeyboardNavigationMode.Once;
    }

    public ItemsRepeater Repeater { get; }

    /// <summary>Realised rows (recycled ones that show no item are skipped).</summary>
    internal IEnumerable<RowHost> Rows()
    {
        int n = VisualTreeHelper.GetChildrenCount(Repeater);
        for (int i = 0; i < n; i++)
            if (VisualTreeHelper.GetChild(Repeater, i) is RowHost h && Repeater.GetElementIndex(h) >= 0) yield return h;
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new RowListHostPeer(this);
}

public sealed partial class RowListHostPeer(RowListHost owner) : FrameworkElementAutomationPeer(owner), ISelectionProvider
{
    private readonly RowListHost _owner = owner;

    protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.List;
    protected override string GetClassNameCore() => "ListView";

    private bool HasSelection => _owner.Rows().Any(h => h.IsCurrent is not null);

    protected override object GetPatternCore(PatternInterface patternInterface) =>
        patternInterface == PatternInterface.Selection && HasSelection ? this : base.GetPatternCore(patternInterface);

    public bool CanSelectMultiple => false;
    public bool IsSelectionRequired => false;

    public IRawElementProviderSimple[] GetSelection()
    {
        var list = new List<IRawElementProviderSimple>();
        foreach (var h in _owner.Rows())
        {
            if (h.IsCurrent != true) continue;
            var peer = FrameworkElementAutomationPeer.FromElement(h) ?? FrameworkElementAutomationPeer.CreatePeerForElement(h);
            if (peer is not null) list.Add(ProviderFromPeer(peer));
        }
        return list.ToArray();
    }
}

/// <summary>
/// One list row's host: a plain ContentControl that draws nothing of its own (the row keeps its look; only the
/// keyboard focus ring shows), takes keyboard focus for the row, and tells Narrator the row's name, its place in the
/// list, its check state, whether it is the current one (master lists) and, for a row that can't be removed, why.
/// </summary>
public sealed partial class RowHost : ContentControl
{
    private CheckToggle? _check;
    private ToggleSwitch? _switch;
    private ButtonBase? _button;
    private readonly HashSet<object> _hooked = [];

    public RowHost(FrameworkElement row)
    {
        Row = row;
        Content = row;
        HorizontalAlignment = HorizontalAlignment.Stretch;
        HorizontalContentAlignment = HorizontalAlignment.Stretch;
        VerticalContentAlignment = VerticalAlignment.Stretch;
        Padding = new Thickness(0);
        Background = Ui.Transparent;
        CornerRadius = new CornerRadius(10);
        IsTabStop = true;
        UseSystemFocusVisuals = true;
    }

    public FrameworkElement Row { get; }

    /// <summary>The row host around <paramref name="e"/>, if it sits in a list.</summary>
    public static RowHost? Of(DependencyObject? e)
    {
        for (var p = e; p is not null; p = VisualTreeHelper.GetParent(p))
            if (p is RowHost h) return h;
        return null;
    }

    /// <summary>A row's state changed outside its check or switch (selected category, name): tell Narrator.</summary>
    public static void NotifyChanged(FrameworkElement row)
    {
        if (Of(row) is { } h) h.Prepare();
    }

    /// <summary>After a bind: finds the row's check, switch and button, keeps them out of the Tab order, and copies
    /// the row's name and blocked reason onto the host.</summary>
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
        if (FrameworkElementAutomationPeer.FromElement(this) is RowHostPeer peer) peer.Refresh();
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

    /// <summary>Master lists: whether this row is the current one; null for rows that are not chosen that way.</summary>
    public bool? IsCurrent => (Row as IListRow)?.IsCurrent;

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

    /// <summary>Enter (and Narrator's Invoke / Select).</summary>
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

    protected override AutomationPeer OnCreateAutomationPeer() => new RowHostPeer(this);
}

/// <summary>Narrator's view of a row: a list item named for the row, with Toggle when it has a check and SelectionItem
/// when the list picks a current row.</summary>
public sealed partial class RowHostPeer(RowHost owner) : FrameworkElementAutomationPeer(owner), IToggleProvider, ISelectionItemProvider, IInvokeProvider
{
    private readonly RowHost _owner = owner;
    private ToggleState? _last;
    private bool? _lastCurrent;

    protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.ListItem;
    protected override string GetClassNameCore() => "ListViewItem";
    protected override bool IsKeyboardFocusableCore() => true;

    protected override object GetPatternCore(PatternInterface patternInterface) => patternInterface switch
    {
        PatternInterface.Toggle when _owner.CheckState is not null => this,
        PatternInterface.SelectionItem when _owner.IsCurrent is not null => this,
        PatternInterface.Invoke when _owner.CheckState is null && _owner.IsCurrent is null => this,
        _ => base.GetPatternCore(patternInterface),
    };

    public ToggleState ToggleState => _owner.CheckState ?? ToggleState.Off;

    public void Toggle()
    {
        if (_owner.Blocked is not null) throw new ElementNotEnabledException();
        _owner.Toggle();
    }

    public void Invoke() => _owner.Invoke();

    public bool IsSelected => _owner.IsCurrent == true;

    public IRawElementProviderSimple? SelectionContainer
    {
        get
        {
            for (var p = VisualTreeHelper.GetParent(_owner); p is not null; p = VisualTreeHelper.GetParent(p))
            {
                if (p is not RowListHost list) continue;
                var peer = FrameworkElementAutomationPeer.FromElement(list) ?? FrameworkElementAutomationPeer.CreatePeerForElement(list);
                return peer is null ? null : ProviderFromPeer(peer);
            }
            return null;
        }
    }

    public void Select() => _owner.Invoke();
    public void AddToSelection() => _owner.Invoke();
    public void RemoveFromSelection() { }

    /// <summary>Raises the changes since last time (a check flipped, the current row moved, a recycled row now shows
    /// another item).</summary>
    internal void Refresh()
    {
        var now = _owner.CheckState;
        var old = _last;
        _last = now;
        var current = _owner.IsCurrent;
        var wasCurrent = _lastCurrent;
        _lastCurrent = current;
        if (!ListenerExists(AutomationEvents.PropertyChanged)) return;
        if (now is not null && old is not null && now != old)
            RaisePropertyChangedEvent(TogglePatternIdentifiers.ToggleStateProperty, old.Value, now.Value);
        if (current is not null && wasCurrent is not null && current != wasCurrent)
        {
            RaisePropertyChangedEvent(SelectionItemPatternIdentifiers.IsSelectedProperty, wasCurrent.Value, current.Value);
            if (current == true && ListenerExists(AutomationEvents.SelectionItemPatternOnElementSelected))
                RaiseAutomationEvent(AutomationEvents.SelectionItemPatternOnElementSelected);
        }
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
        if (RowHost.Of(row) is { } h) h.Prepare();
    }
}

/// <summary>The keyboard and Narrator plumbing every row list shares.</summary>
public static class RowLists
{
    internal static void Attach(RowListHost host, ItemsRepeater repeater, RowFactory factory, object? source)
    {
        int Count() => repeater.ItemsSourceView?.Count ?? (source as ICollection)?.Count ?? 0;

        void Number(RowHost h, int index)
        {
            if (index < 0) return;
            AutomationProperties.SetPositionInSet(h, index + 1);
            AutomationProperties.SetSizeOfSet(h, Count());
        }

        void Renumber()
        {
            foreach (var h in host.Rows()) Number(h, repeater.GetElementIndex(h));
        }

        repeater.ElementPrepared += (_, e) => { if (e.Element is RowHost h) Number(h, e.Index); };
        repeater.ElementIndexChanged += (_, e) => { if (e.Element is RowHost h) Number(h, e.NewIndex); };
        if (source is INotifyCollectionChanged ncc)
        {
            NotifyCollectionChangedEventHandler changed = (_, _) => host.DispatcherQueue?.TryEnqueue(Renumber);
            host.Loaded += (_, _) => { ncc.CollectionChanged -= changed; ncc.CollectionChanged += changed; };
            host.Unloaded += (_, _) => ncc.CollectionChanged -= changed;
        }

        host.AddHandler(UIElement.KeyDownEvent, new KeyEventHandler((_, e) =>
        {
            var ctrl = (Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Control) & global::Windows.UI.Core.CoreVirtualKeyStates.Down) != 0;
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
            if (ctrl || RowHost.Of(e.OriginalSource as DependencyObject) is not { } row) return;
            int index = repeater.GetElementIndex(row);
            int count = Count();
            int page = Math.Max(1, (int)(host.ActualHeight > 0 && row.ActualHeight > 0 ? Viewport(host) / row.ActualHeight : 10) - 1);
            int target = e.Key switch
            {
                VirtualKey.Down => index + 1,
                VirtualKey.Up => index - 1,
                VirtualKey.Home => 0,
                VirtualKey.End => count - 1,
                VirtualKey.PageDown => Math.Min(count - 1, index + page),
                VirtualKey.PageUp => Math.Max(0, index - page),
                _ => int.MinValue,
            };
            if (target != int.MinValue)
            {
                if (index >= 0 && target >= 0 && target < count && target != index) FocusRow(repeater, target, FocusState.Keyboard);
                e.Handled = true; // the scroller must not also scroll
                return;
            }
            switch (e.Key)
            {
                case VirtualKey.Space:
                    if (row.Toggle()) e.Handled = true;
                    break;
                case VirtualKey.Enter:
                    if (row.Invoke()) e.Handled = true;
                    break;
            }
        }), true);
    }

    private static double Viewport(FrameworkElement host) =>
        host.Parent is ScrollViewer sv && sv.ViewportHeight > 0 ? sv.ViewportHeight : host.ActualHeight;

    /// <summary>Realises row <paramref name="index"/>, scrolls it into view and focuses it.</summary>
    public static bool FocusRow(ItemsRepeater repeater, int index, FocusState how)
    {
        if (repeater.GetOrCreateElement(index) is not RowHost row) return false;
        row.UpdateLayout();
        row.StartBringIntoView(new BringIntoViewOptions { AnimationDesired = false });
        return row.Focus(how);
    }

    /// <summary>Puts keyboard focus on the first row (after a state change), if there is one.</summary>
    public static bool FocusFirst(ItemsRepeater repeater) =>
        (repeater.ItemsSourceView?.Count ?? 0) > 0 && FocusRow(repeater, 0, FocusState.Programmatic);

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
