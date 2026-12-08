using System.ComponentModel;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Spruce.App.Controls;
using Spruce.App.Infrastructure;
using Spruce.App.Shell;
using Spruce.Presentation.ViewModels;

namespace Spruce.App.Pages;

/// <summary>
/// One module's page: the tab switch top right (Overview + tools, DESIGN.md §2), and a body that shows either the
/// standard flow (Overview) or a tool tab. Pages are created once and kept (MainWindow caches them), so their
/// binders live as long as the window.
/// </summary>
public abstract partial class ModulePage : UserControl
{
    protected readonly ShellViewModel Shell;
    protected readonly ModuleViewModelBase Module;
    protected readonly SheetHost Sheets;
    /// <summary>The shell's services for this page and the controls it builds (sounds, messages, Settings, confetti).</summary>
    protected readonly IShellUi ShellUi;
    protected readonly Binder Binder = new();
    private readonly Grid _body = new();
    private readonly Dictionary<string, FrameworkElement> _tabs = [];
    private readonly Segmented? _segmented;
    private ModuleFlowControl? _flow;
    private FrameworkElement? _flowView;
    private FrameworkElement? _visible;

    protected ModulePage(ShellViewModel shell, ModuleViewModelBase module, IShellUi shellUi)
    {
        Shell = shell;
        Module = module;
        ShellUi = shellUi;
        Sheets = shellUi.Sheets;

        // The tab switch sits in a 44 px strip at the top right. The standard flow runs under it over the whole
        // content area (its landing geometry is measured against the full height, as in the mockup); tool tabs and
        // custom overviews start below the strip (ShowTab).
        var root = Ui.Rows(Ui.Px(module.Tabs.Count > 0 ? 44 : 0), Ui.Star());
        root.Children.Add(_body.At(0, 0, rowSpan: 2));
        if (module.Tabs.Count > 0)
        {
            _segmented = new Segmented { HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 24, 0) };
            _segmented.SetItems(module.Tabs.Select(t => (t.Key, t.Label)));
            _segmented.SelectionChanged += (_, key) => { if (module.SelectedTab != key) module.SelectedTab = key; };
            root.Children.Add(_segmented.At(0));
        }
        Content = root;

        // Deferred to the first Loaded: derived pages finish their constructors before any tab is built.
        bool bound = false;
        Loaded += (_, _) =>
        {
            if (bound) return;
            bound = true;
            Binder.On(module, nameof(ModuleViewModelBase.SelectedTab), () => ShowTab(module.SelectedTab));
        };
    }

    /// <summary>The module this page shows (the screenshot tour checks it is on screen).</summary>
    internal ModuleViewModelBase ViewModel => Module;

    public static ModulePage Create(ShellViewModel shell, ModuleViewModelBase vm, IShellUi shellUi) => vm switch
    {
        SmartCareViewModel s => new SmartCarePage(shell, s, shellUi),
        CleanupViewModel c => new CleanupPage(shell, c, shellUi),
        ProtectionViewModel p => new ProtectionPage(shell, p, shellUi),
        PerformanceViewModel p => new PerformancePage(shell, p, shellUi),
        ApplicationsViewModel a => new ApplicationsPage(shell, a, shellUi),
        ClutterViewModel c => new ClutterPage(shell, c, shellUi),
        SpaceLensViewModel l => new SpaceLensPage(shell, l, shellUi),
        TweaksViewModel t => new TweaksPage(shell, t, shellUi),
        ToolsViewModel t => new ToolsPage(shell, t, shellUi),
        InstallerViewModel i => new InstallerPage(shell, i, shellUi),
        ActivityViewModel a => new ActivityPage(shell, a, shellUi),
        _ => throw new ArgumentOutOfRangeException(nameof(vm)),
    };

    /// <summary>The Overview body. Default: the standard flow with the module's art.</summary>
    protected virtual FrameworkElement CreateOverview()
    {
        var options = FlowOptions();
        options.TabStrip = _segmented;
        _flow = new ModuleFlowControl(Module.Flow!, Shell, ShellUi, options);
        _flowView = WrapFlow(_flow);
        return _flowView;
    }

    /// <summary>Lets a module put its own layers around the standard flow (Tweaks: its review pane).</summary>
    protected virtual FrameworkElement WrapFlow(ModuleFlowControl flow) => flow;

    protected virtual FlowOptions FlowOptions() => new() { ArtKey = Module.Descriptor.ArtKey };

    /// <summary>A tool tab's body, built the first time it is shown.</summary>
    protected virtual FrameworkElement? CreateTab(string key) => null;

    /// <summary>The module became visible.</summary>
    public virtual void OnShown()
    {
        if (_visible is not null && _visible == _flowView) _flow?.OnShown();
    }

    /// <summary>Tabs that share one view return the same key here (My Clutter's four review tabs).</summary>
    protected virtual string ViewKeyFor(string tab) => tab;

    /// <summary>A tab whose body runs under the tab switch over the whole content area, like the flow (My Clutter's
    /// Space Lens: its landing has the flow's geometry). Other tabs start below the 44 px strip.</summary>
    protected virtual bool UsesFullHeight(string key) => false;

    /// <summary>A tool tab became the visible one (after its slide-in started).</summary>
    protected virtual void OnTabShown(string key) { }

    private void ShowTab(string key)
    {
        _segmented?.Select(key);
        var viewKey = key.Length == 0 ? "" : ViewKeyFor(key);
        if (!_tabs.TryGetValue(viewKey, out var view))
        {
            view = key.Length == 0 ? CreateOverview() : CreateTab(key) ?? CreateOverview();
            if (view != _flowView && _segmented is not null && !UsesFullHeight(key)) view.Margin = new Thickness(view.Margin.Left, view.Margin.Top + 44, view.Margin.Right, view.Margin.Bottom);
            _tabs[viewKey] = view;
            _body.Children.Add(view);
        }
        if (_visible == view) return;
        if (_visible is not null) _visible.Visibility = Visibility.Collapsed;
        view.Visibility = Visibility.Visible;
        bool first = _visible is null;
        _visible = view;
        if (!first) Motion.SlideIn(view, 8, 280);
        if (view == _flowView) _flow?.OnShown();
        else OnTabShown(key);
    }

    // ---------------- shared helpers for tool tabs ----------------

    /// <summary>A tool tab's frame: title + sentence on top, the body, an optional footer bar.</summary>
    protected static Grid ToolFrame(string title, string sentence, FrameworkElement body, FrameworkElement? right = null, FrameworkElement? footer = null)
    {
        var g = Ui.Rows(Ui.Auto, Ui.Star(), Ui.Auto);
        g.Padding = new Thickness(28, 0, 28, 20);
        var head = Ui.Columns(Ui.Star(), Ui.Auto);
        var texts = new StackPanel { Spacing = 4, Margin = new Thickness(0, 0, 0, 16) };
        texts.Children.Add(new TextBlock { Text = title, FontSize = 26, FontWeight = FontWeights.SemiBold, FontFamily = Ui.Display, Foreground = Ui.White(1) });
        var s = Ui.Text(sentence, 14, 0.78);
        s.TextWrapping = TextWrapping.WrapWholeWords;
        s.TextTrimming = TextTrimming.None;
        texts.Children.Add(s);
        head.Children.Add(texts.At(0, 0));
        if (right is not null)
        {
            right.VerticalAlignment = VerticalAlignment.Top;
            head.Children.Add(right.At(0, 1));
        }
        g.Children.Add(head.At(0));
        g.Children.Add(body.At(1));
        if (footer is not null) g.Children.Add(footer.At(2));
        return g;
    }

    /// <summary>The dark bar along the bottom of a tool: summary text on the left, buttons on the right, a thin meter.</summary>
    protected static (Border Bar, TextBlock Summary, ProgressBar Meter, StackPanel Buttons) FooterBar()
    {
        var summary = Ui.Text("", 13.5, 0.9);
        summary.VerticalAlignment = VerticalAlignment.Center;
        var meter = Ui.Meter(160);
        meter.Visibility = Visibility.Collapsed;
        meter.VerticalAlignment = VerticalAlignment.Center;
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
        var g = Ui.Columns(Ui.Star(), Ui.Auto, Ui.Auto);
        g.ColumnSpacing = 16;
        g.Children.Add(summary.At(0, 0));
        g.Children.Add(meter.At(0, 1));
        g.Children.Add(buttons.At(0, 2));
        var bar = new Border
        {
            Child = g,
            Background = Ui.Black(0.22),
            BorderBrush = Ui.White(0.1),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(16),
            Padding = new Thickness(18, 10, 12, 10),
            Margin = new Thickness(0, 14, 0, 0),
        };
        return (bar, summary, meter, buttons);
    }

    /// <summary>A list row surface (radius 12, white 7%).</summary>
    protected static Grid RowSurface(params GridLength[] columns)
    {
        var g = Ui.Columns(columns);
        g.ColumnSpacing = 12;
        g.Padding = new Thickness(12, 9, 14, 9);
        g.CornerRadius = new CornerRadius(12);
        g.Background = Ui.White(0.07);
        g.MinHeight = 52;
        return g;
    }

    protected static StackPanel TwoLines(string first = "", string second = "")
    {
        var s = new StackPanel { Spacing = 1, VerticalAlignment = VerticalAlignment.Center };
        s.Children.Add(Ui.Text(first, 14, 1, semibold: true));
        s.Children.Add(Ui.Text(second, 12.5, 0.7));
        return s;
    }

    protected static void SetLines(StackPanel s, string first, string? second)
    {
        ((TextBlock)s.Children[0]).Text = first;
        var t = (TextBlock)s.Children[1];
        t.Text = second ?? "";
        t.Visibility = Ui.Show(!string.IsNullOrEmpty(second));
    }

    /// <summary>A message line under a tool (errors and results from the view-model).</summary>
    protected TextBlock MessageText(INotifyPropertyChanged vm, string property, Func<string?> get)
    {
        var t = Ui.Text("", 13, 0.85);
        t.TextWrapping = TextWrapping.WrapWholeWords;
        Binder.On(vm, property, () =>
        {
            var m = get();
            if (!string.IsNullOrEmpty(m) && m != t.Text) ShellUi.ShowToast(m);
            t.Text = m ?? "";
        });
        t.Visibility = Visibility.Collapsed;
        return t;
    }

    /// <summary>Opens a confirmation sheet while a view-model flag is set.</summary>
    protected void BindConfirm(INotifyPropertyChanged vm, string property, Func<bool> isOpen, Func<Border> build, Action cancel)
    {
        Border? panel = null;
        Binder.On(vm, property, () =>
        {
            if (isOpen())
            {
                panel = build();
                Sheets.Open(panel, true, cancel);
            }
            else if (panel is not null)
            {
                Sheets.Close(panel);
                panel = null;
            }
        });
    }

    /// <summary>A round check box bound to a bool on a (possibly recycled) row item.</summary>
    protected static void BindCheck(RoundCheck check, Binder b, INotifyPropertyChanged item, string prop, Func<bool> get, Action<bool> set, string name)
    {
        check.SetName(name);
        EventHandler h = (_, _) => set(!get());
        b.Hook(() => check.Click += h, () => check.Click -= h);
        b.On(item, prop, () => check.State = get());
    }

    /// <summary>A ToggleSwitch bound two-way to a bool on a (possibly recycled) row item.</summary>
    protected static void BindSwitch(ToggleSwitch sw, Binder b, INotifyPropertyChanged item, string prop, Func<bool> get, Action<bool> set)
    {
        bool sync = false;
        RoutedEventHandler h = (_, _) => { if (!sync && sw.IsOn != get()) set(sw.IsOn); };
        b.Hook(() => sw.Toggled += h, () => sw.Toggled -= h);
        b.On(item, prop, () =>
        {
            sync = true;
            sw.IsOn = get();
            sync = false;
        });
    }

    protected static FrameworkElement LoadingView(string text)
    {
        var s = new StackPanel { Spacing = 12, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        s.Children.Add(new ProgressRing { IsActive = true, Width = 32, Height = 32 });
        s.Children.Add(Ui.Text(text, 13.5, 0.75));
        return s;
    }
}
