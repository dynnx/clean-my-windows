using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Spruce.App.Infrastructure;
using Spruce.App.Shell;
using Spruce.Presentation.Models;
using Spruce.Presentation.ViewModels;
using Windows.Foundation;
using Windows.System;

namespace Spruce.App.Pages;

/// <summary>
/// App Installer: the header ("App Installer", its sentence, a rounded search box top right), category chips and the
/// presets, then the apps by category in a responsive grid (3 columns at the default window) of selectable cards in
/// My Tools' card style (GridPageStyle) — the app's real icon (assets\art\apps\&lt;id&gt;.png, else our monogram on the
/// category colour), the name, two or three lines of description, the winget id, a glowing check when selected (the
/// card's rim brightens) and an Installed pill when the app is already there. A floating white "Install Selected (n)"
/// button sits bottom right over the grid while anything is ticked; installing turns the grid into the list of apps with
/// each one's live progress bar and status (Cancel), and "Done" goes back to the grid.
/// </summary>
public sealed partial class InstallerPage(ShellViewModel shell, InstallerViewModel vm, IShellUi shellUi) : ModulePage(shell, vm, shellUi)
{
    /// <summary>Card surface (the My Tools recipe, GridPageStyle): white 4.5 % fill, 1 px white 9 % rim, radius 16;
    /// selected: white 7 % fill and a brighter white 45 % rim.</summary>
    private const double CardFill = GridPageStyle.CardFill, CardHover = GridPageStyle.CardHover, CardRim = GridPageStyle.CardRim,
        CardRadius = GridPageStyle.CardRadius, SelectedFill = 0.07, SelectedRim = 0.45;

    /// <summary>Badge colours by category (catalog order): amber, green, blue, pink, cyan, violet, then spares.</summary>
    private static readonly string[] CategoryHues = ["#F59E0B", "#22C55E", "#3B82F6", "#EC4899", "#06B6D4", "#8B5CF6", "#EF4444", "#14B8A6"];

    private readonly Dictionary<string, ToggleButton> _cards = [];
    private readonly List<CardGrid> _grids = [];

    internal static string HueFor(int categoryIndex) => CategoryHues[(categoryIndex < 0 ? 0 : categoryIndex) % CategoryHues.Length];

    /// <summary>Each time the page is shown, which apps are installed is read again (one may have been removed in the
    /// Uninstaller or installed from My Tools meanwhile).</summary>
    public override void OnShown()
    {
        base.OnShown();
        _ = vm.RefreshInstalledAsync();
    }

    protected override FrameworkElement CreateOverview()
    {
        var root = Ui.Rows(Ui.Auto, Ui.Auto, Ui.Star());
        root.Padding = new Thickness(28, 18, 28, 16);
        root.Children.Add(Header().At(0));
        var filters = Filters();
        root.Children.Add(filters.At(1));

        var browse = Browse();
        var (install, cancel, done) = Buttons();
        var run = RunView(cancel, done);
        var loading = LoadingView(Loc.T("Loading"));
        var body = new Grid();
        body.Children.Add(browse);
        body.Children.Add(run);
        body.Children.Add(loading);
        body.Children.Add(FloatingInstall(install));
        root.Children.Add(body.At(2));

        bool first = true;
        Binder.On(vm, [nameof(InstallerViewModel.State), nameof(InstallerViewModel.IsLoading)], () =>
        {
            bool browsing = vm.IsBrowsing;
            loading.Visibility = Ui.Show(vm.IsLoading);
            filters.Visibility = Ui.Show(browsing);
            bool showRun = !browsing;
            if (showRun && run.Visibility != Visibility.Visible && !first) Motion.SlideIn(run, 10, 300);
            if (!showRun && browse.Visibility != Visibility.Visible && !first) Motion.SlideIn(browse, 10, 280);
            run.Visibility = Ui.Show(showRun);
            browse.Visibility = Ui.Show(browsing && !vm.IsLoading);
            first = false;
        });
        MessageText(vm, nameof(InstallerViewModel.Message), () => vm.Message);
        return root;
    }

    // ---------------- header + filters ----------------

    private Grid Header()
    {
        var head = Ui.Columns(Ui.Star(), Ui.Auto);
        head.ColumnSpacing = 16;
        head.Margin = new Thickness(0, 0, 0, 16);
        var texts = new StackPanel { Spacing = 4 };
        texts.Children.Add(GridPageStyle.HeaderTitle(vm.Descriptor.Title));
        texts.Children.Add(GridPageStyle.HeaderSentence(vm.Descriptor.Sub));
        head.Children.Add(texts.At(0, 0));

        var search = GridPageStyle.SearchBox(Loc.T("InstallerSearch"));
        search.Margin = new Thickness(0, 8, 0, 0);
        var setSearch = Ui.TwoWay(search, v => vm.SearchText = v);
        Binder.On(vm, nameof(InstallerViewModel.SearchText), () => setSearch(vm.SearchText));
        search.KeyDown += (_, e) =>
        {
            if (e.Key != VirtualKey.Escape || search.Text.Length == 0) return;
            search.Text = "";
            e.Handled = true;
        };
        Binder.On(vm, nameof(InstallerViewModel.State), () => search.IsEnabled = vm.IsBrowsing);
        head.Children.Add(search.At(0, 1));
        return head;
    }

    /// <summary>Category chips on one line, the presets (and Clear) under them.</summary>
    private StackPanel Filters()
    {
        var chips = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        Binder.OnCollection(vm.Chips, () =>
        {
            chips.Children.Clear();
            foreach (var c in vm.Chips) chips.Children.Add(Chip(c));
        });
        var chipScroll = new ScrollViewer
        {
            Content = chips,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollMode = ScrollMode.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalScrollMode = ScrollMode.Disabled,
            Padding = new Thickness(0, 0, 0, 6),
        };

        var presets = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        var label = Ui.Text(Loc.T("InstallerPresets"), 13, 0.7, semibold: true);
        label.VerticalAlignment = VerticalAlignment.Center;
        label.Margin = new Thickness(2, 0, 4, 0);
        Binder.OnCollection(vm.Presets, () =>
        {
            presets.Children.Clear();
            if (vm.Presets.Count == 0) return;
            presets.Children.Add(label);
            foreach (var p in vm.Presets)
            {
                var b = Ui.Pill(p.Name, PillKind.Secondary, vm.ApplyPresetCommand, null, p, 30);
                ToolTipService.SetToolTip(b, p.Description);
                AutomationProperties.SetHelpText(b, p.Description);
                presets.Children.Add(b);
            }
            presets.Children.Add(Ui.Pill(Loc.T("ClearSelection"), PillKind.Ghost, vm.ClearSelectionCommand, height: 30));
        });

        var s = new StackPanel { Spacing = 8, Margin = new Thickness(0, 0, 0, 14) };
        s.Children.Add(chipScroll);
        s.Children.Add(presets);
        return s;
    }

    private Button Chip(InstallerCategoryChip c)
    {
        var content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, VerticalAlignment = VerticalAlignment.Center };
        if (c.ColorIndex >= 0)
            content.Children.Add(new Ellipse { Width = 8, Height = 8, Fill = HighContrast.IsOn ? HighContrast.WindowText : Ui.Brush(HueFor(c.ColorIndex)), VerticalAlignment = VerticalAlignment.Center });
        content.Children.Add(new TextBlock { Text = c.Label, FontSize = 13.5, FontWeight = FontWeights.SemiBold, Foreground = Ui.White(0.95), VerticalAlignment = VerticalAlignment.Center });
        var b = new Button
        {
            Content = content,
            Height = 32,
            Padding = new Thickness(14, 0, 14, 0),
            CornerRadius = new CornerRadius(16),
            BorderThickness = new Thickness(1),
        };
        AutomationProperties.SetName(b, c.Label);
        b.Click += (_, _) => vm.SelectCategoryCommand.Execute(c.Name);
        Binder.On(vm, nameof(InstallerViewModel.CategoryFilter), () =>
        {
            bool on = vm.CategoryFilter == c.Name;
            Ui.Style(b, on ? Ui.White(0.2) : Ui.White(0.06), on ? Ui.White(0.24) : Ui.White(0.1), Ui.White(0.08), Ui.White(1), on ? Ui.White(0.4) : Ui.White(0.1));
            AutomationProperties.SetItemStatus(b, on ? Loc.T("InstallerSelectedA11y") : "");
        });
        return b;
    }

    // ---------------- the grid ----------------

    private Grid Browse()
    {
        // The bottom padding keeps the last row clear of the floating Install button.
        var sections = new StackPanel { Spacing = 22, Padding = new Thickness(0, 2, 0, 76) };
        var empty = Ui.Text(Loc.T("InstallerNoMatches"), 14, 0.78);
        empty.HorizontalAlignment = HorizontalAlignment.Center;
        empty.Margin = new Thickness(0, 40, 0, 0);
        Binder.OnCollection(vm.Categories, () =>
        {
            // Cached cards keep their bindings; detach them from the old sections before they go into the new ones.
            foreach (var g in _grids) g.Children.Clear();
            _grids.Clear();
            sections.Children.Clear();
            foreach (var cat in vm.Categories)
            {
                var section = new StackPanel { Spacing = 10 };
                var head = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
                head.Children.Add(new Ellipse { Width = 10, Height = 10, Fill = HighContrast.IsOn ? HighContrast.WindowText : Ui.Brush(HueFor(cat.ColorIndex)), VerticalAlignment = VerticalAlignment.Center });
                head.Children.Add(Ui.Text(cat.Name, 16, 1, semibold: true, display: true));
                var count = Ui.Text(cat.Apps.Count.ToString(System.Globalization.CultureInfo.CurrentCulture), 13, 0.6);
                count.VerticalAlignment = VerticalAlignment.Center;
                head.Children.Add(count);
                section.Children.Add(head);
                var grid = new CardGrid { MinItemWidth = 250, MaxColumns = 3, Spacing = 14 };
                foreach (var a in cat.Apps)
                {
                    if (!_cards.TryGetValue(a.Id, out var card)) _cards[a.Id] = card = Card(a);
                    grid.Children.Add(card);
                }
                _grids.Add(grid);
                section.Children.Add(grid);
                sections.Children.Add(section);
            }
        });
        Binder.On(vm, nameof(InstallerViewModel.NoMatches), () => empty.Visibility = Ui.Show(vm.NoMatches));
        var g = new Grid();
        g.Children.Add(Ui.Scroll(sections));
        g.Children.Add(empty);
        return g;
    }

    /// <summary>One app: its icon and the check (or Installed) on top, the name, the description, the winget id.</summary>
    private ToggleButton Card(InstallerAppViewModel a)
    {
        var g = Ui.Rows(Ui.Auto, Ui.Auto, Ui.Star(), Ui.Auto);

        var top = Ui.Columns(Ui.Auto, Ui.Star(), Ui.Auto);
        top.Children.Add(AppIcon(a, GridPageStyle.BadgeSize).At(0, 0));
        var (check, setCheck) = CheckBadge();
        check.VerticalAlignment = VerticalAlignment.Top;
        top.Children.Add(check.At(0, 2));
        var installed = Ui.Badge(Loc.T("InstallerInstalledBadge"), "safe");
        installed.VerticalAlignment = VerticalAlignment.Top;
        top.Children.Add(installed.At(0, 2));
        g.Children.Add(top.At(0));

        g.Children.Add(GridPageStyle.CardTitle(a.Name).At(1));
        g.Children.Add(GridPageStyle.CardDescription(a.Description).At(2));

        var id = Ui.Text(a.WingetId, 11.5, 0.5);
        id.Margin = new Thickness(0, 10, 0, 0);
        g.Children.Add(id.At(3));

        // The highlight along the inside top edge, then the content in its padding.
        var inner = new Grid();
        inner.Children.Add(GridPageStyle.TopHighlight(CardRadius));
        inner.Children.Add(new Border { Padding = new Thickness(18, 16, 16, 14), Child = g });

        var b = new ToggleButton
        {
            Content = inner,
            MinHeight = 178,
            Padding = new Thickness(0),
            CornerRadius = new CornerRadius(CardRadius),
            BorderThickness = new Thickness(1),
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            VerticalContentAlignment = VerticalAlignment.Stretch,
        };
        AutomationProperties.SetName(b, a.Name);
        AutomationProperties.SetHelpText(b, a.Description);
        b.Click += (_, _) =>
        {
            vm.Toggle(a.Id);
            b.IsChecked = a.IsSelected; // the view-model decides (installed apps and a running install say no)
        };
        Binder.On(a, [nameof(InstallerAppViewModel.IsSelected), nameof(InstallerAppViewModel.IsInstalled)], () => Apply());
        Binder.On(vm, nameof(InstallerViewModel.State), () => Apply());
        return b;

        void Apply()
        {
            bool on = a.IsSelected;
            b.IsChecked = on;
            b.IsEnabled = a.CanSelect && vm.IsBrowsing;
            Ui.StyleToggle(b, Ui.White(on ? SelectedFill : CardFill), Ui.White(on ? SelectedFill + 0.03 : CardHover), Ui.White(on ? SelectedFill : CardFill),
                Ui.White(1), Ui.White(on ? SelectedRim : CardRim));
            // The disabled look comes from opacity: the card's own colours are fixed.
            if (!HighContrast.IsOn)
            {
                b.Resources["ToggleButtonBackgroundDisabled"] = Ui.White(CardFill);
                b.Resources["ToggleButtonBorderBrushDisabled"] = Ui.White(CardRim);
            }
            b.Opacity = a.IsInstalled ? 0.72 : 1;
            check.Visibility = Ui.Show(!a.IsInstalled);
            installed.Visibility = Ui.Show(a.IsInstalled);
            setCheck(on);
        }
    }

    /// <summary>The app's real icon when the art set has it (assets\art\apps\&lt;catalog id&gt;.png), else our monogram.</summary>
    internal static FrameworkElement AppIcon(InstallerAppViewModel a, double size) =>
        GridPageStyle.AppIcon(a.Id, size, () => Monogram(a.Monogram, a.CategoryIndex, size));

    /// <summary>Our monogram on the category colour (light at the top, deeper at the bottom).</summary>
    internal static Border Monogram(string text, int categoryIndex, double size, double? radius = null)
    {
        var c = Ui.Hex(HueFor(categoryIndex));
        return new Border
        {
            Width = size,
            Height = size,
            CornerRadius = new CornerRadius(radius ?? size * 0.28),
            Background = HighContrast.IsOn ? HighContrast.Window : Ui.Gradient(Ui.Mix(c, Microsoft.UI.Colors.White, 0.3), Ui.Mix(c, Microsoft.UI.Colors.Black, 0.25), diagonal: false),
            BorderBrush = HighContrast.IsOn ? HighContrast.WindowText : Ui.White(0.22),
            BorderThickness = new Thickness(1),
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top,
            Child = new TextBlock
            {
                Text = text,
                FontSize = size * (text.Length switch { 1 => 0.46, 2 => 0.38, _ => 0.3 }),
                FontWeight = FontWeights.Bold,
                FontFamily = Ui.Display,
                Foreground = HighContrast.IsOn ? HighContrast.WindowText : Ui.White(1),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            },
        };
    }

    /// <summary>The round check top right: an empty ring, or, when selected, white with a dark check and a soft white
    /// glow around it. Returns the badge and its setter.</summary>
    private static (Grid Badge, Action<bool> Set) CheckBadge()
    {
        var g = new Grid { Width = 24, Height = 24 };
        var glowHost = new Grid { IsHitTestVisible = false };
        var ring = new Ellipse { Width = 24, Height = 24, StrokeThickness = 1.5 };
        var mark = Icons.Create("check", 14, HighContrast.IsOn ? HighContrast.Window : Ui.Brush(GridPageStyle.ButtonInk), 2.4);
        mark.HorizontalAlignment = HorizontalAlignment.Center;
        mark.VerticalAlignment = VerticalAlignment.Center;
        g.Children.Add(glowHost);
        g.Children.Add(ring);
        g.Children.Add(mark);
        var glow = GridPageStyle.AttachShadow(glowHost, ring, Microsoft.UI.Colors.White, blur: 12, offsetY: 0, opacity: 0);
        void Set(bool on)
        {
            if (HighContrast.IsOn)
            {
                ring.Fill = on ? HighContrast.WindowText : HighContrast.Window;
                ring.Stroke = HighContrast.WindowText;
            }
            else
            {
                ring.Fill = on ? Ui.White(1) : Ui.Transparent;
                ring.Stroke = on ? Ui.White(1) : Ui.White(0.35);
            }
            mark.Visibility = Ui.Show(on);
            if (glow is not null) glow.Opacity = on ? 0.9f : 0f;
        }
        return (g, Set);
    }

    // ---------------- the run ----------------

    /// <summary>While installing and after: every app of the run with its live status, the overall meter on top.</summary>
    private Border RunView(Button cancel, Button done)
    {
        var title = Ui.Text("", 18, 1, semibold: true, display: true);
        var line = Ui.Text("", 13.5, 0.8);
        line.TextWrapping = TextWrapping.WrapWholeWords;
        line.TextTrimming = TextTrimming.None;
        var meter = Ui.Meter();
        meter.Margin = new Thickness(0, 6, 0, 2);
        Binder.On(vm, [nameof(InstallerViewModel.State), nameof(InstallerViewModel.ProgressText), nameof(InstallerViewModel.ResultText), nameof(InstallerViewModel.OverallProgress)], () =>
        {
            title.Text = vm.IsFinished ? Loc.T("InstallerFinishedTitle") : Loc.T("InstallerProgressTitle");
            line.Text = vm.IsFinished ? vm.ResultText ?? "" : vm.ProgressText;
            meter.Value = vm.OverallProgress;
            meter.Visibility = Ui.Show(vm.IsInstalling);
        });

        var factory = RowFactory.For<Grid, InstallerAppViewModel>(
            () =>
            {
                var g = RowSurface(Ui.Auto, Ui.Star(), Ui.Auto);
                g.Children.Add(new Border().At(0, 0));
                g.Children.Add(TwoLines().At(0, 1));
                var right = new Grid { Width = 150, VerticalAlignment = VerticalAlignment.Center };
                right.Children.Add(Ui.Meter(150));
                right.Children.Add(new Border { HorizontalAlignment = HorizontalAlignment.Right });
                g.Children.Add(right.At(0, 2));
                return g;
            },
            (g, a, b) =>
            {
                ((Border)g.Children[0]).Child = AppIcon(a, 32);
                var lines = (StackPanel)g.Children[1];
                var right = (Grid)g.Children[2];
                var rowMeter = (ProgressBar)right.Children[0];
                var glyph = (Border)right.Children[1];
                AutomationProperties.SetName(g, a.Name);
                InstallPhase? shown = null;
                b.On(a, [nameof(InstallerAppViewModel.Phase), nameof(InstallerAppViewModel.StatusText), nameof(InstallerAppViewModel.Progress)], () =>
                {
                    SetLines(lines, a.Name, a.StatusText);
                    var status = (TextBlock)lines.Children[1];
                    status.Foreground = HighContrast.IsOn ? HighContrast.WindowText
                        : a.Phase == InstallPhase.Failed ? Ui.Danger
                        : a.Phase is InstallPhase.Installed or InstallPhase.InstalledRestart ? Ui.Safe
                        : Ui.White(0.72);
                    status.TextWrapping = TextWrapping.WrapWholeWords;
                    ToolTipService.SetToolTip(status, a.StatusText);
                    AutomationProperties.SetItemStatus(g, a.StatusText ?? "");
                    rowMeter.Value = a.Progress;
                    rowMeter.Visibility = Ui.Show(a.IsActive);
                    if (shown != a.Phase)
                    {
                        shown = a.Phase;
                        glyph.Child = a.IsActive ? null : StatusGlyph(a.Phase);
                    }
                });
            });
        factory.SelectAll = () => { }; // the run's list is not a selection
        var (list, _) = RowFactory.List(factory, vm.Queue, 6);

        var notes = Ui.Text(Loc.T("InstallerUacNote") + " " + Loc.T("InstallerUndoNote"), 12.5, 0.66);
        notes.TextWrapping = TextWrapping.WrapWholeWords;
        notes.TextTrimming = TextTrimming.None;

        // Cancel while installing, Done when finished: bottom right of the run, where the floating button was.
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, VerticalAlignment = VerticalAlignment.Bottom };
        buttons.Children.Add(cancel);
        buttons.Children.Add(done);
        var foot = Ui.Columns(Ui.Star(), Ui.Auto);
        foot.ColumnSpacing = 16;
        foot.Margin = new Thickness(0, 10, 0, 0);
        notes.VerticalAlignment = VerticalAlignment.Center;
        foot.Children.Add(notes.At(0, 0));
        foot.Children.Add(buttons.At(0, 1));

        var g = Ui.Rows(Ui.Auto, Ui.Auto, Ui.Auto, Ui.Star(), Ui.Auto);
        g.RowSpacing = 6;
        g.Children.Add(title.At(0));
        g.Children.Add(line.At(1));
        g.Children.Add(meter.At(2));
        list.Margin = new Thickness(0, 8, 0, 0);
        g.Children.Add(list.At(3));
        g.Children.Add(foot.At(4));
        var card = GridPageStyle.Card(g, new Thickness(18, 16, 18, 14), hover: false);
        card.Visibility = Visibility.Collapsed;
        return card;
    }

    private static FrameworkElement? StatusGlyph(InstallPhase? phase)
    {
        var (icon, brush) = phase switch
        {
            InstallPhase.Installed or InstallPhase.InstalledRestart => ("check", Ui.Safe),
            InstallPhase.AlreadyInstalled => ("check", Ui.White(0.6)),
            InstallPhase.Failed => ("x", Ui.Danger),
            InstallPhase.Cancelled => ("minus", Ui.White(0.6)),
            InstallPhase.Queued => ("clock", Ui.White(0.5)),
            _ => ((string?)null, Ui.White(1)),
        };
        if (icon is null) return null;
        return Icons.Create(icon, 18, HighContrast.IsOn ? HighContrast.WindowText : brush, 2);
    }

    // ---------------- the buttons ----------------

    /// <summary>Install Selected (the floating button), Cancel and Done (the run's), with focus following the run.</summary>
    private (Button Install, Button Cancel, Button Done) Buttons()
    {
        var install = GridPageStyle.WhiteButton("", 14);
        install.Padding = new Thickness(22, 10, 22, 10);
        var cancel = Ui.Pill(Loc.T("Cancel"), PillKind.Secondary, vm.CancelCommand, height: 34);
        var done = GridPageStyle.WhiteButton(Loc.T("Done"));
        done.Command = vm.FinishCommand;
        install.Command = vm.InstallSelectedCommand;
        ToolTipService.SetToolTip(install, Loc.T("InstallerUacNote"));
        InstallerState? last = null;
        Binder.On(vm, nameof(InstallerViewModel.State), () =>
        {
            var now = vm.State;
            if (last is { } before && before != now)
            {
                // Read before the new state's buttons show: was focus on this page (or in the button that is going away)?
                bool ours = FocusIsOursOrLost();
                if (now == InstallerState.Installing) Announce.Say(this, Loc.T("InstallerProgressTitle"));
                // After this pass's layout, so the button that is now visible can take focus.
                if (ours) DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () => FocusFor(now, install, cancel, done));
            }
            last = now;
        });
        Binder.On(vm, [nameof(InstallerViewModel.State), nameof(InstallerViewModel.SelectedCount), nameof(InstallerViewModel.SelectionSummary),
            nameof(InstallerViewModel.InstallButtonText)], () =>
        {
            GridPageStyle.SetLabel(install, vm.InstallButtonText);
            AutomationProperties.SetHelpText(install, vm.HasSelection ? Loc.F("InstallerSelectedWithNote", vm.SelectionSummary, Loc.T("InstallerUacNote")) : "");
            cancel.Visibility = Ui.Show(vm.IsInstalling);
            done.Visibility = Ui.Show(vm.IsFinished);
        });
        return (install, cancel, done);
    }

    /// <summary>The floating "Install Selected (n)" button: white, dark text, a soft shadow, bottom right over the grid;
    /// it shows while the grid is up and something is ticked.</summary>
    private Grid FloatingInstall(Button install)
    {
        var host = new Grid
        {
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Bottom,
            Margin = new Thickness(0, 0, 6, 10),
            Visibility = Visibility.Collapsed,
        };
        var shadowHost = new Grid { IsHitTestVisible = false };
        var plate = new Rectangle { RadiusX = 8, RadiusY = 8, Fill = HighContrast.IsOn ? HighContrast.ButtonFace : Ui.White(1), IsHitTestVisible = false };
        host.Children.Add(shadowHost);
        host.Children.Add(plate);
        host.Children.Add(install);
        GridPageStyle.AttachShadow(shadowHost, plate, Microsoft.UI.Colors.Black, blur: 24, offsetY: 8, opacity: 0.45f);
        Binder.On(vm, [nameof(InstallerViewModel.State), nameof(InstallerViewModel.SelectedCount)], () =>
        {
            bool show = vm.IsBrowsing && vm.HasSelection;
            bool was = host.Visibility == Visibility.Visible;
            host.Visibility = Ui.Show(show);
            if (show && !was) Motion.SlideIn(host, 12, 260);
        });
        return host;
    }

    /// <summary>
    /// Keyboard focus follows the run: Cancel while installing, Done when finished, back on the grid the Install pill
    /// (or the first app that can be ticked when nothing is ticked). Pressing the pill that then collapses would
    /// otherwise drop focus to the window and send Tab back to the top.
    /// </summary>
    private void FocusFor(InstallerState s, Button install, Button cancel, Button done)
    {
        if (vm.State != s || XamlRoot is null || Visibility != Visibility.Visible) return;
        if (!FocusIsOursOrLost()) return;
        Control? target = s switch
        {
            InstallerState.Installing => cancel,
            InstallerState.Finished => done,
            _ => install.IsEnabled ? install : FirstCard(),
        };
        if (target is not { IsEnabled: true, Visibility: Visibility.Visible } || !target.Focus(FocusState.Keyboard))
            install.Focus(FocusState.Keyboard);
    }

    /// <summary>The first app card that can be ticked, in grid order.</summary>
    private ToggleButton? FirstCard() =>
        _grids.SelectMany(g => g.Children).OfType<ToggleButton>().FirstOrDefault(b => b.IsEnabled && b.Visibility == Visibility.Visible);

    /// <summary>True when focus is on this page, sits in something now hidden, or is gone; a user working elsewhere
    /// (the sidebar, a sheet) keeps their place.</summary>
    private bool FocusIsOursOrLost()
    {
        if (XamlRoot is null) return false;
        if (Microsoft.UI.Xaml.Input.FocusManager.GetFocusedElement(XamlRoot) is not DependencyObject focused) return true;
        for (var p = focused; p is not null; p = VisualTreeHelper.GetParent(p))
        {
            if (p == this) return true;
            if (p is UIElement { Visibility: Visibility.Collapsed }) return true;
        }
        return false;
    }

    /// <summary>Equal-width cards in up to <see cref="MaxColumns"/> columns, each row as tall as its tallest card.</summary>
    private sealed partial class CardGrid : Panel
    {
        public double MinItemWidth { get; set; } = 250;
        public int MaxColumns { get; set; } = 3;
        public double Spacing { get; set; } = 14;

        private int Columns(double width)
        {
            if (double.IsInfinity(width) || width <= 0) return Math.Max(1, MaxColumns);
            int n = (int)Math.Floor((width + Spacing) / (MinItemWidth + Spacing));
            return Math.Clamp(n, 1, Math.Max(1, MaxColumns));
        }

        private double CellWidth(double width, int columns) =>
            double.IsInfinity(width) ? MinItemWidth : Math.Max(0, (width - (columns - 1) * Spacing) / columns);

        protected override Size MeasureOverride(Size availableSize)
        {
            int cols = Columns(availableSize.Width);
            double cell = CellWidth(availableSize.Width, cols);
            var visible = Children.Where(c => c.Visibility != Visibility.Collapsed).ToList();
            double height = 0;
            for (int start = 0; start < visible.Count; start += cols)
            {
                double row = 0;
                foreach (var c in visible.Skip(start).Take(cols))
                {
                    c.Measure(new Size(cell, double.PositiveInfinity));
                    row = Math.Max(row, c.DesiredSize.Height);
                }
                height += row + (start + cols < visible.Count ? Spacing : 0);
            }
            double width = double.IsInfinity(availableSize.Width) ? cols * cell + (cols - 1) * Spacing : availableSize.Width;
            return new Size(width, height);
        }

        protected override Size ArrangeOverride(Size finalSize)
        {
            int cols = Columns(finalSize.Width);
            double cell = CellWidth(finalSize.Width, cols);
            var visible = Children.Where(c => c.Visibility != Visibility.Collapsed).ToList();
            double y = 0;
            for (int start = 0; start < visible.Count; start += cols)
            {
                var row = visible.Skip(start).Take(cols).ToList();
                double h = row.Max(c => c.DesiredSize.Height);
                for (int k = 0; k < row.Count; k++) row[k].Arrange(new Rect(k * (cell + Spacing), y, cell, h));
                y += h + Spacing;
            }
            return finalSize;
        }
    }
}
