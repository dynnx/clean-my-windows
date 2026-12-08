using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Spruce.App.Infrastructure;
using Windows.System;

namespace Spruce.App.Controls;

/// <summary>
/// The toggle under <see cref="RoundCheck"/>: a three-state ToggleButton that Narrator reads as a check box
/// ("Downloads, check box, checked"). It never flips itself: every way of toggling it (click, Space, Narrator's
/// Toggle) raises <see cref="ToggleRequested"/> once, and the owner sets <see cref="ToggleButton.IsChecked"/> (the
/// tri-state rules live in the view-models).
/// </summary>
public sealed partial class CheckToggle : ToggleButton
{
    public CheckToggle() => IsThreeState = true;

    public event EventHandler? ToggleRequested;

    /// <summary>Asks for a toggle as if the user clicked (list rows: Space on the row).</summary>
    public void RequestToggle()
    {
        if (IsEnabled) OnToggle();
    }

    protected override void OnToggle() => ToggleRequested?.Invoke(this, EventArgs.Empty);

    protected override AutomationPeer OnCreateAutomationPeer() => new CheckTogglePeer(this);
}

public sealed partial class CheckTogglePeer(CheckToggle owner) : ToggleButtonAutomationPeer(owner)
{
    protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.CheckBox;
    protected override string GetClassNameCore() => "CheckBox";
}

/// <summary>
/// A button that is one choice of a single-select group (a sidebar row, a segment). It looks and clicks like any
/// button; Narrator reads it as a list item or tab item with its place in the set and whether it is selected
/// ("Cleanup, list item, 2 of 8, selected").
/// </summary>
public sealed partial class SelectItemButton : Button
{
    public SelectItemButton(AutomationControlType type) => ItemType = type;

    public AutomationControlType ItemType { get; }

    /// <summary>Called by Narrator's Select (the owner selects this item, as a click would).</summary>
    public Action? SelectAction { get; set; }

    /// <summary>The group element (its peer is the selection container).</summary>
    public UIElement? Group { get; set; }

    public bool IsSelected
    {
        get => _selected;
        set
        {
            if (_selected == value) return;
            _selected = value;
            if (FrameworkElementAutomationPeer.FromElement(this) is SelectItemPeer peer) peer.RaiseSelected(value);
        }
    }

    private bool _selected;

    protected override AutomationPeer OnCreateAutomationPeer() => new SelectItemPeer(this);
}

public sealed partial class SelectItemPeer(SelectItemButton owner) : ButtonAutomationPeer(owner), ISelectionItemProvider
{
    private readonly SelectItemButton _owner = owner;

    protected override AutomationControlType GetAutomationControlTypeCore() => _owner.ItemType;
    protected override string GetClassNameCore() => _owner.ItemType == AutomationControlType.TabItem ? "TabItem" : "ListItem";

    protected override object GetPatternCore(PatternInterface patternInterface) =>
        patternInterface == PatternInterface.SelectionItem ? this : base.GetPatternCore(patternInterface);

    public bool IsSelected => _owner.IsSelected;

    public IRawElementProviderSimple? SelectionContainer
    {
        get
        {
            if (_owner.Group is not { } g) return null;
            var peer = FrameworkElementAutomationPeer.FromElement(g) ?? FrameworkElementAutomationPeer.CreatePeerForElement(g);
            return peer is null ? null : ProviderFromPeer(peer);
        }
    }

    public void Select()
    {
        if (!_owner.IsEnabled) throw new ElementNotEnabledException();
        _owner.SelectAction?.Invoke();
    }

    public void AddToSelection() => Select();

    public void RemoveFromSelection()
    {
        // Single select: one item is always selected; removing it is not a thing.
        if (_owner.IsSelected) throw new InvalidOperationException();
    }

    internal void RaiseSelected(bool selected)
    {
        if (!ListenerExists(AutomationEvents.PropertyChanged) && !ListenerExists(AutomationEvents.SelectionItemPatternOnElementSelected)) return;
        RaisePropertyChangedEvent(SelectionItemPatternIdentifiers.IsSelectedProperty, !selected, selected);
        if (selected) RaiseAutomationEvent(AutomationEvents.SelectionItemPatternOnElementSelected);
    }
}

/// <summary>The selection container of a group of <see cref="SelectItemButton"/>s (list for the sidebar, tab for a
/// segmented control).</summary>
public sealed partial class SelectGroupPeer(FrameworkElement owner, AutomationControlType type, Func<IEnumerable<SelectItemButton>> items)
    : FrameworkElementAutomationPeer(owner), ISelectionProvider
{
    protected override AutomationControlType GetAutomationControlTypeCore() => type;
    protected override string GetClassNameCore() => type == AutomationControlType.Tab ? "Tab" : "List";

    protected override object GetPatternCore(PatternInterface patternInterface) =>
        patternInterface == PatternInterface.Selection ? this : base.GetPatternCore(patternInterface);

    public bool CanSelectMultiple => false;
    public bool IsSelectionRequired => true;

    public IRawElementProviderSimple[] GetSelection()
    {
        var list = new List<IRawElementProviderSimple>();
        foreach (var item in items())
        {
            if (!item.IsSelected) continue;
            var peer = FrameworkElementAutomationPeer.FromElement(item) ?? FrameworkElementAutomationPeer.CreatePeerForElement(item);
            if (peer is not null) list.Add(ProviderFromPeer(peer));
        }
        return list.ToArray();
    }
}

/// <summary>
/// Arrow keys over a single-select group with one tab stop ("roving tab index"): only the selected item is a tab
/// stop; the arrows move focus between items; Space or Enter picks the focused one (the button's own click).
/// </summary>
public static class Roving
{
    /// <summary>Makes the selected item (or the first) the group's only tab stop.</summary>
    public static void Reset(IReadOnlyList<SelectItemButton> items)
    {
        if (items.Count == 0) return;
        bool any = false;
        foreach (var b in items)
        {
            b.IsTabStop = b.IsSelected && !any;
            any |= b.IsTabStop;
        }
        if (!any) items[0].IsTabStop = true;
    }

    /// <summary>Hooks the arrows on <paramref name="host"/>: Left/Up go back, Right/Down go forward, Home/End jump.</summary>
    public static void Attach(UIElement host, Func<IReadOnlyList<SelectItemButton>> items, bool vertical)
    {
        host.AddHandler(UIElement.KeyDownEvent, new KeyEventHandler((_, e) =>
        {
            var list = items();
            if (list.Count == 0) return;
            int current = -1;
            for (int i = 0; i < list.Count; i++)
                if (list[i].FocusState != FocusState.Unfocused) { current = i; break; }
            if (current < 0) return;
            int next = e.Key switch
            {
                VirtualKey.Down when vertical => current + 1,
                VirtualKey.Up when vertical => current - 1,
                VirtualKey.Right when !vertical => current + 1,
                VirtualKey.Left when !vertical => current - 1,
                VirtualKey.Home => 0,
                VirtualKey.End => list.Count - 1,
                _ => int.MinValue,
            };
            if (next == int.MinValue) return;
            next = Math.Clamp(next, 0, list.Count - 1);
            // Skip hidden or disabled items in the direction of travel.
            int step = next >= current ? 1 : -1;
            while (next >= 0 && next < list.Count && (list[next].Visibility != Visibility.Visible || !list[next].IsEnabled)) next += step;
            if (next < 0 || next >= list.Count || next == current) { e.Handled = true; return; }
            var target = list[next];
            target.IsTabStop = true;
            if (target.Focus(FocusState.Keyboard))
                foreach (var b in list) if (b != target) b.IsTabStop = false;
            e.Handled = true;
        }), true);
    }
}
