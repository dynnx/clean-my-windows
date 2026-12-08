using System.ComponentModel;
using Microsoft.UI.Text;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Spruce.App.Infrastructure;
using Spruce.App.Shell;
using Spruce.Presentation.ViewModels;
using Spruce.Presentation.ViewModels.Tools;
using Windows.System;

namespace Spruce.App.Pages;

/// <summary>
/// My Tools: the header ("My Tools", its sentence, a rounded search box top right) over a responsive grid of tool cards
/// (3 columns at the default window) built to brief 2's numbers (GridPageStyle): a 3D badge with an optional magenta
/// "New" pill above it, a bold title, two or three lines of description, the drive pill where the tool acts on a drive
/// and a white rounded-rectangle button. A card either goes to another page, installs or launches a
/// third-party tool, or opens its panel inside this page (a back button returns to the grid). The panels are built in
/// Pages/Tools/ToolsPage.*.cs.
/// </summary>
public sealed partial class ToolsPage(ShellViewModel shell, ToolsViewModel vm, IShellUi shellUi) : ModulePage(shell, vm, shellUi)
{
    /// <summary>The panel sections' surface: the grid cards' recipe (GridPageStyle).</summary>
    internal const double CardFill = GridPageStyle.CardFill, CardRim = GridPageStyle.CardRim, CardRadius = GridPageStyle.CardRadius;

    private readonly Dictionary<string, FrameworkElement> _panelViews = [];
    private readonly Dictionary<string, FrameworkElement> _cardViews = [];
    /// <summary>Each card's action pill: focus goes back to it when its panel closes.</summary>
    private readonly Dictionary<string, Control> _cardActions = [];
    /// <summary>The panel that is (or was last) open, so closing it can return focus to its card.</summary>
    private string? _lastOpenId;

    protected override FrameworkElement CreateOverview()
    {
        var grid = GridView();
        var (layer, host, title, sentence, back) = PanelLayer();
        var root = new Grid();
        root.Children.Add(grid);
        root.Children.Add(layer);

        // Esc goes back to the grid from anywhere on the page (sheets close themselves first; they sit above the page),
        // except inside a text box, where Esc belongs to the box.
        root.KeyDown += (_, e) =>
        {
            if (e.Key != VirtualKey.Escape || !vm.IsToolOpen || Sheets.IsOpen || e.OriginalSource is TextBox) return;
            vm.CloseTool();
            e.Handled = true;
        };
        TrackWindow(root);

        bool first = true;
        Binder.On(vm, nameof(ToolsViewModel.OpenToolId), () =>
        {
            if (vm.OpenToolId is { } id && vm.OpenPanel is { } panel)
            {
                _lastOpenId = id;
                if (!_panelViews.TryGetValue(id, out var view))
                {
                    view = BuildPanel(panel);
                    _panelViews[id] = view;
                    host.Children.Add(view);
                }
                foreach (var v in _panelViews.Values) v.Visibility = Ui.Show(v == view);
                title.Text = vm.OpenTitle;
                sentence.Text = vm.Card(id)?.Description ?? "";
                grid.Visibility = Visibility.Collapsed;
                layer.Visibility = Visibility.Visible;
                if (!first) Motion.SlideIn(layer, 14, 320);
                // The card's pill (which had focus) is gone with the grid: focus the back button, after layout, so the
                // panel is announced and Esc / Tab work at once.
                Motion.After(1, () => { if (vm.OpenToolId == id && back.IsLoaded) back.Focus(FocusState.Keyboard); });
            }
            else
            {
                bool wasOpen = layer.Visibility == Visibility.Visible;
                layer.Visibility = Visibility.Collapsed;
                grid.Visibility = Visibility.Visible;
                if (wasOpen)
                {
                    Motion.SlideIn(grid, 10, 280);
                    // Back to the card the user came from.
                    if (_lastOpenId is { } last && _cardActions.TryGetValue(last, out var action))
                        Motion.After(1, () => { if (!vm.IsToolOpen && action.IsLoaded) action.Focus(FocusState.Keyboard); });
                }
            }
            first = false;
        });

        MessageText(vm, nameof(ToolsViewModel.Message), () => vm.Message);
        BindConfirm(vm, nameof(ToolsViewModel.IsExpertConfirmOpen), () => vm.IsExpertConfirmOpen,
            () => Sheets.Confirm(Loc.T("ExpertModeConfirmTitle"), Loc.T("ExpertModeConfirmBody"), null, Loc.T("TurnOnExpert"),
                () => vm.ConfirmExpertCommand.Execute(null), () => vm.CancelExpertCommand.Execute(null), danger: true),
            () => vm.CancelExpertCommand.Execute(null));
        return root;
    }

    // ---------------- the grid ----------------

    private Grid GridView()
    {
        var g = Ui.Rows(Ui.Auto, Ui.Star());
        g.Padding = new Thickness(28, 18, 28, 0);

        var head = Ui.Columns(Ui.Star(), Ui.Auto);
        head.ColumnSpacing = 16;
        head.Margin = new Thickness(0, 0, 0, 20);
        var texts = new StackPanel { Spacing = 4 };
        texts.Children.Add(GridPageStyle.HeaderTitle(vm.Descriptor.Title));
        texts.Children.Add(GridPageStyle.HeaderSentence(vm.Descriptor.Sub));
        head.Children.Add(texts.At(0, 0));

        var search = GridPageStyle.SearchBox(Loc.T("ToolsSearch"));
        search.Margin = new Thickness(0, 8, 0, 0);
        var setSearch = Ui.TwoWay(search, v => vm.SearchText = v);
        Binder.On(vm, nameof(ToolsViewModel.SearchText), () => setSearch(vm.SearchText));
        search.KeyDown += (_, e) =>
        {
            if (e.Key != VirtualKey.Escape || search.Text.Length == 0) return;
            search.Text = "";
            e.Handled = true;
        };
        head.Children.Add(search.At(0, 1));
        g.Children.Add(head.At(0));

        // 3 columns at the default 1100 × 720 window (824 px of content), 2 when narrower.
        var cards = new ToolGrid { MinItemWidth = 250, MaxColumns = 3, Spacing = 14 };
        var empty = Ui.Text("", 14, 0.78);
        empty.HorizontalAlignment = HorizontalAlignment.Center;
        empty.Margin = new Thickness(0, 40, 0, 0);
        // Room above the first row for the badges' shadows and below the last for its own.
        var stack = new StackPanel { Padding = new Thickness(0, 2, 0, 28) };
        stack.Children.Add(cards);
        stack.Children.Add(empty);
        g.Children.Add(Ui.Scroll(stack).At(1));

        Binder.OnCollection(vm.Cards, () =>
        {
            cards.Children.Clear();
            foreach (var c in vm.Cards)
            {
                if (!_cardViews.TryGetValue(c.Id, out var view)) _cardViews[c.Id] = view = Card(c);
                cards.Children.Add(view);
            }
            empty.Text = vm.HasNoResults ? Loc.F("ToolsNoResults", vm.SearchText.Trim()) : "";
            empty.Visibility = Ui.Show(vm.HasNoResults);
        });
        return g;
    }

    /// <summary>The tools that wear the shield badge (the ones that protect or repair); the rest wear the hexagon.</summary>
    private static readonly HashSet<string> ShieldTools = [ToolIds.Repair, ToolIds.RestorePoint, ToolIds.Registry, ToolIds.Hosts, ToolIds.ShadowCopies];

    /// <summary>One card: the "New" pill above the badge (lock mark top right), the title, the description, then the
    /// drive pill (or a status line) bottom left and the white button bottom right.</summary>
    private Border Card(ToolCardViewModel c)
    {
        var g = Ui.Rows(Ui.Auto, Ui.Auto, Ui.Star(), Ui.Auto);

        var top = Ui.Columns(Ui.Star(), Ui.Auto);
        var mark = new StackPanel { HorizontalAlignment = HorizontalAlignment.Left };
        // Cards without the pill keep its space, so titles in a row line up.
        var pill = GridPageStyle.NewPill(Loc.T("ToolsNew"));
        if (!c.IsNew)
        {
            pill.Opacity = 0;
            pill.IsHitTestVisible = false;
            AutomationProperties.SetAccessibilityView(pill, Microsoft.UI.Xaml.Automation.Peers.AccessibilityView.Raw);
            if (pill.Child is UIElement word) AutomationProperties.SetAccessibilityView(word, Microsoft.UI.Xaml.Automation.Peers.AccessibilityView.Raw);
        }
        mark.Children.Add(pill);
        mark.Children.Add(Badge(c.IconKey, c.Hue, GridPageStyle.BadgeSize, ShieldTools.Contains(c.Id)));
        top.Children.Add(mark.At(0, 0));
        var lockMark = Icons.Create("lock", 16, Ui.White(0.8));
        lockMark.VerticalAlignment = VerticalAlignment.Top;
        lockMark.Margin = new Thickness(0, 2, 0, 0);
        top.Children.Add(lockMark.At(0, 1));
        g.Children.Add(top.At(0));

        g.Children.Add(GridPageStyle.CardTitle(c.Title).At(1));
        g.Children.Add(GridPageStyle.CardDescription(c.Description).At(2));

        var bottom = Ui.Columns(Ui.Star(), Ui.Auto);
        bottom.ColumnSpacing = 10;
        bottom.Margin = new Thickness(0, 16, 0, 0);
        var left = new StackPanel { Spacing = 6, VerticalAlignment = VerticalAlignment.Bottom };
        if (c.UsesDrive) left.Children.Add(DrivePill());
        var status = Ui.Text("", 12.5, 0.78);
        status.TextWrapping = TextWrapping.WrapWholeWords;
        status.MaxLines = 2;
        left.Children.Add(status);
        var meter = Ui.Meter();
        left.Children.Add(meter);
        bottom.Children.Add(left.At(0, 0));
        var action = GridPageStyle.WhiteButton(c.ActionLabel);
        action.Click += (_, _) => vm.ActivateCommand.Execute(c);
        _cardActions[c.Id] = action;
        bottom.Children.Add(action.At(0, 1));
        g.Children.Add(bottom.At(3));

        var card = GridPageStyle.Card(g, new Thickness(18, 18, 16, 16));
        card.MinHeight = 210;
        AutomationProperties.SetName(card, c.Title);

        Binder.On(c, [nameof(ToolCardViewModel.IsLocked), nameof(ToolCardViewModel.External), nameof(ToolCardViewModel.IsBusy),
            nameof(ToolCardViewModel.IsReady), nameof(ToolCardViewModel.Progress)], () =>
        {
            GridPageStyle.SetLabel(action, c.ActionLabel);
            AutomationProperties.SetName(action, c.ActionLabel + ", " + c.Title);
            action.IsEnabled = c.CanAct;
            status.Text = c.StatusText ?? "";
            status.Visibility = Ui.Show(!string.IsNullOrEmpty(c.StatusText));
            lockMark.Visibility = Ui.Show(c.IsLocked);
            meter.Visibility = Ui.Show(c.IsBusy && c.Kind == ToolCardKind.External && !c.IsInstalled);
            meter.Value = c.Progress;
            if (c.IsLocked) status.Foreground = Ui.Warn;
            else status.Foreground = Ui.White(Ui.TextOpacity(12.5, 0.78));
        });
        return card;
    }

    /// <summary>The drive pill ("C:\ ⌄" with a tiny blue folder): its menu lists the local drives; the pick is the
    /// drive the tool's panel acts on.</summary>
    private Button DrivePill()
    {
        var d = vm.Drive;
        var pill = GridPageStyle.DrivePill(d.SelectedLabel);
        pill.HorizontalAlignment = HorizontalAlignment.Left;
        var menu = new MenuFlyout { Placement = Microsoft.UI.Xaml.Controls.Primitives.FlyoutPlacementMode.BottomEdgeAlignedLeft };
        pill.Flyout = menu;
        void Fill()
        {
            menu.Items.Clear();
            foreach (var drive in d.Drives)
            {
                var detail = DriveToolViewModel.Detail(drive);
                var item = new ToggleMenuFlyoutItem
                {
                    Text = detail.Length == 0 ? DriveToolViewModel.Letter(drive.Letter) : DriveToolViewModel.Letter(drive.Letter) + "  " + detail,
                    IsChecked = d.SelectedDrive == drive,
                };
                var picked = drive;
                item.Click += (_, _) => d.SelectDriveCommand.Execute(picked);
                menu.Items.Add(item);
            }
            pill.IsEnabled = d.Drives.Count > 0 && !d.IsRunning;
        }
        Binder.OnCollection(d.Drives, Fill);
        Binder.On(d, [nameof(DriveToolViewModel.SelectedDrive), nameof(DriveToolViewModel.Status)], () =>
        {
            GridPageStyle.SetDriveLabel(pill, d.SelectedLabel, Loc.F("ToolDrivePick", d.SelectedLabel));
            Fill();
        });
        return pill;
    }

    /// <summary>The 3D badge (rounded hexagon, or the shield) in the tool's colour with a white line glyph.</summary>
    internal static Grid Badge(string icon, string hue, double size, bool shield = false) =>
        GridPageStyle.Badge(icon, hue, size, shield ? GridPageStyle.BadgeShape.Shield : GridPageStyle.BadgeShape.Hexagon);

    // ---------------- the panel layer ----------------

    /// <summary>The tool panel over the page: back button, title and sentence, then the tool's own view.</summary>
    private (Grid Layer, Grid Host, TextBlock Title, TextBlock Sentence, Button Back) PanelLayer()
    {
        var layer = Ui.Rows(Ui.Auto, Ui.Star());
        layer.Padding = new Thickness(20, 14, 28, 0);
        layer.Visibility = Visibility.Collapsed;

        var head = Ui.Columns(Ui.Auto, Ui.Star());
        head.ColumnSpacing = 10;
        head.Margin = new Thickness(0, 0, 0, 14);
        var back = Ui.IconButton("chevL", Loc.T("Back"), vm.CloseCommand, 36, 18);
        back.VerticalAlignment = VerticalAlignment.Top;
        back.Margin = new Thickness(0, 2, 0, 0);
        head.Children.Add(back.At(0, 0));
        var texts = new StackPanel { Spacing = 3 };
        var title = new TextBlock { FontSize = 24, FontWeight = FontWeights.Bold, FontFamily = Ui.Display, Foreground = Ui.White(1), TextWrapping = TextWrapping.WrapWholeWords };
        var sentence = Ui.Text("", 13.5, 0.78);
        sentence.TextWrapping = TextWrapping.WrapWholeWords;
        sentence.TextTrimming = TextTrimming.None;
        sentence.MaxWidth = 760;
        sentence.HorizontalAlignment = HorizontalAlignment.Left;
        texts.Children.Add(title);
        texts.Children.Add(sentence);
        head.Children.Add(texts.At(0, 1));
        layer.Children.Add(head.At(0));

        var host = new Grid { Margin = new Thickness(46, 0, 0, 0) };
        layer.Children.Add(host.At(1));

        return (layer, host, title, sentence, back);
    }

    /// <summary>Keeps <see cref="ToolsViewModel.IsWindowShown"/> up to date: CPU Parker's live view makes no reads while
    /// the window is minimised or in the tray.</summary>
    private void TrackWindow(FrameworkElement root)
    {
        bool attached = false;
        root.Loaded += (_, _) =>
        {
            if (attached || App.Window is not { } w) return;
            attached = true;
            void Update()
            {
                try
                {
                    bool minimized = w.AppWindow.Presenter is OverlappedPresenter { State: OverlappedPresenterState.Minimized };
                    vm.IsWindowShown = w.AppWindow.IsVisible && !minimized;
                }
                catch (Exception) { vm.IsWindowShown = true; }
            }
            void OnChanged(AppWindow _, AppWindowChangedEventArgs e) { if (e.DidPresenterChange || e.DidVisibilityChange) Update(); }
            void OnVisibility(object _, WindowVisibilityChangedEventArgs e) => Update();
            w.AppWindow.Changed += OnChanged;
            w.VisibilityChanged += OnVisibility;
            Binder.Own(new DisposeLater(() =>
            {
                w.AppWindow.Changed -= OnChanged;
                w.VisibilityChanged -= OnVisibility;
            }));
            Update();
        };
    }

    private FrameworkElement BuildPanel(ToolPanelViewModel panel)
    {
        FrameworkElement view = panel switch
        {
            CpuParkerViewModel p => CpuParkerPanel(p),
            DebloatViewModel p => DebloatPanel(p),
            DnsToolViewModel p => DnsPanel(p),
            RepairToolViewModel p => RepairPanel(p),
            DriveToolViewModel p => DrivePanel(p),
            RestorePointToolViewModel p => RestorePointPanel(p),
            HostsToolViewModel p => HostsPanel(p),
            RegistryToolViewModel p => RegistryPanel(p),
            ShadowCopiesToolViewModel p => ShadowCopiesPanel(p),
            _ => new Grid(),
        };
        MessageText(panel, nameof(ToolPanelViewModel.Message), () => panel.Message);
        return view;
    }

    // ---------------- shared pieces for the panels ----------------

    /// <summary>A panel section: the card surface with an optional heading.</summary>
    private static Border Section(string? heading, UIElement content, string? note = null)
    {
        var s = new StackPanel { Spacing = 10 };
        if (heading is not null) s.Children.Add(Ui.Text(heading, 15, 1, semibold: true));
        if (note is not null)
        {
            var n = Ui.Text(note, 12.5, 0.75);
            n.TextWrapping = TextWrapping.WrapWholeWords;
            n.TextTrimming = TextTrimming.None;
            s.Children.Add(n);
        }
        s.Children.Add(content);
        return Surface(s);
    }

    /// <summary>The card surface (fill 5 %, rim 8 %, radius 16).</summary>
    internal static Border Surface(UIElement child, Thickness? padding = null) => new()
    {
        Child = child,
        Padding = padding ?? new Thickness(18, 16, 18, 16),
        CornerRadius = new CornerRadius(CardRadius),
        BorderThickness = new Thickness(1),
        Background = HighContrast.IsOn ? HighContrast.Window : Ui.White(CardFill),
        BorderBrush = HighContrast.IsOn ? HighContrast.WindowText : Ui.White(CardRim),
    };

    /// <summary>A wrapping paragraph.</summary>
    private static TextBlock Para(string text, double size = 13.5, double opacity = 0.82)
    {
        var t = Ui.Text(text, size, opacity);
        t.TextWrapping = TextWrapping.WrapWholeWords;
        t.TextTrimming = TextTrimming.None;
        return t;
    }

    /// <summary>A row of choice buttons (presets, DNS services, repair jobs); the picked one is highlighted.</summary>
    private Grid Choices<T>(IReadOnlyList<T> items, Func<T, (string Title, string Detail, string? Icon)> describe, Action<T> pick,
        INotifyPropertyChanged source, string property, Func<T?> selected, int columns) where T : class
    {
        var grid = new ToolGrid { MinItemWidth = 180, MaxColumns = columns, Spacing = 12 };
        var buttons = new List<(Button B, T Item)>();
        foreach (var item in items)
        {
            var (title, detail, icon) = describe(item);
            var s = new StackPanel { Spacing = 4, Padding = new Thickness(14, 12, 14, 12) };
            if (icon is not null)
            {
                var mark = Icons.Create(icon, 22, Ui.White(1));
                mark.HorizontalAlignment = HorizontalAlignment.Left;
                mark.Margin = new Thickness(0, 0, 0, 4);
                s.Children.Add(mark);
            }
            s.Children.Add(Ui.Text(title, 14.5, 1, semibold: true));
            var d = Para(detail, 12.5, 0.76);
            s.Children.Add(d);
            var b = Ui.Plain(s, radius: 14);
            b.VerticalAlignment = VerticalAlignment.Stretch;
            b.HorizontalContentAlignment = HorizontalAlignment.Left;
            b.VerticalContentAlignment = VerticalAlignment.Top;
            b.BorderThickness = new Thickness(1.5);
            AutomationProperties.SetName(b, title);
            var picked = item;
            b.Click += (_, _) => pick(picked);
            buttons.Add((b, item));
            grid.Children.Add(b);
        }
        void Highlight()
        {
            var sel = selected();
            foreach (var (b, item) in buttons)
            {
                bool on = ReferenceEquals(item, sel) || Equals(item, sel);
                Ui.Style(b, on ? Ui.White(0.16) : Ui.White(0.05), on ? Ui.White(0.2) : Ui.White(0.09), Ui.White(0.07), Ui.White(1), on ? Ui.White(0.8) : Ui.White(0.1));
            }
        }
        Binder.On(source, property, Highlight);
        var holder = new Grid();
        holder.Children.Add(grid);
        return holder;
    }

    /// <summary>The two confirmations of a risky Expert action (red warning, then the final question).</summary>
    private void BindTwoStep(INotifyPropertyChanged vmSource, string property, Func<ConfirmStage> stage,
        Func<Border> warning, Func<Border> final, Action cancel)
    {
        Border? open = null;
        Binder.On(vmSource, property, () =>
        {
            if (open is not null) { Sheets.Close(open); open = null; }
            switch (stage())
            {
                case ConfirmStage.Warning: open = warning(); break;
                case ConfirmStage.Final: open = final(); break;
                default: return;
            }
            Sheets.Open(open, true, cancel);
        });
    }

    /// <summary>A busy ring that shows while <paramref name="busy"/> is true.</summary>
    private ProgressRing BusyRing(INotifyPropertyChanged source, Func<bool> busy)
    {
        var ring = new ProgressRing { IsActive = false, Width = 20, Height = 20, Foreground = Ui.White(0.9), VerticalAlignment = VerticalAlignment.Center };
        Binder.On(source, nameof(ToolPanelViewModel.IsBusy), () =>
        {
            ring.IsActive = busy();
            ring.Visibility = Ui.Show(busy());
        });
        return ring;
    }

    private static StackPanel ButtonRow(params UIElement[] items)
    {
        var s = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
        foreach (var i in items) s.Children.Add(i);
        return s;
    }

    private static FontFamily Mono { get; } = new("Cascadia Mono, Consolas");
}
